using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 static partial class Core {
    internal static string Unit { get; private set; }
    internal static CultureInfo MoneyCulture { get; private set; }
    internal static string Symbol { get { return MoneyCulture.NumberFormat.CurrencySymbol; } }
    internal static bool IsNZ { get { return Unit=="NZD"; } }
    internal static string[] WorkdayOptions {
        get { return IsNZ ? new[]{"Scheduled dates","NZ prior workday","NZ next workday"} : new[]{"Scheduled dates"}; }
    }
    static Core(){UseUnit("NZD");}
    internal static void UseUnit(string unit,FileFormats formats=null){
        var f=formats??FileFormats.Legacy();
        MoneyCulture=f.Culture(unit);
        Formats=f;
        Unit=unit;
    }
 }

 partial class App {
    internal static Window CurrencyWindow(Action<string,FileFormats> select,bool edit=false){
        var dialog=new Window{Title=edit?"Regional settings":"New money file   ·   Step 1",Width=510,
            SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink")};
        var owner=Application.Current.MainWindow;
        if(owner!=null && owner.IsVisible)dialog.Owner=owner;
        else dialog.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var body=new StackPanel();
        dialog.Content=new Border{Background=dialog.Background,Padding=new Thickness(20,16,20,16),Child=body};
        body.Children.Add(new TextBlock{Text=edit?"Regional settings":"Currency and region",Style=DesktopType.Role("MWTitle")});
        body.Children.Add(new TextBlock{Text=edit?"These choices apply to this file. Saving reopens the workspace.":
            "First, choose how this file handles money and dates. Next, save it and add your first account.",
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,12)});
        Func<string,string,string[],ComboBox> field=(name,label,values)=>{
            var line=new DockPanel{Margin=new Thickness(0,3,0,3)};
            var box=new ComboBox{Name=name,ItemsSource=values,Padding=new Thickness(7,5,7,5)};
            System.Windows.Automation.AutomationProperties.SetName(box,label);
            line.Children.Add(new TextBlock{Text=label,Width=138,VerticalAlignment=VerticalAlignment.Center});
            line.Children.Add(box);body.Children.Add(line);return box;
        };
        var units=new[]{"NZD","AUD","CAD","EUR","GBP","USD"};
        var picker=field("FileCurrency","Currency",new[]{"NZD   New Zealand dollar ($)","AUD   Australian dollar ($)",
            "CAD   Canadian dollar ($)","EUR   Euro (€)","GBP   British pound (£)","USD   US dollar ($)"});
        var dates=field("FileDates","Date format",new[]{"YYYY-MM-DD   ·   2027-03-24","DD/MM/YYYY   ·   24/03/2027","MM/DD/YYYY   ·   03/24/2027"});
        var numbers=field("FileNumbers","Number format",new[]{"1,234.56   ·   Decimal point","1.234,56   ·   Decimal comma"});
        var week=field("FileWeek","Week starts on",new[]{"Monday","Sunday"});
        string currency="";
        try{currency=RegionInfo.CurrentRegion.ISOCurrencySymbol;}catch(ArgumentException){}
        picker.SelectedIndex=Array.IndexOf(units,edit?Core.Unit:currency);
        picker.IsEnabled=!edit;
        var os=CultureInfo.CurrentCulture;
        string pattern=os.DateTimeFormat.ShortDatePattern.TrimStart();
        var defaults=edit?Core.Formats:new FileFormats{
            dates=pattern.StartsWith("M")?"mdy":pattern.StartsWith("d")?"dmy":"iso",
            numbers=os.NumberFormat.NumberDecimalSeparator==","?"comma":"dot",
            week=os.DateTimeFormat.FirstDayOfWeek==DayOfWeek.Sunday?"sun":"mon"};
        var orders=new[]{"iso","dmy","mdy"};
        dates.SelectedIndex=Array.IndexOf(orders,defaults.dates);
        numbers.SelectedIndex=defaults.numbers=="comma"?1:0;
        week.SelectedIndex=defaults.week=="sun"?1:0;
        Func<FileFormats> formats=()=>new FileFormats{dates=orders[dates.SelectedIndex],
            numbers=numbers.SelectedIndex==1?"comma":"dot",week=week.SelectedIndex==1?"sun":"mon"};
        var preview=new TextBlock{FontWeight=FontWeights.SemiBold,Foreground=Appearance.Get("Accent"),TextWrapping=TextWrapping.Wrap};
        body.Children.Add(new Border{Child=preview,Background=Appearance.Get("Paper"),Padding=new Thickness(10),Margin=new Thickness(0,12,0,10)});
        body.Children.Add(new TextBlock{Text="One currency per file. It stays fixed and amounts are never converted. You can change the other choices in View → Regional settings.",
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,15)});
        var bar=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var next=new Button{Content=edit?"_Save":"_Continue",IsDefault=true,MinWidth=100,Padding=new Thickness(8,5,8,5)};
        var cancel=new Button{Content="Cancel",IsCancel=true,MinWidth=84,Margin=new Thickness(8,0,0,0)};
        Action update=()=>{
            next.IsEnabled=picker.SelectedIndex>=0;
            if(!next.IsEnabled){preview.Text="Select a supported currency to continue.";return;}
            string unit=units[picker.SelectedIndex];var f=formats();var culture=f.Culture(unit);
            preview.Text=unit+"   "+1234.56m.ToString("C2",culture)+"     ·     "+new DateTime(2027,3,24).ToString("d",culture)+"     ·     "+f.FirstDay+" start";
        };
        foreach(var box in new[]{picker,dates,numbers,week})box.SelectionChanged+=(s,e)=>update();
        update();
        next.Click+=(s,e)=>{if(next.IsEnabled){select(units[picker.SelectedIndex],formats());dialog.Close();}};
        bar.Children.Add(next);bar.Children.Add(cancel);body.Children.Add(bar);
        return dialog;
    }
 }
}
