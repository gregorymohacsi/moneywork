using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Moneywork {
 // File and Welcome share the same review. Selecting a file never changes Core.Db.
 sealed class SnapshotWindow : Window {
    readonly bool restore;
    string source,destination,secret;
    readonly CheckBox protect=new CheckBox{Name="ProtectSnapshot",Content="_Password protection",IsChecked=true,Margin=new Thickness(0,4,0,0)};
    readonly TextBlock privacy=Text("");
    internal static string TestSecret;
    bool busy,finished;
    Dictionary<string,object> review;
    readonly TextBlock from=Text(""),to=Text(""),summary=Text(""),evidence=Text(""),status=Text(""),latest=Text("");
    readonly Button choose,save,cancel,pick;
    internal static SnapshotWindow TestWindow;
    internal static string TestSource,TestTarget;

    internal static void Open(Window parent,bool restore,string path=null){
        var w=new SnapshotWindow(restore);
        if(parent.IsLoaded)w.Owner=parent;
        if(path!=null&&restore)w.Loaded+=(s,e)=>w.UseSource(path);
        if(App.Smoke){TestWindow=w;w.Closed+=(s,e)=>TestWindow=null;}
        else w.ShowDialog();
    }
    static TextBlock Text(string value,string role="MWHelper"){
        var t=DesktopType.Text(role,value);
        t.TextWrapping=TextWrapping.Wrap;t.VerticalAlignment=VerticalAlignment.Center;
        return t;
    }
    static Button Command(string label,Action action){
        var b=new Button{Content=label,Margin=new Thickness(4,1,0,1),Padding=new Thickness(9,4,9,4),MinHeight=27};
        b.Click+=(s,e)=>action();return b;
    }
    static void Location(Grid files,string caption,TextBlock value,Button browse){
        int row=files.RowDefinitions.Count;
        files.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var label=Text(caption);label.FontWeight=FontWeights.SemiBold;
        label.FontSize=value.FontSize=DesktopType.Body;label.Foreground=value.Foreground=Appearance.Get("Ink");
        label.Margin=new Thickness(0,0,17,0);
        value.Margin=new Thickness(0,5,6,5);
        Grid.SetRow(label,row);files.Children.Add(label);
        Grid.SetRow(value,row);Grid.SetColumn(value,1);files.Children.Add(value);
        AutomationProperties.SetLabeledBy(value,label);
        if(browse==null){Grid.SetColumnSpan(value,2);return;}
        browse.MinWidth=88;browse.VerticalAlignment=VerticalAlignment.Center;browse.Margin=new Thickness(4,3,0,3);
        AutomationProperties.SetName(browse,"Choose "+caption.ToLowerInvariant());
        Grid.SetRow(browse,row);Grid.SetColumn(browse,2);files.Children.Add(browse);
    }
    Expander Details(){
        var panel=new StackPanel();
        summary.Name="SnapshotSummary";summary.FontWeight=FontWeights.SemiBold;summary.Foreground=Appearance.Get("Ink");
        evidence.Name="SnapshotCounts";evidence.Margin=new Thickness(0,4,0,0);
        panel.Children.Add(summary);panel.Children.Add(evidence);
        foreach(var pair in new[]{
            new[]{"Included","All saved ledger data, including import history, transfers, bank mappings, receipt text, plans, scenarios, savings holds and reminder rules."},
            new[]{"Excluded","Original receipts, exports, linked files, Windows credentials, notification permissions and queued alerts, themes and personal layouts."}
        }){
            var heading=Text(pair[0]);heading.FontWeight=FontWeights.SemiBold;heading.Foreground=Appearance.Get("Ink");
            heading.Margin=new Thickness(0,7,0,1);panel.Children.Add(heading);panel.Children.Add(Text(pair[1]));
        }
        var details=new Expander{Name="SnapshotDetails",IsExpanded=false,Foreground=Appearance.Get("Ink"),
            Header=new AccessText{Text="_Details",Margin=new Thickness(3,0,0,0),Foreground=Appearance.Get("Ink")},
            ToolTip="Show or hide details (F4)",Margin=new Thickness(0,6,0,0),
            HorizontalContentAlignment=HorizontalAlignment.Stretch,
            Content=new Border{Background=Appearance.Get("Paper"),Margin=new Thickness(0,6,0,0),Padding=new Thickness(10,7,10,10),Child=panel}};
        AutomationProperties.SetName(details,"Backup details");
        AutomationProperties.SetAcceleratorKey(details,"F4");
        PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.F4&&Keyboard.Modifiers==ModifierKeys.None){
                if(!e.IsRepeat)details.IsExpanded=!details.IsExpanded;
                e.Handled=true;
            }
        };
        return details;
    }
    SnapshotWindow(bool restoring){
        restore=restoring;source=restore?null:Core.Db;
        Title=restore?"Restore backup as copy":"Back up money file";
        Width=522;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;
        MaxHeight=SystemParameters.WorkArea.Height-12;UseLayoutRounding=true;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=Appearance.Get("Chrome");Foreground=Appearance.Get("Ink");
        DesktopType.WindowText(this);
        var root=new Grid();
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        Content=new Border{Background=Background,Child=root,Padding=new Thickness(15,10,15,10)};
        var body=new StackPanel();
        root.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false});
        var files=new Grid();
        files.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        files.ColumnDefinitions.Add(new ColumnDefinition());
        files.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        body.Children.Add(files);
        pick=Command("_Choose...",()=>Select(true));choose=Command("_Location...",()=>Select(false));
        from.Name="SnapshotSource";to.Name="SnapshotDestination";
        Location(files,restore?"Backup":"Money file",from,restore?pick:null);
        Location(files,restore?"New copy":"Backup",to,choose);
        latest.Name="SnapshotLatest";latest.Margin=new Thickness(0,4,0,0);latest.Visibility=Visibility.Collapsed;
        body.Children.Add(latest);body.Children.Add(Details());
        // Errors and actions are outside the expandable, scrollable area.
        status.Name="SnapshotStatus";status.FontWeight=FontWeights.SemiBold;
        status.Visibility=Visibility.Collapsed;status.Margin=new Thickness(0,7,0,0);
        Grid.SetRow(status,1);root.Children.Add(status);
        var bar=new DockPanel();
        var footer=new Border{Child=bar,Margin=new Thickness(0,10,0,0),Padding=new Thickness(0,8,0,0),
            BorderBrush=Appearance.Get("Line"),BorderThickness=new Thickness(0,1,0,0)};
        Grid.SetRow(footer,2);root.Children.Add(footer);
        var commands=new StackPanel{Orientation=Orientation.Horizontal};
        DockPanel.SetDock(commands,Dock.Right);bar.Children.Add(commands);
        save=Command(restore?"_Restore copy":"_Save backup",()=>Run(true));
        cancel=Command("Cancel",Close);cancel.IsCancel=true;cancel.MinWidth=76;
        commands.Children.Add(save);commands.Children.Add(cancel);
        privacy.Text=restore?"Restored copy is unencrypted.":"Keep your password safe.";
        if(!restore){
            body.Children.Add(protect);DesktopChrome.Help(protect,"Enter a password after choosing a location. You will need it to restore this backup.");
            RoutedEventHandler changed=(s,e)=>{ClearReview();secret=null;destination=null;Locations();Message("");Enable();
                privacy.Text=protect.IsChecked==true?"Keep your password safe.":"Backup is unencrypted.";};
            protect.Checked+=changed;protect.Unchecked+=changed;
        }
        privacy.Name="SnapshotPrivacy";privacy.Foreground=Appearance.Get("Warning");
        privacy.Margin=new Thickness(0,0,6,0);bar.Children.Add(privacy);
        Closing+=(s,e)=>e.Cancel=busy;
        Locations();ClearReview();Enable();
        FocusManager.SetFocusedElement(this,restore?pick:choose);
    }
    void Message(string value,bool error=false){
        status.Foreground=Appearance.Get(error?"Warning":"Ink");
        status.Text=value;status.Visibility=value.Length==0?Visibility.Collapsed:Visibility.Visible;
    }
    void ClearReview(){
        review=null;summary.Visibility=evidence.Visibility=latest.Visibility=Visibility.Collapsed;
        summary.Text=evidence.Text=latest.Text="";evidence.ToolTip=null;
    }
    void Locations(){
        Action<TextBlock,string> show=(t,p)=>{
            t.Text=p==null?"Not selected":App.Smoke?Path.GetFileName(p):p;
            t.ToolTip=t.Text;AutomationProperties.SetName(t,t.Text);
        };
        show(from,source);show(to,destination);
    }
    void Enable(){
        protect.IsEnabled=!busy&&!finished;pick.IsEnabled=!busy&&!finished;choose.IsEnabled=!busy&&!finished&&source!=null;
        save.IsEnabled=!busy&&!finished&&review!=null;cancel.IsEnabled=!busy;
    }
    void Select(bool input){
        if(busy||finished||!input&&restore&&source==null)return;
        try{
            string selected;
            if(App.Smoke)selected=input?TestSource:TestTarget;
            else if(input){
                var f=new OpenFileDialog{Title="Inspect Moneywork backup",Filter="Moneywork backup|*.mwbackup",CheckFileExists=true};
                if(f.ShowDialog(this)!=true)return;selected=f.FileName;
            }else{
                var f=new SaveFileDialog{Title=restore?"New restored money file":"New Moneywork backup",
                    Filter=restore?"Moneywork database|*.sqlite":"Moneywork backup|*.mwbackup",
                    FileName=(restore?"Restored-":"Moneywork-")+DateTime.Now.ToString("yyyyMMdd-HHmmss")+(restore?".sqlite":".mwbackup"),
                    DefaultExt=restore?".sqlite":".mwbackup",AddExtension=true,OverwritePrompt=false,CheckPathExists=true};
                if(f.ShowDialog(this)!=true)return;selected=f.FileName;
            }
            if(String.IsNullOrWhiteSpace(selected))return;
            if(input){UseSource(selected);return;}
            if(!restore&&protect.IsChecked==true){
                string password=App.Smoke?TestSecret:BackupPrompt.Ask(this,true);
                if(String.IsNullOrEmpty(password))return;
                secret=password;
            }
            destination=selected;
            Locations();Run(false);
        }catch(Exception ex){Fail(ex.Message);Enable();}
    }
    void UseSource(string selected){
        source=selected;destination=null;secret=null;
        Locations();Run(false);
    }
    void Fail(string reason){
        ClearReview();
        Message(String.IsNullOrWhiteSpace(reason)?"File check failed. Choose another file.":reason,true);
    }
    async void Run(bool commit){
        if(busy||finished||source==null||commit&&review==null)return;
        var approved=commit?review:null;
        string verb=commit?(restore?"restore_copy":"save_backup"):destination==null?"inspect_backup":restore?"preview_restore":"preview_backup";
        busy=true;ClearReview();Enable();Message(commit?"Saving...":"Checking...");
        try{
            Func<Dictionary<string,object>> request=()=>Core.Snapshot(source,destination,verb,approved,secret);
            Dictionary<string,object> data=null;
            try{data=App.Smoke?request():await Task.Run(request);}
            catch(Exception ex){
                if(commit||!restore||destination!=null||secret!=null||!ex.Message.Contains("Enter the password"))throw;
                secret=App.Smoke?TestSecret:BackupPrompt.Ask(this,false);
                if(String.IsNullOrEmpty(secret)){source=null;Locations();Message("Choose a backup to continue.");return;}
            }
            if(data==null)data=App.Smoke?request():await Task.Run(request);
            var r=Core.Dict(data["review"]);
            string posting="Latest posting   "+(r["latest_posting"]??"None");
            if(restore){
                latest.Text=posting;latest.Visibility=Visibility.Visible;
                summary.Text="Verified   \u00b7   "+new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)
                    .AddSeconds(Core.Num(r["created_utc_seconds"])).ToLocalTime().ToString("d MMM yyyy, HH:mm")+" local";
            }else summary.Text="Verified   \u00b7   "+posting;
            evidence.Text="Accounts "+r["accounts"]+"    \u00b7    Postings "+r["postings"]+"    \u00b7    Imports "+r["imports"]+"    \u00b7    Reconciliations "+r["statements"]+
                "\nScenarios "+r["scenarios"]+"    \u00b7    Savings goals "+r["goals"]+"    \u00b7    Receipt texts "+r["receipt_texts"]+"    \u00b7    Schema "+r["schema"];
            evidence.ToolTip="Snapshot SHA-256\n"+r["snapshot_sha256"];
            summary.Visibility=evidence.Visibility=Visibility.Visible;
            if(commit){
                if(!Equals(data["published"],true))throw new Exception("Copy could not be verified.");
                finished=true;cancel.Content="_Close";save.Visibility=Visibility.Collapsed;
                Message(restore?"Copy restored.":"Backup saved.");
                if(!restore&&!App.Smoke){
                    try{new BackupPlan(source).Remember(destination,secret!=null);}
                    catch{Message("Backup saved. Could not update history.",true);}
                }
                secret=null;
            }else{
                if(destination!=null)review=r;
                Message("");
            }
        }catch(Exception ex){
            Fail(commit?"Copy not confirmed. "+ex.Message:ex.Message);
            if(restore&&destination==null){source=null;secret=null;Locations();}
        }
        finally{
            busy=false;Enable();
            if(finished)FocusManager.SetFocusedElement(this,cancel);
        }
    }
 }
}
