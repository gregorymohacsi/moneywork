using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Moneywork {
 // One scale for native controls, content templates and custom-drawn charts.
 // Read Windows' message font at startup, retaining the desktop's 13 DIP floor.
 static class DesktopType {
    public static readonly FontFamily Family=SystemFonts.MessageFontFamily;
    public static readonly double Body=Math.Max(13,SystemFonts.MessageFontSize);
    public static readonly double Helper=Body-1, Pane=Body+2, Figure=Body+5, Title=Body+7;
    public static readonly double Row=Math.Max(24,Math.Ceiling(Body*Family.LineSpacing)+5);
    public static readonly double AnnualLine=Math.Max(15.5,Body*15.5/13);
    public static readonly Typeface Regular=new Typeface(Family,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
    public static readonly Typeface Strong=new Typeface(Family,FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);

    public static void Install(ResourceDictionary resources){
        resources["MWFamily"]=Family;resources["MWBodySize"]=Body;
        resources["MWHelperSize"]=Helper;resources["MWPaneSize"]=Pane;
        resources["MWAnnualLine"]=AnnualLine;
        resources["MWFigureSize"]=Figure;resources["MWTitleSize"]=Title;
    }

    // Window subclasses don't inherit the implicit style for Window.
    public static void WindowText(Window window){
        window.FontFamily=Family;window.FontSize=Body;
        Typography.SetNumeralAlignment(window,FontNumeralAlignment.Tabular);
    }

    public static Style Role(string name){return (Style)Application.Current.FindResource(name);}
    public static TextBlock Text(string role,string value=""){
        return new TextBlock{Style=Role(role),Text=value};
    }
 }
}
