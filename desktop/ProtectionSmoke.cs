using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    internal static void ProtectionJourney(string folder){
        var source=System.IO.Path.Combine(folder,"Example.sqlite");
        var w=App.OpenFixtureThroughWelcome(source,true);
        try{w.ExerciseProtection(folder);}finally{w.Close();SnapshotWindow.TestSecret=null;SnapshotWindow.TestTarget=SnapshotWindow.TestSource=null;}
    }
    void ExerciseProtection(string folder){
        string pass="Sample "+Guid.NewGuid().ToString("N");
        string file=Core.Db;
        MakeCashAccount("2027-04-01","1000");
        LoadAccounts();ChooseFixtureAccount("Fictional everyday");
        Click(PreviewWindow("Sample.ofx","ofx",RecoveryBank(),"auto"),"Import selected");
        Check(Selected.Balance==96475,"Missing sample posting.");
        var review=Core.Dict(Core.Call(Core.Req("preview_undo_import","id",Selected.Id)));
        Check(Core.Num(review["count"])==1&&Core.Num(review["change"])==3525,"Wrong undo impact.");
        Core.Call(Core.Req("undo_import","id",Selected.Id,"review",review,"approve",true));
        RefreshWorkspace();Check(Selected.Balance==100000,"Undo balance did not refresh.");
        Click(PreviewWindow("Sample.ofx","ofx",RecoveryBank(),"auto"),"Import selected");
        Check(Selected.Balance==96475,"Reimport failed.");
        var initial=Digest();
        var instant=new DateTime(2027,4,7,0,30,0,DateTimeKind.Utc);
        Check(!plan.Run(instant,false),"Schedule must be opt in.");
        string manual=System.IO.Path.Combine(folder,"Manual.mwbackup");
        SnapshotWindow.TestSecret=pass;SnapshotWindow.TestTarget=manual;
        InvokeMenu(this,"_Back up money file...");
        var backup=SnapshotWindow.TestWindow;
        Check(Controls<CheckBox>(backup).Single(x=>x.Name=="ProtectSnapshot").IsChecked==true,"Missing default protection.");
        Click(backup,"_Location..."); Click(backup,"_Save backup");
        Check(File.Exists(manual)&&File.ReadAllText(manual,System.Text.Encoding.ASCII).StartsWith("MWCRYPT1"),"Plaintext backup.");
        Click(backup,"_Close");
        plan.Remember(manual,true);
        plan.Configure(24,2,folder,true,pass,instant);
        Check(plan.Read().Secret!=pass&&!plan.Run(instant,false)&&!plan.Run(instant.AddHours(23),false),"Schedule timing.");
        var first=plan.Read().History.First();
        Check(first.Encrypted&&first.Automatic,"Expected protected scheduled backup.");
        string neighbour=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(first.FileName),"MW-auto-"+Guid.NewGuid().ToString("N")+".mwbackup");
        File.Copy(first.FileName,neighbour);
        Check(plan.Run(instant.AddDays(1),false)&&plan.Run(instant.AddDays(4),false),"Overdue schedules.");
        Check(!File.Exists(first.FileName)&&File.Exists(neighbour)&&File.Exists(manual)&&plan.Read().History.Count==3,"Retention scope.");
        var latest=plan.Read().History.First();
        string copy=System.IO.Path.Combine(folder,"New copy.sqlite");
        SnapshotWindow.TestSource=latest.FileName;SnapshotWindow.TestTarget=copy;
        InvokeMenu(this,"_Restore backup as copy...");
        var restore=SnapshotWindow.TestWindow;
        SnapshotWindow.TestSecret="Fictional wrong password";
        Click(restore,"_Choose...");
        Check(!CopyAction("_Restore copy").IsEnabled&&!File.Exists(copy),"Wrong password accepted.");
        SnapshotWindow.TestSecret=pass;
        Click(restore,"_Choose...");Click(restore,"_Location...");Click(restore,"_Restore copy");
        Check(File.Exists(copy)&&Core.Num(Core.Dict(Core.Snapshot(copy,null,"check_ledger",null)["review"])["postings"])==1,"Restore failed.");
        Click(restore,"_Close");
        string export=System.IO.Path.Combine(folder,"Ledger.json");
        var exportReview=Core.Snapshot(file,export,"preview_export",null);
        Core.Snapshot(file,export,"save_export",exportReview["review"]);
        Check(File.ReadAllText(export).Contains("Fictional market"),"Incomplete JSON export.");
        InvokeMenu(this,"_Data and privacy...");
        var d=protectionTest;
        Check(Controls<ComboBox>(d).Single(b=>b.Name=="BackupInterval").SelectedIndex==2,"Saved frequency.");
        Field(d,"BackupFolder").Text=@"C:\Example\Backups";
        var page=Controls<TabControl>(d).Single();
        int i=0;
        foreach(string name in new[]{"backups","history","tools"}){
            page.SelectedIndex=i++;
            RenderElement((FrameworkElement)d.Content,System.IO.Path.Combine(folder,name+".png"),662,468);
            RenderElement((FrameworkElement)d.Content,System.IO.Path.Combine(folder,name+"-compact.png"),560,360,144);
        }
        d.Close();
        var help=OfflineHelp(null,"Data and privacy help","ProtectionHelp");
        Check(Controls<TextBlock>(help).Any(b=>b.Text=="Recovery"),"Missing offline help.");help.Close();
        tabs.SelectedIndex=1;
        RenderElement((FrameworkElement)Content,System.IO.Path.Combine(folder,"before.png"),1210,700);
        var prior=Content;
        InvokeMenu(this,"_Privacy mode");
        Check(Content!=prior&&Title=="Moneywork · Privacy mode"&&!Controls<TextBlock>(this).Any(b=>b.Text.Contains("Fictional")),"Sensitive data in privacy view.");
        RenderElement((FrameworkElement)Content,System.IO.Path.Combine(folder,"privacy.png"),1210,700);
        Click(this,"Show my file");
        Check(Content==prior&&Selected.Balance==96475,"Privacy mode did not restore the workspace.");
        plan.Configure(0,2,folder,true,null,instant);
        Check(plan.Read().Secret==null&&!plan.Run(instant.AddDays(5),false),"Disabled schedule ran.");
        Check(file==Core.Db&&initial.SequenceEqual(Digest()),"Ledger changed during recovery.");
        plan.CleanTestSettings();
    }
 }
}
