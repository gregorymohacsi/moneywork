using System;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 internal static class BackupPrompt {
    public static string Ask(Window owner,bool create){
        var w=new Window{Title=create?"Protect backup":"Unlock backup",Owner=owner,Width=430,
            SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        DesktopType.WindowText(w);
        var stack=new StackPanel{Margin=new Thickness(18)};
        w.Content=stack;
        var first=new PasswordBox{MaxLength=256,Margin=new Thickness(0,5,0,10)};
        var again=new PasswordBox{MaxLength=256,Margin=new Thickness(0,5,0,10)};
        stack.Children.Add(new Label{Content="_Backup password",Target=first,Padding=new Thickness(0)});
        stack.Children.Add(first);
        if(create){
            stack.Children.Add(new Label{Content="_Confirm password",Target=again,Padding=new Thickness(0)});
            stack.Children.Add(again);
        }
        var hint=DesktopType.Text("MWHelper",create?"Use at least 12 characters. Keep a separate copy of the password. Moneywork cannot reset it.":"Enter the password used when you saved this copy.");
        hint.TextWrapping=TextWrapping.Wrap; stack.Children.Add(hint);
        var bar=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        stack.Children.Add(bar);
        var ok=new Button{Content=create?"Continue":"Unlock",MinWidth=86,IsDefault=true};
        ok.Click+=(s,e)=>{
            if(first.Password.Length<12||String.IsNullOrWhiteSpace(first.Password)||create&&first.Password!=again.Password){
                hint.Foreground=Appearance.Get("Danger");hint.Text="Use at least 12 characters"+(create?" and enter the same password twice.":".");return;
            }
            w.DialogResult=true;
        };
        bar.Children.Add(ok);bar.Children.Add(new Button{Content="Cancel",IsCancel=true,MinWidth=76,Margin=new Thickness(6,0,0,0)});
        FocusManager.SetFocusedElement(w,first);
        return w.ShowDialog()==true?first.Password:null;
    }
 }

 partial class MainWindow {
    BackupPlan plan;
    bool backupRunning;
    DispatcherTimer backupClock;
    readonly TextBlock backupWarning=new TextBlock{Foreground=Appearance.Get("Danger"),Visibility=Visibility.Collapsed};
    void InstallProtection(){
        plan=new BackupPlan(Core.Db);
        PreviewKeyDown+=(s,e)=>{
            bool toggle=e.Key==Key.P&&Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift);
            if(toggle){e.Handled=true;if(!e.IsRepeat)TogglePrivacy();}
            else if(privateRoot!=null&&e.Key!=Key.Tab&&e.Key!=Key.Space&&e.Key!=Key.Enter)e.Handled=true;
        };
        if(demo||App.Smoke)return;
        backupClock=new DispatcherTimer{Interval=TimeSpan.FromMinutes(5)};
        backupClock.Tick+=(s,e)=>RunSchedule();
        Loaded+=(s,e)=>{backupClock.Start();RunSchedule();};
        Closed+=(s,e)=>backupClock.Stop();
    }
    async void RunSchedule(){
        if(backupRunning)return;
        backupRunning=true;
        try{
            await Task.Run(()=>plan.Run(DateTime.UtcNow,false));
            backupWarning.Visibility=Visibility.Collapsed;
        }catch(Exception ex){
            backupWarning.Text="Backup needs attention · File → Data and privacy";
            backupWarning.ToolTip=ex.Message;
            backupWarning.Visibility=Visibility.Visible;
        }finally{backupRunning=false;}
    }
    void UndoLatest(Window parent){
        RequireAccount();
        long id=Selected.Id;
        var info=Core.Dict(Core.Call(Core.Req("preview_undo_import","id",id)));
        string prompt=Selected.Name+"   ·   "+info["source"]+"\n"+info["first"]+" to "+info["last"]+
            "\n\nRemove "+info["count"]+" imported entries and this statement’s import history?\nBalance change   "+
            Core.SignedMoney(info["change"])+"\n\nThe account, opening balance and saved payee rules stay in place. Back up first if you might need this batch.";
        if(MessageBox.Show(parent,prompt,"Undo latest import",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        Core.Call(Core.Req("undo_import","id",id,"review",info,"approve",true));
        RefreshWorkspace();
        MessageBox.Show(parent,"Import removed. You can import the statement again.","Moneywork");
    }
    void OpenProtection(){
        var w=new ProtectionWindow(this,plan,demo,Selected==null?null:Selected.Name);
        if(IsLoaded)w.Owner=this;
        if(App.Smoke){protectionTest=w;return;}
        if(w.ShowDialog()==true)TogglePrivacy();
        else if(!demo)RunSchedule();
    }
    internal ProtectionWindow protectionTest;

    internal sealed class ProtectionWindow : Window {
        readonly BackupPlan plan;
        readonly MainWindow host;
        readonly string database;
        readonly TextBlock state=Copy(""), banner=Copy(""),last=Copy(""),passwordState=Copy("");
        readonly ComboBox frequency=new ComboBox{Name="BackupInterval",ItemsSource=new[]{"Off","Hourly","Daily","Weekly"},MinWidth=120};
        readonly TextBox folder=new TextBox{Name="BackupFolder",MinWidth=130,VerticalContentAlignment=VerticalAlignment.Center};
        readonly TextBox keep=new TextBox{Name="BackupCount",Width=56,VerticalContentAlignment=VerticalAlignment.Center};
        readonly CheckBox encrypted=new CheckBox{Name="ScheduledProtection",Content="Password protection",VerticalAlignment=VerticalAlignment.Center};
        readonly DataGrid history=new DataGrid{GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,HorizontalGridLinesBrush=Appearance.Get("SoftEdge"),AlternatingRowBackground=Appearance.Get("Stripe"),RowHeight=DesktopType.Row,Background=Appearance.Get("Paper"),Name="BackupHistory",IsReadOnly=true,AutoGenerateColumns=false,CanUserAddRows=false,
            CanUserDeleteRows=false,HeadersVisibility=DataGridHeadersVisibility.Column,SelectionMode=DataGridSelectionMode.Single,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,MinHeight=135,MaxHeight=220,Margin=new Thickness(0,7,0,5)};
        readonly Button password,choose,apply;
        readonly TabControl tabs=new TabControl{Margin=new Thickness(0,10,0,7)};
        readonly int[] intervals={0,1,24,168};
        bool working,hasPassword;
        string newPassword;
        static TextBlock Copy(string content){
            var t=DesktopType.Text("MWHelper",content);t.TextWrapping=TextWrapping.Wrap;
            t.VerticalAlignment=VerticalAlignment.Center;return t;
        }
        static void Heading(Panel panel,string title){
            panel.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,FontSize=DesktopType.Pane,Margin=new Thickness(0,7,0,5),Foreground=Appearance.Get("Ink")});
        }
        static StackPanel Row(Panel panel,params UIElement[] items){
            var p=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,3,0,5)};
            foreach(FrameworkElement item in items){item.Margin=new Thickness(0,0,8,0);p.Children.Add(item);}
            panel.Children.Add(p); return p;
        }
        static Label LabelFor(string caption,UIElement target){
            return new Label{Content=caption,Target=target,VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(0,0,4,0)};
        }
        Button Act(string label,Action callback,string tip){
            var b=new Button{Content=label,Padding=new Thickness(11,4,11,4),MinHeight=28,MinWidth=75};
            DesktopChrome.Help(b,tip);
            b.Click+=(s,e)=>{try{if(!working)callback();}catch(Exception ex){Status(ex.Message,true);}};
            return b;
        }
        void Status(string message,bool error=false){
            state.Text=message;state.Foreground=Appearance.Get(error?"Danger":"Ink");state.ToolTip=message;
        }
        async void Work(Func<string> action,bool schedule=false){
            if(working)return;
            working=true;tabs.IsEnabled=false;Status("Working…");
            try{
                string message=await Task.Run(action);
                if(schedule){newPassword=null;host.backupWarning.Visibility=Visibility.Collapsed;}
                RefreshHistory();Status(message);
            }catch(Exception ex){Status(ex.Message,true);}
            finally{working=false;tabs.IsEnabled=true;}
        }
        StackPanel Page(string title){
            var panel=new StackPanel{Margin=new Thickness(17,8,17,14)};
            tabs.Items.Add(new TabItem{Header=title,Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false}});
            return panel;
        }
        public ProtectionWindow(MainWindow owner,BackupPlan settings,bool demo,string selected){
            plan=settings;host=owner;database=Core.Db;
            Title="Data and privacy";Width=678;Height=507;MinWidth=572;MinHeight=365;
            MaxHeight=SystemParameters.WorkArea.Height-12;WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Background=Appearance.Get("Chrome");Foreground=Appearance.Get("Ink");DesktopType.WindowText(this);
            var body=new DockPanel();Content=new Border{Child=body,Background=Background,Padding=new Thickness(16,12,16,12)};
            var head=new StackPanel();DockPanel.SetDock(head,Dock.Top);body.Children.Add(head);
            head.Children.Add(DesktopType.Text("MWTitle","Data and privacy"));
            var path=Copy(demo?"Fictional sample":App.Smoke?"Example.sqlite":database);
            path.TextTrimming=TextTrimming.CharacterEllipsis;path.TextWrapping=TextWrapping.NoWrap;
            path.ToolTip=path.Text;head.Children.Add(path);
            var bar=new DockPanel();DockPanel.SetDock(bar,Dock.Bottom);body.Children.Add(bar);
            var close=Act("_Close",Close,"Close without applying unsaved schedule changes.");
            close.IsCancel=true;DockPanel.SetDock(close,Dock.Right);bar.Children.Add(close);
            state.Margin=new Thickness(0,0,10,0);bar.Children.Add(state);body.Children.Add(tabs);
            Closing+=(s,e)=>e.Cancel=working;
            var backups=Page("Backups");
            Heading(backups,"Save and recover");
            backups.Children.Add(last);
            Row(backups,Act("_Back up now…",()=>{SnapshotWindow.Open(this,false);RefreshHistory();},"Choose where to save a verified copy."),
                Act("_Restore from file…",()=>SnapshotWindow.Open(this,true),"Open any .mwbackup and restore to a new file."));
            Heading(backups,"Automatic backups");
            Row(backups,LabelFor("_Frequency",frequency),frequency,LabelFor("_Keep",keep),keep,Copy("copies"));
            choose=Act("Bro_wse…",ChooseFolder,"Choose the parent folder. Each money file has its own subfolder.");
            var directory=new DockPanel{Margin=new Thickness(0,2,0,6)};
            var fl=LabelFor("F_older",folder);DockPanel.SetDock(fl,Dock.Left);directory.Children.Add(fl);
            DockPanel.SetDock(choose,Dock.Right);choose.Margin=new Thickness(6,0,0,0);directory.Children.Add(choose);
            directory.Children.Add(folder);backups.Children.Add(directory);
            password=Act("Set _password…",()=>{
                var value=BackupPrompt.Ask(this,true);
                if(value!=null){newPassword=value;UpdateSchedule();}
            },"A new password only affects future backups. Keep old passwords for older copies.");
            Row(backups,encrypted,password,passwordState);
            banner.Margin=new Thickness(0,3,0,7);backups.Children.Add(banner);
            apply=Act("_Save schedule",SaveSchedule,"When enabled, save a verified copy now and prune older automatic copies in this folder.");
            apply.HorizontalAlignment=HorizontalAlignment.Left;backups.Children.Add(apply);
            frequency.SelectionChanged+=(s,e)=>UpdateSchedule();
            encrypted.Checked+=(s,e)=>UpdateSchedule();encrypted.Unchecked+=(s,e)=>UpdateSchedule();
            DesktopChrome.Help(keep,"Only automatic copies in this folder are rotated. Keep 1 to 365.");
            DesktopChrome.Help(encrypted,"The scheduled password is protected by this Windows account. Keep a separate copy for recovery.");
            var copies=Page("History");
            Heading(copies,"Backup history");
            copies.Children.Add(Copy("Copies saved on this PC for the current file. Restoring always creates a new money file."));
            foreach(var col in new[]{"LocalTime","Type","Protection","Size"}){
                history.Columns.Add(new DataGridTextColumn{Header=col=="LocalTime"?"Saved locally":col,Binding=new System.Windows.Data.Binding(col),
                    Width=new DataGridLength(col=="LocalTime"?160:col=="Size"?86:102)});
            }
            copies.Children.Add(history);
            Row(copies,Act("Review and _restore…",Restore,"Verify the selected backup and choose a new filename."),Act("Refresh",RefreshHistory,"Reload saved copies."));
            var detail=Copy("");copies.Children.Add(detail);
            history.SelectionChanged+=(s,e)=>{var item=history.SelectedItem as BackupPlan.Copy;detail.Text=item==null?"":App.Smoke?item.Name:item.FileName;};
            var tools=Page("File tools");
            Heading(tools,"Money file");
            tools.Children.Add(Copy("The working file and JSON exports are unencrypted. Store them on a private drive."));
            Row(tools,Act("_Check integrity",CheckFile,"Check database pages, relationships, currency and structure without editing the file."),
                Act("_Export all data…",Export,"Write every ledger table to a single readable JSON file."));
            Heading(tools,"Latest statement import");
            tools.Children.Add(Copy(selected==null?"Choose an account in the register.":selected));
            var undo=Act("_Undo import…",()=>host.UndoLatest(this),"Review the amount and entry count before confirming removal.");
            undo.IsEnabled=selected!=null;Row(tools,undo);
            Heading(tools,"Screen sharing");
            Row(tools,Act("_Privacy mode",()=>DialogResult=true,"Hide personal information until you show it again."),Copy("Ctrl + Shift + P"));
            var s0=plan.Read();
            frequency.SelectedIndex=Array.IndexOf(intervals,s0.Hours);
            keep.Text=s0.Keep.ToString();folder.Text=s0.Folder;
            encrypted.IsChecked=s0.Encrypted;hasPassword=!String.IsNullOrEmpty(s0.Secret);
            UpdateSchedule();RefreshHistory();
            if(demo){
                frequency.IsEnabled=apply.IsEnabled=false;
                Status("Schedules are available in saved money files.");
            }else if(!String.IsNullOrEmpty(s0.Failure))Status(s0.Failure,true);
            else Status("F1 for backup and recovery help.");
            PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F1){e.Handled=true;OfflineHelp(this,"Data and privacy help","ProtectionHelp").ShowDialog();}};
        }
        void ChooseFolder(){
            using(var f=new System.Windows.Forms.FolderBrowserDialog{Description="Choose the parent folder for automatic backups",SelectedPath=folder.Text}){
                if(f.ShowDialog()==System.Windows.Forms.DialogResult.OK)folder.Text=f.SelectedPath;
            }
        }
        void UpdateSchedule(){
            bool on=frequency.SelectedIndex>0,locked=encrypted.IsChecked==true;
            choose.IsEnabled=keep.IsEnabled=folder.IsEnabled=encrypted.IsEnabled=on;
            password.IsEnabled=locked&&on;
            passwordState.Text=!on||!locked?"":newPassword!=null?"Ready to save":hasPassword?"Saved on this PC":"Password required";
            banner.Text=on?"Runs while open and catches up on launch. Older automatic copies rotate after verification."+
                (locked?" Windows protects your saved password.":" Copies are unencrypted."):
                "Choose a schedule to back up while Moneywork is open. Missed backups run at next launch.";
            banner.Foreground=Appearance.Get(on&&!locked?"Warning":"Muted");
        }
        void SaveSchedule(){
            int n;
            if(frequency.SelectedIndex==0)n=plan.Read().Keep;
            else if(!Int32.TryParse(keep.Text,out n)||n<1||n>365)throw new Exception("Keep 1 to 365 automatic copies.");
            var hours=intervals[frequency.SelectedIndex];
            bool locked=encrypted.IsChecked==true;
            if(hours>0&&locked&&!hasPassword&&newPassword==null){newPassword=BackupPrompt.Ask(this,true);if(newPassword==null)return;}
            string location=folder.Text.Trim(),secret=newPassword;
            Work(()=>{
                plan.Configure(hours,n,location,locked,secret,DateTime.UtcNow);
                if(hours==0)return "Schedule off. Existing backups kept.";
                return "Schedule saved. Backup verified.";
            },true);
        }
        void RefreshHistory(){
            var s=plan.Read();
            hasPassword=!String.IsNullOrEmpty(s.Secret);
            UpdateSchedule();
            history.ItemsSource=s.History;
            if(s.History.Count>0)history.SelectedIndex=0;
            last.Text=s.History.Count==0?"No copies recorded here yet.":"Last saved   "+s.History[0].LocalTime+"   ·   "+s.History[0].Type+"   ·   "+s.History[0].Protection;
        }
        void Restore(){
            var selected=history.SelectedItem as BackupPlan.Copy;
            if(selected==null)throw new Exception("Select a backup.");
            if(!File.Exists(selected.FileName))throw new Exception("File unavailable. Use Restore from file to locate a moved copy.");
            if(!BackupPlan.Matches(selected))throw new Exception("This copy has changed. Choose another trusted backup.");
            SnapshotWindow.Open(this,true,selected.FileName);
        }
        void CheckFile(){
            Work(()=>{
                Map r=Core.Dict(Core.Snapshot(database,null,"check_ledger",null)["review"]);
                return "Integrity passed   ·   "+r["accounts"]+" accounts   ·   "+r["postings"]+" entries   ·   Linked records checked";
            });
        }
        void Export(){
            var f=new SaveFileDialog{Title="Export all ledger tables",Filter="JSON data|*.json",DefaultExt=".json",FileName="Moneywork-"+DateTime.Now.ToString("yyyy-MM-dd")+".json",OverwritePrompt=false};
            if(f.ShowDialog(this)!=true)return; // Engine refuses existing files.
            var path=f.FileName;
            var r=Core.Dict(Core.Snapshot(database,path,"preview_export",null)["review"]);
            if(MessageBox.Show(this,"Export all saved data for "+r["accounts"]+" accounts, including "+r["postings"]+
                " entries, drafts and receipt text?\n\nThis JSON file will be unencrypted.\n"+path,"Export private data",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            Work(()=>{Core.Snapshot(database,path,"save_export",r);return "All ledger tables exported.";});
        }
    }
 }
}
