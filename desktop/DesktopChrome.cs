using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 // Keep native button focus, keyboard activation and high-contrast brushes.
 // Segoe MDL2 Assets ships with Windows 10 and 11. No image or emoji fonts.
 static class DesktopChrome {
    public const string Settings="\uE713",Inbox="\uE715",Info="\uE946",Forward="\uE76C";
    public const string Back="\uE76B",Filter="\uE71C",Refresh="\uE72C",Chart="\uE9D2",History="\uE81C",
        Calendar="\uE787",Open="\uE8A7",Close="\uE711",Add="\uE710",Edit="\uE70F",Bell="\uEA8F",Reset="\uE777";
    public static DockPanel Bar(bool fill=true){
        var bar=new DockPanel{LastChildFill=fill};Band(bar);return bar;
    }
    public static void Band(Panel bar){
        bar.Background=Appearance.Get("Header");bar.MinHeight=31;bar.Margin=new Thickness(0,0,0,4);
    }
    public static Border Divider(){
        return new Border{Width=1,Height=18,Background=Appearance.Get("Line"),Margin=new Thickness(6,0,6,0),VerticalAlignment=VerticalAlignment.Center};
    }
    static void Compact(Button b){
        b.Background=Brushes.Transparent;b.BorderThickness=new Thickness(0);b.MinHeight=27;
        b.Padding=new Thickness(6,2,6,2);b.Margin=new Thickness(1);b.VerticalAlignment=VerticalAlignment.Center;
        ToolTipService.SetShowOnDisabled(b,true);
    }
    public static Button Tool(Button b,string glyph,string hint=null){
        Compact(b);b.Resources["MWToolGlyph"]=glyph;b.Style=DesktopType.Role("MWCommand");
        if(hint!=null){b.ToolTip=hint;AutomationProperties.SetHelpText(b,hint);}
        return b;
    }
    public static void Active(Button b,bool active){
        b.Background=active?Appearance.Get("Selection"):Brushes.Transparent;
        b.Foreground=Appearance.Get(active?"SelectedInk":"Ink");
        b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
    }
    public static TextBlock Symbol(string glyph,double size=16){
        return new TextBlock{Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=size,
            VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
    }
    public static void Icon(Button button,string glyph,string hint,long count=0){
        Compact(button);var content=new StackPanel{Orientation=Orientation.Horizontal};
        content.Children.Add(Symbol(glyph));
        if(count>0){
            var badge=new TextBlock{Text=count.ToString(),FontSize=DesktopType.Helper,FontWeight=FontWeights.SemiBold,
                Foreground=Appearance.Get("SelectedInk"),TextAlignment=TextAlignment.Center};
            content.Children.Add(new Border{Child=badge,Background=Appearance.Get("Selection"),CornerRadius=new CornerRadius(3),
                Margin=new Thickness(4,0,0,0),Padding=new Thickness(4,0,4,1),MinWidth=18,VerticalAlignment=VerticalAlignment.Center});
        }
        button.Content=content;button.Foreground=Appearance.Get("Ink");button.MinWidth=29;
        button.HorizontalContentAlignment=HorizontalAlignment.Center;
        button.VerticalContentAlignment=VerticalAlignment.Center;button.Cursor=Cursors.Hand;
        button.Padding=new Thickness(5,3,5,3);button.Margin=new Thickness(1,0,2,0);
        button.ToolTip=hint;AutomationProperties.SetName(button,hint);
        ToolTipService.SetShowOnDisabled(button,true);
    }
    public static TextBlock Section(string title){
        return DesktopType.Text("MWSection",title);
    }
    public static void Help(FrameworkElement control,string detail){
        control.ToolTip=detail;
        AutomationProperties.SetHelpText(control,detail);
    }
    // A search field with a visual hint that never becomes part of the query.
    public static Grid FindBox(TextBox input,string hint,int width){
        var grid=new Grid{Width=width,Margin=new Thickness(3,2,4,2),VerticalAlignment=VerticalAlignment.Center};
        input.Padding=new Thickness(28,3,6,3);input.VerticalContentAlignment=VerticalAlignment.Center;
        AutomationProperties.SetName(input,hint);
        grid.Children.Add(input);
        var icon=Symbol("\uE721",13);icon.IsHitTestVisible=false;icon.Foreground=Appearance.Get("Muted");
        icon.HorizontalAlignment=HorizontalAlignment.Left;icon.Margin=new Thickness(8,0,0,0);grid.Children.Add(icon);
        var label=new TextBlock{Text=hint,Margin=new Thickness(30,0,4,0),IsHitTestVisible=false,
            VerticalAlignment=VerticalAlignment.Center,Foreground=Appearance.Get("Muted")};
        grid.Children.Add(label);
        input.TextChanged+=(s,e)=>label.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        return grid;
    }
 }
}
