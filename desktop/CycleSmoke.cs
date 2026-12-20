using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
partial class MainWindow {
    const string CycleFood="Home / Groceries";
    internal static void CycleJourney(string folder,bool restored){
        var prior=Core.Db;
        MainWindow w=null;
        try{
            string path=Path.Combine(folder,restored?"Fictional-restored.sqlite":"Fictional-source.sqlite");
            var before=restored?File.ReadAllBytes(path):null;
            w=App.OpenFixtureThroughWelcome(path,!restored);
            if(!restored)w.BuildCycleYear(folder);
            w.CheckCycles(folder,restored);
            if(restored)Check(before.SequenceEqual(File.ReadAllBytes(path)),"Reopening or drilling changed the restored ledger.");
        }finally{if(w!=null)w.Close();Core.Db=prior;}
    }
    void SwitchBasis(bool cycle,bool cancel=false){
        InvokeMenu(this,"Budget _basis…");
        Combo(openEntry,"BudgetBasis").SelectedIndex=cycle?1:0;
        if(cycle)Check(Equals(Combo(openEntry,"BudgetAnchor").SelectedItem,"18"),"Wrong default start day.");
        Click(openEntry,cancel?"Cancel":"Save basis");
        Check(openEntry==null,"Could not switch basis.");
    }
    void EditCycleFood(string amount){
        categoriesGrid.SelectedItem=MonthlyRow(CycleFood);
        Press(categoriesGrid,Key.F2,Keyboard.PreviewKeyDownEvent);
        if(FixedBudget)Check(Combo(openEntry,"TargetPeriod").Items.Count==2,"Calendar-only rate available in a cycle.");
        Field(openEntry,"TargetAmount").Text=amount;Click(openEntry,"Save target");
        Check(openEntry==null,"Target editor did not save.");
    }
    void BuildCycleYear(string folder){
        MakeCashAccount("2027-01-01","2500");
        long cash=Selected.Id;
        long other=Core.Num(Core.Dict(Core.Call(Core.Req("new_account","name","Fictional joint","kind","Everyday","date","2027-01-01","amount","800")))["id"]);
        Action<long,string,string,string,string> add=(acct,day,name,group,amt)=>
            Core.Call(Core.Req("add_entry","id",acct,"date",day,"payee",name,"category",group,"amount",amt));
        for(int i=1;i<=11;i++){
            string prefix="2027-"+i.ToString("00")+"-";
            add(cash,prefix+"20","Sample wages","Salary","5000");
            add(cash,prefix+"21","Sample rent","Home / Rent","-1800");
            add(other,prefix+"23","Sample market",CycleFood,DecimalText(-7500-(i*2137)%5500));
        }
        add(cash,"2027-12-17","Sample wages paid Friday","Salary","5000");
        add(cash,"2027-12-18","Sample market",CycleFood,"-90");
        Core.Call(Core.Req("transfer","from",cash,"to",other,"date","2027-12-19","amount","950"));
        add(cash,"2027-12-21","Sample rent","Home / Rent","-1800");
        add(other,"2027-12-22","Sample holiday work","Other income","400");
        add(other,"2028-01-17","Sample produce",CycleFood,"-12.34");
        add(other,"2028-01-18","Sample next period",CycleFood,"-25");
        LoadAccounts();ChooseFixtureAccount("Fictional everyday");
        CalendarPeriod("2027-12","2028-01-17");tabs.SelectedIndex=0;
        FixtureDefault("Expense",CycleFood,"110");
        FixtureDefault("Expense","Home / Rent","1800");
        FixtureDefault("Income","Salary","5000");
        EditCycleFood("125");
        Check(!FixedBudget&&MonthlyRow(CycleFood).Actual==90,"Legacy file did not start on calendar months.");
        var before=Digest();
        string originalCutoff=paydayCutoff;
        var independent=BudgetData(null,true);
        SwitchBasis(true,true);
        Check(!FixedBudget&&before.SequenceEqual(Digest()),"Cancel wrote a budget preference.");
        SwitchBasis(true);
        var calendar=BudgetData(null,true);
        Check(paydayCutoff==originalCutoff&&Equals(calendar["as_of"],"2027-12-31")&&
            Core.Num(Core.Dict(calendar["allocation"])["expense_plan"])==192500&&
            Core.Num(Core.Dict(calendar["allocation"])["expense_actual"])==189000&&
            Core.Arr(calendar["baseline"]).Select(Core.Dict).Select(r=>r["balance"]).SequenceEqual(
            Core.Arr(independent["baseline"]).Select(Core.Dict).Select(r=>r["balance"])),"Independent monthly card, payday or forecast changed.");
        Check(FixedBudget&&MonthlyRow(CycleFood).Planned==110&&MonthlyRow(CycleFood).Actual==102.34m,"Cycle inherited calendar override or lost boundary posting.");
        InvokeMenu(this,"_Annual budget");
        SelectMonthCell(AnnualRow(CycleFood),11);
        Press(annualGrid,Key.F2,Keyboard.PreviewKeyDownEvent);
        Field(openEntry,"TargetAmount").Text="119.99";Click(openEntry,"Save target");
        Check(Core.Num(AnnualRow(CycleFood).Cells[11].Planned)==11999,"Annual edit missed fixed cycle.");
        Press(annualGrid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(!inAnnual&&MonthlyRow(CycleFood).Planned==119.99m,"Annual to Monthly mismatch.");
        EditCycleFood("115");
        InvokeMenu(this,"_Annual budget");SelectMonthCell(AnnualRow(CycleFood),11);
        Check(Core.Num(SelectedLine.Total.Planned)==132500,"Monthly to Annual mismatch.");
        InvokeMenu(this,"Annual chart");
        SwitchBasis(false);
        Check(annualPlot.Visibility==Visibility.Visible&&!SelectedMonth.Fixed&&Core.Num(annualPlot.Line.Cells[11].Planned)==12500&&Core.Num(annualPlot.Line.Cells[11].Actual)==9000,"Calendar chart contaminated by fixed edits.");
        SwitchBasis(true);
        Check(SelectedMonth.Fixed&&Core.Num(annualPlot.Line.Cells[11].Planned)==11500,"Fixed target lost on return.");
        Activate(toMonthly);
        InvokeMenu(this,"Save view");
        AnnualShot(folder,"monthly",96,1210);
    }
    void CheckCycles(string folder,bool restored){
        Check(budgetDay==18&&budgetMonth.Text=="2027-12"&&asOf.Text=="2028-01-17","Saved period lost on open.");
        Check(System.Windows.Automation.AutomationProperties.GetName(monthButton).Contains("start month"),"Missing cycle navigation name.");
        Check(periodLabel=="18 Dec 2027–17 Jan 2028"&&MonthlyRow(CycleFood).Remaining==12.66m,"Wrong label or remainder.");
        Check(MonthlyRow("Salary").Actual==0&&MonthlyRow("Other income").Actual==400,"Friday pay or transfer counted as cycle earnings.");
        var before=Digest();
        InvokeMenu(this,"_Annual budget");SelectMonthCell(AnnualRow(CycleFood),11);
        InvokeMenu(this,"Annual chart");
        AnnualShot(folder,restored?"reopened":"chart",restored?120:96,1440);
        Check(annualPlot.Line==SelectedLine&&annualPlot.Index==11&&SelectedMonth.Status=="partial"&&
            Core.Num(annualPlot.Line.Cells[11].Planned)==11500&&Core.Num(annualPlot.Line.Cells[11].Actual)==10234&&
            Core.Num(AnnualRow("Salary").Cells[10].Actual)==1000000&&SelectedLine.Cells[11].PostingIds.Length==2,"Wrong plotted values or coverage.");
        if(!restored)AnnualShot(folder,"chart-short",144,1060);
        Activate(yearNext);
        Press(annualPlot,Key.Home,Keyboard.KeyDownEvent);
        Check(annualIndex==0&&SelectedMonth.Status=="future"&&annualPlot.Line.Cells[0].Actual==null,"Future cycle displayed an actual.");
        Activate(yearPrevious);
        Press(annualPlot,Key.End,Keyboard.KeyDownEvent);
        Check(annualIndex==11,"End did not reach start-year December.");
        annualPlot.Pick(new Point(annualPlot.Center(10),70));
        Check(annualIndex==10&&SelectedMonth.End==new DateTime(2027,12,17),"Chart click lost preceding Friday.");
        Press(annualPlot,Key.Right,Keyboard.KeyDownEvent);
        if(restored)annualPlot.Pick(new Point(annualPlot.Center(11),70),true);
        else Press(annualPlot,Key.Enter,Keyboard.KeyDownEvent);
        var grid=Controls<DataGrid>(inspectorHost).Single(d=>d.Name=="BudgetPostingRows");
        var postings=grid.Items.Cast<BudgetPosting>().ToList();
        Check(!inAnnual&&postings.Count==2&&postings.Sum(r=>r.Amount)==-102.34m,"Drill-down includes adjacent or internal items.");
        if(!restored)AnnualShot(folder,"postings",120,1270);
        var last=postings.Single(r=>r.Amount==-12.34m);
        grid.SelectedItem=last;Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(tabs.SelectedIndex==1&&Selected.Id==last.AccountId&&((Row)register.SelectedItem).Id==last.Id&&before.SequenceEqual(Digest()),"Drill-down lost the joint posting or wrote data.");
    }
}
}
