using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    public static void ExerciseInline(string folder){
        string original=Core.Db;string db=Path.Combine(Path.GetTempPath(),"Moneywork-Inline-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow win=null;
        try{
            Core.Db=db;Core.Call(Core.Req("sample_household"));win=new MainWindow(true);win.InlineJourney(folder);
            long balance=win.Selected.Balance;win.Close();
            var sealedHash=Digest();win=new MainWindow(true);win.tabs.SelectedIndex=1;
            win.search.Text="Fictional bicycle shop";
            var corrected=win.register.Items.Cast<Row>().Single();
            Check(corrected.Category=="Transport / Repairs"&&corrected.Payment==8.51m&&win.Selected.Balance==balance,"Saved correction did not reopen.");
            win.FocusRegisterRow(corrected);
            CommandManager.InvalidateRequerySuggested();
            win.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            RenderElement((FrameworkElement)win.Content,Path.Combine(folder,"register-reopened.png"),932,610,96);
            Check(win.registerAdd.IsEnabled&&win.registerAdd.Visibility==Visibility.Visible,"New action unavailable.");
            var last=(DataGridRow)win.register.ItemContainerGenerator.ContainerFromItem(corrected);
            Check(win.registerAdd.TranslatePoint(new Point(),last).Y<last.ActualHeight+28,"New action detached from filtered entries.");
            Check(sealedHash.SequenceEqual(Digest()),"Reopened register wrote data.");
        }
        finally{if(win!=null)win.Close();Core.Db=original;File.Delete(db);}
    }
    static void InlineClick(InlineDraft d,string name){
        Activate(Controls<Button>(d.Frame).Single(b=>Equals(b.Content,name)));
    }
    void AssertAligned(InlineDraft d){
        var names=new[]{"Date","Payee","Payment","Deposit"};var host=(FrameworkElement)Content;
        var heads=VisualControls<System.Windows.Controls.Primitives.DataGridColumnHeader>(register).Where(h=>h.Column!=null).ToArray();
        for(int i=0;i<4;i++){
            var header=heads.Single(h=>h.Column.SortMemberPath==names[i]);
            var control=(FrameworkElement)d.Fields.Children[i];
            var offset=control.TranslatePoint(new Point(0,0),host).X-header.TranslatePoint(new Point(0,0),host).X;
            Check(Math.Abs(offset)<8,"Draft alignment differs for "+names[i]+" by "+offset+" DIPs.");
        }
    }
    void TestRegisterCorrection(string folder,long posted){
        var original=Digest();long balance=Selected.Balance;
        var host=(FrameworkElement)Content;
        var row=register.Items.Cast<Row>().Single(r=>r.Id==posted);
        var saved=register.Items.Cast<Row>().Select(r=>new{r.Id,r.Date,r.Payment,r.Deposit,r.Payee,r.Balance,r.Memo,r.Cleared}).ToArray();
        FocusRegisterRow(register.Items.Cast<Row>().First(r=>r.Cleared!=null));
        Press(register,Key.F2,Keyboard.PreviewKeyDownEvent);
        Check(inlineDraft==null&&registerDetails.Text.Contains("protected"),"Reconciled edit.");
        FocusRegisterRow(register.Items.Cast<Row>().First(r=>r.Peer!=0));
        Press(register,Key.Enter,Keyboard.PreviewKeyDownEvent);Check(inlineDraft==null,"Transfer edit.");
        FocusRegisterRow(row);host.UpdateLayout();Press(register,Key.F2,Keyboard.PreviewKeyDownEvent);
        var d=inlineDraft;
        Check(d!=null&&d.Existing==row&&d.Category.Text==row.Category,"F2 missed posting.");
        d.Category.Text="Example provisional";Press(d.Category,Key.Escape,Keyboard.PreviewKeyDownEvent);
        Check(inlineDraft==null&&register.SelectedItem==row&&original.SequenceEqual(Digest()),"Escape changed posting.");
        InvokeMenu(this,"_Edit selected row");
        inlineDraft.Category.Text="Example provisional";
        register.SelectedIndex=1;
        Check(inlineDraft==null&&original.SequenceEqual(Digest()),"Navigation saved an edit.");
        search.Text="Fictional";FocusRegisterRow(row);host.UpdateLayout();
        Press(register,Key.Enter,Keyboard.PreviewKeyDownEvent);d=inlineDraft;
        d.Category.Text="Transport / Repairs";
        string mode=Appearance.Mode;bool teal=Appearance.Teal;
        try{
            Appearance.Apply("Light",false);
            RenderElement(host,Path.Combine(folder,"register-correction.png"),1070,620,96);
            Check(registerAdd.Visibility!=Visibility.Visible&&d.Container!=null&&d.Frame.ActualHeight>40&&d.Container.ActualHeight>60&&VisualControls<ComboBox>(register).Contains(d.Category),"Editor outside row.");
            Appearance.Apply("Dark",false);
            RenderElement(host,Path.Combine(folder,"register-correction-dark.png"),925,590,144);
            Check(d.Frame.ActualHeight>40&&d.Container.Item==row,"Narrow edit lost its posting.");
            var popup=register.ContextMenu;
            popup.Measure(new Size(360,620));
            RenderElement(popup,Path.Combine(folder,"register-menu-dark.png"),310,(int)Math.Max(260,Math.Ceiling(popup.DesiredSize.Height)),120);
            Check(VisualControls<ContentPresenter>(popup).Count(p=>p.Content is string)>=8,"Popup captions missing.");
        }finally{Appearance.Apply(mode,teal);}
        Press(d.Category,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(inlineDraft==null&&search.Text=="Fictional"&&register.SelectedItem!=null&&((Row)register.SelectedItem).Id==posted&&
            ((Row)register.SelectedItem).Category=="Transport / Repairs","Failed scoped edit. "+d.Note.Text);
        search.Clear();
        Check(Selected.Balance==balance&&saved.SequenceEqual(register.Items.Cast<Row>().Select(r=>new{r.Id,r.Date,r.Payment,r.Deposit,r.Payee,r.Balance,r.Memo,r.Cleared})),"Correction changed posting evidence.");
    }
    void InlineJourney(string folder){
        tabs.SelectedIndex=1;register.SelectedIndex=2;
        long balance=Selected.Balance,account=Selected.Id;var before=Digest();var selected=register.SelectedItem;
        var shortcut=(RoutedUICommand)InputBindings.OfType<KeyBinding>().Single(b=>b.Key==Key.N&&b.Modifiers==ModifierKeys.Control).Command;
        shortcut.Execute(null,this);var d=inlineDraft;
        Check(d!=null&&FocusManager.GetFocusedElement(this)==d.Date&&AutomationProperties.GetName(d.Payment)=="Payment","Inline keyboard or field label missing.");
        Press(d.Date,Key.Tab,Keyboard.PreviewKeyDownEvent);
        Check(FocusManager.GetFocusedElement(this)==d.Payee&&NextInline(d,d.Payee,true)==d.Date&&
              NextInline(d,d.Date,true)==d.Cancel&&NextInline(d,d.Memo,false)==d.Enter,"Entry tab order.");
        d.Date.Text="2027-02-08";d.Payee.Text="Fictional bicycle shop";d.Deposit.Text="1";d.Payment.Text="8.51";
        InlineClick(d,"_Enter");Check(d.Review==null&&before.SequenceEqual(Digest())&&d.Note.Text.Contains("either"),"Ambiguous amount reached review.");
        d.Deposit.Clear();d.Payment.Text="8.511";InlineClick(d,"_Enter");Check(before.SequenceEqual(Digest())&&d.Review==null,"Fractional cents reached review.");
        Press(d.Payee,Key.Escape,Keyboard.PreviewKeyDownEvent);Check(inlineDraft==null&&register.SelectedItem==selected&&before.SequenceEqual(Digest()),"Escape lost selection or changed the file.");
        search.Text="No synthetic match";Press(registerAdd,Key.Enter,Keyboard.KeyDownEvent);d=inlineDraft;
        d.Date.Text="2027-02-08";d.Payee.Text="Fictional bicycle shop";d.Payment.Text="8.51";d.Category.Text="Transport / Bus";d.Memo.Text="Wheel repair";
        Press(d.Memo,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(d.Review!=null&&Selected.Balance==balance&&before.SequenceEqual(Digest()),"Review wrote a draft.");
        d.Memo.Text="Reviewed wheel repair";Check(d.Review==null&&d.Post.Visibility!=Visibility.Visible,"Changed draft retained approval.");
        var intervening=new PostingReview(new PostingValues(account,"2027-02-08","Fictional refund",2m,"Other",""));InlineClick(d,"_Enter");intervening.Post();
        Activate(d.Post);Check(inlineDraft==d&&d.Review==null&&d.Note.Text.Contains("fresh draft"),"Stale review was committed.");
        InlineClick(d,"_Enter");var retry=d.Review;Press(d.Payee,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(inlineDraft==null&&Selected.Balance==balance+200-851&&register.Items.Count==0&&search.Text=="No synthetic match"&&registerDetails.Text.Contains("hide"),"Filtered posting disturbed filters or cash.");
        long posted=retry.Post();search.Clear();var row=register.Items.Cast<Row>().Single(r=>r.Id==posted);
        Check(row.Payee=="Fictional bicycle shop"&&row.Payment==8.51m&&row.Memo=="Reviewed wheel repair","Idempotent retry or saved row differs.");
        var duplicateBefore=Digest();register.SelectedItem=row;InvokeMenu(this,"_New transaction...");d=inlineDraft;
        d.Date.Text="2027-02-08";d.Payee.Text=row.Payee;d.Payment.Text="8.51";d.Category.Text=row.Category;
        InlineClick(d,"_Enter");Check(d.Review.Duplicate&&d.Note.Text.Contains("Possible duplicate"),"Matching posting did not warn.");
        Press(d.Payee,Key.Escape,Keyboard.PreviewKeyDownEvent);Check(Selected.Balance==balance+200-851&&duplicateBefore.SequenceEqual(Digest()),"Cancelled duplicate changed the file.");
        Press(registerAdd,Key.Enter,Keyboard.KeyDownEvent);d=inlineDraft;d.Date.Text="2027-02-08";d.Payee.Text="Fictional community centre";d.Deposit.Text="25.40";d.Category.Text="Other";d.Memo.Text="Weekend equipment refund";
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"61-inline-draft-100.png"),1280,730,96);
        RenderMatrix(folder,"quick-entry",(FrameworkElement)Content,1280,730);
        AssertAligned(d);
        string mode=Appearance.Mode;bool teal=Appearance.Teal;
        try{Appearance.Apply("Dark",false);
            RenderElement((FrameworkElement)Content,Path.Combine(folder,"62-inline-draft-125.png"),1280,730,120);
            AssertAligned(d);
        }finally{Appearance.Apply(mode,teal);}
        var payeeColumn=register.Columns.Single(c=>c.SortMemberPath=="Payee");int oldIndex=payeeColumn.DisplayIndex;
        payeeColumn.DisplayIndex=0;((FrameworkElement)Content).UpdateLayout();AlignInlineFields(null,EventArgs.Empty);
        ((FrameworkElement)Content).UpdateLayout();AssertAligned(d);payeeColumn.DisplayIndex=oldIndex;
        payeeColumn.Visibility=Visibility.Collapsed;((FrameworkElement)Content).UpdateLayout();AlignInlineFields(null,EventArgs.Empty);
        Check(d.Fields.ColumnDefinitions.Count==4&&d.Fields.ColumnDefinitions.All(c=>c.Width.IsStar),"Hidden payee did not yield a usable draft layout.");
        payeeColumn.Visibility=Visibility.Visible;
        InlineClick(d,"_Split…");Check(Combo(openEntry,"Direction").Text=="Deposit"&&Field(openEntry,"EntryMemo").Text==d.Memo.Text,"Split handoff lost the draft.");
        Click(openEntry,"Cancel");Check(inlineDraft==d&&Selected.Balance==balance+200-851,"Split handoff posted before approval.");
        InlineClick(d,"_Split…");Click(openEntry,"Save and open split");
        Check(testSplit!=null&&inlineDraft==null&&((Row)register.SelectedItem).Deposit==25.40m&&Selected.Balance==balance+200-851+2540,"Approved deposit failed to open its split editor.");
        var split=Controls<ComboBox>(testSplit).Single(b=>b.Name=="SplitCategory");
        split.Text="Transport / Refunds";Field(testSplit,"SplitAmount").Text="15.25";Click(testSplit,"_Add line");
        split.Text="Other";Click(testSplit,"_Add line");
        Check(Controls<TextBlock>(testSplit).Single(t=>t.Name=="Unallocated").Text.Contains("$0.00"),"Split remainder.");
        Click(testSplit,"_Save split");testSplit=null;
        Check(Selected.Balance==balance+200-851+2540&&register.Items.Cast<Row>().Single(r=>r.Payee=="Fictional community centre").SplitCategories.Length==2,"Split changed register amount.");
        TestRegisterCorrection(folder,posted);
        var reads=AccountAction(account,"query","start","2027-02-08","end","2027-02-08","search","bicycle shop");
        Check(Core.Arr(reads["rows"]).Length==1&&Core.Num(Core.Dict(Core.Arr(reads["rows"])[0])["cents"])==-851,"Assistant and native row differ.");
        Check((string)Core.Dict(Core.Arr(reads["rows"])[0])["category"]=="Transport / Repairs","Correction differed from assistant.");
    }
 }
}
