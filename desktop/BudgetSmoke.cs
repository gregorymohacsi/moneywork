using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    void ExerciseBudgetJourney(string folder){
        string prior=Core.Db;
        string sample=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Moneywork-Budget-"+Guid.NewGuid().ToString("N")+".sqlite");
        try{
            Core.Db=sample;
            Core.Call(Core.Req("new_account","name","Fictional current account","kind","Everyday","date","2027-01-01","amount","1000.00"));
            Core.Call(Core.Req("new_account","name","Fictional savings","kind","Savings","date","2027-01-01","amount","0.00"));
            var win=new MainWindow(false);if(win.tabs.SelectedIndex!=0)throw new Exception("Budget is not the startup workspace");
            win.budgetMonth.Text="2027-01";win.asOf.Text="2027-01-05";win.cashBuffer.Text="800.00";
            const string csv="Date,Unique Id,Payee,Amount\n2027-01-02,d01,Example grocer,-40.00\n2027-01-03,d02,Example wages,200.00";
            var preview=win.PreviewWindow("Fictional register.csv","csv",csv,"auto");Click(preview,"Import selected");
            if(!win.budgetWarnings.Text.Contains("2 imported"))throw new Exception("Unreviewed imports did not appear in budget");
            foreach(var row in win.register.Items.Cast<Row>().Where(x=>x.Id>0))Core.Call(Core.Req("categorize","id",1,"entry_id",row.Id,"category",row.Payment.HasValue?"Household / Groceries":"Income / Salary"));
            Core.Call(Core.Req("transfer","from",1,"to",2,"date","2027-01-04","amount","100.00"));
            Action<string,string,string,string> addBill=(name,day,amount,cat)=>{
                var editor=win.BillEditor(win,null);((TextBox)editor.FieldControl("Description")).Text=name;((TextBox)editor.FieldControl("First date")).Text=day;
                ((TextBox)editor.FieldControl("Amount (negative for bill)")).Text=amount;((ComboBox)editor.FieldControl("Budget category")).Text=cat;Click(editor,"_Save");
            };
            addBill("Fictional mortgage interest","2027-01-10","-200.00","Housing / Mortgage interest");addBill("Fictional payday","2027-01-20","1000.00","Income / Salary");
            win.LoadAccounts();win.RenderTo(System.IO.Path.Combine(folder,"14-budget-before.png"));
            Action<string,string,string> plan=(flow,cat,n)=>win.SetTargetThroughMenu(flow,cat,n);
            plan("Expense","Housing / Mortgage interest","250.00");plan("Expense","Household / Groceries","100.00");plan("Income","Income / Salary","1200.00");
            if(!win.cashText.Text.Contains("$860.00 on 2027-01-10"))throw new Exception("Baseline low differs from opening, posted cash and scheduled mortgage");
            var bill=win.ReadSchedules().Single(x=>x.Name.Contains("mortgage"));var edit=win.BillEditor(win,bill);((TextBox)edit.FieldControl("Amount (negative for bill)")).Text="-240.00";Click(edit,"_Save");win.RefreshBudget();
            if(win.categoryRows.Single(x=>x.Name.StartsWith("Housing")).Available!=10m||!win.cashText.Text.Contains("$820.00 on 2027-01-10"))throw new Exception("Edited bill did not change projected budget and cash");
            var variant=win.ScenarioEditor(null);Field(variant,"ScenarioName").Text="Higher mortgage interest";Field(variant,"ChangeDate").Text="2027-01-10";Field(variant,"ChangeName").Text="Interest increase";Field(variant,"ChangeAmount").Text="-50.00";
            Controls<ComboBox>(variant).Single(x=>x.IsEditable).Text="Housing / Mortgage interest";Click(variant,"_Add change");Click(variant,"_Save");win.RefreshBudget();
            var housing=win.categoryRows.Single(x=>x.Name.StartsWith("Housing"));if(housing.Actual!=0||housing.Remaining!=250m||housing.Available!=-40m||!win.cashText.Text.Contains("$770.00 on 2027-01-10"))throw new Exception("Scenario changed actuals or missed forecast shortfall");
            InvokeMenu(win,"Save view");win.Close();
            var reopened=new MainWindow(false);if(reopened.tabs.SelectedIndex!=0||reopened.CurrentVariant.Name!="Higher mortgage interest"||reopened.budgetMonth.Text!="2027-01"||!reopened.cashText.Text.Contains("$770.00 on 2027-01-10"))throw new Exception("Saved budget view did not reopen");
            reopened.RenderTo(System.IO.Path.Combine(folder,"15-budget-first.png"));
            RenderElement((FrameworkElement)reopened.Content,System.IO.Path.Combine(folder,"16-budget-125.png"),1090,650,120);
            if(reopened.categoriesGrid.Columns[0].ActualWidth<195)throw new Exception("Category column collapsed at compact width");
            InvokeMenu(reopened,"Cash-flow _calendar");if(Core.Num(Core.Dict(reopened.scenarioDays[9])["balance"])!=77000||Core.Num(Core.Dict(reopened.baseDays[9])["balance"])!=82000)throw new Exception("Calendar and budget differ on the mortgage date");
            reopened.RenderTo(System.IO.Path.Combine(folder,"17-budget-calendar.png"));reopened.Close();
        }finally{Core.Db=prior;if(File.Exists(sample))File.Delete(sample);}
    }
 }
}
