using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 sealed class EntryForm : Window {
    readonly Grid fields=new Grid();
    readonly TextBlock problem=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Appearance.Get("Danger")};
    readonly StackPanel actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};

    Control initial;
    public EntryForm(string title,string context){
        Title=title;Width=495;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;DesktopType.WindowText(this);
        Background=Appearance.Get("Chrome");
        var page=new StackPanel{Background=Appearance.Get("Chrome")};Content=page;
        var sheet=new StackPanel{Background=Appearance.Get("Paper")};page.Children.Add(sheet);
        var body=new StackPanel{Margin=new Thickness(18,14,18,14)};sheet.Children.Add(body);
        body.Children.Add(DesktopType.Text("MWTitle",title));
        body.Children.Add(new TextBlock{Text=context,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,12)});
        fields.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto,MinWidth=128});fields.ColumnDefinitions.Add(new ColumnDefinition());
        body.Children.Add(fields);problem.Name="Validation";problem.Visibility=Visibility.Collapsed;body.Children.Add(problem);
        actions.Margin=new Thickness(12,6,12,6);page.Children.Add(actions);
        Foreground=Appearance.Get("Ink");
        Loaded+=(s,e)=>{if(initial!=null)Keyboard.Focus(initial);};
    }
    public void StartWith(Control control){
        initial=control;FocusManager.SetFocusedElement(this,control);
    }
    public void PrimaryText(string caption){
        actions.Children.OfType<Button>().Single(b=>b.IsDefault).Content=caption;
    }
    public Button ActionButton(string caption,Action action){
        var button=new Button{Content=caption,MinWidth=75,Padding=new Thickness(8,3,8,3),Margin=new Thickness(3)};
        actions.Children.Add(button);
        button.Click+=(s,e)=>{
            ClearProblem();
            try{action();}catch(Exception ex){ShowProblem(ex.Message);}
        };
        return button;
    }
    public void HelpButton(Action show){
        var button=new Button{Content="_Help (F1)",Padding=new Thickness(8,3,8,3),Margin=new Thickness(3,3,16,3)};
        button.Click+=(s,e)=>show();
        actions.Children.Insert(0,button);
    }
    public void ScrollFields(double heightLimit,double minHeight){
        // Keep the commands visible if the fields grow taller than the desktop.
        var page=(StackPanel)Content;Content=null;page.Children.Remove(actions);
        var frame=new DockPanel{MinHeight=Math.Min(minHeight,heightLimit),MaxHeight=heightLimit,Background=Background};
        DockPanel.SetDock(actions,Dock.Bottom);frame.Children.Add(actions);
        frame.Children.Add(new ScrollViewer{Content=page,Background=Appearance.Get("Paper"),HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        Content=frame;
    }
    void ShowProblem(string message){
        problem.Text=message;problem.Margin=new Thickness(0,8,0,0);problem.Visibility=Visibility.Visible;
        if(IsLoaded)Dispatcher.BeginInvoke(new Action(()=>problem.BringIntoView()));
    }
    public void StartOnDefault(){
        StartWith(actions.Children.OfType<Button>().Single(b=>b.IsDefault));
    }
    public void Field(string caption,Control control){
        int n=fields.RowDefinitions.Count;fields.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var label=new Label{Content=caption,Target=control,Padding=new Thickness(0,4,5,4),VerticalAlignment=VerticalAlignment.Center};
        control.MinHeight=25;control.Margin=new Thickness(0,3,0,3);Grid.SetRow(label,n);Grid.SetRow(control,n);Grid.SetColumn(control,1);
        fields.Children.Add(label);fields.Children.Add(control);if(initial==null && control.IsEnabled)StartWith(control);
    }
    public void ShowField(Control control,bool visible){
        int row=Grid.GetRow(control);foreach(UIElement item in fields.Children)
            if(Grid.GetRow(item)==row)item.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
    }
    public void Detail(FrameworkElement text){
        fields.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetRow(text,fields.RowDefinitions.Count-1);
        Grid.SetColumnSpan(text,2);text.Margin=new Thickness(0,10,0,2);fields.Children.Add(text);
    }
    public Button Finish(string verb,Func<Action> save){
        var commit=new Button{Content=verb,IsDefault=true,MinWidth=94,Padding=new Thickness(8,3,8,3),Margin=new Thickness(3)};
        var cancel=new Button{Content="Cancel",IsCancel=true,MinWidth=75,Margin=new Thickness(3)};actions.Children.Add(commit);actions.Children.Add(cancel);
        cancel.Click+=(s,e)=>{if(!IsVisible)Close();};
        commit.Click+=(s,e)=>{
            Action refresh;
            try{refresh=save();}catch(Exception ex){ShowProblem(ex.Message);return;}
            commit.IsEnabled=false;Close();if(refresh!=null)refresh();
        };
        return commit;
    }
    public void CloseOnly(){
        var close=new Button{Content="Close",IsDefault=true,IsCancel=true,MinWidth=75,Padding=new Thickness(8,3,8,3),Margin=new Thickness(3)};
        close.Click+=(s,e)=>{if(!IsVisible)Close();};
        actions.Children.Add(close);FocusManager.SetFocusedElement(this,close);
    }
    public void ClearProblem(){problem.Text="";problem.Visibility=Visibility.Collapsed;}
    public bool HasProblem {get{return problem.Visibility==Visibility.Visible;}}
 }

 partial class MainWindow {
    EntryForm openEntry;
    void Present(EntryForm f,Control returnTo=null){
        if(IsLoaded)f.Owner=this;
        openEntry=f;f.Closed+=(s,e)=>{openEntry=null;if(returnTo!=null)returnTo.Focus();else if(tabs.SelectedIndex==1)register.Focus();else if(inAnnual)FocusAnnual();else if(tabs.SelectedIndex==0)categoriesGrid.Focus();else if(tabs.SelectedIndex==2)graph.Focus();};
        if(!App.Smoke)f.ShowDialog();
    }
    static string InputDate(TextBox box){
        DateTime d;if(!DateTime.TryParseExact(box.Text.Trim(),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out d)){
            box.Focus();throw new Exception("Enter the date as YYYY-MM-DD.");}
        return d.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    }
    static bool ValidAmount(string value,bool zeroAllowed,out decimal n){
        return decimal.TryParse(value.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n)&&
            n<=long.MaxValue/100m&&(zeroAllowed||n>0)&&n>=0&&decimal.Round(n,2)==n;
    }
    static decimal InputAmount(TextBox box,bool zeroAllowed){
        decimal n;if(!ValidAmount(box.Text,zeroAllowed,out n)){
            box.Focus();throw new Exception(zeroAllowed?"Enter zero or a positive amount in dollars and cents.":"Enter a positive amount in dollars and cents.");}
        return n;
    }
    ComboBox AccountChoice(string name,Account value){
        return new ComboBox{Name=name,ItemsSource=accounts,DisplayMemberPath="Name",SelectedItem=value};
    }
    static ComboBox Choice(string name,string[] options,string selected){
        return new ComboBox{Name=name,ItemsSource=options,SelectedItem=selected};
    }
    void RegisterEntry(bool transfer,InlineDraft fromRow=null,bool splitAfter=false){
        RequireAccount();
        if(transfer && accounts.Count<2)throw new Exception("Add a second account before transferring.");
        var f=new EntryForm(transfer?"Transfer between accounts":"New transaction",transfer?"Records a withdrawal and a matching deposit.":"Records one payment or deposit in the selected account.");
        var account=AccountChoice("Source",Selected);
        var day=new DateInput{Name="EntryDate",Text=(demo?asOf.Text:AkahuReader.Today.ToString("yyyy-MM-dd"))};
        var amount=new TextBox{Name="EntryAmount"};
        f.Field(transfer?"_From account":"_Account",account);
        var destination=AccountChoice("Destination",null);
        var kind=Choice("Direction",new[]{"Payment","Deposit"},"Payment");
        var payee=new TextBox{Name="EntryPayee"};var category=new ComboBox{Name="EntryCategory",IsEditable=true,ItemsSource=Categories,Text="Uncategorised"};
        if(transfer){
            Action choices=()=>{var previous=destination.SelectedItem;destination.ItemsSource=accounts.Where(a=>a!=account.SelectedItem).ToList();destination.SelectedItem=previous;};
            choices();account.SelectionChanged+=(s,e)=>choices();f.Field("_To account",destination);
        }else f.Field("_Type",kind);
        f.Field(transfer?"Date _sent (YYYY-MM-DD)":"_Date (YYYY-MM-DD)",day);
        var received=new DateInput{Name="ReceivedDate",ToolTip="Leave blank for the same date."};if(transfer)f.Field("_Received date (if different)",received);
        if(!transfer)f.Field("_Payee or payer",payee);
        f.Field("A_mount (NZD)",amount);
        System.Collections.Generic.Dictionary<long,long> balances=null;
        var memo=new TextBox{Name="EntryMemo",MaxLength=2048};
        if(!transfer){f.Field("_Category",category);NewCategoryLink(f,category,()=>Equals(kind.SelectedItem,"Deposit")?"Income":"Expense",null);f.Field("_Memo (optional)",memo);}
        else{
            balances=Core.Arr(Core.Call(Core.Req("accounts"))).Select(Core.Dict).ToDictionary(a=>Core.Num(a["id"]),a=>Core.Num(a["Balance"]));
            var preview=new TextBlock{Name="TransferPreview",TextWrapping=TextWrapping.Wrap};f.Detail(preview);
            Action update=()=>{
                var source=account.SelectedItem as Account;var to=destination.SelectedItem as Account;decimal n;
                if(source==null||to==null||!ValidAmount(amount.Text,false,out n)){
                    preview.Text="Choose both accounts and enter an amount to preview the transfer.";return;}
                Func<decimal,string> money=v=>(v/100m).ToString("C2",CultureInfo.GetCultureInfo("en-NZ"));
                decimal fromBalance=balances[source.Id],toBalance=balances[to.Id];
                preview.Text="Recorded balances after transfer"+Environment.NewLine+
                    source.Name+"    "+money(fromBalance)+"  to  "+money(fromBalance-n*100)+Environment.NewLine+
                    to.Name+"    "+money(toBalance)+"  to  "+money(toBalance+n*100)+Environment.NewLine+
                    "Household spending is unchanged.";
            };
            account.SelectionChanged+=(s,e)=>update();destination.SelectionChanged+=(s,e)=>update();amount.TextChanged+=(s,e)=>update();update();
        }
        if(fromRow!=null){
            f.Closed+=(sender,args)=>Dispatcher.BeginInvoke(new Action(()=>{if(inlineDraft==fromRow&&tabs.SelectedIndex==1)fromRow.Date.Focus();}));
            day.Text=fromRow.Date.Text;payee.Text=fromRow.Payee.Text;memo.Text=fromRow.Memo.Text;category.Text=fromRow.Category.Text;
            bool deposit=!String.IsNullOrWhiteSpace(fromRow.Deposit.Text);kind.SelectedItem=deposit?"Deposit":"Payment";
            amount.Text=deposit?fromRow.Deposit.Text:fromRow.Payment.Text;
        }
        if(splitAfter)f.Detail(new TextBlock{Text="Save records this transaction. The split editor then opens to allocate its amount.",TextWrapping=TextWrapping.Wrap});
        PostingReview review=null;
        f.Finish(transfer?"Save transfer":splitAfter?"Save and open split":"Save transaction",()=>{
            var source=account.SelectedItem as Account;
            if(source==null)throw new Exception("Select the account.");
            string date=InputDate(day);decimal value=InputAmount(amount,false);
            long id;
            if(transfer){
                var to=destination.SelectedItem as Account;if(to==null||to.Id==source.Id){destination.Focus();throw new Exception("Choose a different destination account.");}
                var request=Core.Req("transfer","from",source.Id,"to",to.Id,"to_date",String.IsNullOrWhiteSpace(received.Text)?date:InputDate(received),"expected_from",balances[source.Id],"expected_to",balances[to.Id],"date",date,"amount",value.ToString("0.00",CultureInfo.InvariantCulture));
                id=Core.Num(Core.Dict(Core.Call(request))["id"]);
            }else{
                if(String.IsNullOrWhiteSpace(payee.Text)){payee.Focus();throw new Exception("Enter the payee or payer.");}
                if(String.IsNullOrWhiteSpace(category.Text)){category.Focus();throw new Exception("Choose or enter a category.");}
                decimal signed=Equals(kind.SelectedItem,"Payment")?-value:value;
                var values=new PostingValues(source.Id,date,payee.Text,signed,category.Text,memo.Text);
                if(review==null||!review.Matches(values)){
                    review=new PostingReview(values);
                    if(review.Duplicate)throw new Exception("A matching posting already exists. Save again only to record a separate transaction.");
                }
                try{id=review.Post();}catch(Exception ex){if(PostingReview.Stale(ex))review=null;throw;}
            }
            return ()=>Safe(()=>{
                if(fromRow!=null)CloseInline(false);
                if(transfer)RevealPosting(source.Id,id);else DisplayNewPosting(source.Id,id);
                if(splitAfter){var split=SplitWindow(source.Id,id,date,payee.Text.Trim());if(!App.Smoke)split.ShowDialog();else testSplit=split;}
            });
        });Present(f);
    }
    void RevealPosting(long account,long id){
        LoadAccounts();list.SelectedItem=accounts.Single(a=>a.Id==account);tabs.SelectedIndex=1;
        if(!register.Items.Cast<Row>().Any(r=>r.Id==id)){ResetRegisterFilters();}
        var row=register.Items.Cast<Row>().Single(r=>r.Id==id);
        register.SelectedItem=row;register.ScrollIntoView(row);register.Focus();
        // A newly activated virtualized register can still be measuring its
        // first page. Reveal again after layout unless the user has moved on.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=>{
            if(tabs.SelectedIndex!=1||register.SelectedItem!=row)return;
            register.ScrollIntoView(row);
            var viewer=VisualControls<ScrollViewer>(register).FirstOrDefault();
            if(viewer==null||viewer.ViewportHeight<=0||!viewer.CanContentScroll||
                VirtualizingPanel.GetScrollUnit(register)!=ScrollUnit.Item)return;
            int index=register.Items.IndexOf(row);
            if(index<0)return;
            if(index<viewer.VerticalOffset||index+1>viewer.VerticalOffset+viewer.ViewportHeight)
                viewer.ScrollToVerticalOffset(Math.Max(0,index-Math.Floor(viewer.ViewportHeight/2)));
        }));
    }
    void EditTarget(bool newTarget,string presetCategory=null,string first=null,Queue<BudgetCategory> remaining=null){
        RequireAccount();var r=newTarget?null:categoriesGrid.SelectedItem as BudgetCategory;
        if(!newTarget && r==null)throw new Exception("Select a budget category.");
        string month=BudgetFirst();var shown=WorkingPlan;ReadMonthPlans(true);var plan=WorkingPlan;
        if((plan==null?0:plan.Id)!=(shown==null?0:shown.Id)){
            RefreshBudget();throw new Exception("The selected budget changed. Check the plan and try again.");
        }
        if(plan!=null&&plan.Revision!=shown.Revision){
            RefreshBudget();
            if(r!=null){
                r=categoryRows.FirstOrDefault(x=>x.Flow==r.Flow&&String.Equals(x.Name,r.Name,StringComparison.OrdinalIgnoreCase));
                if(r==null)throw new Exception("This category changed. Choose it again.");
            }
        }
        var f=new EntryForm(r==null?"Add to budget":r.Name,
            periodLabel+"    ·    "+(plan==null?"Baseline":plan.Name)+(r==null?"":"    ·    "+r.Flow));
        bool income=CategoryFlow(presetCategory)=="Income";
        var flow=Choice("TargetFlow",new[]{"Expense","Income"},r==null?(income?"Income":"Expense"):r.Flow);
        var category=new ComboBox{Name="TargetCategory",ItemsSource=Categories.Concat(categoryRows.Select(x=>x.Name)).Distinct().ToList(),IsEditable=true,Text=r==null?(presetCategory??""):r.Name};
        if(r==null){
            f.Field("_Category",category);f.Field("_Type",flow);
            category.SelectionChanged+=(s,e)=>{
                var chosen=category.SelectedItem as string;if(chosen==null)return;
                flow.SelectedItem=CategoryFlow(chosen);
            };
            category.ToolTip="Choose a category or type its name.";
        }
        var snapshot=categoryRows.ToList();
        Func<string> nameOf=()=>r==null?category.Text.Trim():r.Name;
        Func<string> flowOf=()=>r==null?(string)flow.SelectedItem:r.Flow;
        Func<BudgetCategory> current=()=>snapshot.FirstOrDefault(x=>x.Flow==flowOf()&&String.Equals(x.Name,nameOf(),StringComparison.OrdinalIgnoreCase));
        Func<Dictionary<string,object>> layers=()=>{var item=current();return item==null?EmptyLayers():item.Layers;};
        var editor=new LimitFields(f,plan!=null,layers,false,false,FixedBudget,()=>{
            var item=current();return item==null?(decimal?)null:item.DisplayActual;
        });
        long revision=targetRevision;
        Func<string,string,Action> refreshed=(name,direction)=>()=>Safe(()=>{
            ReadCategories();
            setupOffer.Visibility=Visibility.Collapsed;
            ReadMonthPlans(true);tabs.SelectedIndex=0;RefreshBudget();
            var row=categoryRows.FirstOrDefault(x=>String.Equals(x.Name,name,StringComparison.OrdinalIgnoreCase)&&x.Flow==direction);
            if(row!=null){
                if(!categoriesGrid.Items.Contains(row)){branch="";CategoryTree();FilterBudget();}
                categoriesGrid.SelectedItem=row;
                categoriesGrid.CurrentCell=new DataGridCellInfo(row,categoriesGrid.Columns[2]);
                categoriesGrid.ScrollIntoView(row,categoriesGrid.Columns[2]);
            }
            categoriesGrid.Focus();
        });
        var tools=new DockPanel();
        var yearly=Btn(FixedBudget?"Plan 12 _cycles...":"Plan by _month...",()=>{
            string name=nameOf(),direction=flowOf();
            if(name.Length==0)throw new Exception("Choose or enter a category first.");
            PlanAmounts(f,month,budgetDay,plan==null?0:plan.Id,name,direction,editor.Seed,revision,refreshed(name,direction));
        });
        DesktopChrome.Tool(yearly,DesktopChrome.Calendar);
        yearly.Name="PlanYear";yearly.ToolTip="Fill the year or change individual amounts. Save once.";
        if(plan==null||plan.YearMember)tools.Children.Add(yearly);
        if(r==null)NewCategoryLink(f,category,()=>(string)flow.SelectedItem,flow);
        editor.Amount.ToolTip="A target changes your budget only. Bills and payments stay unchanged.";
        f.Detail(tools);
        if(r==null&&presetCategory!=null)f.StartWith(editor.Amount);
        if(plan!=null&&plan.YearMember)editor.IndependentYear();
        BeginBudgetTyping(f,editor.Amount,first);
        if(r==null){
            // Observe the choice itself. Creating the editable ComboBox template
            // can raise a second TextChanged and erase an amount already typed.
            var last=current();
            EventHandler refresh=(s,e)=>{
                var item=current();
                if(item==last)return;
                last=item;editor.Refresh();
            };
            var text=System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty,typeof(ComboBox));
            text.AddValueChanged(category,refresh);
            f.Closed+=(s,e)=>text.RemoveValueChanged(category,refresh);
            flow.SelectionChanged+=(s,e)=>refresh(s,e);
            category.PreviewKeyDown+=(s,e)=>{
                if(e.Key!=Key.Enter||category.IsDropDownOpen||nameOf()=="")return;
                e.Handled=true;editor.Amount.Focus();editor.Amount.SelectAll();
            };
        }
        if(r!=null&&remaining==null)
            remaining=new Queue<BudgetCategory>(categoriesGrid.Items.Cast<BudgetCategory>().SkipWhile(x=>x!=r).Skip(1));
        bool advance=false;
        Button save=null;
        int anchor=budgetDay;
        if(remaining!=null&&remaining.Count>0){
            var next=f.ActionButton("Save & next",()=>{
                if(!editor.SinglePeriod)return;
                advance=true;
                try{save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}finally{advance=false;}
            });
            next.ToolTip="Save and edit "+remaining.Peek().Name+" (Ctrl+Enter)";
            editor.ScopeChanged+=()=>next.Visibility=editor.SinglePeriod?Visibility.Visible:Visibility.Collapsed;
            editor.Amount.PreviewKeyDown+=(s,e)=>{
                if(e.Key!=Key.Enter||Keyboard.Modifiers!=ModifierKeys.Control||!editor.SinglePeriod)return;
                e.Handled=true;if(!e.IsRepeat)next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
        }
        save=f.Finish("Save target",()=>{
            string name=nameOf(),direction=flowOf();
            if(name.Length==0)throw new Exception("Choose or enter a category.");
            var after=refreshed(name,direction);
            if(editor.Recurring)return PreviewRate(month,name,direction,editor.RateAmount,revision,after);
            EditPlan(month,editor.Change(name,direction,"category",plan),revision);
            if(!advance)return after;
            return ()=>{after();NextBudgetEntry(remaining,month,anchor,plan==null?0:plan.Id);};
        });Present(f);
    }
 }
}
