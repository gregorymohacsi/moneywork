using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    // Each stage runs in a new process. Only the OS file pickers are substituted.
    internal static void SnapshotJourney(string folder,string stage){
        string prior=Core.Db;
        string source=Path.Combine(folder,"Fictional-source.sqlite");
        string backup=Path.Combine(folder,"Fictional-dated.mwbackup");
        string copy=Path.Combine(folder,"Fictional-restored.sqlite");
        MainWindow w=null;
        try{
            if(stage=="restore"){
                var welcome=App.Welcome(win=>{throw new Exception("Unexpected file switch.");});
                Click(welcome,"_Restore backup as copy...");
                var dialog=SnapshotWindow.TestWindow;
                var invalid=Path.Combine(folder,"Fictional-incomplete.mwbackup");
                using(var f=new FileStream(invalid,FileMode.CreateNew,FileAccess.Write))f.WriteByte(1);
                try{
                    SnapshotWindow.TestSource=invalid;Click(dialog,"_Choose...");
                    CheckSnapshotError(dialog,"_Restore copy","Incomplete",Path.Combine(folder,"restore-incomplete.png"));
                    Check(!CopyAction("_Location...").IsEnabled,"Invalid source allowed a destination.");
                }finally{File.Delete(invalid);}
                // A full-length envelope with a bad checksum must also fail above the buttons.
                var bad=Path.Combine(folder,"Fictional-corrupt.mwbackup");
                var bytes=File.ReadAllBytes(backup);bytes[bytes.Length-1]^=1;
                using(var f=new FileStream(bad,FileMode.CreateNew,FileAccess.Write))f.Write(bytes,0,bytes.Length);
                try{
                    SnapshotWindow.TestSource=bad;Click(dialog,"_Choose...");
                    CheckSnapshotError(dialog,"_Restore copy","checksum failed",Path.Combine(folder,"restore-corrupt.png"));
                }finally{File.Delete(bad);}
                SnapshotWindow.TestSource=backup;Click(dialog,"_Choose...");
                Check(Controls<TextBlock>(dialog).Any(t=>t.Name=="SnapshotCounts"&&t.Text.Contains("Postings 5")),"No inspection result.");
                Check(!CopyAction("_Restore copy").IsEnabled&&Core.Db==prior,"Inspect changed files.");
                Click(SnapshotWindow.TestWindow,"Cancel");welcome.Close();
            }
            var path=stage=="reopen-copy"?copy:source;
            if(stage!="backup")Check(File.Exists(path),"Missing rehearsal file.");
            w=App.OpenFixtureThroughWelcome(path,stage=="backup");
            if(stage=="backup")w.PrepareRecovery();
            var before=Digest();
            if(stage=="reopen-copy")w.CheckRecoveredFile(folder);
            else w.RehearseSnapshot(folder,stage=="restore",source,backup,copy);
            Check(path==Core.Db&&Digest().SequenceEqual(before),"Active money file changed.");
        }finally{
            if(w!=null)w.Close();Core.Db=prior;SnapshotWindow.TestSource=SnapshotWindow.TestTarget=null;
        }
    }
    static Button CopyAction(string name){
        return Controls<Button>(SnapshotWindow.TestWindow).Single(b=>Equals(b.Content,name));
    }
    static string RecoveryBank(){
        return FictionalOfx(FictionalOfxRow("20270404","fiction-one","Fictional market","-35.25"),"20270404","964.75");
    }
    void PrepareRecovery(){
        MakeCashAccount("2027-04-01","1000");
        Core.Call(Core.Req("new_account","name","Fictional savings","kind","Savings","date","2027-04-01","amount","300"));
        LoadAccounts();ChooseFixtureAccount("Fictional everyday");PaydayPeriod("2027-04-10","100");
        Click(PreviewWindow("Sample.ofx","ofx",RecoveryBank(),"auto"),"Import selected");
        var other=PreviewWindow("Sample.qif","qif","!Type:Bank\nD04/04/2027\nT-35.25\nPMarket NZ\n^\nD05/04/2027\nT-12.80\nPBus fare\n^\n","dmy");
        Click(other,"E_xclude from import");Click(other,"Import selected");
        InvokeMenu(this,"Statement review _inbox...");
        foreach(string name in new[]{"Sample.ofx","Sample.qif"}){
            var batches=InboxGrid("InboxBatches");batches.SelectedItem=batches.Items.Cast<InboxBatch>().Single(x=>x.Source==name);
            var rows=InboxGrid("InboxRows");rows.SelectedItem=rows.Items.Cast<InboxItem>().Single(r=>r.Id>0);
            Click(inboxWindow,"Mark selected _reviewed");
        }
        Click(inboxWindow,"Close");Check(Selected.Balance==95195,"Import balance.");
        InvokeMenu(this,"_Transfer...");
        Combo(openEntry,"Destination").SelectedItem=accounts.Single(a=>a.Id==2);
        Field(openEntry,"EntryDate").Text="2027-04-07";Field(openEntry,"EntryAmount").Text="100";
        Click(openEntry,"Save transfer");
        InvokeMenu(this,"Full transaction _form...");Field(openEntry,"EntryPayee").Text="Fictional repair";
        Field(openEntry,"EntryDate").Text="2027-04-10";Field(openEntry,"EntryAmount").Text="18.03";
        Combo(openEntry,"EntryCategory").Text="Other";Click(openEntry,"Save transaction");
        Check(Selected.Balance==83392,"Latest payment.");
        CloseFictionStatement("2027-04-10","1000","833.92");
        ChooseFixtureAccount("Fictional savings");CloseFictionStatement("2027-04-10","300","400");
        ChooseFixtureAccount("Fictional everyday");PaydayPeriod("2027-04-10","100");
        CalendarBill("2027-04-15","School bus","-80","Transport");CalendarBill("2027-04-18","Salary","2000","Salary",true);
        EnterPayday("2027-04-16");NewGoalHold("WOF and service","2027-07-31","300","125.01");Click(holdWindow,"_Save hold");
        Check(overviewValues["payday"].Contains("$528.91"),"Source margin "+overviewValues["payday"]);
        var scenario=ScenarioEditor(null);Field(scenario,"ScenarioName").Text="Earlier repairs";
        Field(scenario,"ChangeDate").Text="2027-04-14";Field(scenario,"ChangeName").Text="Repairs";
        Field(scenario,"ChangeAmount").Text="-50.00";Click(scenario,"_Add change");Click(scenario,"_Save");
        LoadVariants(0);RefreshBudget();RememberBudget();
    }
    static TextBlock SnapshotText(Window d,string suffix){
        return Controls<TextBlock>(d).Single(t=>t.Name=="Snapshot"+suffix);
    }
    static int RenderSnapshot(Window d,string file,int width,int dpi){
        var root=(FrameworkElement)d.Content;
        // Let native template visibility changes remeasure before sampling the auto height.
        root.UpdateLayout();
        root.Measure(new Size(width,Double.PositiveInfinity));
        int height=(int)Math.Ceiling(root.DesiredSize.Height);
        RenderElement(root,file,width,height,dpi);
        var warning=SnapshotText(d,"Privacy");
        Check(warning.Text.ToLowerInvariant().Contains("unencrypted")&&warning.ActualHeight>=14&&
            warning.TranslatePoint(new Point(0,warning.ActualHeight),root).Y<=height,"Hidden privacy warning.");
        foreach(var t in Controls<TextBlock>(d).Where(t=>t.Name.StartsWith("Snapshot")&&t.Visibility==Visibility.Visible)){
            if((t.Name=="SnapshotCounts"||t.Name=="SnapshotSummary")&&!Controls<Expander>(d).Single().IsExpanded)continue;
            Check(t.ActualWidth>0&&t.ActualHeight>=14&&t.TranslatePoint(new Point(t.ActualWidth,t.ActualHeight),root).Y<=height+1,"Clipped "+t.Name+" ("+t.ActualWidth+", "+t.ActualHeight+" in "+height+")");
        }
        return height;
    }
    static void CheckSnapshotError(Window d,string action,string reason,string png){
        var message=SnapshotText(d,"Status");
        Check(!CopyAction(action).IsEnabled&&!Controls<Expander>(d).Single().IsExpanded&&
            message.Visibility==Visibility.Visible&&message.Text.Contains(reason)&&
            SnapshotText(d,"Summary").Visibility==Visibility.Collapsed,"Error not shown or stale approval: "+message.Text);
        RenderSnapshot(d,png,420,144);
    }
    void RehearseSnapshot(string folder,bool restore,string source,string backup,string copy){
        string menu=restore?"_Restore backup as copy...":"_Back up money file...";
        string action=restore?"_Restore copy":"_Save backup";
        InvokeMenu(this,menu);
        var d=SnapshotWindow.TestWindow;
        if(!restore)Controls<CheckBox>(d).Single(b=>b.Name=="ProtectSnapshot").IsChecked=false;
        Check(!CopyAction(action).IsEnabled&&!CopyAction(action).IsDefault&&
            FocusManager.GetFocusedElement(d)==CopyAction(restore?"_Choose...":"_Location..."),"Unexpected approval or focus.");
        if(restore){
            Click(d,"_Choose...");
            SnapshotWindow.TestTarget=source;Click(d,"_Location...");
            CheckSnapshotError(d,action,"already in use",Path.Combine(folder,"restore-occupied.png"));
        }else{
            SnapshotWindow.TestTarget=backup;Click(d,"_Location...");Click(d,"Cancel");
            Check(!File.Exists(backup),"Cancel published backup.");
            InvokeMenu(this,menu);d=SnapshotWindow.TestWindow;
            Controls<CheckBox>(d).Single(b=>b.Name=="ProtectSnapshot").IsChecked=false;
        }
        SnapshotWindow.TestTarget=restore?copy:backup;Click(d,"_Location...");
        var counts=Controls<TextBlock>(d).Single(t=>t.Name=="SnapshotCounts");
        Check(CopyAction(action).IsEnabled&&counts.Text.Contains("Postings 5")&&counts.Text.Contains("Reconciliations 2")&&
              counts.Text.Contains("Imports 2")&&counts.Text.Contains("Scenarios 1")&&counts.Text.Contains("Savings goals 1"),"Review: "+counts.Text);
        var stem=Path.Combine(folder,restore?"restore":"backup");
        var details=Controls<Expander>(d).Single();
        Check(!details.IsExpanded&&SnapshotText(d,"Status").Visibility==Visibility.Collapsed&&
            (SnapshotText(d,"Latest").Visibility==Visibility.Visible)==restore,"Unexpected default details or status.");
        Check(d.SizeToContent==SizeToContent.Height&&d.ResizeMode==ResizeMode.NoResize,"Dialog does not fit content.");
        int normal=RenderSnapshot(d,stem+"-normal.png",504,96);
        int compact=RenderSnapshot(d,stem+"-short.png",420,144);
        int review=RenderSnapshot(d,stem+"-review.png",504,120);
        Check(normal==review&&review<=205&&compact<=230&&CopyAction(action).ActualHeight>=24,"Excess space or hidden action.");
        // Use a deliberately long fictional display path. Never expose an executor path.
        var pathLabel=SnapshotText(d,"Destination");string leaf=pathLabel.Text;
        pathLabel.Text=@"C:\Fictional household\Year end review\Archived financial documents\December savings and household plans\"+leaf;
        int wrapped=RenderSnapshot(d,stem+"-long.png",420,144);
        Check(wrapped>compact&&pathLabel.ActualHeight>=34&&CopyAction(action).IsEnabled&&
            CopyAction("_Location...").ActualHeight<pathLabel.ActualHeight,"Long filename clipped or picker stretched.");
        pathLabel.Text=leaf;
        var before=Digest();
        Press(d,Key.F4,Keyboard.PreviewKeyDownEvent);
        Check(details.IsExpanded&&SnapshotText(d,"Summary").Text.StartsWith("Verified"),"Keyboard details.");
        int expanded=RenderSnapshot(d,stem+"-details.png",504,120);
        Check(expanded>review+100&&counts.ActualHeight>=24&&counts.ActualWidth>340&&counts.Text.Contains("Schema 4"),"Missing verification.");
        RenderSnapshot(d,stem+"-details-short.png",420,144);
        Press(d,Key.F4,Keyboard.PreviewKeyDownEvent);
        Check(!details.IsExpanded&&RenderSnapshot(d,stem+"-collapsed.png",504,96)==normal&&before.SequenceEqual(Digest()),"Closing details changed layout or file.");
        // A file appearing after approval must block publication and invalidate the preview.
        string target=SnapshotWindow.TestTarget;
        using(var f=new FileStream(target,FileMode.CreateNew,FileAccess.Write))f.WriteByte(42);
        try{
            Click(d,action);
            CheckSnapshotError(d,action,"already in use",stem+"-collision.png");
            Check(File.ReadAllBytes(target).SequenceEqual(new byte[]{42}),"Occupied file replaced.");
        }finally{File.Delete(target);}
        Click(d,"_Location...");
        Check(CopyAction(action).IsEnabled&&SnapshotText(d,"Status").Visibility==Visibility.Collapsed,"Error left after recheck.");
        Click(d,action);
        Check(File.Exists(target)&&SnapshotText(d,"Status").Text==(restore?"Copy restored.":"Backup saved.")&&
            SnapshotText(d,"Summary").Text.StartsWith("Verified")&&FocusManager.GetFocusedElement(d)==CopyAction("_Close"),"Publish: "+counts.Text);
        RenderSnapshot(d,stem+"-done.png",504,120);
        Click(d,"_Close");
    }
    void CheckRecoveredFile(string folder){
        ChooseFixtureAccount("Fictional savings");Check(Selected.Balance==40000,"Recovered savings.");
        ChooseFixtureAccount("Fictional everyday");Check(Selected.Balance==83392,"Recovered cash.");
        PaydayPeriod("2027-04-10","100");BudgetCalendarOpen();
        LoadVariants(1);RefreshForecast();ChooseDay("2027-04-15");
        Check(CurrentVariant.Name=="Earlier repairs"&&DailyClose(baseDays,"2027-04-15")==75392&&
            DailyClose(scenarioDays,"2027-04-15")==70392&&DailyClose(scenarioDays,"2027-04-16")==270392,"Missing scenario or changed curve.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"restored-scenario.png"),1120,745,120);
        LoadVariants(0);RefreshBudget();EnterPayday("2027-04-16");
        Check(overviewValues["payday"].Contains("$528.91")&&overviewValues["payday"].Contains("$753.92")&&
            overviewValues["payday"].Contains("$125.01"),"Restored margin "+overviewValues["payday"]);
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"restored-overview.png"),1030,685,120);
        ChooseFixtureAccount("Fictional everyday");
        var again=PreviewWindow("Sample.ofx","ofx",RecoveryBank(),"auto");
        Check(Controls<DataGrid>(again).Single().Items.Cast<ImportRow>().Single(r=>r.Status=="duplicate").Include==false,"Missing repeat ID.");
        Click(again,"Cancel");
        InvokeMenu(this,"Statement review _inbox...");
        var batches=InboxGrid("InboxBatches");batches.SelectedItem=batches.Items.Cast<InboxBatch>().Single(x=>x.Source=="Sample.qif");
        var rows=InboxGrid("InboxRows").Items.Cast<InboxItem>().ToList();
        Check(rows.Any(r=>r.Id==0&&r.Status.StartsWith("Excluded"))&&rows.Any(r=>r.Id>0&&r.Review=="Reviewed"&&r.Cleared=="2027-04-10"),"Missing review or reconciliation.");
        RenderElement((FrameworkElement)inboxWindow.Content,Path.Combine(folder,"restored-inbox.png"),1060,570,120);
        Click(inboxWindow,"Close");
    }
 }
}
