using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    static readonly Dictionary<string,string> colourLabels=new Dictionary<string,string>{
        {"Accent","Highlights and links"},{"Navigation","Navigation bar"},{"NavInk","Navigation text"},
        {"Paper","Page background"},{"Chrome","Window background"},{"Ink","Main text"},{"Muted","Secondary text"},
        {"Line","Dividers and outlines"},{"SoftEdge","Subtle borders"},{"Header","Table header"},{"Stripe","Alternating rows"},
        {"Selection","Selected row"},{"SelectedInk","Selected text"},{"Editor","Active editor"},
        {"LedgerBand","Register and budget bands"},{"LedgerBandInk","Band text"},
        {"Highlight","Calculator selection"},{"HighlightInk","Calculator selection text"},
        {"ResultGain","Positive values"},{"Danger","Negative values and errors"},{"DangerPaper","Error background"},
        {"Warning","Warning text"},{"WarningPaper","Warning background"},{"ChartPlan","Planned amounts"},
        {"SliceBlue","Chart 1"},{"SliceOrange","Chart 2"},{"SliceGreen","Chart 3"},{"SliceViolet","Chart 4"},
        {"SlicePink","Chart 5"},{"SliceTeal","Chart 6"},{"SliceGold","Chart 7"},{"SliceIndigo","Chart 8"},{"SliceInk","Chart labels"}
    };
    void AppearanceForm(){
        var f=new EntryForm("Appearance","Changes are saved on this PC."){Width=542};
        var edits=Appearance.Colours.Where(k=>k.Value!=null).ToDictionary(k=>k.Key,k=>new Dictionary<string,string>(k.Value));
        var modes=Choice("AppearanceMode",Appearance.Modes,Appearance.Mode);
        var teal=new CheckBox{Name="TealAccent",Content="Teal accent",IsChecked=Appearance.Teal};
        f.Field("_Preset",modes);f.Field("A_ccent",teal);
        DesktopChrome.Help(modes,"System follows Windows. Slate and Graphite are light. Midnight is dark.");
        var sample=new Border{Padding=new Thickness(9),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(3)};
        f.Detail(sample);
        var roles=new ComboBox{Name="ColourRole",ItemsSource=colourLabels,DisplayMemberPath="Value",SelectedValuePath="Key",SelectedValue="Accent"};
        f.Field("Custom co_lour",roles);
        var entry=new TextBox{Name="ColourHex",Width=102,MaxLength=7,Padding=new Thickness(5,3,5,3),VerticalContentAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(entry,"Colour hex code");DesktopChrome.Help(entry,"Enter a six-digit RGB value, with or without #.");
        var swatch=new Border{Width=38,Margin=new Thickness(0,2,6,2),CornerRadius=new CornerRadius(2),BorderThickness=new Thickness(1),BorderBrush=Appearance.Get("Line")};
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        var field=new ContentControl{Content=line,HorizontalContentAlignment=HorizontalAlignment.Left};
        f.Field("_Value",field);line.Children.Add(swatch);line.Children.Add(entry);
        Func<string> key=()=>roles.SelectedItem==null?null:((KeyValuePair<string,string>)roles.SelectedItem).Key;
        Func<string> mode=()=>(string)modes.SelectedItem;
        Func<Dictionary<string,string>> custom=()=>{
            Dictionary<string,string> set;
            if(!edits.TryGetValue(mode(),out set))edits[mode()]=set=new Dictionary<string,string>();
            return set;
        };
        bool loading=false,valid=true;
        var status=CaptionText("","Muted",12);f.Detail(status);
        Action paint=()=>{
            bool dark=Appearance.DarkMode(mode());var overrides=custom();
            Func<string,Color> color=role=>Appearance.Resolve(mode(),teal.IsChecked==true,role,overrides,dark);
            Func<string,Brush> brush=role=>new SolidColorBrush(color(role));
            swatch.Background=brush(key());
            sample.Background=brush("Chrome");sample.BorderBrush=brush("SoftEdge");
            var sheet=new StackPanel();sample.Child=sheet;
            Action<string,string,string,string> row=(left,right,paper,ink)=>{
                var strip=new DockPanel{Background=brush(paper)};
                var a=CaptionText(left,"Ink",13,true);var b=CaptionText(right,"Ink",13,true);
                a.Margin=b.Margin=new Thickness(9,4,9,4);a.Foreground=b.Foreground=brush(ink);
                DockAt(strip,b,Dock.Right);strip.Children.Add(a);sheet.Children.Add(strip);
            };
            row("Home      Spending      Planning","Reports","Navigation","NavInk");
            row("Account","Balance","Header","Muted");
            row("Everyday",Core.Money(128000),"Paper","Accent");
            row("Savings",Core.Money(45000),"Selection","SelectedInk");
            row("Monthly surplus","+"+Core.Money(12500),"Stripe","ResultGain");
            var bars=new UniformGrid{Columns=8,Margin=new Thickness(1,6,1,0)};
            foreach(string role in colourLabels.Keys.Where(r=>r.StartsWith("Slice")&&r!="SliceInk")){
                var tile=new Border{Height=12,Background=brush(role),Margin=new Thickness(1,0,1,0),ToolTip=colourLabels[role]};
                tile.MouseLeftButtonDown+=(s,e)=>roles.SelectedValue=role;bars.Children.Add(tile);
            }
            sheet.Children.Add(bars);
            string weak=WeakContrast(color);
            status.Text=SystemParameters.HighContrast?"Windows high contrast is active.":!valid?"Enter six hex digits.":weak!=null?"Low contrast • "+weak:
                (overrides.Count==0?"Preset colours":overrides.Count+" custom "+(overrides.Count==1?"colour":"colours"));
            status.Foreground=Appearance.Get(!valid||weak!=null?"Warning":"Muted");
        };
        Action sync=()=>{
            if(loading||mode()==null||key()==null)return;
            loading=true;
            try{
                f.ShowField(teal,!Appearance.Neutral(mode()));
                var color=Appearance.Resolve(mode(),teal.IsChecked==true,key(),custom(),Appearance.DarkMode(mode()));
                entry.Text="#"+color.ToString(CultureInfo.InvariantCulture).Substring(3);
                valid=true;paint();
            }finally{loading=false;}
        };
        entry.TextChanged+=(s,e)=>{
            if(loading)return;
            string value=entry.Text.Trim().TrimStart('#').ToUpperInvariant();
            valid=Appearance.ValidColour(value);if(valid)custom()[key()]=value;
            paint();
        };
        var choose=Btn("Choose…",()=>{
            var c=((SolidColorBrush)swatch.Background).Color;
            using(var picker=new System.Windows.Forms.ColorDialog{FullOpen=true,Color=System.Drawing.Color.FromArgb(c.R,c.G,c.B)}){
                if(picker.ShowDialog()==System.Windows.Forms.DialogResult.OK)
                    entry.Text="#"+(picker.Color.ToArgb()&0xFFFFFF).ToString("X6");
            }
        });
        var clear=Btn("Reset",()=>{custom().Remove(key());sync();});
        DesktopChrome.Help(clear,"Restore this colour from the selected preset.");
        DesktopChrome.Help(choose,"Open the Windows colour picker.");
        line.Children.Add(choose);line.Children.Add(clear);
        roles.SelectionChanged+=(s,e)=>sync();modes.SelectionChanged+=(s,e)=>sync();
        teal.Checked+=(s,e)=>sync();teal.Unchecked+=(s,e)=>sync();
        var reset=f.ActionButton("Reset preset",()=>{custom().Clear();teal.IsChecked=false;sync();});
        DesktopChrome.Help(reset,"Reset all colours for this preset only. Cancel to undo.");
        sync();
        f.Finish("_Save",()=>{
            if(!valid)throw new Exception("Enter a six-digit colour or choose Reset.");
            if(!SystemParameters.HighContrast){
                string warning=WeakContrast(role=>Appearance.Resolve(mode(),teal.IsChecked==true,role,custom(),Appearance.DarkMode(mode())),1.6);
                if(warning!=null)throw new Exception("Increase contrast for "+warning+" or reset the preset.");
            }
            Appearance.Save(mode(),teal.IsChecked==true&&!Appearance.Neutral(mode()),edits);
            return ()=>graph.InvalidateVisual();
        });
        f.ScrollFields(Math.Max(280,SystemParameters.WorkArea.Height-92),270);Present(f);
    }
    static string WeakContrast(Func<string,Color> colour,double minimum=4.5){
        foreach(var pair in new[]{"Ink Paper","Ink Chrome","Muted Paper","Muted Header","NavInk Navigation","SelectedInk Selection",
            "LedgerBandInk LedgerBand","Accent Paper","HighlightInk Highlight","ResultGain Stripe","Danger DangerPaper","Warning WarningPaper"}){
            var parts=pair.Split(' ');double a=RelativeLight(colour(parts[0])),b=RelativeLight(colour(parts[1]));
            if((Math.Max(a,b)+.05)/(Math.Min(a,b)+.05)<minimum)return colourLabels[parts[0]]+" / "+colourLabels[parts[1]];
        }
        return null;
    }
    static double RelativeLight(Color c){
        Func<byte,double> channel=b=>{double n=b/255d;return n<=0.04045?n/12.92:Math.Pow((n+.055)/1.055,2.4);};
        return .2126*channel(c.R)+.7152*channel(c.G)+.0722*channel(c.B);
    }
 }
}
