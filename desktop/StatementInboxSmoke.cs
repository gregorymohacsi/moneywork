using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    static string FictionalOfxRow(string day,string id,string name,string amount){
        return "<STMTTRN><DTPOSTED>"+day+"<FITID>"+id+"<NAME>"+name+"<TRNAMT>"+amount+"</STMTTRN>";
    }
    static string FictionalOfx(string rows,string date,string closing){
        return "<OFX><STMTRS><CURDEF>NZD<BANKTRANLIST>"+rows+"</BANKTRANLIST><LEDGERBAL><BALAMT>"+closing+"<DTASOF>"+date+"</LEDGERBAL></STMTRS></OFX>";
    }
    internal static void ExerciseInbox(string folder){
        string previous=Core.Db,path=Path.Combine(Path.GetTempPath(),"Moneywork-Statements-"+Guid.NewGuid().ToString("N")+".sqlite");MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(path,true);w.MakeCashAccount("2027-01-01","1000");
            var setup=w.SetupWindow();Field(setup,"AccountName").Text="Fictional savings";Field(setup,"OpeningDate").Text="2027-01-01";Field(setup,"OpeningBalance").Text="300";
            Click(setup,"_Next >");Click(setup,"_Next >");Click(setup,"_Finish");w.InboxJourney(folder);w.Close();
            w=App.OpenFixtureThroughWelcome(path,false);InvokeMenu(w,"Statement review _inbox...");
            var everyday=w.InboxGrid("InboxAccounts").Items.Cast<InboxAccount>().Single(a=>a.Name=="Fictional everyday");
            Check(everyday.Pending==0&&everyday.Closed=="2027-01-31"&&everyday.BankBalance==Core.Money(138500),"Reopen lost review or statement history.");
            var copy=Directory.CreateDirectory(Path.Combine(folder,"walkthrough"));File.Copy(path,Path.Combine(copy.FullName,"Fictional-statement-inbox.sqlite"),true);
            var reopenHash=Digest();
            Check(FocusManager.GetFocusedElement(w.inboxWindow)==w.InboxGrid("InboxAccounts"),"Inbox initial focus missed account list.");
            var postings=w.InboxGrid("InboxRows");
            postings.SelectedItem=postings.Items.Cast<InboxItem>().Single(r=>r.Id!=0);
            long id=((InboxItem)postings.SelectedItem).Id;
            Press(postings,Key.Enter,Keyboard.PreviewKeyDownEvent);
            Check(w.inboxWindow==null&&w.tabs.SelectedIndex==1&&w.Selected.Name=="Fictional everyday"&&
                ((Row)w.register.SelectedItem).Id==id&&reopenHash.SequenceEqual(Digest()),"Enter missed the original posting or changed the file.");
            w.CheckRegisterReview(folder);
        }finally{if(w!=null)w.Close();Core.Db=previous;File.Delete(path);}
    }
    DataGrid InboxGrid(string name){return Controls<DataGrid>(inboxWindow).Single(g=>g.Name==name);}
    void CheckRegisterReview(string folder){
        var saved=Digest();ResetRegisterFilters();
        var row=register.Items.Cast<Row>().First(r=>r.Cleared!=null&&r.MissingCategory);
        FocusRegisterRow(row);
        Check(row.StatementReviewed==true&&row.NeedsReview&&!row.Flagged&&row.ReviewAction=="Categorise"&&
            row.ReviewStatus.Contains("reconciled")&&registerDetails.Text.Contains("Ctrl+Shift+K"),"Closed category action was ambiguous.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"register-review.png"),1120,650,120);
        var action=VisualControls<Button>(register).Single(b=>b.Name=="ReviewPosting"&&b.DataContext==row);
        Check(action.Visibility==Visibility.Visible,"Category link hidden.");
        Activate(action);
        Check(smokeCategoryEditor!=null,"Category link missed the selected posting.");
        RenderElement((FrameworkElement)smokeCategoryEditor.Content,Path.Combine(folder,"choose-category.png"),465,256,120);
        smokeCategoryEditor.Close();smokeCategoryEditor=null;
        Check(saved.SequenceEqual(Digest()),"Opening a category changed the ledger.");
        var menu=register.ContextMenu;menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Check(menu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,"Review rule flags…")).Visibility==Visibility.Collapsed,"Non-flagged posting offered flag removal.");
        PayeeMenu("Choose category…");
        ((ComboBox)smokeCategoryEditor.FieldControl("Category")).Text="Household / Supplies";
        Click(smokeCategoryEditor,"_Apply");
        var updated=register.Items.Cast<Row>().Single(r=>r.Id==row.Id);
        Check(updated.Category=="Household / Supplies"&&updated.State=="Closed"&&!updated.NeedsReview&&updated.StatementReviewed==true&&
            updated.Date==row.Date&&updated.Balance==row.Balance&&updated.Cleared==row.Cleared&&updated.Payment==row.Payment&&updated.Deposit==row.Deposit,
            "Category correction lost statement status or changed the amount.");
        SetRegisterScope(new RegisterScope{Status="No category"},"");
        Check(register.Items.Count==2&&register.Items.Cast<Row>().All(r=>r.MissingCategory&&r.Id!=row.Id),"No category filter is stale.");
        ResetRegisterFilters();
        ChooseFixtureAccount("Fictional savings");
        var pending=register.Items.Cast<Row>().Single(r=>r.StatementReviewed==false);
        FocusRegisterRow(pending);Check(pending.ReviewAction=="Check bank","Expected bank evidence for transfer.");
        saved=Digest();ReviewPosting(pending);Click(openEntry,"Cancel");
        Check(saved.SequenceEqual(Digest()),"Cancel acknowledged an import.");
        ReviewPosting(pending);Click(openEntry,"_Mark reviewed");
        updated=register.Items.Cast<Row>().Single(r=>r.Id==pending.Id);
        Check(updated.StatementReviewed==true&&!updated.NeedsReview&&updated.Peer==pending.Peer&&updated.Cleared==null,"Bank review changed the transfer or closed the statement.");
    }
    void InboxJourney(string folder){
        var market=FictionalOfxRow("20270107","grocer","Fictional market","-20");
        var first=FictionalOfx(market+FictionalOfxRow("20270111","move","Fictional savings transfer","-100")+FictionalOfxRow("20270123","salary","Fictional wages","500"),"20270131","1385");
        ChooseFixtureAccount("Fictional everyday");var cancel=PreviewWindow("January.ofx","ofx",first,"auto");var before=Digest();Click(cancel,"Cancel");
        Check(before.SequenceEqual(Digest()),"Cancelled import changed file.");
        Click(PreviewWindow("January.ofx","ofx",first,"auto"),"Import selected");ChooseFixtureAccount("Fictional savings");
        var incoming=PreviewWindow("Savings.ofx","ofx",FictionalOfx(FictionalOfxRow("20270112","in","Fictional incoming transfer","100"),"20270131","400"),"auto");
        Click(incoming,"_Keep as new");Click(incoming,"Import selected");
        ChooseFixtureAccount("Fictional everyday");
        var again=PreviewWindow("January.ofx","ofx",first,"auto");
        Check(Controls<DataGrid>(again).Single().Items.Cast<ImportRow>().All(r=>!r.Include&&r.Status=="duplicate"),"Reimport did not identify exact duplicates.");Click(again,"Cancel");
        budgetMonth.Text="2027-01";asOf.Text="2027-01-31";tabs.SelectedIndex=0;RefreshBudget();
        Check(dataStatus.Content.ToString().Contains("Bank mismatch -$5.00"),"Budget hid mismatch until status was opened.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"69-budget-mismatch.png"),1040,680,120);
        tabs.SelectedIndex=4;Check(Controls<TextBlock>(home).Any(t=>t.Text.Contains("Bank mismatch -$5.00")),"Overview hid the signed discrepancy.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"overview-mismatch.png"),1040,680,120);
        var link=Controls<Button>(home).Single(button=>button.Name=="OverviewInbox");Activate(link);
        var a=(InboxAccount)InboxGrid("InboxAccounts").SelectedItem;
        Check(Controls<TextBlock>(inboxWindow).Any(t=>t.Text.Contains("$5.00 below")),"Inbox missed the direction of the closing mismatch.");
        RenderElement((FrameworkElement)inboxWindow.Content,Path.Combine(folder,"67-statement-difference.png"),1060,570,120);
        Check(a.Pending==3&&a.BankDate=="2027-01-31"&&a.Adjusted==Core.Money(138000),"Inbox lost bank date or mismatch.");
        Click(inboxWindow,"Reconcile statement…");var statement=inboxHandoff;Click(statement,"Mark all shown");Click(statement,"_Finish statement");
        Check(Controls<TextBlock>(statement).Any(t=>t.Text.Contains("differs"))&&Core.Arr(Assistant("statement_history")["statements"]).Length==0,"Mismatched close passed.");Click(statement,"Cancel");
        var older=FictionalOfx(market+FictionalOfxRow("20270107","other","Fictional market","-20")+FictionalOfxRow("20270105","rebate","Fictional rebate","5"),"20270108","985");
        Click(PreviewWindow("Earlier activity.ofx","ofx",older,"auto"),"Import selected");
        InvokeMenu(this,"Statement review _inbox...");
        var b=(InboxBatch)InboxGrid("InboxBatches").SelectedItem;
        Check(b.New=="1"&&b.Exact=="1"&&b.Possible=="1"&&b.Posted=="1","Older import counts are wrong.");
        var batches=InboxGrid("InboxBatches");batches.SelectedItem=batches.Items.Cast<InboxBatch>().Single(x=>x.Source=="January.ofx");
        var rows=InboxGrid("InboxRows");rows.SelectedItem=rows.Items.Cast<InboxItem>().Single(r=>r.Payee=="Fictional savings transfer");Click(inboxWindow,"Open in _register");
        Check(Selected.Name=="Fictional everyday"&&((Row)register.SelectedItem).Payee=="Fictional savings transfer"&&registerDetails.Text.Contains("Statement row to review"),"Inbox drilldown lost posting.");
        var match=TransferReviewWindow();Controls<DataGrid>(match).Single().SelectedIndex=0;Click(match,"_Link selected postings");
        InvokeMenu(this,"Statement review _inbox...");batches=InboxGrid("InboxBatches");batches.SelectedItem=batches.Items.Cast<InboxBatch>().Single(x=>x.Source=="January.ofx");
        b=(InboxBatch)batches.SelectedItem;a=(InboxAccount)InboxGrid("InboxAccounts").SelectedItem;
        Check(b.Matched=="1"&&a.Pending==4&&a.BankBalance==Core.Money(138500)&&a.Adjusted==a.BankBalance&&a.BankDate=="2027-01-31","Older file displaced latest bank balance or transfer lost provenance.");
        rows=InboxGrid("InboxRows");rows.SelectedItem=rows.Items.Cast<InboxItem>().Single(r=>r.Payee=="Fictional market");Click(inboxWindow,"Mark selected _reviewed");
        b=(InboxBatch)InboxGrid("InboxBatches").SelectedItem;Check(b.Pending=="2"&&b.Cleared=="0"&&Selected.Balance==138500,"Review changed cash or cleared state.");
        Click(inboxWindow,"Close");ReviewPendingFixture(Selected.Id);
        InvokeMenu(this,"Statement review _inbox...");batches=InboxGrid("InboxBatches");batches.SelectedItem=batches.Items.Cast<InboxBatch>().Single(x=>x.Source=="January.ofx");
        Click(inboxWindow,"Reconcile statement…");Click(inboxHandoff,"Mark all shown");Click(inboxHandoff,"_Finish statement");
        InvokeMenu(this,"Statement review _inbox...");batches=InboxGrid("InboxBatches");batches.SelectedItem=batches.Items.Cast<InboxBatch>().Single(x=>x.Source=="January.ofx");
        b=(InboxBatch)batches.SelectedItem;Check(b.Pending=="0"&&b.Cleared=="3"&&Selected.Balance==138500,"Reconciliation marked rows reviewed or changed cash.");
        RenderElement((FrameworkElement)inboxWindow.Content,Path.Combine(folder,"63-statement-review-inbox.png"),1060,570,120);
        RenderMatrix(folder,"inbox",(FrameworkElement)inboxWindow.Content,1060,570);Click(inboxWindow,"Close");
        var digest=Digest();tabs.SelectedIndex=1;InvokeMenu(this,"Register filters...");Combo(openEntry,"FilterStatus").SelectedItem="Review";Click(openEntry,"Apply filters");
        var flagged=register.Items.Cast<Row>().ToList();
        Check(flagged.Count==3&&flagged.All(r=>r.StatementReviewed==true)&&
            !flagged.Any(r=>r.Category=="Transfer")&&
            flagged.Any(r=>r.Category=="Uncategorised"&&r.StatementReviewed==true),
            "Review filter lost pending transfers or unclassified purchases.");
        ResetRegisterFilters();budgetMonth.Text="2027-01";asOf.Text="2027-01-31";tabs.SelectedIndex=0;RefreshBudget();
        Check(!dataStatus.Content.ToString().Contains("mismatch")&&budgetWarnings.Text.Contains("1 imported")&&budgetWarnings.Text.Contains("3 uncategorised")&&digest.SequenceEqual(Digest()),
            "Household warnings missed the pending transfer legs, counted accepted rows, or wrote to the file.");
    }
 }
}
