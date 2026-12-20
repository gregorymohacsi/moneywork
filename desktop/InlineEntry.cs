using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    sealed class PostingValues {
        public readonly long Account;
        public readonly string Date,Payee,Amount,Category,Memo;
        public PostingValues(long account,string date,string payee,decimal signed,string category,string memo){
            Account=account;Date=date;Payee=payee.Trim();Amount=signed.ToString("0.00",CultureInfo.InvariantCulture);
            Category=category.Trim();Memo=memo.Trim();
        }
        public bool Same(PostingValues v){
            return Account==v.Account&&Date==v.Date&&Payee==v.Payee&&Amount==v.Amount&&Category==v.Category&&Memo==v.Memo;
        }
    }
    sealed class PostingReview {
        readonly PostingValues values;
        string token;
        readonly long revision;
        public readonly bool Duplicate;
        Dictionary<string,object> Read(string action,long? expected){
            var v=values;
            return AccountAction(v.Account,action,"date",v.Date,"payee",v.Payee,"amount",v.Amount,"category",v.Category,"memo",v.Memo,"expected_revision",expected);
        }
        static string Status(Dictionary<string,object> answer){
            return (string)Core.Dict(Core.Arr(answer["rows"]).Single())["status"];
        }
        public PostingReview(PostingValues v){
            values=v;
            var preview=Read("preview_transaction",null);
            revision=Core.Num(preview["revision"]);
            var status=Status(preview);
            if(status!="new"&&status!="possible_duplicate")throw new Exception("This entry cannot be posted: "+status);
            Duplicate=status=="possible_duplicate";
        }
        public bool Matches(PostingValues v){return values.Same(v);}
        public long Post(){
            // Only explicit approval creates a durable token. Retry the same
            // token if the reply is interrupted after the core has committed.
            if(token==null){
                var draft=Read("draft_transaction",revision);
                if(Status(draft)!=(Duplicate?"possible_duplicate":"new"))throw new Exception("Posting changed. Prepare a fresh draft.");
                token=(string)draft["token"];
            }
            var result=AccountAction(values.Account,"commit","token",token,"rows",new[]{0},"approve",true,"confirm_duplicates",Duplicate);
            return Core.Num(Core.Arr(result["entry_ids"]).Single());
        }
        public static bool Stale(Exception e){return e.Message.IndexOf("Prepare a fresh draft",StringComparison.OrdinalIgnoreCase)>=0;}
    }
    sealed class InlineDraft {
        public long AccountId,Revision;
        public Row Existing;
        public readonly List<Control> Order=new List<Control>();
        public bool Busy;
        public Button Enter,Split,Cancel;
        public DataGridRow Container;
        public readonly DateInput Date=new DateInput(); public readonly TextBox Payee=new TextBox(),Payment=new TextBox(),Deposit=new TextBox(),Memo=new TextBox{MaxLength=2048};
        public readonly ComboBox Category=new ComboBox{IsEditable=true};
        public readonly Grid Fields=new Grid();
        public readonly Border Frame=new Border{BorderThickness=new Thickness(3,1,0,1),BorderBrush=Appearance.Get("Accent"),Background=Appearance.Get("Editor"),Padding=new Thickness(0,2,2,2)};
        public readonly TextBlock Note=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,0,4,0),VerticalAlignment=VerticalAlignment.Center,Foreground=Appearance.Get("Ink")};
        public Button Post;
        public PostingReview Review;
        public ScrollViewer Scroller;
    }
    StackPanel inlineHost;
    InlineDraft inlineDraft;
    Window testSplit;
    UIElement InlineHost(){
        inlineHost=new StackPanel();inlineHost.Children.Add(RegisterEntryLink());return inlineHost;
    }
    static FrameworkElement EntryField(string caption,Control field){
        var group=new DockPanel{Margin=new Thickness(2,0,2,0)};
        var label=new Label{Content=caption,Target=field,FontSize=DesktopType.Helper,FontWeight=FontWeights.SemiBold,Padding=new Thickness(1,0,1,1)};
        AutomationProperties.SetName(field,caption.Replace("_",""));
        DockPanel.SetDock(label,Dock.Top);group.Children.Add(label);group.Children.Add(field);
        return group;
    }
    static FrameworkElement InlineField(string name,Control field,bool labelled){
        var group=new DockPanel{Margin=new Thickness(2,1,2,1)};
        AutomationProperties.SetName(field,name);
        field.ToolTip=name;
        if(labelled){
            group.Children.Add(new Label{Content=name,Target=field,Foreground=Appearance.Get("Ink"),VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(3,0,6,0)});
        }
        group.Children.Add(field);
        return group;
    }
    void OpenInline(){
        RequireAccount();tabs.SelectedIndex=1;
        if(inlineDraft!=null){
            if(inlineDraft.Existing!=null){ResumeEdit();return;}
            if(Selected.Id!=inlineDraft.AccountId)list.SelectedItem=accounts.Single(a=>a.Id==inlineDraft.AccountId);
            FocusInline(inlineDraft.Date);return;
        }
        var d=new InlineDraft{AccountId=Selected.Id};inlineDraft=d;
        d.Date.Text=demo?asOf.Text:AkahuReader.Today.ToString("yyyy-MM-dd");
        d.Category.ItemsSource=Categories;d.Category.Text="Uncategorised";
        var hints=register.ItemsSource.Cast<Row>().Where(r=>r.Id>0).Reverse().Select(r=>r.Payee).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        d.Payee.PreviewKeyDown+=(s,e)=>{
            if(e.Key!=Key.Down||d.Payee.Text.Length==0)return;
            string term=d.Payee.Text.Substring(0,d.Payee.SelectionLength>0?d.Payee.SelectionStart:d.Payee.Text.Length);
            var found=hints.Where(x=>x.StartsWith(term,StringComparison.OrdinalIgnoreCase)).ToList();
            if(found.Count==0)return;int i=(found.IndexOf(d.Payee.Text)+1)%found.Count;
            d.Payee.Text=found[i];d.Payee.Select(term.Length,d.Payee.Text.Length-term.Length);e.Handled=true;
        };
        d.Payee.ToolTip="Type a payee prefix and press Down to cycle through past payees.";
        d.Payment.TextAlignment=d.Deposit.TextAlignment=TextAlignment.Right;
        var inputs=new[]{d.Date,d.Payee,d.Payment,d.Deposit};
        var names=new[]{"Date","Payee","Payment","Deposit"};
        for(int i=0;i<inputs.Length;i++)d.Fields.Children.Add(InlineField(names[i],inputs[i],false));
        d.Order.AddRange(inputs);
        var panel=new StackPanel();d.Frame.Child=panel;
        panel.Children.Add(d.Fields);
        // Payment and deposit have their own cue even when their headers
        // are out of view or a custom layout hides the payee.
        for(int i=0;i<inputs.Length;i++){
            var box=inputs[i];var wrap=(DockPanel)d.Fields.Children[i];wrap.Children.Remove(box);
            var cell=new Grid();cell.Children.Add(box);
            var hint=new TextBlock{Text=names[i],Foreground=Appearance.Get("Muted"),Margin=new Thickness(6,0,5,0),
                IsHitTestVisible=false,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=i<2?HorizontalAlignment.Left:HorizontalAlignment.Right};
            Action update=()=>hint.Visibility=box.Text.Length==0&&!box.IsKeyboardFocusWithin?Visibility.Visible:Visibility.Collapsed;
            box.TextChanged+=(s,e)=>update();box.IsKeyboardFocusWithinChanged+=(s,e)=>update();
            update();cell.Children.Add(hint);wrap.Children.Add(cell);
        }
        var fields=new Grid();
        fields.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
        fields.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(3,GridUnitType.Star)});
        fields.Children.Add(InlineField("Category",d.Category,true));var memo=InlineField("Memo",d.Memo,true);
        Grid.SetColumn(memo,1);fields.Children.Add(memo);panel.Children.Add(fields);
        d.Order.Add(d.Category);d.Order.Add(d.Memo);
        InlineActions(d,panel);
        d.Frame.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler((s,e)=>InvalidateReview(d)));
        d.Category.SelectionChanged+=(s,e)=>InvalidateReview(d);
        registerAdd.Visibility=Visibility.Collapsed;inlineHost.Children.Add(d.Frame);
        d.Fields.LayoutUpdated+=AlignInlineFields;AlignInlineFields(null,EventArgs.Empty);
        FocusInline(d.Date);
    }
    void InlineActions(InlineDraft d,StackPanel panel){
        var bar=new DockPanel{Margin=new Thickness(1,0,1,0)};
        d.Enter=Btn("_Enter",()=>AcceptInline(d));
        d.Enter.ToolTip=d.Existing==null?"Review before posting (Enter)":"Save edits (Enter)";
        d.Post=Btn("_Post transaction",()=>CommitInline(d));d.Post.Visibility=Visibility.Collapsed;
        d.Split=Btn("_Split…",()=>{if(d.Existing==null)ExpandInline(d,true);else SplitExisting(d);});
        d.Cancel=Btn("Cancel",()=>CloseInline(true));d.Cancel.ToolTip="Discard changes (Esc)";
        foreach(var button in new[]{d.Enter,d.Post,d.Split,d.Cancel}){
            button.MinWidth=63;button.Padding=new Thickness(8,2,8,2);
            bar.Children.Add(button);d.Order.Add(button);
        }
        bar.Children.Add(d.Note);panel.Children.Add(bar);
        AutomationProperties.SetLiveSetting(d.Note,AutomationLiveSetting.Polite);
        KeyboardNavigation.SetTabNavigation(d.Frame,KeyboardNavigationMode.Cycle);
        for(int i=0;i<d.Order.Count;i++)KeyboardNavigation.SetTabIndex(d.Order[i],i);
        d.Frame.PreviewKeyDown+=(s,e)=>{
            if(d.Category.IsDropDownOpen||((DateInput)d.Date).Browsing)return;
            if(e.Key==Key.Escape){e.Handled=true;CloseInline(true);return;}
            if(e.Key==Key.Enter&&e.IsRepeat){e.Handled=true;return;}
            if(e.Key==Key.Tab&&(Keyboard.Modifiers==ModifierKeys.None||Keyboard.Modifiers==ModifierKeys.Shift)){
                var current=d.Order.FirstOrDefault(x=>x.IsKeyboardFocusWithin||e.OriginalSource==x);
                if(current!=null){e.Handled=true;FocusInline(NextInline(d,current,Keyboard.Modifiers==ModifierKeys.Shift));}
            }else if(e.Key==Key.Enter&&!(e.OriginalSource is Button)&&!d.Order.OfType<Button>().Any(b=>b.IsKeyboardFocusWithin)){
                e.Handled=true;AcceptInline(d);
            }
        };
    }
    static Control NextInline(InlineDraft d,Control field,bool back){
        int step=back?-1:1,index=d.Order.IndexOf(field);
        for(int i=0;i<d.Order.Count;i++){
            index=(index+step+d.Order.Count)%d.Order.Count;
            var x=d.Order[index];if(x.Visibility==Visibility.Visible&&x.IsEnabled)return x;
        }
        return field;
    }
    void FocusInline(Control field){
        FocusManager.SetFocusedElement(this,field);field.Focus();
        var text=field as TextBox;if(text!=null)text.SelectAll();
    }
    void AcceptInline(InlineDraft d){
        if(inlineDraft!=d||d.Busy)return;
        if(d.Existing!=null){SaveCategory(d);return;}
        if(d.Review==null)ReviewInline(d);else CommitInline(d);
    }
    // Use the live header widths and order. Keep all four inputs reachable in narrow,
    // horizontally scrolled or customized layouts where a matching header is offscreen.
    void AlignInlineFields(object sender,EventArgs e){
        var d=inlineDraft;if(d==null||d.Existing!=null)return;
        string[] names={"Date","Payee","Payment","Deposit"};
        var widths=new List<GridLength>();int[] positions=new int[names.Length];
        var columns=register.Columns.Where(c=>c.Visibility==Visibility.Visible).OrderBy(c=>c.DisplayIndex).ToArray();
        var scroll=d.Scroller??(d.Scroller=VisualControls<ScrollViewer>(register).FirstOrDefault());
        double occupied=Math.Max(0,register.CellsPanelHorizontalOffset-d.Frame.BorderThickness.Left-d.Frame.Padding.Left);
        bool aligned=scroll!=null&&scroll.HorizontalOffset<1&&columns.All(c=>!Double.IsNaN(c.ActualWidth))&&names.All(n=>columns.Any(c=>c.SortMemberPath==n));
        if(aligned){
            widths.Add(new GridLength(Math.Max(0,occupied)));
            foreach(var col in columns){
                int i=Array.IndexOf(names,col.SortMemberPath);if(i>=0)positions[i]=widths.Count;
                double w=col.ActualWidth;
                if(widths.Count==1)w=Math.Max(1,w-d.Frame.BorderThickness.Left-d.Frame.Padding.Left-2);
                occupied+=w;widths.Add(new GridLength(w));
                if(i>=0&&(col.ActualWidth<(i==0?116:58)||occupied>d.Frame.ActualWidth-1))aligned=false;
                if(positions.All(p=>p>0))break;
            }
        }
        if(!aligned){widths.Clear();for(int i=0;i<4;i++){positions[i]=i;widths.Add(new GridLength(i==1?2:1,GridUnitType.Star));}}
        // Use adjacent space for the payee when Category sits immediately to its right.
        int span=aligned&&positions[1]<columns.Length&&columns[positions[1]].SortMemberPath=="Category"?2:1;
        if(Grid.GetColumnSpan(d.Fields.Children[1])!=span)Grid.SetColumnSpan(d.Fields.Children[1],span);
        var defs=d.Fields.ColumnDefinitions;
        if(defs.Count!=widths.Count){defs.Clear();foreach(var width in widths)defs.Add(new ColumnDefinition{Width=width});}
        else for(int i=0;i<widths.Count;i++)if(defs[i].Width!=widths[i])defs[i].Width=widths[i];
        for(int i=0;i<4;i++)if(Grid.GetColumn(d.Fields.Children[i])!=positions[i])Grid.SetColumn(d.Fields.Children[i],positions[i]);
    }
    void InvalidateReview(InlineDraft d){
        d.Review=null;d.Post.Visibility=Visibility.Collapsed;d.Enter.Visibility=Visibility.Visible;
        d.Note.Foreground=Appearance.Get("Ink");d.Note.Text="";
    }
    void CheckContext(InlineDraft d){
        if(inlineDraft!=d||Selected==null||Selected.Id!=d.AccountId)throw new Exception("Return to the draft's account to continue, or cancel it.");
    }
    PostingValues InlineValues(InlineDraft d){
        CheckContext(d);string date=InputDate(d.Date);bool debit=!String.IsNullOrWhiteSpace(d.Payment.Text);
        if(debit==!String.IsNullOrWhiteSpace(d.Deposit.Text))throw new Exception("Enter either a payment or a deposit.");
        return new PostingValues(d.AccountId,date,d.Payee.Text,debit?-InputAmount(d.Payment,false):InputAmount(d.Deposit,false),d.Category.Text,d.Memo.Text);
    }
    void ReviewInline(InlineDraft d){
        try{
            var v=InlineValues(d);if(d.Review==null||!d.Review.Matches(v))d.Review=new PostingReview(v);
            d.Note.Foreground=Appearance.Get(d.Review.Duplicate?"Warning":"Ink");
            d.Note.Text=(d.Review.Duplicate?"Possible duplicate. Post only for a separate payment or deposit. ":"Ready to post. ")+v.Date+"   "+v.Payee+"   "+Core.Unit+" "+v.Amount+"   "+v.Category;
            d.Post.Content=d.Review.Duplicate?"_Post separate transaction":"_Post transaction";d.Enter.Visibility=Visibility.Collapsed;d.Post.Visibility=Visibility.Visible;FocusInline(d.Post);
        }catch(Exception ex){d.Note.Foreground=Appearance.Get("Danger");d.Note.Text=ex.Message;}
    }
    void CommitInline(InlineDraft d){
        if(inlineDraft!=d||d.Review==null||d.Busy)return;
        try{
            if(!d.Review.Matches(InlineValues(d))){InvalidateReview(d);return;}
            d.Busy=true;long id=d.Review.Post();CloseInline(false);DisplayNewPosting(d.AccountId,id);
        }catch(Exception ex){d.Busy=false;if(PostingReview.Stale(ex))InvalidateReview(d);d.Note.Foreground=Appearance.Get("Danger");d.Note.Text=ex.Message;}
    }
    void FullEntry(){if(inlineDraft==null||inlineDraft.Existing!=null)RegisterEntry(false);else ExpandInline(inlineDraft,false);}
    void ExpandInline(InlineDraft d,bool split){
        try{CheckContext(d);if(!String.IsNullOrWhiteSpace(d.Payment.Text)&&!String.IsNullOrWhiteSpace(d.Deposit.Text))throw new Exception("Choose one amount before opening the form.");
            RegisterEntry(false,d,split);
        }catch(Exception ex){d.Note.Foreground=Appearance.Get("Danger");d.Note.Text=ex.Message;}
    }
    void CloseInline(bool focus){
        var d=inlineDraft;if(d==null)return;d.Fields.LayoutUpdated-=AlignInlineFields;inlineDraft=null;
        if(d.Existing!=null){DetachEdit(d);registerAdd.Visibility=Visibility.Visible;if(focus)FocusRegisterRow(d.Existing);return;}
        inlineHost.Children.Remove(d.Frame);registerAdd.Visibility=Visibility.Visible;if(focus)registerAdd.Focus();
    }
    void DisplayNewPosting(long account,long id){
        LoadAccounts();list.SelectedItem=accounts.Single(a=>a.Id==account);tabs.SelectedIndex=1;
        var row=register.Items.Cast<Row>().SingleOrDefault(r=>r.Id==id);
        if(row==null){registerDetails.Text="Transaction saved. The current register filters hide this posting.";registerAdd.Focus();return;}
        FocusRegisterRow(row);
    }
 }
}
