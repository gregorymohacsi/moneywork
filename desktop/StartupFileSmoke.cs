using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    internal static void ExerciseStartup(string folder){
        string path=Path.Combine(folder,"Practice file.sqlite"),old=Core.Db;
        Window w=null;
        Func<bool,Window> launch=bypass=>App.FirstWindow(bypass,main=>{throw new Exception("Unexpected selection.");});
        try{
            w=launch(false);
            Check(!(w is MainWindow),"Fresh install skipped Welcome.");w.Close();
            w=App.OpenFixtureThroughWelcome(path,true,"EUR",new FileFormats{dates="dmy",numbers="comma",week="sun"});
            Check(!Controls<MenuItem>(w).Any(m=>Equals(m.Header,"Refresh _ASB…")),"ASB offered for EUR.");
            InvokeMenu(w,"Open this file at _startup");w.Close();
            Check(App.PreferredFile()==path,"Startup choice not saved.");
            byte[] before=Digest();
            Core.Db=null;Core.UseUnit("NZD");
            w=launch(true);Check(!(w is MainWindow)&&App.PreferredFile()==path,"Welcome override changed preference.");w.Close();
            w=launch(false);
            Check(w is MainWindow&&Core.Db==path&&Core.Unit=="EUR"&&Core.Formats.Key=="dmy:comma:sun","Preferred file or regional settings lost.");
            InvokeMenu(w,"Show _welcome at startup");w.Close();
            Check(App.PreferredFile()==null&&before.SequenceEqual(Digest()),"Clear changed file or preference persisted.");
            WritePreference(App.StartupPreference,path);
            var demoWindow=new MainWindow(true);w=demoWindow;
            Check(!Controls<MenuItem>(w).Single(m=>Equals(m.Header,"Open this file at _startup")).IsEnabled,"Demo can be pinned.");
            Check(!Controls<MenuItem>(w).Any(m=>Equals(m.Header,"Refresh _ASB…")),"Demo has live import.");w.Close();
            Core.Db=null;File.Delete(path);
            w=launch(false);Check(!(w is MainWindow)&&!File.Exists(path),"Recreated missing file.");
            RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"startup-recovery.png"),430,410);w.Close();
            File.WriteAllText(path,"unrelated file");
            w=launch(false);
            Check(!(w is MainWindow)&&File.ReadAllText(path)=="unrelated file","Damaged file opened or overwritten.");
            Click(w,"Show _welcome at startup");w.Close();
            Check(!File.Exists(App.StartupPreference),"Recovery could not clear setting.");
            File.WriteAllText(App.StartupPreference,"{");
            w=launch(false);Check(!(w is MainWindow),"Invalid preference skipped Welcome.");w.Close();w=null;
        }finally{
            if(w!=null)w.Close();Core.Db=old;
            File.Delete(App.StartupPreference);File.Delete(path);
        }
    }
 }
}
