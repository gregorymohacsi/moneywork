using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Moneywork {
 static class Appearance {
    public static readonly string[] Modes={"System","Light","Dark","Classic"};
    public static string Mode{get;private set;}
    public static bool Teal{get;private set;}
    public static int Revision{get;private set;}
    public class Choice{public string Mode{get;set;} public bool Teal{get;set;}}
    // Existing controls keep their brush when the palette changes. The binding also prevents
    // WPF from freezing that brush when sealing a style. Chart caches take a frozen snapshot.
    sealed class Tone {
        public readonly SolidColorBrush Source=new SolidColorBrush(), Brush=new SolidColorBrush();
        public readonly Color Light,Dark,Classic;
        public readonly Func<Color> Contrast;
        public Tone(string light,string dark,string classic,Func<Color> contrast){
            Light=Parse(light);Dark=Parse(dark);Classic=Parse(classic);Contrast=contrast;
            BindingOperations.SetBinding(Brush,SolidColorBrush.ColorProperty,new Binding("Color"){Source=Source,Mode=BindingMode.OneWay});
        }
    }
    static Color Parse(string hex){return (Color)ColorConverter.ConvertFromString("#"+hex);}
    static readonly Dictionary<string,Tone> tones=new Dictionary<string,Tone>{
        {"Editor",new Tone("D7EBFD","183C56","D1E6FC",()=>SystemColors.WindowColor)},
        {"Navigation",new Tone("196CB1","194B74","195FA0",()=>SystemColors.HighlightColor)},
        {"NavInk",new Tone("FFFFFF","FFFFFF","FFFFFF",()=>SystemColors.HighlightTextColor)},
        {"LedgerBand",new Tone("124B88","253F57","204673",()=>SystemColors.ControlColor)},
        {"LedgerBandInk",new Tone("FFFFFF","F2F8FF","FFFFFF",()=>SystemColors.ControlTextColor)},
        {"Paper",new Tone("FFFFFF","202327","FFFFFF",()=>SystemColors.WindowColor)},
        {"Chrome",new Tone("F1F3F4","2C3036","E1EAF3",()=>SystemColors.ControlColor)},
        {"Header",new Tone("EDF2F7","363D44","CEDDEA",()=>SystemColors.ControlColor)},
        {"Ink",new Tone("182630","F0F2F4","172737",()=>SystemColors.WindowTextColor)},
        {"Muted",new Tone("46555F","C1CAD2","435669",()=>SystemColors.WindowTextColor)},
        {"Line",new Tone("CAD4DD","606B75","9DACBC",()=>SystemColors.ControlDarkColor)},
        {"Stripe",new Tone("F3F9FE","292E33","EFF4FA",()=>SystemColors.WindowColor)},
        {"Accent",new Tone("084F91","9DD7FF","205889",()=>SystemColors.HotTrackColor)},
        {"Selection",new Tone("245C88","215A82","295D91",()=>SystemColors.HighlightColor)},
        {"SelectedInk",new Tone("FFFFFF","FFFFFF","FFFFFF",()=>SystemColors.HighlightTextColor)},
        {"Warning",new Tone("784900","FFD484","734500",()=>SystemColors.WindowTextColor)},
        {"WarningPaper",new Tone("FFF3D9","49391C","FFF2D8",()=>SystemColors.WindowColor)},
        {"SliceBlue",new Tone("236EB0","64B8FF","236EB0",()=>SystemColors.WindowTextColor)},
        {"SliceOrange",new Tone("B74A07","FFA053","B74A07",()=>SystemColors.WindowTextColor)},
        {"SliceGreen",new Tone("007A52","55D6A3","007A52",()=>SystemColors.WindowTextColor)},
        {"SliceViolet",new Tone("814EB5","BD9DFB","814EB5",()=>SystemColors.WindowTextColor)},
        {"SlicePink",new Tone("AF366A","F585BD","AF366A",()=>SystemColors.WindowTextColor)},
        {"SliceTeal",new Tone("00717C","51C9DD","00717C",()=>SystemColors.WindowTextColor)},
        {"SliceGold",new Tone("8C6504","F1D05B","8C6504",()=>SystemColors.WindowTextColor)},
        {"SliceIndigo",new Tone("4850AA","949FFC","4850AA",()=>SystemColors.WindowTextColor)},
        {"SliceInk",new Tone("FFFFFF","142332","FFFFFF",()=>SystemColors.WindowColor)},
        {"ResultGain",new Tone("00633C","76E8AF","005A38",()=>SystemColors.WindowTextColor)},
        {"ChartPlan",new Tone("B55409","FFAF66","A84D03",()=>SystemColors.WindowTextColor)},
        {"Danger",new Tone("92272B","FFADB1","91262C",()=>SystemColors.WindowTextColor)},
        {"DangerPaper",new Tone("FAE8E9","46282C","F9E5E6",()=>SystemColors.WindowColor)}
    };
    public static string ResultTone(object cents){
        return cents==null||Core.Num(cents)==0?"Ink":Core.Num(cents)<0?"Danger":"ResultGain";
    }
    public static SolidColorBrush Get(string role){return tones[role].Brush;}
    public static SolidColorBrush Snapshot(string role){return new SolidColorBrush(tones[role].Source.Color);}
    static bool WindowsDark(){
        try{return Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1),0);}
        catch(System.Security.SecurityException){return false;}
    }
    // Keep the Windows caption, system menu, snap layouts and resize handles.
    // DWM ignores unsupported attributes on older Windows builds.
    const int ImmersiveDarkMode=20, BorderColor=34, CaptionColor=35, TextColor=36, DefaultColor=-1;
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    static bool darkFrame;
    static int FrameColor(string role){
        if(!darkFrame)return DefaultColor;
        var c=tones[role].Source.Color;
        return c.R|(c.G<<8)|(c.B<<16); // COLORREF
    }
    static void UpdateFrame(Window window){
        var hwnd=new WindowInteropHelper(window).Handle;
        if(hwnd==IntPtr.Zero)return;
        int dark=darkFrame?1:0,caption=FrameColor("Chrome");
        int text=FrameColor(window.IsActive?"Ink":"Muted"),border=FrameColor(window.IsActive?"Line":"Header");
        DwmSetWindowAttribute(hwnd,ImmersiveDarkMode,ref dark,sizeof(int));
        DwmSetWindowAttribute(hwnd,CaptionColor,ref caption,sizeof(int));
        DwmSetWindowAttribute(hwnd,TextColor,ref text,sizeof(int));
        DwmSetWindowAttribute(hwnd,BorderColor,ref border,sizeof(int));
    }
    static void ActivationChanged(object sender,EventArgs e){
        if(darkFrame)UpdateFrame((Window)sender);
    }
    static void WindowLoaded(object sender,RoutedEventArgs e){
        var window=(Window)sender;
        window.Activated+=ActivationChanged;
        window.Deactivated+=ActivationChanged;
        if(darkFrame)UpdateFrame(window);
    }
    public static void Apply(string mode,bool teal){
        if(!Modes.Contains(mode))throw new ArgumentException("Unknown appearance.");
        Mode=mode;Teal=teal;bool hc=SystemParameters.HighContrast,dark=mode=="Dark"||(mode=="System"&&WindowsDark());
        foreach(var pair in tones){
            var t=pair.Value;var color=hc?t.Contrast():dark?t.Dark:mode=="Classic"?t.Classic:t.Light;
            if(!hc&&teal&&pair.Key=="Accent")color=Parse(dark?"90E2D1":"00655C");
            if(!hc&&teal&&pair.Key=="Selection")color=Parse("16655E");
            t.Source.Color=color;
        }
        var app=Application.Current;
        app.Resources["MWLedgerScrollMode"]=hc?"System":"Slim";
        app.Resources["MWChromeFill"]=mode=="Classic"&&!hc?
            (Brush)new LinearGradientBrush(Parse("F4F8FC"),Parse("CEDDEA"),90):Get("Chrome");
        darkFrame=dark&&!hc;
        foreach(Window window in app.Windows)UpdateFrame(window);
        Revision++;
    }
    static void PreferencesChanged(object sender,UserPreferenceChangedEventArgs e){
        var app=Application.Current;if(app!=null&&!app.Dispatcher.HasShutdownStarted)app.Dispatcher.BeginInvoke(new Action(()=>Apply(Mode,Teal)));
    }
    public static void Initialize(Application app){
        DesktopType.Install(app.Resources);
        foreach(var pair in tones)app.Resources["MW"+pair.Key]=pair.Value.Brush;
        var keys=new Dictionary<ResourceKey,string>{
            {SystemColors.WindowBrushKey,"Paper"},{SystemColors.WindowTextBrushKey,"Ink"},
            {SystemColors.ControlBrushKey,"Chrome"},{SystemColors.ControlTextBrushKey,"Ink"},
            {SystemColors.HighlightBrushKey,"Selection"},{SystemColors.HighlightTextBrushKey,"SelectedInk"},
            {SystemColors.MenuBrushKey,"Chrome"},{SystemColors.MenuTextBrushKey,"Ink"},
            {SystemColors.GrayTextBrushKey,"Muted"},{SystemColors.ControlDarkBrushKey,"Line"}
        };
        foreach(var pair in keys)app.Resources[pair.Key]=Get(pair.Value);
        Restore();
        using(var stream=typeof(Appearance).Assembly.GetManifestResourceStream("Moneywork.Appearance.xaml"))
            app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(stream));
        // Also covers Window subclasses, which don't inherit the implicit Window style.
        EventManager.RegisterClassHandler(typeof(Window),FrameworkElement.LoadedEvent,new RoutedEventHandler(WindowLoaded));
        SystemEvents.UserPreferenceChanged+=PreferencesChanged;
        app.Exit+=(s,e)=>SystemEvents.UserPreferenceChanged-=PreferencesChanged;
    }
    public static void Restore(){
        var path=MainWindow.PreferenceFile("appearance-v1");
        if(File.Exists(path)){
            try{var p=new JavaScriptSerializer().Deserialize<Choice>(File.ReadAllText(path));
                if(p!=null&&Modes.Contains(p.Mode)){Apply(p.Mode,p.Teal);return;}}
            catch(IOException){}catch(ArgumentException){}catch(InvalidOperationException){}
        }
        Apply("System",false);
    }
    public static void Save(string mode,bool teal){
        MainWindow.WritePreference(MainWindow.PreferenceFile("appearance-v1"),new Choice{Mode=mode,Teal=teal});
        Apply(mode,teal);
    }
 }
 partial class MainWindow {
    void AppearanceForm(){
        var f=new EntryForm("Appearance","Choose how Moneywork looks on this computer. System follows the Windows app setting.");
        var modes=Choice("AppearanceMode",Appearance.Modes,Appearance.Mode);
        var accent=new CheckBox{Name="TealAccent",Content="Use a restrained teal accent",IsChecked=Appearance.Teal};
        f.Field("_Appearance",modes);f.Field("A_ccent",accent);
        f.Finish("_Save",()=>{var mode=(string)modes.SelectedItem;bool teal=accent.IsChecked==true;
            Appearance.Save(mode,teal);return ()=>graph.InvalidateVisual();});Present(f);
    }
 }
}
