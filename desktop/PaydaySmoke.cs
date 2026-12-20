using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    public static void ExerciseCashConfidence(string folder){
        var old=Core.Db;
        foreach(string variation in new[]{"reviewed","delay","stale"}){
            string file=Path.Combine(Path.GetTempPath(),"Moneywork-Payday-"+Guid.NewGuid().ToString("N")+".sqlite");
            MainWindow w=null;
            try{
                Core.Db=file;w=new MainWindow(true);
                if(variation=="reviewed")w.ReviewedPayday(folder);
                if(variation=="delay")w.DelayedPayday(folder);
                if(variation=="stale")w.StalePayday(folder);
            }finally{if(w!=null)w.Close();Core.Db=old;File.Delete(file);}
        }
    }
    void PaydayPeriod(string cut,string buffer){
        detailedHome=true;
        InvokeMenu(this,"_Period and buffer");Field(openEntry,"ViewMonth").Text=cut.Substring(0,7);
        Field(openEntry,"ViewCutoff").Text=cut;Field(openEntry,"ViewReserve").Text=buffer;
        Click(openEntry,"Apply view");
    }
    void EnterPayday(string next){
        InvokeMenu(this,"_Overview");OpenOverviewCard("payday");
        var end=Field(this,"NextPayday");end.Text=next;
        Press(end,Key.Enter,Keyboard.KeyDownEvent);
        Check(paydaySignal.Text.Contains(next),"Keyboard did not calculate for "+next+" · "+Controls<TextBlock>(this).Single(t=>t.Name=="PaydayResult").Text);
        InvokeMenu(this,"_Overview");
    }
    void StalePayday(string folder){
        MakeCashAccount("2026-08-01","100");
        ImportFiction(StatementHeader+"2026-08-25,fiction-ref,Sample reimbursement,350.00");
        CloseFictionStatement("2026-08-31","100","450");
        PaydayPeriod("2026-11-15","100");
        var before=Digest();EnterPayday("2026-11-18");
        string card=overviewValues["payday"];
        Check(card.Contains("Stale data")&&card.Contains("Margin unavailable")&&card.Contains("76 days old")&&card.Contains("2026-08-31")&&
            !card.Contains("$350")&&!card.Contains("Projected low")&&overviewValues["low"].Contains("No scheduled activity"),"Stale confidence mismatch: "+card);
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"92-payday-stale.png"),1030,680,120);
        CheckBalanceCards(folder,"stale");
        Check(overviewValues["accounts"].Contains("Stale evidence 31 Aug 2026")&&overviewValues["accounts"].Contains("$450.00 posted cash"),"Stale balance not labelled.");
        Check(before.SequenceEqual(Digest()),"Stale payday changed ledger");
        SaveCalendarFixture(folder,"Fictional-stale-payday.sqlite");
    }
    void ReviewedPayday(string folder){
        MakeCashAccount("2027-04-01","700");
        PaydayPeriod("2027-04-13","100");
        CalendarBill("2027-04-14","School bus","-80","Transport");
        CalendarBill("2027-04-15","Power","-125.35","Household / Power");
        CalendarBill("2027-04-18","Fictional salary","2000","Income / Salary",true);
        EnterPayday("2027-04-16");
        Check(overviewValues["payday"].Contains("No dated balance evidence"),"Opening replaced missing activity.");
        var initial=Digest();
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"overview-no-data.png"),980,660,120);
        CheckBalanceCards(folder,"missing");
        Check(overviewValues["budget"].Contains("No spending data")&&overviewValues["accounts"].Contains("No dated cash balance")&&overviewValues["low"].Contains("Projection unavailable")
            &&initial.SequenceEqual(Digest()),"Opening only became a supported forecast.");
        File.Copy(Core.Db,Path.Combine(Directory.CreateDirectory(Path.Combine(folder,"walkthrough")).FullName,"Fictional-opening-only.sqlite"),true);
        tabs.SelectedIndex=0;CloseFictionStatement("2027-04-13","700","700");
        ImportFiction(StatementHeader+"2027-04-15,power-ref,Fictional power,-125.35");
        EnterPayday("2027-04-16");
        Check(overviewValues["payday"].Contains("later postings"),"Overlapping later posting passed as safe.");
        tabs.SelectedIndex=0;
        var mat=OccurrenceWindow();
        var due=Controls<DataGrid>(mat).Single(g=>g.Name=="DueList");
        due.SelectedItem=due.Items.Cast<Occurrence>().Single(x=>x.Date=="2027-04-15");
        var postings=Controls<DataGrid>(mat).Single(g=>g.Name=="PossiblePostings");
        postings.SelectedItem=postings.Items.Cast<BillMatch>().Single(m=>m.Payee=="Fictional power");
        Click(mat,"_Match selected posting");mat.Close();
        EnterPayday("2027-04-16");
        Check(overviewValues["payday"].Contains("Review imports (1)"),"Match bypassed statement review.");
        InvokeMenu(this,"Statement review _inbox...");
        var imported=InboxGrid("InboxRows");
        imported.SelectedItem=imported.Items.Cast<InboxItem>().Single(r=>r.Payee=="Fictional power");
        Click(inboxWindow,"Mark selected _reviewed");Click(inboxWindow,"Close");
        SaveCalendarFixture(folder,"Fictional-reviewed-payday.sqlite");
        var before=Digest();EnterPayday("2027-04-16");
        string card=overviewValues["payday"];
        Check(card.Contains("Scheduled margin $394.65")&&card.Contains("$494.65 on 2027-04-15")&&
            card.Contains("Matched bills $125.35")&&card.Contains("Scheduled $80.00")&&card.Contains("reserves excluded"),
            "Reviewed payday differs: "+card);
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"90-payday-overview.png"),1040,680);
        CheckBalanceCards(folder,"reviewed","2027-04-15",49465);
        Check(overviewValues["budget"].Contains("$0.00 of")&&!overviewValues["budget"].Contains("No spending data"),"Reconciled zero spending hidden.");
        OpenOverviewCard("low");
        Check(selectedDate=="2027-04-15"&&DailyClose(scenarioDays,selectedDate)==49465,"Reviewed low did not open on the matched bill.");
        InvokeMenu(this,"_Overview");OpenOverviewCard("payday");
        var events=Controls<DataGrid>(this).Single(g=>g.Name=="PaydayMovements");
        Check(events.Items.Count==2&&events.Items.Cast<PaydayEvent>().Single(e=>e.Source=="Matched bill").Amount==-125.35m,"Bill counted twice or lost.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"91-payday-details.png"),1140,765,120);
        Check(events.Columns[1].ActualWidth>=230,"Payday descriptions are clipped.");
        Field(this,"NextPayday").Text="2027-04-13";Click(this,"_Calculate");
        Check(events.Items.Count==0&&!Controls<TextBlock>(this).Single(t=>t.Name=="PaydayResult").Text.Contains("$394.65"),"Invalid date retained estimate.");
        InvokeMenu(this,"_Overview");Check(overviewValues["payday"]==card&&before.SequenceEqual(Digest()),"Invalid input changed reviewed result or ledger.");
    }
    void DelayedPayday(string folder){
        MakeCashAccount("2027-04-01","700");
        PaydayPeriod("2027-04-15","0");
        CloseFictionStatement("2027-04-15","700","700");
        CalendarBill("2027-04-18","Fictional salary","2000","Income / Salary",true);
        var bill=BillEditor(this,null);
        ((TextBox)bill.FieldControl("Description")).Text="Sunday school fees";
        ((TextBox)bill.FieldControl("First date")).Text="2027-04-18";
        ((TextBox)bill.FieldControl("Amount (negative for bill)")).Text="-900";
        ((ComboBox)bill.FieldControl("Budget category")).Text="School fees";
        ((ComboBox)bill.FieldControl("Frequency")).SelectedItem="monthly";Click(bill,"_Save");
        EnterPayday("2027-04-16");
        Check(overviewValues["payday"].Contains("Payday is tomorrow"),"Payday day included.");
        OpenOverviewCard("low");
        Check(DailyClose(baseDays,"2027-04-16")==270000&&DailyClose(baseDays,"2027-04-17")==270000&&
              DailyClose(baseDays,"2027-04-18")==180000,"Weekend baseline drifted.");
        var scenario=ScenarioEditor(null);Field(scenario,"ScenarioName").Text="Monday pay";
        Controls<ComboBox>(scenario).Single(x=>!x.IsEditable).SelectedItem="Income";
        foreach(var row in new[]{new[]{"16","Reverse Friday pay","-2000"},new[]{"19","Monday salary","2000"}}){
            Field(scenario,"ChangeDate").Text="2027-04-"+row[0];Field(scenario,"ChangeName").Text=row[1];
            Field(scenario,"ChangeAmount").Text=row[2];Click(scenario,"_Add change");
        }
        Click(scenario,"_Save");
        Check(DailyClose(scenarioDays,"2027-04-18")==-20000&&DailyClose(scenarioDays,"2027-04-19")==180000,"Delayed cash low or recovery differed.");
        SaveCalendarFixture(folder,"Fictional-delayed-payday.sqlite");
        var before=Digest();EnterPayday("2027-04-19");
        var card=overviewValues["payday"];
        Check(card.Contains(Core.Money(-20000)+" on 2027-04-18")&&card.Contains("Monday pay")&&card.Contains("Scheduled $900.00")&&
              !card.Contains("Estimated margin")&&overviewValues["low"].Contains(Core.Money(-20000)),"Delayed payday differs: "+card);
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"93-payday-delay.png"),1010,660,144);
        CheckBalanceCards(folder,"negative","2027-04-18",-20000);
        Check(overviewValues["low"].Contains("Negative balance"),"Negative close mislabelled.");
        OpenOverviewCard("payday");
        Check(Controls<DataGrid>(this).Single(g=>g.Name=="PaydayMovements").Items.Count==3,"Sunday or Friday evidence differs.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"94-payday-delay-detail.png"),1100,750,96);
        Check(before.SequenceEqual(Digest()),"Reading the scenario changed the ledger.");
    }
 }
}
