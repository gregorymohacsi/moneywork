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
 static partial class Appearance {
    public static readonly string[] Modes={"System","Slate","Graphite","Midnight","Light","Dark","Classic"};
    public static string Mode{get;private set;}
    public static bool Teal{get;private set;}
    public static int Revision{get;private set;}
    public class Choice{
        public string Mode{get;set;}
        public bool Teal{get;set;}
        public Dictionary<string,Dictionary<string,string>> Colours{get;set;}
    }
    internal static Dictionary<string,Dictionary<string,string>> Colours=new Dictionary<string,Dictionary<string,string>>();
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
        {"SoftEdge",new Tone("DAE3EA","3B444D","D6E1EB",()=>SystemColors.WindowTextColor)},
        {"Highlight",new Tone("DAEAF8","263D54","DAEAF8",()=>SystemColors.HighlightColor)},
        {"HighlightInk",new Tone("184774","DAEAF8","184774",()=>SystemColors.HighlightTextColor)},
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
    // Each row is Slate, Graphite and Midnight. Status colours retain their meaning.
    static readonly Dictionary<string,string> presets=new Dictionary<string,string>{
        {"Editor","DFE9F5 E5E7EB 2A394D"},{"Navigation","E7EDF4 E8EAED 242E3C"},{"NavInk","243F60 292F38 E1EBFB"},
        {"LedgerBand","D7E1EE DADDE1 303D50"},{"LedgerBandInk","1F3653 282D34 F0F5FE"},
        {"Paper","FFFFFF FFFFFF 20252C"},{"Chrome","F3F5F8 F4F4F5 181C22"},{"Header","E9EEF4 ECEDEF 2A313C"},
        {"Ink","202B39 24272C E8EDF4"},{"Muted","515F71 585C63 BCC5D1"},{"Line","BEC9D6 C3C6CB 596371"},
        {"SoftEdge","DCE2EA E0E1E4 38414E"},{"Highlight","DBE7F7 E1E4E8 304565"},{"HighlightInk","193E70 21262B E4EEFC"},
        {"Stripe","F6F8FB F7F7F8 252B33"},{"Accent","305681 3D4A59 9CBDEA"},
        {"Selection","D2E1F4 DADDE3 3A5073"},{"SelectedInk","15385E 21262E F0F5FF"},{"ResultGain","2D537B 36414E B0CCF4"},
        {"SliceBlue","365D89 394756 9EBEE7"},{"SliceOrange","646D7A 676D74 B9C2D0"},{"SliceGreen","3A657E 4D6272 94C2DA"},
        {"SliceViolet","525484 4E5570 B8B6E1"},{"SlicePink","6B5266 645D67 D9B9CC"},{"SliceTeal","3B5269 4B525C C1D3E5"},
        {"SliceGold","776242 6F6451 DFCBA1"},{"SliceIndigo","384776 3D465B BAC9F0"},{"SliceInk","FFFFFF FFFFFF 181C22"},
        {"ChartPlan","656F7F 616B79 C3CBD6"}
    };
    public static bool Neutral(string mode){return mode=="System"||mode=="Slate"||mode=="Graphite"||mode=="Midnight";}
    public static IEnumerable<string> Roles{get{return tones.Keys;}}
    internal static bool ValidColour(string value){
        return value!=null&&value.Length==6&&value.All(Uri.IsHexDigit);
    }
    internal static Color Resolve(string mode,bool teal,string role,Dictionary<string,string> custom,bool dark){
        var t=tones[role];if(SystemParameters.HighContrast)return t.Contrast();
        string value;
        if(custom!=null&&custom.TryGetValue(role,out value)&&ValidColour(value))return Parse(value);
        if(Neutral(mode)&&presets.TryGetValue(role,out value))
            return Parse(value.Split(' ')[dark?2:mode=="Graphite"?1:0]);
        if(!Neutral(mode)&&teal&&role=="Accent")return Parse(dark?"90E2D1":"00655C");
        if(!Neutral(mode)&&teal&&role=="Selection")return Parse("16655E");
        return dark?t.Dark:mode=="Classic"?t.Classic:t.Light;
    }
    internal static bool DarkMode(string mode){return mode=="Midnight"||mode=="Dark"||(mode=="System"&&WindowsDark());}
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
        Mode=mode;Teal=teal&&!Neutral(mode);
        bool hc=SystemParameters.HighContrast,dark=DarkMode(mode);
        Dictionary<string,string> custom;Colours.TryGetValue(mode,out custom);
        foreach(var pair in tones)pair.Value.Source.Color=Resolve(mode,Teal,pair.Key,custom,dark);
        var app=Application.Current;
        app.Resources["MWLedgerScrollMode"]=hc?"System":"Slim";
        app.Resources["MWChromeFill"]=mode=="Classic"&&!hc&&(custom==null||custom.Count==0)?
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
        Colours=new Dictionary<string,Dictionary<string,string>>();
        var path=MainWindow.PreferenceFile("appearance-v1");
        if(File.Exists(path)){
            try{var p=new JavaScriptSerializer().Deserialize<Choice>(File.ReadAllText(path));
                if(p!=null&&Modes.Contains(p.Mode)){if(p.Colours!=null)Colours=p.Colours;Apply(p.Mode,p.Teal);return;}}
            catch(IOException){}catch(ArgumentException){}catch(InvalidOperationException){}
        }
        Apply("System",false);
    }
    public static void Save(string mode,bool teal,Dictionary<string,Dictionary<string,string>> colours){
        MainWindow.WritePreference(MainWindow.PreferenceFile("appearance-v1"),new Choice{Mode=mode,Teal=teal,Colours=colours});
        Colours=colours;
        Apply(mode,teal);
    }
 }
}
