using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork{
 partial class MainWindow{
    void MakeCashAccount(string day,string opening){
        var f=SetupWindow();Field(f,"AccountName").Text="Fictional everyday";Field(f,"OpeningDate").Text=day;
        Field(f,"OpeningBalance").Text=opening;Click(f,"_Next >");Click(f,"_Next >");Click(f,"_Finish");
    }
    void CalendarPeriod(string month,string cutoff){
        InvokeMenu(this,"_Period and buffer");Field(openEntry,"ViewMonth").Text=month;
        Field(openEntry,"ViewCutoff").Text=cutoff;Field(openEntry,"ViewReserve").Text="500";Click(openEntry,"Apply view");
        BudgetCalendarOpen();
    }
    void CalendarBill(string day,string name,string amount,string category,bool payday=false){
        var f=BillEditor(this,null);((TextBox)f.FieldControl("Description")).Text=name;((TextBox)f.FieldControl("First date")).Text=day;
        ((TextBox)f.FieldControl("Amount (negative for bill)")).Text=amount;((ComboBox)f.FieldControl("Budget category")).Text=category;
        if(payday)((ComboBox)f.FieldControl("Frequency")).SelectedItem="Monthly (previous weekday)";Click(f,"_Save");
    }
    void ChooseDay(string day){
        int i=Array.FindIndex(scenarioDays,x=>Equals(Core.Dict(x)["date"],day));Check(i>=0,"Date absent in calendar: "+day);
        Activate(calendar.Children.OfType<Button>().ElementAt(i));
        Check(graph.SelectedIndex==i&&selectedDate==day,"Calendar and chart selection disagree.");
    }
    static long DailyClose(object[] days,string day){return Core.Num(Core.Dict(days.Single(x=>Equals(Core.Dict(x)["date"],day)))["balance"]);}
    internal static void ExercisePaydayCalendar(string folder){
        string old=Core.Db;
        foreach(bool quiet in new[]{false,true}){
            string file=Path.Combine(Path.GetTempPath(),"Moneywork-PayCycle-"+Guid.NewGuid().ToString("N")+".sqlite");MainWindow w=null;
            try{Core.Db=file;w=new MainWindow(true);if(quiet)w.QuietCalendar(folder);else w.PayCycleCalendar(folder);}
            finally{if(w!=null)w.Close();Core.Db=old;File.Delete(file);}
        }
    }
    void SaveCalendarFixture(string folder,string name){
        RememberBudget();var directory=Directory.CreateDirectory(Path.Combine(folder,"walkthrough"));File.Copy(Core.Db,Path.Combine(directory.FullName,name),true);
    }
    void QuietCalendar(string folder){
        MakeCashAccount("2026-08-01","100");ImportFiction(StatementHeader+"2026-08-25,fiction-ref,Sample reimbursement,350.00");
        CloseFictionStatement("2026-08-31","100","450");
        CalendarPeriod("2026-11","2026-11-15");ChooseDay("2026-11-18");
        Check(scenarioDays.All(o=>Core.Num(Core.Dict(o)["balance"])==45000)&&forecastSummary.Text.Contains("Carried-forward ledger balance $450.00")
          &&forecastSummary.Text.Contains("No income or bills scheduled")&&forecastSummary.Text.Contains("2026-08-25")&&forecastSummary.Text.Contains("2026-08-31"),"A quiet month obscured missing activity or statement coverage.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"53-calendar-no-activity.png"),1180,760,120);SaveCalendarFixture(folder,"Fictional-carry-forward.sqlite");
        tabs.SelectedIndex=0;
        Check(dataStatus.Content.ToString().Contains("Stale data"),"Stale import warning hidden on Budget.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"70-budget-stale.png"),1040,680,120);
    }
    void PayCycleCalendar(string folder){
        MakeCashAccount("2027-01-01","900");ImportFiction(StatementHeader+"2027-01-07,cal1,Sample market,-110.00\n2027-01-13,cal2,Sample transport,-90.00\n2027-01-16,cal3,Sample school books,-250.00");
        CalendarBill(IsoDay(18),"Salary","5000","Income / Salary",true);CalendarBill(IsoDay(19),"Mortgage","-2400","Housing");
        CalendarBill(IsoDay(20),"Loan repayment","-350","Other");CalendarBill(IsoDay(21),"School fees","-850","Education / School fees");CalendarBill(IsoDay(22),"Utilities","-250","Household / Power");
        CalendarBill("2027-04-18","Sunday sports fee","-90","Education / School fees");
        CalendarPeriod("2027-01",IsoDay(17));
        var expected=new long[]{45000,545000,305000,270000,185000,160000,160000};
        for(int i=0;i<expected.Length;i++)Check(DailyClose(baseDays,IsoDay(17+i))==expected[i],"Unexpected closing on "+IsoDay(17+i));
        ChooseDay(IsoDay(18));Check(explanation.Text.Contains("Opening $450.00")&&explanation.Text.Contains("Closing $5,450.00")&&explanation.Text.Contains("Salary $5,000.00")
            &&forecastSummary.Text.Contains("$50.00 below buffer"),"Payday opening, event or cutoff breach missing.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"51-calendar-salary.png"),1180,760,120);
        var scenario=ScenarioEditor(null);Field(scenario,"ScenarioName").Text="Late salary and repairs";
        foreach(var row in new[]{new[]{"18","Salary delayed","-5000"},new[]{"21","Delayed salary received","5000"},new[]{"23","Surprise repair","-600"}}){
            Field(scenario,"ChangeDate").Text="2027-01-"+row[0];Field(scenario,"ChangeName").Text=row[1];Field(scenario,"ChangeAmount").Text=row[2];Click(scenario,"_Add change");
        }
        Click(scenario,"_Save");ChooseDay(IsoDay(20));
        Check(DailyClose(scenarioDays,IsoDay(20))==-230000&&DailyClose(scenarioDays,IsoDay(23))==100000&&DailyClose(baseDays,IsoDay(20))==270000&&Selected.Balance==45000,"Delayed pay or repair changed baseline/ledger.");
        Check(graph.LowIndex==Array.FindIndex(scenarioDays,o=>Equals(Core.Dict(o)["date"],IsoDay(20)))&&explanation.Text.Contains("Loan repayment"),"Chart low and day details differ.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"52-calendar-delay.png"),1180,760,120);
        RenderMatrix(folder,"calendar",(FrameworkElement)Content,1180,760);SaveCalendarFixture(folder,"Fictional-pay-cycle.sqlite");
        var intact=Digest();ExerciseRange(folder);
        Press(selectedCell,Key.Left,Keyboard.PreviewKeyDownEvent);
        Press(selectedCell,Key.Left,Keyboard.PreviewKeyDownEvent);
        Check(selectedDate==IsoDay(18)&&graph.SelectedIndex==17&&explanation.Text.Contains("Salary delayed")&&
            explanation.Text.Contains("Salary $5,000.00")&&explanation.Text.Contains("Projected")&&
            calendar.Children.OfType<Button>().Count(x=>x.IsTabStop)==1,"Keyboard lost the chart or hid a second movement.");
        Press(selectedCell,Key.Down,Keyboard.PreviewKeyDownEvent);
        Check(selectedDate==IsoDay(25)&&graph.SelectedIndex==24&&intact.SequenceEqual(Digest()),"Calendar week navigation wrote to the ledger.");
        LoadVariants(0);RefreshBudget();CalendarPeriod("2027-04","2027-04-15");
        var due=Core.Arr(Assistant("bills_due","from","2027-04-15","through","2027-04-18")["events"]).Select(Core.Dict).ToArray();
        Check(due.Length==2&&Equals(due[0]["date"],"2027-04-16")&&Core.Num(due[0]["cents"])==500000&&Equals(due[1]["date"],"2027-04-18")&&Core.Num(due[1]["cents"])==-9000&&
            DailyClose(baseDays,"2027-04-16")-DailyClose(baseDays,"2027-04-15")==500000&&DailyClose(baseDays,"2027-04-17")==DailyClose(baseDays,"2027-04-16")&&DailyClose(baseDays,"2027-04-18")==DailyClose(baseDays,"2027-04-16")-9000,"Sunday payday did not roll to Friday in agent and WPF.");
        CalendarPeriod("2027-01",IsoDay(17));tabs.SelectedIndex=1;ImportFiction(StatementHeader+"2027-01-18,confirmed-salary,Fictional employer,5000.00");
        var mat=OccurrenceWindow();var dueRows=Controls<DataGrid>(mat).Single(g=>g.Name=="DueList");dueRows.SelectedItem=dueRows.Items.Cast<Occurrence>().Single(o=>o.Name=="Salary"&&o.Date==IsoDay(18));
        var candidates=Controls<DataGrid>(mat).Single(g=>g.Name=="PossiblePostings");candidates.SelectedItem=candidates.Items.Cast<BillMatch>().Single(m=>m.Payee=="Fictional employer");Click(mat,"_Match selected posting");mat.Close();
        CalendarPeriod("2027-01",IsoDay(18));ChooseDay(IsoDay(18));Check(Core.Arr(Core.Dict(scenarioDays[graph.SelectedIndex])["events"]).Length==1&&DailyClose(baseDays,IsoDay(18))==545000&&DailyClose(baseDays,IsoDay(19))==305000,"Matched salary counted twice across actuals cutoff.");
        var go=selectedCell.ContextMenu.Items.OfType<MenuItem>().Single();go.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(tabs.SelectedIndex==1&&((Row)register.SelectedItem).Payee=="Fictional employer"&&Selected.Balance==545000,"Posted calendar item did not open its register posting.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"54-calendar-posted-drilldown.png"),1100,690,96);
    }
 }
}
