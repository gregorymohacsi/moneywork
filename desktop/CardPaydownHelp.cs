using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    static Window CardHelpWindow(Window owner){return OfflineHelp(owner,"Credit card payoff help","CardPayoffHelp");}
    static Window OfflineHelp(Window owner,string title,string resource){
        var w=new Window{Title=title,Width=580,Height=Math.Min(670,SystemParameters.WorkArea.Height),
            MinWidth=340,MinHeight=290,Background=Appearance.Get("Paper"),Foreground=Appearance.Get("Ink"),
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        DesktopType.WindowText(w);
        if(owner!=null&&owner.IsLoaded)w.Owner=owner;
        var root=new DockPanel();w.Content=root;
        var close=new Button{Content="_Close",IsCancel=true,HorizontalAlignment=HorizontalAlignment.Right,
            Margin=new Thickness(12),Padding=new Thickness(14,4,14,4)};
        close.Click+=(s,e)=>w.Close();DockAt(root,close,Dock.Bottom);
        var content=new StackPanel{Margin=new Thickness(22,5,22,10)};
        using(var reader=new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream("Moneywork."+resource+".txt"))){
            string line;
            while((line=reader.ReadLine())!=null){
                if(line.Length==0)continue;
                bool section=line.StartsWith("# ");
                var t=CaptionText(section?line.Substring(2):line,section?"Accent":"Ink",section?17:14,section);
                t.Margin=new Thickness(0,section?14:6,0,1);content.Children.Add(t);
            }
        }
        root.Children.Add(new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        return w;
    }
    static void CardHelp(Window owner){
        CardHelpWindow(owner).ShowDialog();
    }
    sealed partial class CardWizard {
        void InstallHelp(DockPanel footer){
            var help=Button("_Help",()=>CardHelp(Window));
            DesktopChrome.Help(help,"Card settings, interest calculations and assumptions (F1)");
            help.Margin=new Thickness(0,2,10,2);DockAt(footer,help,Dock.Left);
            Window.PreviewKeyDown+=(s,e)=>{
                if(e.Key!=Key.F1||Keyboard.Modifiers!=ModifierKeys.None)return;
                e.Handled=true;if(!e.IsRepeat)CardHelp(Window);
            };
        }
    }
 }
}
