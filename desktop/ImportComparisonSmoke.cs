using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    Window smokeImport;
    string smokeImportFile;
    Window PreviewFixtureFile(string file){
        smokeImport=null;smokeImportFile=file;
        try{InvokeMenu(this,"_Import statement...");return smokeImport;}
        finally{smokeImportFile=null;}
    }
    internal static void ExerciseImportReview(string folder){
        string prior=Core.Db,theme=Appearance.Mode;bool teal=Appearance.Teal;
        string temp=Path.Combine(Path.GetTempPath(),"Moneywork-Review-"+Guid.NewGuid().ToString("N"));
        string wlk=Directory.CreateDirectory(Path.Combine(folder,"walkthrough")).FullName;
        string qif=Path.Combine(wlk,"Fictional-April.qif"),ofx=Path.Combine(wlk,"Fictional-April.ofx");
        string market=FictionalOfxRow("20270417","f1","Tui Market","-35.25").Replace("</STMTTRN>","<MEMO>Card purchase</STMTTRN>");
        File.WriteAllText(ofx,FictionalOfx(market+FictionalOfxRow("20270418","f2","Harbour Cafe","-12.80")+
            FictionalOfxRow("20270418","f3","Fern Bakery","-12.80"),"20270418","939.15"));
        File.WriteAllText(qif,"!Type:Bank\nD17/04/2027\nT-35.25\nPTUI MKT CITY\nMWeekend groceries\n^\n"+
            "D17/04/2027\nT-35.25\nPKoru Books\nMSchool books\n^\nD18/04/2027\nT-12.80\nPFERN BAKERY NZ\nMCard payment\n^\n"+
            "D19/04/2027\nT-78.40\nPSample petrol\n^\nD20/04/2027\nT1800\nPSample wages\n^\nD21/04/2027\nT-215\nPKowhai School\n^\n"+
            "D22/04/2027\nT-49.90\nPSample internet\n^\nD22/04/2027\nT-6.00\nPVillage parking\n^\n");
        MainWindow w=null;
        foreach(bool reverse in new[]{false,true}){
            string path=temp+(reverse?"-reverse":"")+".sqlite";
            try{
                w=App.OpenFixtureThroughWelcome(path,true);
                w.MakeCashAccount("2027-04-01","1000");
                w.CompareJourney(folder,ofx,qif,reverse);w.Close();w=null;
                var before=Digest();
                w=App.OpenFixtureThroughWelcome(path,false);
                if(!reverse){
                    Check(w.Selected.Balance==235460,"Reopen changed the total.");
                    InvokeMenu(w,"Statement review _inbox...");
                    var rows=w.InboxGrid("InboxRows").Items.Cast<InboxItem>().ToList();
                    Check(rows.Count(r=>r.Status.StartsWith("Excluded")&&r.Id==0)==2&&rows.Count(r=>r.Status=="Kept as new"&&r.Id>0)==1,"Import decisions lost.");
                    Click(w.inboxWindow,"Close");
                }
                Check(before.SequenceEqual(Digest()),"Reopening import history changed the ledger.");
                if(!reverse)File.Copy(path,Path.Combine(wlk,"Fictional-comparison.sqlite"),true);
            }finally{
                if(w!=null)w.Close();w=null;Appearance.Apply(theme,teal);Core.Db=prior;File.Delete(path);
            }
        }
    }
    void CompareJourney(string folder,string ofx,string qif,bool reverse){
        var seed=PreviewFixtureFile(reverse?qif:ofx);
        Click(seed,"Import selected");var before=Digest();
        var dialog=PreviewFixtureFile(reverse?ofx:qif);
        var grid=Controls<DataGrid>(dialog).Single();
        var rows=grid.Items.Cast<ImportRow>().ToArray();
        Check(rows.Take(3).All(r=>!r.Include&&r.Decision=="Undecided")&&FocusManager.GetFocusedElement(dialog)==grid,"Ambiguous rows or focus.");
        if(reverse){
            Check(!Controls<Button>(dialog).Single(b=>b.Name=="ApplyImport").IsEnabled,"Unresolved rows enabled Import.");
            Click(dialog,"Cancel");Check(before.SequenceEqual(Digest()),"Reverse preview wrote to register.");
            var stale=PreviewFixtureFile(ofx);
            Click(stale,"_Keep as new");
            Core.Call(Core.Req("add_entry","id",Selected.Id,"date","2027-04-27","payee","Sample late posting","category","Food","amount","-4.00"));
            var changed=Digest();Click(stale,"Import selected");
            Check(Controls<TextBlock>(stale).Any(t=>t.Name=="ImportOutcome"&&t.Text.Contains("reopen"))&&changed.SequenceEqual(Digest()),"Stale approval wrote data.");
            Click(stale,"Cancel");return;
        }
        var root=(FrameworkElement)dialog.Content;
        foreach(string theme in new[]{"Classic","Dark","Light"}){
            Appearance.Apply(theme,false);
            foreach(int dpi in new[]{96,120,144}){
                RenderElement(root,Path.Combine(folder,"compare-"+theme+"-"+dpi+".png"),dpi==144?865:1030,dpi==144?525:640,dpi);
                Check(grid.ActualHeight>4*DesktopType.Row&&grid.Columns.Where(c=>c.Visibility==Visibility.Visible).Sum(c=>c.ActualWidth)<=grid.ActualWidth,"Comparison grid clipped.");
                Check(Controls<TextBlock>(dialog).Count(t=>t.Name.EndsWith("Date")&&t.Text.Contains("35.25"))==2,"Comparison evidence missing.");
            }
        }
        Check(Controls<TextBlock>(dialog).Any(t=>t.Text.Contains("Weekend groceries"))&&Controls<TextBlock>(dialog).Any(t=>t.Text.Contains("Card purchase")),"Missing memos.");
        Click(dialog,"E_xclude from import");
        Press(dialog,Key.F8,Keyboard.PreviewKeyDownEvent);
        Check(grid.SelectedItem==rows[1]&&!Controls<Button>(dialog).Single(b=>Equals(b.Content,"E_xclude from import")).IsEnabled,"Double use of candidate.");
        RenderElement(root,Path.Combine(folder,"compare-collision.png"),1020,625,120);
        Click(dialog,"_Keep as new");Click(dialog,"_Undecided");Check(!rows[1].Include,"Decision not reversed.");
        Click(dialog,"_Keep as new");Click(dialog,"_Next undecided (F8)");
        var pick=Combo(dialog,"ExistingPostings");
        Check(pick.Items.Count==2&&pick.SelectedIndex==-1,"Multiple choices were decided automatically.");
        pick.SelectedIndex=1;Click(dialog,"E_xclude from import");
        pick.SelectedIndex=0;Check(rows[2].LinkedId==0&&rows[2].Decision=="Undecided","Changed evidence retained an old decision.");
        pick.SelectedIndex=1;Click(dialog,"E_xclude from import");
        RenderElement(root,Path.Combine(folder,"compare-decisions.png"),1030,620,120);
        Check(rows.Count(r=>r.Include)==6&&before.SequenceEqual(Digest()),"Decisions posted before approval.");
        Click(dialog,"Import selected");
        Check(Selected.Balance==235460&&Selected.ToReview==9,"Posting count or closing differs.");
        var hash=Digest();var repeat=PreviewFixtureFile(ofx);
        Check(Controls<DataGrid>(repeat).Single().Items.Cast<ImportRow>().All(r=>!r.Include&&r.Status=="duplicate"),"Exact FITID not locked.");
        Click(repeat,"Cancel");Check(hash.SequenceEqual(Digest()),"Exact repeat changed ledger.");
    }
 }
}
