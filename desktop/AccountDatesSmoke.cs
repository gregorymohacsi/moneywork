using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    const string StatementHeader="Date,Unique Id,Payee,Amount\n";
    void FixtureAccount(string name,string kind,string opening){
        var f=SetupWindow();Field(f,"AccountName").Text=name;Combo(f,"AccountType").SelectedItem=kind;
        Field(f,"OpeningDate").Text="2027-01-12";Field(f,"OpeningBalance").Text=opening;
        Click(f,"_Next >");Click(f,"_Next >");Click(f,"_Finish");
    }
    void ChooseFixtureAccount(string name){tabs.SelectedIndex=1;list.SelectedItem=accounts.Single(a=>a.Name==name);}
    Row FixturePosting(string payee){return register.Items.Cast<Row>().Single(r=>r.Payee==payee);}
    void PairFixture(string from,string debit,string target,string credit){
        ChooseFixtureAccount(from);register.SelectedItem=FixturePosting(debit);
        var f=TransferReviewWindow();var g=Controls<DataGrid>(f).Single();
        g.SelectedItem=g.Items.Cast<TransferCandidate>().Single(x=>x.Account==target&&x.Description==credit);
        Click(f,"_Link selected postings");
    }
    void FixtureBudget(string day){
        InvokeMenu(this,"_Period and buffer");Field(openEntry,"ViewMonth").Text="2027-01";
        Field(openEntry,"ViewCutoff").Text=day;Field(openEntry,"ViewReserve").Text="300.00";Click(openEntry,"Apply view");
    }
    void FixtureReport(string day){
        InvokeMenu(this,"Balances on date...");Field(openEntry,"BalanceDate").Text=day;Click(openEntry,"Show balances");
    }
    BalanceLine PositionRow(string name){return worthGrid.Items.Cast<BalanceLine>().Single(r=>r.Account==name);}
    static string IsoDay(int day){return "2027-01-"+day.ToString("00",CultureInfo.InvariantCulture);}
    internal static void ExerciseAccountDates(string folder){
        foreach(var variant in new[]{"On time","Late","No draw"}){
            string old=Core.Db,path=Path.Combine(Path.GetTempPath(),"Moneywork-Dates-"+Guid.NewGuid().ToString("N")+".sqlite");
            MainWindow w=null;try{Core.Db=path;w=new MainWindow(true);w.RunAccountDates(folder,variant);}
            finally{if(w!=null)w.Close();Core.Db=old;File.Delete(path);}
        }
    }
    void RunAccountDates(string folder,string variant){
        bool late=variant=="Late",draw=variant!="No draw";string posted=IsoDay(late?16:15);
        FixtureAccount("Everyday","Everyday","1300");FixtureAccount("Savings","Savings","600");FixtureAccount("Card","Credit card","0");
        FixtureAccount("Mortgage","Mortgage","-10000");FixtureAccount("House","Property","50000");FixtureAccount("Facility","Revolving credit","0");
        InvokeMenu(this,"Credit limit...");Field(openEntry,"LimitDate").Text=IsoDay(12);Field(openEntry,"CreditLimit").Text="1000";Click(openEntry,"Save limit");
        FixtureReport(IsoDay(12));Check(reportTotals.Text.Contains("Net worth $41,900.00")&&PositionRow("Facility").Undrawn==1000m,"Opening household or facility limit is wrong.");

        // Destination account first and rows newest first, as in independent bank exports.
        var exports=new Dictionary<string,string>{
            {"Savings","2027-01-18,sv80,Savings receipt,80.00"},
            {"Card","2027-01-14,cc120,Card settlement,120.00\n2027-01-12,food,Sample groceries,-120.00"},
            {"Mortgage",posted+",pr800,Lender principal,800.00"},
            {"Everyday","2027-01-18,pay,Sample salary,2000.00\n2027-01-17,c80,To savings,-80.00\n"+
                (draw?"2027-01-16,c250,Facility proceeds,250.00\n":"")+posted+",c1000,Mortgage debit,-1000.00\n2027-01-14,c120,To card,-120.00"}
        };
        if(draw)exports["Facility"]="2027-01-16,rc250,Draw to everyday,-250.00";
        foreach(string name in new[]{"Savings","Card","Mortgage","Facility","Everyday"})if(exports.ContainsKey(name)){ChooseFixtureAccount(name);ImportFiction(StatementHeader+exports[name]);}
        ChooseFixtureAccount("Card");ClassifyFiction("Sample groceries","Household / Groceries");
        ChooseFixtureAccount("Everyday");ClassifyFiction("Sample salary","Income / Salary");
        // Allocate while open, then prove that the statement protects both postings.
        ChooseFixtureAccount("Everyday");register.SelectedItem=FixturePosting("Mortgage debit");var loan=LoanWindow();
        Field(loan,"Principal").Text="800.00";Field(loan,"Interest").Text="200.00";Click(loan,"Find credits");
        Controls<DataGrid>(loan).Single().SelectedIndex=0;Click(loan,"_Confirm allocation");
        // Clear the outgoing bank side before reviewing the matching credit on the next date.
        CloseFictionStatement(IsoDay(17),"1300.00",draw?"350.00":"100.00");
        var locked=FixturePosting("Mortgage debit");
        bool refused=false;
        try{Core.Call(Core.Req("undo_loan","id",Selected.Id,"entry_id",locked.Id,"principal_id",locked.Peer));}
        catch(Exception ex){refused=ex.Message.Contains("protected");}
        Check(refused,"Closed loan allocation was not locked.");
        PairFixture("Everyday","To savings","Savings","Savings receipt");
        Check(FixturePosting("To savings").Date==IsoDay(17)&&FixturePosting("To savings").Cleared==IsoDay(17),"Debit date or clearance changed.");
        ChooseFixtureAccount("Savings");Check(FixturePosting("Savings receipt").Date==IsoDay(18)&&FixturePosting("Savings receipt").Cleared==null,"Credit adopted the debit date or clearance.");
        CloseFictionStatement(IsoDay(18),"600.00","680.00");
        PairFixture("Card","Card settlement","Everyday","To card");
        if(draw)PairFixture("Everyday","Facility proceeds","Facility","Draw to everyday");
        ChooseFixtureAccount("Everyday");

        var bill=BillEditor(this,null);((TextBox)bill.FieldControl("Description")).Text="Scheduled mortgage";
        ((TextBox)bill.FieldControl("First date")).Text=IsoDay(15);((TextBox)bill.FieldControl("Amount (negative for bill)")).Text="-1000.00";
        ((ComboBox)bill.FieldControl("Budget category")).Text="Housing / Mortgage interest";Click(bill,"_Save");
        FixtureBudget(IsoDay(14));BudgetCalendarOpen();
        Check((long)Core.Num(Core.Dict(baseDays.Single(o=>Equals(Core.Dict(o)["date"],IsoDay(15))))["balance"])==18000,"Original Jan 15 plan was not present.");
        var review=OccurrenceWindow();var due=Controls<DataGrid>(review).Single(g=>g.Name=="DueList");var choices=Controls<DataGrid>(review).Single(g=>g.Name=="PossiblePostings");
        due.SelectedItem=due.Items.Cast<Occurrence>().Single(o=>o.Date==IsoDay(15));
        choices.SelectedItem=choices.Items.Cast<BillMatch>().Single(m=>m.Date==posted&&m.Payee=="Mortgage debit");
        Click(review,"_Match selected posting");var matched=due.Items.Cast<Occurrence>().Single();
        Check(matched.Date==IsoDay(15)&&matched.Posted==posted&&matched.Status=="Matched","Bill match lost either business date.");review.Close();
        var forecast=baseDays.Select(Core.Dict).ToList();
        var matchedCash=forecast.SelectMany(d=>Core.Arr(d["events"]).Select(Core.Dict)).Where(e=>Equals(e["name"],"Mortgage debit")).ToList();
        Check(matchedCash.Count==1&&Core.Num(matchedCash[0]["cents"])==-100000&&Equals(matchedCash[0]["date"],posted)
            &&categoryRows.Single(r=>r.Name=="Housing / Mortgage interest").Baseline==200m,"Matched forecast split or duplicated the cash payment.");
        Check(ReadSchedules().Single(s=>s.Name=="Scheduled mortgage").Start==IsoDay(15),"Matching changed original bill.");
        FixtureBudget(IsoDay(18));BudgetCalendarOpen();
        var expected=late?new long[]{118000,118000,43000,35000,235000}:draw?new long[]{118000,18000,43000,35000,235000}:new long[]{118000,18000,18000,10000,210000};
        var daily=baseDays.Select(Core.Dict).Where(d=>String.CompareOrdinal((string)d["date"],IsoDay(14))>=0&&String.CompareOrdinal((string)d["date"],IsoDay(18))<=0)
            .Select(d=>Core.Num(d["balance"])).ToArray();
        Check(expected.SequenceEqual(daily),"Daily register cash differs for "+variant+".");
        Check(daily.Min()==(late?35000:draw?18000:10000),"Daily closing cash low is wrong.");
        if(late){var day=Array.FindIndex(scenarioDays,o=>Equals(Core.Dict(o)["date"],posted));SelectCalendarDay(day);RenderTo(Path.Combine(folder,"43-late-mortgage.png"));}
        FixtureReport(IsoDay(17));
        Check(PositionRow("Everyday").Balance==(draw?350m:100m)&&PositionRow("Savings").Balance==600m&&
            reportTotals.Text.Contains("Linked transfers in transit $80.00")&&reportTotals.Text.Contains("Net worth $41,580.00"),"Transit was spendable, lost or counted twice.");
        if(variant=="On time")RenderElement((FrameworkElement)Content,Path.Combine(folder,"42-account-balances.png"),1120,670,120);
        FixtureReport(IsoDay(18));Check(reportTotals.Text.Contains("Income $2,000.00")&&reportTotals.Text.Contains("Spending $320.00")&&reportTotals.Text.Contains("Net worth $43,580.00")
            &&PositionRow("Everyday").Balance==(draw?2350m:2100m)&&PositionRow("Card").Balance==0&&PositionRow("Mortgage").Balance==-9200m
            &&PositionRow("Savings").Balance==680m&&PositionRow("Facility").Balance==(draw?-250m:0)&&PositionRow("Facility").Undrawn==(draw?750m:1000m),
            "End position differs for "+variant+".");
        ChooseFixtureAccount("Everyday");CloseFictionStatement(IsoDay(18),draw?"350":"100",draw?"2350":"2100");
        ChooseFixtureAccount("Card");CloseFictionStatement(IsoDay(18),"0","0");
        ChooseFixtureAccount("Mortgage");CloseFictionStatement(IsoDay(18),"-10000","-9200");
        if(draw){ChooseFixtureAccount("Facility");CloseFictionStatement(IsoDay(18),"0","-250");}
        var hash=Digest();
        foreach(var x in exports){ChooseFixtureAccount(x.Key);var p=PreviewWindow("Synthetic reimport.csv","csv",StatementHeader+x.Value,"auto");
            Check(Controls<DataGrid>(p).Single().Items.Cast<ImportRow>().All(r=>!r.Include&&r.Status!="new"&&r.Status!="possible_duplicate"),"Reimport offered a classified or linked posting as new.");p.Close();}
        Check(hash.SequenceEqual(Digest()),"Preview or browsing changed the reconciled file.");
        if(variant=="On time")ExerciseOverviewHousehold(folder);
    }
 }
}
