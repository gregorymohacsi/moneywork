using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    public static void ExerciseWeeklyReview(string folder){
        if(!App.Smoke)throw new InvalidOperationException();
        string previous=Core.Db,path=Path.Combine(Path.GetTempPath(),"Moneywork-Weekly-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(path,true);
            w.MakeCashAccount("2027-01-01","1000");
            Core.Call(Core.Req("new_account","name","Fictional reserve","kind","Savings","date","2027-01-01","amount","0"));
            w.LoadAccounts();w.CreateReviewWeek();w.Close();
            w=App.OpenFixtureThroughWelcome(path,false);
            w.ChooseFixtureAccount("Fictional everyday");
            w.PaydayPeriod("2027-01-17","100");
            w.CheckReviewWeek(folder);
            var copy=Directory.CreateDirectory(Path.Combine(folder,"walkthrough"));
            File.Copy(path,Path.Combine(copy.FullName,"Fictional-weekly.sqlite"),true);
        }finally{
            if(w!=null)w.Close();Core.Db=previous;File.Delete(path);
        }
        ExerciseRenewalWatch(folder);
    }

    void CreateReviewWeek(){
        ChooseFixtureAccount("Fictional everyday");
        PaydayPeriod("2027-01-17","100");
        CalendarBill("2027-01-12","Fictional fibre","-19.50","Utilities");
        CalendarBill("2027-01-12","Fictional school bus","-42","Transport");
        CalendarBill("2027-01-14","Fictional lessons","-45","School");
        CalendarBill("2027-01-17","Due today","-18","Other");
        CalendarBill("2027-01-18","Due tomorrow","-15","Other");
        CalendarBill("2027-01-11","Deposit","2000","Income");
        string rows=FictionalOfxRow("20270108","move","Fictional transfer","-100")+
            FictionalOfxRow("20270113","market","Fictional market","-20.50")+
            FictionalOfxRow("20270115","isp","Fictional fibre","-19.50");
        var batch=FictionalOfx(rows,"20270117","865");
        var incoming=PreviewWindow("Fictional January.ofx","ofx",batch,"auto");
        var registerRows=Controls<DataGrid>(incoming).Single();
        registerRows.SelectedItem=registerRows.Items.Cast<ImportRow>().Single(r=>r.Matches.Any(m=>Equals(m["kind"],"Scheduled")));
        Click(incoming,"_Keep as new");Click(incoming,"Import selected");
        var duplicate=PreviewWindow("Fictional January.ofx","ofx",batch,"auto");
        Check(Controls<DataGrid>(duplicate).Single().Items.Cast<ImportRow>().All(r=>!r.Include&&r.Status=="duplicate"),"Repeated statement was not excluded.");
        Click(duplicate,"Cancel");
        var later=FictionalOfx(FictionalOfxRow("20270118","later","Later posting","30"),"20270118","890");
        Click(PreviewWindow("Later.ofx","ofx",later,"auto"),"Import selected");
        var bills=OccurrenceWindow();
        var due=Controls<DataGrid>(bills).Single(g=>g.Name=="DueList");
        due.SelectedItem=due.Items.Cast<Occurrence>().Single(r=>r.Name=="Fictional fibre");
        Controls<DataGrid>(bills).Single(g=>g.Name=="PossiblePostings").SelectedIndex=0;
        Click(bills,"_Match selected posting");
        due.SelectedItem=due.Items.Cast<Occurrence>().Single(r=>r.Name=="Fictional lessons");
        Click(bills,"_Skip this occurrence");bills.Close();
        InvokeMenu(this,"Statement review _inbox...");
        var batches=InboxGrid("InboxBatches");
        batches.SelectedItem=batches.Items.Cast<InboxBatch>().Single(b=>b.Source=="Fictional January.ofx");
        var imported=InboxGrid("InboxRows");
        imported.SelectedItem=imported.Items.Cast<InboxItem>().Single(r=>r.Payee=="Fictional fibre");
        Click(inboxWindow,"Mark selected _reviewed");Click(inboxWindow,"Close");
        ChooseFixtureAccount("Fictional reserve");
        ImportFiction(StatementHeader+"2027-01-09,one,Reserve only A,100.00\n2027-01-10,two,Reserve only B,100.00");
        CalendarBill("2027-01-11","Reserve only bill","-100","Other");
    }

    DataGrid WeeklyGrid(){
        var pages=Controls<TabControl>(weeklyWindow).Single(t=>t.Name=="WeeklyPages");
        return Controls<DataGrid>((TabItem)pages.SelectedItem).Single();
    }
    void CheckReviewWeek(string folder){
        var before=Digest();
        InvokeMenu(this,"_Weekly review…");
        var grid=WeeklyGrid();
        var rows=grid.Items.Cast<WeeklyItem>().ToList();
        Check(grid.IsReadOnly&&FocusManager.GetFocusedElement(weeklyWindow)==grid&&rows.Count==4&&
            rows.Count(r=>r.Status=="Difference")==1&&rows[0].Amount==-5m&&rows[0].Id==1&&
            rows[1].Subject=="Fictional school bus"&&rows[1].Amount==-42m&&rows[1].Status=="Overdue"&&
            rows[2].Amount==-100m&&rows[3].Amount==-20.50m,"Weekly totals, scope or carry-in failed.");
        Check(Controls<TextBlock>(weeklyWindow).Single(t=>t.Name=="WeeklyEvidence").Text.Contains("Register below bank close"),"Missing signed evidence.");
        CheckDialogChrome(folder,"weekly",weeklyWindow,705,394);
        RenderElement((FrameworkElement)weeklyWindow.Content,Path.Combine(folder,"98-weekly-review.png"),828,425);
        var pages=Controls<TabControl>(weeklyWindow).Single(t=>t.Name=="WeeklyPages");
        var pending=(TabItem)pages.Items[0];var resolved=(TabItem)pages.Items[1];
        Check(pending.IsSelected&&Equals(pending.Header,"_Open (4)")&&Equals(resolved.Header,"_Resolved (3)"),"Weekly tab counts missing.");
        grid.SelectedIndex=3;
        Press(pending,Key.Right,Keyboard.PreviewKeyDownEvent);grid=WeeklyGrid();
        Check(resolved.IsSelected&&FocusManager.GetFocusedElement(weeklyWindow)==resolved,"Right did not select and focus Resolved.");
        Check(grid.Items.Cast<WeeklyItem>().Select(r=>r.Status).SequenceEqual(new[]{"Matched","Skipped","Reviewed"}),"Resolved decisions differ.");
        RenderElement((FrameworkElement)weeklyWindow.Content,Path.Combine(folder,"99-weekly-resolved.png"),705,394,120);
        Press(resolved,Key.Left,Keyboard.PreviewKeyDownEvent);
        Press(pending,Key.Enter,Keyboard.PreviewKeyDownEvent);
        grid=WeeklyGrid();
        Check(pending.IsSelected&&grid.SelectedIndex==3&&FocusManager.GetFocusedElement(weeklyWindow)==grid&&
            before.SequenceEqual(Digest()),"Weekly tab navigation lost row or changed the file.");
        var end=Field(weeklyWindow,"WeekEnding");end.Text="2027-02-30";
        Check(grid.Items.Count==0&&!pages.IsEnabled,"Stale actions left active during date edits.");
        Press(end,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(grid.Items.Count==0&&FocusManager.GetFocusedElement(weeklyWindow)==end,"Invalid date retained a source.");
        end.Text="2027-01-17";Press(end,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(WeeklyGrid()==grid&&grid.SelectedIndex==0&&pending.IsSelected,"Reload did not restore the active tab.");
        Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(weeklyWindow==null&&InboxGrid("InboxAccounts").Items.Count==1&&
            ((InboxBatch)InboxGrid("InboxBatches").SelectedItem).Source=="Fictional January.ofx"&&
            FocusManager.GetFocusedElement(inboxWindow)==InboxGrid("InboxBatches")&&before.SequenceEqual(Digest()),"Statement link lost scope or wrote to disk.");
        Click(inboxWindow,"Close");
        InvokeMenu(this,"_Weekly review…");
        pages=Controls<TabControl>(weeklyWindow).Single(t=>t.Name=="WeeklyPages");
        Press((TabItem)pages.Items[0],Key.Right,Keyboard.PreviewKeyDownEvent);
        grid=WeeklyGrid();grid.SelectedItem=grid.Items.Cast<WeeklyItem>().Single(x=>x.Status=="Reviewed");
        var reviewed=(WeeklyItem)grid.SelectedItem;
        Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(weeklyWindow==null&&tabs.SelectedIndex==1&&((Row)register.SelectedItem).Id==reviewed.Id&&
            ((Row)register.SelectedItem).StatementReviewed==true&&before.SequenceEqual(Digest()),
            "Resolved tab opened the wrong source or changed a decision.");
        InvokeMenu(this,"_Weekly review…");
        grid=WeeklyGrid();grid.SelectedIndex=1;Click(weeklyWindow,"Open _bill");
        var due=Controls<DataGrid>(weeklyBillWindow).Single(g=>g.Name=="DueList");
        var item=(Occurrence)due.SelectedItem;
        Check(due.Items.Count==2&&item.Name==rows[1].Subject&&item.Date==rows[1].Date&&item.BillId==rows[1].Id&&
            item.Status=="Unreviewed"&&FocusManager.GetFocusedElement(weeklyBillWindow)==due&&before.SequenceEqual(Digest()),"Bill link lost the exact occurrence or changed a decision.");
        weeklyBillWindow.Close();

        tabs.SelectedIndex=1;SetRegisterScope(new RegisterScope{Status="All"},"Does not match");
        Check(register.Items.Count==0,"Expected an empty filtered register.");
        InvokeMenu(this,"_Weekly review…");grid=WeeklyGrid();grid.SelectedIndex=3;
        Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(weeklyWindow==null&&Selected.Id==1&&tabs.SelectedIndex==1&&((Row)register.SelectedItem).Id==rows[3].Id&&
            ((Row)register.SelectedItem).StatementReviewed==false&&before.SequenceEqual(Digest()),"Register link acknowledged or missed a hidden posting.");

        ChooseFixtureAccount("Fictional reserve");
        InvokeMenu(this,"_Weekly review…");
        grid=WeeklyGrid();
        Check(grid.Items.Count==3&&grid.Items.Cast<WeeklyItem>().All(r=>r.Subject.StartsWith("Reserve only"))&&
            Controls<TextBlock>(weeklyWindow).Single(t=>t.Name=="WeeklyCoverage").Text.Contains("unknown"),"Unknown evidence or second account scope lost.");
        Field(weeklyWindow,"WeekEnding").Text="2027-01-07";Click(weeklyWindow,"_Load week");
        Check(grid.Items.Count==0&&Controls<TextBlock>(weeklyWindow).Single(t=>t.Name=="WeeklyEvidence").Text.Contains("unknown"),"Empty week suggested verified zero.");
        RenderElement((FrameworkElement)weeklyWindow.Content,Path.Combine(folder,"100-weekly-unknown.png"),758,385,144);
        Click(weeklyWindow,"Close");
        Check(before.SequenceEqual(Digest()),"Weekly review changed the ledger.");
    }
 }
}
