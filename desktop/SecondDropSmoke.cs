using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
partial class MainWindow {
    internal static void SecondDropJourney(string folder){
        string prior=Core.Db,file=Path.Combine(folder,"Fictional-source.sqlite");
        MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(file,true);
            w.MakeCashAccount("2026-11-18","2000");
            var setup=w.SetupWindow();Field(setup,"AccountName").Text="Fictional savings";
            Field(setup,"OpeningDate").Text="2026-11-18";Field(setup,"OpeningBalance").Text="300";
            Click(setup,"_Next >");Click(setup,"_Next >");Click(setup,"_Finish");
            w.SeedDrop(folder);w.Close();
            w=App.OpenFixtureThroughWelcome(file,false);
            w.ImportDrop(folder);w.Close();
            w=App.OpenFixtureThroughWelcome(file,false);
            var hash=Digest();
            foreach(string label in new[]{"Everyday","Savings"}){
                w.ChooseFixtureAccount("Fictional "+label.ToLowerInvariant());
                Check(w.Selected.Balance==(label=="Everyday"?143525:45125),"Reopened balance differs.");
                var retry=w.PreviewFixtureFile(Path.Combine(folder,label+".ofx"));
                Check(Controls<DataGrid>(retry).Single().Items.Cast<ImportRow>().All(r=>!r.Include&&r.Status=="duplicate")&&
                    !Controls<Button>(retry).Single(b=>b.Name=="ApplyImport").IsEnabled,"Retry allowed another import.");
                Click(retry,"Cancel");
            }
            w.CheckDropBudget();
            w.ExerciseCheck(folder);
            Check(hash.SequenceEqual(Digest()),"Reopen, preview or switching periods changed the file.");
            w.Close();w=App.OpenFixtureThroughWelcome(Path.Combine(folder,"Fictional-gap.sqlite"),true);
            w.MakeCashAccount("2026-12-01","1000");w.CheckGap(folder);
        }finally{if(w!=null)w.Close();Core.Db=prior;}
    }
    static string ExportDays(string start,string exclusive,string rows,string bankDate,string close){
        return FictionalOfx("<DTSTART>"+start+"<DTEND>"+exclusive+rows,bankDate,close);
    }
    static string FirstFood(){return FictionalOfxRow("20270117","food1","New World Village","-63.25");}
    static string FirstLunch(){return FictionalOfxRow("20270117","lunch3","Sample Lunch Bar","-18.50");}
    static string FirstSavings(){return FictionalOfxRow("20270117","s1","Sample bank interest","1.25");}
    void SeedDrop(string folder){
        ChooseFixtureAccount("Fictional everyday");
        var rows=FictionalOfxRow("20261120","cinema","Sample Cinema","-10.25")+
            FictionalOfxRow("20261126","lunch1","Sample Lunch Bar","-24.00")+
            FictionalOfxRow("20261218","power1","Sample Power","-90.00")+
            FictionalOfxRow("20261224","lunch2","Sample Lunch Bar","-32.00")+FirstLunch()+FirstFood();
        var preview=PreviewWindow("Earlier.ofx","ofx",ExportDays("20261118","20270118",rows,"20270117","1762.00"),"auto");
        var grid=Controls<DataGrid>(preview).Single();
        foreach(var rule in new[]{new[]{"Sample Lunch Bar","Dining / Lunch"},new[]{"Sample Power","Household / Power"},new[]{"Sample Cinema","Leisure / Cinema"}}){
            grid.SelectedItem=grid.Items.Cast<ImportRow>().First(r=>r.Payee==rule[0]);Click(preview,"By _merchant...");
            Combo(smokeMerchant,"MerchantCategory").Text=rule[1];
            Controls<CheckBox>(smokeMerchant).Single().IsChecked=true;Click(smokeMerchant,"Apply to preview");
        }
        Click(preview,"Use shown suggestions");Click(preview,"Import selected");
        Check(Selected.Balance==176200,"Initial closing mismatch.");
        ChooseFixtureAccount("Fictional savings");
        Click(PreviewWindow("Earlier savings.ofx","ofx",ExportDays("20261118","20270118",FirstSavings(),"20270117","301.25"),"auto"),"Import selected");
        ChooseFixtureAccount("Fictional everyday");
        var bill=BillEditor(this,null);((TextBox)bill.FieldControl("Description")).Text="Sample Power";
        ((TextBox)bill.FieldControl("First date")).Text="2027-01-18";
        ((TextBox)bill.FieldControl("Amount (negative for bill)")).Text="-90.00";
        ((ComboBox)bill.FieldControl("Budget category")).Text="Household / Power";
        ((ComboBox)bill.FieldControl("Frequency")).SelectedItem="monthly";Click(bill,"_Save");
        budgetMonth.Text="2027-01";asOf.Text="2027-01-17";tabs.SelectedIndex=0;RefreshBudget();
        InvokeMenu(this,"_Import targets...");var f=smokeStarter;
        Combo(f,"StartOn").SelectedIndex=17;
        Field(f,"PlanLines").Text="Household / Groceries=250\nHousehold / Power=90\nLeisure / Cinema=0";
        Click(f,"_Review");Click(f,"_Save targets");
        Check(budgetDay==18&&categoryRows.Any(r=>r.Name=="Household / Power"&&r.Planned==90m),"Missing original cycle budget.");
    }
    void ImportDrop(string folder){
        ChooseFixtureAccount("Fictional everyday");
        var rows=FirstFood()+FirstLunch()+FictionalOfxRow("20270118","food2","New World Village","-36.75")+
            FictionalOfxRow("20270118","move","Transfer to savings","-150")+
            FictionalOfxRow("20270119","lunch4","Sample Lunch Bar","-26.00")+
            FictionalOfxRow("20270119","power2","Sample Power","-102.00")+
            FictionalOfxRow("20270120","movie2","Sample Cinema","-12.00");
        string file=Path.Combine(folder,"Everyday.ofx");
        File.WriteAllText(file,ExportDays("20270117","20270121",rows,"20270120","1435.25"));
        var p=PreviewFixtureFile(file);var grid=Controls<DataGrid>(p).Single();
        var incoming=grid.Items.Cast<ImportRow>().ToList();Click(p,"Use shown suggestions");
        Check(incoming.Count(r=>r.Include)==5&&incoming.Count(r=>r.Status=="duplicate")==2&&
            incoming[4].ReviewedCategory=="Dining / Lunch"&&incoming[5].ReviewedCategory=="Household / Power"&&
            incoming[2].ReviewedCategory=="Household / Groceries"&&incoming[6].ReviewedCategory=="Leisure / Cinema"&&
            incoming[3].ReviewedCategory==null,"Repeat drop category or duplicate mismatch.");
        grid.SelectedItem=incoming[4];
        RenderElement((FrameworkElement)p.Content,Path.Combine(folder,"second-drop.png"),1080,674,96);
        Click(p,"Import selected");
        ChooseFixtureAccount("Fictional savings");
        file=Path.Combine(folder,"Savings.ofx");
        File.WriteAllText(file,ExportDays("20270117","20270121",FirstSavings()+
            FictionalOfxRow("20270119","move","Transfer from everyday","150"),"20270120","451.25"));
        var s=PreviewFixtureFile(file);
        var savings=Controls<DataGrid>(s).Single();
        savings.SelectedItem=savings.Items.Cast<ImportRow>().Single(r=>r.Matches.Any(m=>Equals(m["kind"],"Transfer")));
        // Exercise the independent register-link path after declining a suggested match.
        Click(s,"_Keep as new");
        Check(savings.Items.Cast<ImportRow>().Count(r=>r.Include)==1,"Savings overlap mismatch.");
        Click(s,"Import selected");
        ChooseFixtureAccount("Fictional everyday");
        register.SelectedItem=FixturePosting("Transfer to savings");
        var link=TransferReviewWindow();var candidates=Controls<DataGrid>(link).Single();
        Check(candidates.Items.Count==1,"Transfer has no unique counterpart.");
        candidates.SelectedIndex=0;Click(link,"_Link selected postings");
        budgetMonth.Text="2027-01";asOf.Text="2027-01-20";tabs.SelectedIndex=0;RefreshBudget();
        var before=Digest();
        InvokeMenu(this,"_Weekly review…");var weekly=WeeklyGrid();
        weekly.SelectedItem=weekly.Items.Cast<WeeklyItem>().Single(x=>x.Kind=="bill"&&x.Date=="2027-01-18");
        Press(weekly,Key.Enter,Keyboard.PreviewKeyDownEvent);
        var matches=Controls<DataGrid>(weeklyBillWindow).Single(g=>g.Name=="PossiblePostings");
        Check(matches.SelectedItem==null,"Changed amount preselected.");
        matches.SelectedItem=matches.Items.Cast<BillMatch>().Single(r=>r.Changed&&r.Amount==-102m&&r.Date=="2027-01-19");
        RenderElement((FrameworkElement)weeklyBillWindow.Content,Path.Combine(folder,"changed-bill.png"),884,433,120);
        Check(before.SequenceEqual(Digest()),"Viewing changed charge wrote to the file.");
        Click(weeklyBillWindow,"_Confirm changed amount");
        Check(Controls<DataGrid>(weeklyBillWindow).Single(g=>g.Name=="DueList").Items.Cast<Occurrence>().Single().Status=="Matched","Changed charge not resolved.");
        weeklyBillWindow.Close();CheckDropBudget();
    }
    void CheckDropBudget(){
        ChooseFixtureAccount("Fictional everyday");
        tabs.SelectedIndex=0;asOf.Text="2027-01-20";budgetMonth.Text="2026-12";RefreshBudget();
        Check(budgetDay==18&&categoryRows.Single(r=>r.Name=="Household / Groceries").Actual==63.25m&&
            categoryRows.Single(r=>r.Name=="Dining / Lunch").Actual==50.50m,"17th in wrong cycle.");
        budgetMonth.Text="2027-01";RefreshBudget();
        var power=categoryRows.Single(r=>r.Name=="Household / Power");
        var grocery=categoryRows.Single(r=>r.Name=="Household / Groceries");
        var cinema=categoryRows.Single(r=>r.Name=="Leisure / Cinema");
        Check(power.Planned==90m&&power.Actual==102m&&power.Projected==102m&&grocery.Planned==250m&&grocery.Actual==36.75m&&
            cinema.Planned==0m&&cinema.Source!="unset"&&cinema.Actual==12m&&categoryRows.Sum(r=>r.Actual)==176.75m,"Changed bill, transfer or plan counted incorrectly.");
    }
    void ExerciseCheck(string folder){
        var before=Digest();
        InvokeMenu(this,"_Budget check...");
        var grid=Controls<DataGrid>(checkReport).Single(g=>g.Name=="CheckFindings");
        Check(FocusManager.GetFocusedElement(checkReport)==grid,"Keyboard focus missed budget check.");
        var lunch=grid.Items.Cast<ExpenseCheck>().Single(r=>r.Name=="Dining / Lunch");
        var power=grid.Items.Cast<ExpenseCheck>().Single(r=>r.Name=="Household / Power");
        var film=grid.Items.Cast<ExpenseCheck>().Single(r=>r.Name=="Leisure / Cinema");
        Check(lunch.Frequency=="2 / 2"&&lunch.Suggested==37.25m&&lunch.Actual==26m&&lunch.Plan==null&&
             power.Actual==102m&&power.Projected==102m&&power.Plan==90m&&film.Plan==0&&film.Suggested==null&&grid.Items.Count==4,"Native Budget check values differ.");
        grid.SelectedItem=lunch;
        RenderElement((FrameworkElement)checkReport.Content,Path.Combine(folder,"budget-check.png"),912,482,120);
        RenderElement((FrameworkElement)checkReport.Content,Path.Combine(folder,"budget-check-small.png"),750,416,96);
        RenderElement((FrameworkElement)checkReport.Content,Path.Combine(folder,"budget-check-short.png"),826,410,144);
        var right=VisualControls<DataGridCell>(grid).First(c=>c.Column==grid.Columns.Last());
        Check(right.TranslatePoint(new Point(right.ActualWidth,0),grid).X<=grid.ActualWidth+1,"Suggestion column clipped.");
        Click(checkReport,"_Review target...");
        Check(Combo(openEntry,"TargetCategory").Text==lunch.Name&&Combo(openEntry,"TargetFlow").Text=="Expense","Target lost the selected expense.");
        Click(openEntry,"Cancel");
        InvokeMenu(this,"_Budget check...");
        grid=Controls<DataGrid>(checkReport).Single(g=>g.Name=="CheckFindings");
        grid.SelectedItem=grid.Items.Cast<ExpenseCheck>().Single(r=>r.Name==lunch.Name);
        Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        var items=Controls<DataGrid>(checkReport).Single(g=>g.Name=="CheckEvidence");
        Check(items.Items.Count==4,"Missing posting evidence.");
        var sample=items.Items.Cast<BudgetPosting>().Single(r=>r.Date=="2027-01-17");
        items.SelectedItem=sample;Press(items,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(tabs.SelectedIndex==1&&Selected.Id==sample.AccountId&&((Row)register.SelectedItem).Id==sample.Id&&
            before.SequenceEqual(Digest()),"Evidence link missed the original posting or changed the file.");
    }
    static string GapText(Window w){return Controls<TextBlock>(w).Single(t=>t.Name=="CoverageStatus").Text;}
    void CheckGap(string folder){
        var first=ExportDays("20261201","20261214",FictionalOfxRow("20261210","g1","Sample market","-10"),"20261213","990");
        var next=ExportDays("20261215","20261218",FictionalOfxRow("20261216","g2","Sample books","-5"),"20261217","985");
        Click(PreviewWindow("First.ofx","ofx",first,"auto"),"Import selected");
        var p=PreviewWindow("Next.ofx","ofx",next,"auto");
        Check(GapText(p).EndsWith("Uncovered   2026-12-14"),"Missed true gap or flagged covered quiet days.");
        Click(p,"Import selected");
        InvokeMenu(this,"Statement review _inbox...");
        Check(GapText(inboxWindow).EndsWith("Uncovered   2026-12-14"),"Inbox coverage disagreed.");
        RenderElement((FrameworkElement)inboxWindow.Content,Path.Combine(folder,"gap.png"),1040,600,120);
        Click(inboxWindow,"_Acknowledge gap");
        Check(GapText(inboxWindow).Contains("Acknowledged gaps   1"),"Gap hidden as covered.");
        inboxWindow.Close();
        var retry=PreviewWindow("Next.ofx","ofx",next,"auto");
        Check(!GapText(retry).Contains("Uncovered"),"Acknowledged gap repeated.");Click(retry,"Cancel");
        var idle=ExportDays("20261214","20261215","","20261214","990");
        Click(PreviewWindow("Quiet day.ofx","ofx",idle,"auto"),"Save coverage only");
        InvokeMenu(this,"Statement review _inbox...");
        Check(GapText(inboxWindow).EndsWith("2026-12-01 – 2026-12-17")&&InboxGrid("InboxBatches").Items.Count==2&&Selected.Balance==98500,"Coverage-only backfill failed.");
        inboxWindow.Close();
    }
}
}