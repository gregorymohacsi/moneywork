using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    void ImportFiction(string csv){
        var p=PreviewWindow("Fictional bank export.csv","csv",csv,"auto");
        var incoming=Controls<DataGrid>(p).Single();
        foreach(var row in incoming.Items.Cast<ImportRow>().Where(r=>r.Status=="new"&&!r.Include).ToArray()){incoming.SelectedItem=row;Click(p,"_Keep as new");}
        Click(p,"Import selected");
    }
    void ClassifyFiction(string prefix,string category){
        tabs.SelectedIndex=1;register.SelectedItems.Clear();
        foreach(var r in register.Items.Cast<Row>().Where(x=>x.Payee.StartsWith(prefix)))register.SelectedItems.Add(r);
        var editor=CategoryEditor();((ComboBox)editor.FieldControl("Category")).Text=category;Click(editor,"_Apply");
    }
    static string ShopRows(int month,int first,int last,string amount){
        var csv=new StringBuilder();for(int day=first;day<=last;day++){
            string dt=new DateTime(2027,month,day).ToString("yyyy-MM-dd");csv.AppendLine(dt+",fixture-"+dt+",Fictional grocery "+day+","+amount);
        }return csv.ToString();
    }
    void CloseFictionStatement(string end,string open,string close){
        ReviewPendingFixture(Selected.Id);
        var statement=StatementWindow();Field(statement,"StatementEnd").Text=end;Click(statement,"_Load period");Click(statement,"Mark all shown");
        Field(statement,"StatementOpening").Text=open;Field(statement,"StatementClosing").Text=close;Click(statement,"_Finish statement");
    }
    void ExerciseHousehold(string folder){
        string old=Core.Db;string file=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Moneywork-TwoMonths-"+Guid.NewGuid().ToString("N")+".sqlite");
        const string headerLine="Date,Unique Id,Payee,Amount\n";
        try{
            Core.Db=file;Core.Call(Core.Req("new_account","name","Fictional everyday","kind","Everyday","date","2027-01-01","amount","1000.00"));
            Core.Call(Core.Req("new_account","name","Fictional savings","kind","Savings","date","2027-01-01","amount","500.00"));
            var win=new MainWindow(false);
            win.ImportFiction(headerLine+ShopRows(1,1,24,"-1.25")+"2027-01-20,jan-pay,Fictional salary,2000.00\n2027-01-15,jan-house,Fictional mortgage,-500.00\n2027-01-28,jan-bus,Fictional bus,-20.00");
            win.ClassifyFiction("Fictional grocery","Household / Groceries");win.ClassifyFiction("Fictional salary","Income / Salary");win.ClassifyFiction("Fictional mortgage","Housing / Mortgage interest");win.ClassifyFiction("Fictional bus","Transport");
            if(win.Selected.Balance!=245000)throw new Exception("January balance differs from 1000 + 2000 - 30 - 500 - 20");
            win.CloseFictionStatement("2027-01-31","1000.00","2450.00");
            win.ImportFiction(headerLine+ShopRows(2,1,8,"-1.50"));win.ClassifyFiction("Fictional grocery","Household / Groceries");
            win.budgetMonth.Text="2027-02";win.asOf.Text="2027-02-08";win.cashBuffer.Text="500.00";win.tabs.SelectedIndex=0;
            var bill=win.BillEditor(win,null);((TextBox)bill.FieldControl("Description")).Text="Fictional mortgage";((TextBox)bill.FieldControl("First date")).Text="2027-01-15";
            ((ComboBox)bill.FieldControl("Frequency")).Text="monthly";((TextBox)bill.FieldControl("Amount (negative for bill)")).Text="-500.00";((ComboBox)bill.FieldControl("Budget category")).Text="Housing / Mortgage interest";Click(bill,"_Save");
            var pay=win.BillEditor(win,null);((TextBox)pay.FieldControl("Description")).Text="Fictional salary";((TextBox)pay.FieldControl("First date")).Text="2027-02-20";((TextBox)pay.FieldControl("Amount (negative for bill)")).Text="2000.00";((ComboBox)pay.FieldControl("Budget category")).Text="Income / Salary";Click(pay,"_Save");
            win.RefreshBudget();if(!win.cashText.Text.Contains("2027-01-31")||!win.cashText.Text.Contains("8 entries dated 2027-02-01 to 2027-02-08"))throw new Exception("Imported coverage and reconciliation status disagree");
            win.PickForecastAccount(win.accounts[1].Name);if(win.cashText.Text.Contains("8 entries")||!win.cashText.Text.Contains("No import batch recorded"))throw new Exception("Cash account freshness leaked");win.PickForecastAccount(win.accounts[0].Name);
            var first=win.PaydayWindow();Field(first,"NextPayday").Text="2027-02-20";Click(first,"_Calculate");
            Check(Controls<TextBlock>(first).Single(x=>x.Name=="PaydayResult").Text.Contains("Review past bills")&&
                Controls<TextBlock>(first).Single(x=>x.Name=="PaydayDetails").Text.Contains("Projected low $1,938.00"),
                "Unmatched January bill or baseline February low of 2438 - 500 differs.");first.Close();
            var v=win.ScenarioEditor(null);Field(v,"ScenarioName").Text="Mortgage rate review";Field(v,"ChangeDate").Text="2027-02-15";Field(v,"ChangeName").Text="Interest adjustment";Field(v,"ChangeAmount").Text="-25.00";
            Controls<ComboBox>(v).Single(x=>x.IsEditable).Text="Housing / Mortgage interest";Click(v,"_Add change");Click(v,"_Save");
            var edit=win.ScenarioEditor(win.CurrentVariant);Controls<DataGrid>(edit).Single().SelectedIndex=0;Field(edit,"ChangeAmount").Text="-60.00";Click(edit,"_Replace selected");Click(edit,"_Save");win.RememberBudget();win.Close();
            win=new MainWindow(false);var compare=win.PaydayWindow();Field(compare,"NextPayday").Text="2027-02-20";Click(compare,"_Calculate");
            var details=Controls<TextBlock>(compare).Single(x=>x.Name=="PaydayDetails").Text;
            Check(details.Contains("Projected low $1,878.00")&&details.Contains("Margin unavailable"),"Reopened scenario should reduce projected cash by 60 while earlier bills need review.");
            RenderElement((FrameworkElement)compare.Content,System.IO.Path.Combine(folder,"18-before-payday.png"),780,410);compare.Close();
            var receipt=win.ReceiptWindow();Field(receipt,"DocumentText").Text="Fictional Pharmacy\n09/02/2027\nTOTAL NZD 7.40";Click(receipt,"_Extract fields");Click(receipt,"Find _matches");
            Controls<CheckBox>(receipt).Single(x=>x.Name=="Paid").IsChecked=true;Click(receipt,"Prepare _draft");Click(receipt,"_Post reviewed payment");
            var matches=Controls<ComboBox>(receipt).Single(x=>x.Name=="ReceiptMatches");matches.SelectedIndex=0;Click(receipt,"_Attach text to selected");receipt.Close();
            // The bank line for the reviewed pharmacy receipt remains unchecked as a candidate.
            win.ImportFiction(headerLine+ShopRows(2,9,24,"-1.50")+"2027-02-20,feb-pay,Fictional salary,2000.00\n2027-02-15,feb-house,Fictional mortgage,-500.00\n2027-02-10,feb-pharm,Fictional pharmacy bank reference,-7.40");
            win.ClassifyFiction("Fictional grocery","Household / Groceries");win.ClassifyFiction("Fictional salary","Income / Salary");win.ClassifyFiction("Fictional mortgage","Housing / Mortgage interest");
            if(win.Selected.Balance!=390660||win.register.Items.Count!=55)throw new Exception("Two-month register differs from the independently summed 54 transactions");
            var due=win.OccurrenceWindow();var dueGrid=Controls<DataGrid>(due).Single(x=>x.Name=="DueList");var postingGrid=Controls<DataGrid>(due).Single(x=>x.Name=="PossiblePostings");
            dueGrid.SelectedItem=dueGrid.Items.Cast<Occurrence>().Single(x=>x.Date=="2027-02-15");postingGrid.SelectedItem=postingGrid.Items.Cast<BillMatch>().Single(x=>x.Date=="2027-02-15");Click(due,"_Match selected posting");
            dueGrid.SelectedItem=dueGrid.Items.Cast<Occurrence>().Single(x=>x.Date=="2027-02-20");Click(due,"_Skip this occurrence");
            dueGrid.SelectedItem=dueGrid.Items.Cast<Occurrence>().Single(x=>x.Date=="2027-02-20");Click(due,"_Undo decision");
            dueGrid.SelectedItem=dueGrid.Items.Cast<Occurrence>().Single(x=>x.Date=="2027-02-20");postingGrid.SelectedItem=postingGrid.Items.Cast<BillMatch>().Single(x=>x.Date=="2027-02-20");Click(due,"_Match selected posting");
            if(dueGrid.Items.Cast<Occurrence>().Count(x=>x.Status=="Matched")!=2||win.Selected.Balance!=390660)throw new Exception("Reviewing due bills changed cash or lost a match");
            RenderElement((FrameworkElement)due.Content,System.IO.Path.Combine(folder,"23-reviewed-bills.png"),890,480);due.Close();
            win.CloseFictionStatement("2027-02-28","2450.00","3906.60");win.tabs.SelectedIndex=1;
            RenderElement((FrameworkElement)win.Content,System.IO.Path.Combine(folder,"19-two-month-register.png"),1100,690,120);
            if(win.register.Columns[1].ActualWidth<180 || win.register.Columns[2].ActualWidth<150)throw new Exception("Register payee or category clipped in compact layout");
            var h=win.HistoryWindow();var history=Controls<DataGrid>(h).Single().Items.Cast<PastStatement>().ToList();
            if(history.Count!=2||history[0].Closing!=3906.60m||history[0].Opening!=2450m||history[1].Closing!=2450m)throw new Exception("Reconciliation history did not preserve both independent closes");
            RenderElement((FrameworkElement)h.Content,System.IO.Path.Combine(folder,"20-two-statements.png"),670,310);h.Close();win.Close();
        }finally{Core.Db=old;if(File.Exists(file))File.Delete(file);}
    }
 }
}
