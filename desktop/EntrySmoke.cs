using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    static ComboBox Combo(Window w,string name){return Controls<ComboBox>(w).Single(c=>c.Name==name);}
    void SetTargetThroughMenu(string flow,string category,string amount){
        InvokeMenu(this,"Set category target...");Combo(openEntry,"TargetFlow").SelectedItem=flow;Combo(openEntry,"TargetCategory").Text=category;
        Field(openEntry,"TargetAmount").Text=amount;Click(openEntry,"Save target");
        if(openEntry!=null)throw new Exception("Target form did not complete.");
    }
    static void CaptureEntry(EntryForm form,string path){
        var content=(FrameworkElement)form.Content;content.Measure(new Size(495,Double.PositiveInfinity));
        RenderElement(content,path,495,(int)Math.Ceiling(content.DesiredSize.Height),120);
    }
    long ActualExpenses(){
        var rows=Core.Arr(BudgetData()["rows"]).Select(Core.Dict);
        return rows.Where(r=>Equals(r["flow"],"Expense")).Sum(r=>Core.Num(r["actual"]));
    }
    static void Check(bool test,string message){if(!test)throw new Exception(message);}
    public void ExerciseEntryPaths(string folder){
        var old=Core.Db;string path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Moneywork-Forms-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow win=null;try{Core.Db=path;Core.Call(Core.Req("sample_household"));win=new MainWindow(true);win.EntryPaths(folder);}
        finally{if(win!=null)win.Close();Core.Db=old;File.Delete(path);}
    }
    void EntryPaths(string folder){
        var before=Digest();long current=Selected.Id,opening=Selected.Balance;
        var savings=accounts.Single(a=>a.Id!=current);long reserveId=savings.Id,reserveBalance=savings.Balance;
        long expenses=ActualExpenses();
        Check(!Controls<TextBox>((DependencyObject)((TabItem)tabs.Items[0]).Content).Any(),"Budget browsing exposed an input box.");
        tabs.SelectedIndex=1;register.SelectedIndex=3;long prior=((Row)register.SelectedItem).Id;
        Check(!Controls<Button>((DependencyObject)((TabItem)tabs.Items[1]).Content).Any(b=>Equals(b.Content,"New transaction")||Equals(b.Content,"Import...")),"Register still contains an entry toolbar.");
        RenderElement((FrameworkElement)Content,System.IO.Path.Combine(folder,"36-register-browse.png"),1100,690,120);
        Check(registerAdd.Focusable&&registerAdd.IsTabStop&&registerAdd.Command==newPosting&&System.Windows.Automation.AutomationProperties.GetName(registerAdd)=="New register entry","New entry is missing its accessible command.");
        Press(registerAdd,Key.Enter,Keyboard.KeyDownEvent);Check(inlineDraft!=null,"New entry did not expand the row.");ExpandInline(inlineDraft,false);Check(FocusManager.GetFocusedElement(openEntry)==Combo(openEntry,"Source"),"Transaction initial focus is not the account.");
        Field(openEntry,"EntryPayee").Text="Fictional shoe repair";
        Field(openEntry,"EntryDate").Text="2027-02-08";Field(openEntry,"EntryAmount").Text="18.003";
        Combo(openEntry,"EntryCategory").Text="Other";Click(openEntry,"Save transaction");
        Check(openEntry!=null && openEntry.HasProblem && Digest().SequenceEqual(before),"Invalid payment wrote to the file.");
        Field(openEntry,"EntryAmount").Text="18.03";Field(openEntry,"EntryDate").Text="2027-02-31";Click(openEntry,"Save transaction");
        Check(openEntry.HasProblem && Digest().SequenceEqual(before),"Invalid date wrote to file.");
        Click(openEntry,"Cancel");Press(inlineDraft.Date,Key.Escape,Keyboard.PreviewKeyDownEvent);Check(inlineDraft==null&&openEntry==null && ((Row)register.SelectedItem).Id==prior&&Digest().SequenceEqual(before),"Cancel lost the selected posting or changed the file.");
        var command=InputBindings.OfType<KeyBinding>().Single(b=>b.Key==Key.N && b.Modifiers==ModifierKeys.Control);
        Check(command.Command==registerAdd.Command,"Row action lost the Ctrl+N command.");Press(registerAdd,Key.Enter,Keyboard.KeyDownEvent);ExpandInline(inlineDraft,false);
        Field(openEntry,"EntryMemo").Text="Fictional sole repair for work";Field(openEntry,"EntryPayee").Text="Fictional shoe repair";Field(openEntry,"EntryAmount").Text="18.03";
        Field(openEntry,"EntryDate").Text="2027-02-08";Combo(openEntry,"EntryCategory").Text="Other";
        CaptureEntry(openEntry,System.IO.Path.Combine(folder,"37-payment-form.png"));Click(openEntry,"Save transaction");
        Check(openEntry==null && ((Row)register.SelectedItem).Payment==18.03m && Selected.Balance==opening-1803 && ActualExpenses()==expenses+1803,"Payment or selected row differs from expected.");
        InvokeMenu(this,"Full transaction _form...");Combo(openEntry,"Source").SelectedItem=accounts.Single(a=>a.Id==reserveId);
        Combo(openEntry,"Direction").SelectedItem="Deposit";Field(openEntry,"EntryPayee").Text="Fictional interest";
        Field(openEntry,"EntryAmount").Text="1.23";Field(openEntry,"EntryDate").Text="2027-02-08";Combo(openEntry,"EntryCategory").Text="Income / Interest";Click(openEntry,"Save transaction");
        Check(Selected.Id==reserveId && ((Row)register.SelectedItem).Deposit==1.23m && Selected.Balance==reserveBalance+123,"Deposit posted to wrong account or was not selected.");
        list.SelectedItem=accounts.Single(a=>a.Id==current);RegisterViewAcceptance(folder);
        list.SelectedItem=accounts.Single(a=>a.Id==reserveId);
        var paid=Digest();InvokeMenu(this,"_Transfer...");
        Check(!Controls<ComboBox>(openEntry).Any(x=>x.Name=="EntryCategory"),"Transfer form asked for a spending category.");
        Field(openEntry,"EntryDate").Text="2027-02-08";Field(openEntry,"EntryAmount").Text="40.50";
        Click(openEntry,"Save transfer");Check(openEntry.HasProblem&&Digest().SequenceEqual(paid),"Missing destination was accepted.");
        Click(openEntry,"Cancel");Check(Digest().SequenceEqual(paid),"Cancelled transfer wrote data.");
        command=InputBindings.OfType<KeyBinding>().Single(b=>b.Key==Key.T && b.Modifiers==ModifierKeys.Control);((RoutedUICommand)command.Command).Execute(null,this);
        Combo(openEntry,"Source").SelectedItem=accounts.Single(a=>a.Id==current);Combo(openEntry,"Destination").SelectedItem=accounts.Single(a=>a.Id==reserveId);
        Field(openEntry,"EntryAmount").Text="40.50";Field(openEntry,"EntryDate").Text="2027-02-08";
        var preview=Controls<TextBlock>(openEntry).Single(t=>t.Name=="TransferPreview").Text;
        Check(preview.Contains(Core.Money(opening-1803-4050))&&preview.Contains(Core.Money(reserveBalance+123+4050))&&preview.Contains("Household spending is unchanged")&&Digest().SequenceEqual(paid),"Transfer preview changed data or showed incorrect balances.");
        CaptureEntry(openEntry,System.IO.Path.Combine(folder,"38-transfer-form.png"));Click(openEntry,"Save transfer");
        var sent=(Row)register.SelectedItem;
        Check(Selected.Id==current&&Selected.Balance==opening-1803-4050&&sent.Payment==40.50m&&sent.Peer>0,"Source transfer or focus was wrong.");
        list.SelectedItem=accounts.Single(a=>a.Id==reserveId);var received=register.Items.Cast<Row>().Single(r=>r.Id==sent.Peer);
        Check(received.Peer==sent.Id&&received.Deposit==40.50m&&Selected.Balance==reserveBalance+123+4050&&ActualExpenses()==expenses+1803,"Transfer failed pairing, exact balance or expense exclusion.");
        tabs.SelectedIndex=0;var grocery=categoryRows.Single(r=>r.Name=="Household / Groceries");categoriesGrid.SelectedItem=grocery;
        var preTarget=Digest();InvokeMenu(this,"Edit _target...");Field(openEntry,"TargetAmount").Text="-2";Click(openEntry,"Save target");
        Check(openEntry.HasProblem&&Digest().SequenceEqual(preTarget),"Invalid target wrote data.");Click(openEntry,"Cancel");
        Check(Digest().SequenceEqual(preTarget)&&categoriesGrid.SelectedItem==grocery,"Cancel disturbed target or row.");
        var edit=categoriesGrid.ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"Edit target..."));((WorkflowMenuItem)edit).InvokeItem();
        Check(FocusManager.GetFocusedElement(openEntry)==Field(openEntry,"TargetAmount"),"Target initial focus is not the amount.");Field(openEntry,"TargetAmount").Text="342.10";CaptureEntry(openEntry,System.IO.Path.Combine(folder,"39-target-form.png"));Click(openEntry,"Save target");
        var saved=(BudgetCategory)categoriesGrid.SelectedItem;Check(saved.Name==grocery.Name&&saved.Planned==342.10m&&saved.Actual==grocery.Actual,"Saving a target changed the category or recorded spending.");
        var clean=Digest();tabs.SelectedIndex=2;var cal=(DependencyObject)((TabItem)tabs.Items[2]).Content;
        Check(!Controls<TextBox>(cal).Any()&&!Controls<CheckBox>(cal).Any(),"Calendar browsing exposed forecast settings.");
        var day=calendar.Children.OfType<Button>().Single(b=>b.ContextMenu!=null&&b.ContextMenu.Items.OfType<MenuItem>().Any(m=>Equals(m.Tag,received.Id)));
        day.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));var link=graph.ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Tag,received.Id));link.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(tabs.SelectedIndex==1&&((Row)register.SelectedItem).Id==received.Id&&Digest().SequenceEqual(clean),"Dated posting did not open its exact register row.");
        tabs.SelectedIndex=2;Check(calendar.Children.OfType<Button>().Last().ContextMenu==null,"Forecast-only date offered a posted item.");
        InvokeMenu(this,"Forecast _settings...");CaptureEntry(openEntry,System.IO.Path.Combine(folder,"40-forecast-settings.png"));Field(openEntry,"ViewReserve").Text="999.99";Click(openEntry,"Cancel");
        Check(Digest().SequenceEqual(clean)&&graph.Buffer!=99999,"Cancelling forecast settings applied the draft.");
        InvokeMenu(this,"Forecast _settings...");Combo(openEntry,"ForecastMode").SelectedItem="Manual opening";
        Check(Field(openEntry,"ManualCash").Visibility==Visibility.Visible&&Field(openEntry,"ViewCutoff").Visibility==Visibility.Collapsed,"Forecast form exposed fields from the other balance source.");
        Field(openEntry,"ManualStart").Text="2027-02-01";Field(openEntry,"ManualCash").Text="100.00";Field(openEntry,"ViewReserve").Text="18.00";Click(openEntry,"Apply view");
        Check(budgetCalendar.IsChecked==false&&this.opening.Text=="100.00"&&graph.Buffer==1800&&Digest().SequenceEqual(clean),"Manual display settings posted money or ignored their values.");
        tabs.SelectedIndex=0;categoriesGrid.SelectedItem=categoryRows.First(r=>r.Name=="Household / Groceries");Press(categoriesGrid,Key.F2,Keyboard.PreviewKeyDownEvent);
        Check(openEntry!=null&&Field(openEntry,"TargetAmount").Text=="342.10","F2 did not open selected category target.");Click(openEntry,"Cancel");
    }
 }
}
