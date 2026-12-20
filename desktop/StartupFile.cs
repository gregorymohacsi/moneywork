using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class App {
    internal static string StartupPreference {get{return MainWindow.PreferenceFile("startup-file-v1");}}
    internal static string PreferredFile(){
        try{
            if(!File.Exists(StartupPreference)||new FileInfo(StartupPreference).Length>65536)return null;
            string path=new JavaScriptSerializer().Deserialize<string>(File.ReadAllText(StartupPreference));
            if(String.IsNullOrEmpty(path)||path.Length<4||path[1]!=':'||path[2]!='\\'||
                path.IndexOf('"')>=0||!String.Equals(path,Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))return null;
            return path;
        }catch(Exception){return null;}
    }
    internal static Window FirstWindow(bool welcomeOnly,Action<MainWindow> open){
        if(!welcomeOnly&&File.Exists(StartupPreference)){
            string previous=Core.Db,unit=Core.Unit;
            var formats=Core.Formats;
            try{
                string path=PreferredFile();
                if(!File.Exists(path))throw new FileNotFoundException();
                Core.Db=path;
                // The desktop normally creates a database when needed. Verify the
                // preferred file through the read-only, existing-file API first.
                Core.Call(new Dictionary<string,object>{{"version",1},{"account_id",0},
                    {"action",new{type="capabilities"}}},true);
                SelectDb(path,"accounts");
                return new MainWindow(false);
            }catch(Exception){
                Core.Db=previous;Core.UseUnit(unit,formats);
                return Welcome(open,null,true);
            }
        }
        return Welcome(open);
    }
    static void StartupNotice(Window w,StackPanel panel,bool unavailable){
        if(!File.Exists(StartupPreference))return;
        var status=new StackPanel{Margin=new Thickness(0,0,0,10)};
        var path=PreferredFile();
        var label=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Appearance.Get("Ink"),
            Text=(unavailable?"Couldn’t open the startup file. Open another file or try again later.":"Startup file")+
                (path==null?"":"\n"+Path.GetFileName(path)),ToolTip=path};
        var clear=new Button{Content="Show _welcome at startup",Margin=new Thickness(0,4,0,0),Padding=new Thickness(6,3,6,3),HorizontalAlignment=HorizontalAlignment.Left};
        clear.Click+=(s,e)=>{
            try{File.Delete(StartupPreference);panel.Children.Remove(status);}
            catch(Exception ex){if(Smoke)throw;MessageBox.Show(w,ex.Message,"Moneywork");}
        };
        status.Children.Add(label);status.Children.Add(clear);panel.Children.Add(status);
    }
 }
 partial class MainWindow {
    void AddStartupOptions(MenuItem file){
        var pin=new MenuItem{Header="Open this file at _startup",IsCheckable=true,
            ToolTip="Keep this file as the default on this PC. Hold Shift while launching to bypass it once."};
        var clear=new MenuItem{Header="Show _welcome at startup"};
        Action refresh=()=>{
            pin.IsEnabled=!demo&&Core.Db!=null&&Core.Db.Length>=3&&Core.Db[1]==':';
            pin.IsChecked=pin.IsEnabled&&String.Equals(Core.Db,App.PreferredFile(),StringComparison.OrdinalIgnoreCase);
            clear.IsEnabled=File.Exists(App.StartupPreference);
        };
        pin.Click+=(s,e)=>{
            if(!pin.IsEnabled)return;
            Safe(()=>{
                if(String.Equals(Core.Db,App.PreferredFile(),StringComparison.OrdinalIgnoreCase))File.Delete(App.StartupPreference);
                else WritePreference(App.StartupPreference,Core.Db);
            });
            refresh();
        };
        clear.Click+=(s,e)=>{Safe(()=>File.Delete(App.StartupPreference));refresh();};
        file.Items.Add(new Separator());file.Items.Add(pin);file.Items.Add(clear);
        file.SubmenuOpened+=(s,e)=>refresh();refresh();
    }
 }
}
