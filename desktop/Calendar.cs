using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    readonly ScrollViewer calendarScroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false};

    UIElement Planning(){
        var shell=new DockPanel{Margin=new Thickness(8,3,8,3)};
        ScrollViewer.SetHorizontalScrollBarVisibility(calendarScroll,ScrollBarVisibility.Auto);
        calendar.MinWidth=7*117;
        calendarScroll.PreviewMouseWheel+=CalendarWheel;
        calendarScroll.ToolTip="Ctrl + wheel changes the date range. Shift + wheel or Page Up / Down moves by one period.";
        // Let the grid divide the viewport equally even with long payee names.
        calendar.SetBinding(FrameworkElement.WidthProperty,new System.Windows.Data.Binding("ViewportWidth"){Source=calendarScroll});
        var bar=new WrapPanel();DesktopChrome.Band(bar);
        var monthNav=new StackPanel{Orientation=Orientation.Horizontal};
        calendarMonth=MonthNavigation(monthNav,true);
        bar.Children.Add(monthNav);bar.Children.Add(DesktopChrome.Divider());
        var account=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        account.Children.Add(forecastAccount);
        AutomationProperties.SetName(forecastAccount,"Calendar account");
        bar.Children.Add(account);
        dayMode=Choice("CalendarFocus",new[]{"All days","Actuals","Forecast"},"All days");
        dayMode.Width=106;dayMode.Margin=new Thickness(6,1,6,1);
        dayMode.ToolTip="Focus the calendar grid on posted or forecast days. The chart keeps the selected dates.";
        dayMode.SelectionChanged+=(s,e)=>Safe(RefreshForecast);
        bar.Children.Add(dayMode);
        calendarContext.Foreground=Appearance.Get("Muted");calendarContext.TextWrapping=TextWrapping.Wrap;
        calendarContext.VerticalAlignment=VerticalAlignment.Center;
        calendarContext.Margin=new Thickness(9,0,0,0);
        bar.Children.Add(calendarContext);
        var notice=CaptionText("","Warning",12,true);
        notice.Margin=new Thickness(12,0,0,0);bar.Children.Add(notice);calendarNotice=notice;
        DockPanel.SetDock(bar,Dock.Top);shell.Children.Add(bar);
        forecastAccount.SelectionChanged+=(s,e)=>{
            if(forecastAccount.SelectedItem!=null&&list.SelectedItem!=forecastAccount.SelectedItem)
                list.SelectedItem=forecastAccount.SelectedItem;
        };
        budgetCalendar.Checked+=(s,e)=>Safe(RefreshForecast);
        budgetCalendar.Unchecked+=(s,e)=>Safe(RefreshForecast);
        variants.SelectionChanged+=(s,e)=>{if(!loadingVariants&&CurrentVariant!=null)Safe(RefreshForecast);};

        var summary=new StackPanel();
        forecastSummary.TextWrapping=TextWrapping.Wrap;
        forecastSummary.Margin=new Thickness(4,4,4,2);
        summary.Children.Add(forecastSummary);
        CalendarTools(summary,shell);
        DockPanel.SetDock(summary,Dock.Bottom);shell.Children.Add(summary);
        calendarScroll.Content=calendar;
        shell.Children.Add(calendarScroll);
        return shell;
    }

    void ShiftMonth(int offset){
        if(SharedDates){StepDates(offset);return;}
        if(budgetCalendar.IsChecked==true){
            var target=MonthDate(budgetMonth.Text).AddMonths(offset);
            ApplyDates("",Iso(target),Iso(target.AddMonths(1).AddDays(-1)));
            return;
        }
        var anchor=DateTime.ParseExact(start.Text,"yyyy-MM-dd",CultureInfo.InvariantCulture);
        if(forecastAnchor!=start.Text){viewMonth=anchor;forecastAnchor=start.Text;}
        var next=(viewMonth??anchor).AddMonths(offset);
        if(next<anchor||next>=anchor.AddYears(10))return;
        viewMonth=next;RefreshForecast();
    }

    void RefreshForecast(){
        if(updatingView)return;
        calendarNotice.Text="";
        calendarNotice.Visibility=Visibility.Collapsed;
        if(Selected==null){
            if(calendarMonth!=null){calendarMonth.Content="Choose month";calendarMonth.IsEnabled=false;}
            baseDays=scenarioDays=new object[0];
            calendar.Children.Clear();calendarContext.Text="";
            ClearCalendar("Add or select an account to view its daily closing balances.");
            return;
        }
        if(budgetCalendar.IsChecked==true){
            limit=ParseCents(cashBuffer.Text);
            ReadCalendar(DateTime.ParseExact(BudgetFirst(),"yyyy-MM-dd",CultureInfo.InvariantCulture),true);
            return;
        }
        DateTime anchor=DateTime.ParseExact(start.Text,"yyyy-MM-dd",CultureInfo.InvariantCulture);
        if(anchor.Day!=1)throw new Exception("Enter the first day of the forecast month.");
        if(forecastAnchor!=start.Text){viewMonth=anchor;forecastAnchor=start.Text;}
        DateTime month=viewMonth??anchor;
        limit=ParseCents(buffer.Text);
        ReadCalendar(month,false);
    }

    void ClearCalendar(string message){
        forecastSummary.Foreground=Appearance.Get("Warning");forecastSummary.Text=message;explanation.Text="";
        StopCalendarWheel();ClearPaymentPreview();
        PreviewDay(-1);markedDays.Clear();calendarRanges=null;calendarPostings=new object[0];
        graph.Clear();ShowSpan(false,0,0);graph.ContextMenu=null;selectedDate=null;selectedCell=null;
        AutomationProperties.SetHelpText(graph,message);AutomationProperties.SetItemStatus(graph,"");
    }

    object[] paintedDays;
    string gridStyle;
    static bool SameDay(object prior,object current){
        var a=Core.Dict(prior);var b=Core.Dict(current);
        if(!Equals(a["date"],b["date"])||!Equals(a["balance"],b["balance"]))return false;
        var x=Core.Arr(a["events"]);var y=Core.Arr(b["events"]);
        if(x.Length!=y.Length)return false;
        for(int j=0;j<x.Length;j++){
            var before=Core.Dict(x[j]);var after=Core.Dict(y[j]);
            if(!Equals(before["name"],after["name"])||!Equals(before["cents"],after["cents"]))return false;
        }
        return true;
    }
    void PaintCalendar(DateTime month){
        calendarMonth.IsEnabled=true;
        string caption=month.ToString("MMMM yyyy");
        if(SharedDates){
            var a=BudgetDate(registerScope.From);var b=BudgetDate(registerScope.Through);
            caption=a.Day==1&&b==a.AddMonths(1).AddDays(-1)?a.ToString("MMMM yyyy"):
                a==b?a.ToString("d MMM yyyy"):a.ToString(a.Year==b.Year?"d MMM":"d MMM yyyy")+" – "+b.ToString("d MMM yyyy");
        }
        calendarMonth.Content=caption+"  ▾";
        calendarContext.Text=(budgetCalendar.IsChecked==true?"Through "+OverviewDate(calendarCutoff,"d MMM yyyy"):"Manual opening "+opening.Text)+
            (CurrentVariant==null||CurrentVariant.Id==0?"":"    ·    "+CurrentVariant.Name);
        calendarContext.ToolTip="Buffer "+Core.Money(limit)+" · "+(CurrentVariant==null?"Baseline":CurrentVariant.Name);
        StopCalendarWheel();ClearPaymentPreview();PreviewDay(-1);
        var style=String.Join("|",Selected.Id,dayMode.SelectedIndex,calendarCutoff,limit,SharedDates,Appearance.Revision);
        var postings=calendarPostings.Select(Core.Dict).ToLookup(row=>(string)row["date"]);
        // Retain controls and keyboard focus where the day has not changed.
        // Context menus always follow this read's authoritative posting IDs.
        if(gridStyle==style&&paintedDays!=null&&scenarioDays.Length>0&&markedDays.Count==scenarioDays.Length&&
           paintedDays.Length==scenarioDays.Length&&Equals(Core.Dict(paintedDays[0])["date"],Core.Dict(scenarioDays[0])["date"])){
            for(int i=0;i<scenarioDays.Length;i++){
                var day=Core.Dict(scenarioDays[i]);
                if(!SameDay(paintedDays[i],scenarioDays[i])){
                    var prior=markedDays[i].Cell;bool focused=prior.IsKeyboardFocusWithin;
                    var cell=DayCell(i,BudgetDate(day["date"]).Day,day);
                    Grid.SetRow(cell,Grid.GetRow(prior));Grid.SetColumn(cell,Grid.GetColumn(prior));
                    int pos=calendar.Children.IndexOf(prior);calendar.Children.RemoveAt(pos);
                    markedDays[i]=new MarkedDay(cell);calendar.Children.Insert(pos,cell);
                    if(focused)cell.Focus();
                }
                markedDays[i].Cell.ContextMenu=PostedItemsMenu(postings[(string)day["date"]]);
            }
            paintedDays=scenarioDays;UpdateChartSelection();return;
        }
        gridStyle=style;paintedDays=scenarioDays;markedDays.Clear();
        calendar.Children.Clear();calendar.RowDefinitions.Clear();calendar.ColumnDefinitions.Clear();
        if(scenarioDays.Length==0){ClearCalendar("No balance for this month. Check the account opening date.");return;}
        calendar.RowDefinitions.Add(new RowDefinition{Height=new GridLength(24)});
        var firstDay=BudgetDate(Core.Dict(scenarioDays[0])["date"]);
        bool rolling=SharedDates&&scenarioDays.Length<=31&&
            !(firstDay.Day==1&&scenarioDays.Length==DateTime.DaysInMonth(firstDay.Year,firstDay.Month));
        int startColumn=rolling?(int)firstDay.DayOfWeek:(int)Core.Formats.FirstDay;
        var names=Enumerable.Range(0,7).Select(i=>new[]{"Sun","Mon","Tue","Wed","Thu","Fri","Sat"}[(i+startColumn)%7]).ToArray();
        for(int i=0;i<7;i++){
            calendar.ColumnDefinitions.Add(new ColumnDefinition());
            var label=Label(names[i],DesktopType.Helper);label.FontWeight=FontWeights.SemiBold;label.Foreground=Appearance.Get("Muted");
            Grid.SetColumn(label,i);calendar.Children.Add(label);
        }
        int offset=rolling?0:Core.WeekIndex(firstDay);
        int rowCount=(offset+scenarioDays.Length+6)/7;
        for(int i=0;i<rowCount;i++)calendar.RowDefinitions.Add(new RowDefinition{MinHeight=46});
        for(int i=0;i<scenarioDays.Length;i++){
            var day=Core.Dict(scenarioDays[i]);
            var cell=DayCell(i,BudgetDate(day["date"]).Day,day);
            Grid.SetColumn(cell,(offset+i)%7);Grid.SetRow(cell,1+(offset+i)/7);
            markedDays.Add(new MarkedDay(cell));calendar.Children.Add(cell);
            cell.ContextMenu=PostedItemsMenu(postings[(string)day["date"]]);
        }
        UpdateChartSelection();
    }

    static string EventDescription(object item){
        var e=Core.Dict(item);
        return e["name"]+" "+Core.Money(e["cents"]);
    }

    Button DayCell(int index,int date,Dictionary<string,object> day){
        long bal=Core.Num(day["balance"]);
        string risk=CashRisk(bal);
        bool future=FutureDay(day);
        bool muted=dayMode.SelectedIndex==(future?1:2);
        var events=Core.Arr(day["events"]).Select(EventDescription).ToArray();
        var cell=new StackPanel{Margin=new Thickness(5,2,5,1)};
        var line=new DockPanel();
        line.Children.Add(new TextBlock{Text=(date==1&&index!=0?BudgetDate(day["date"]).ToString("d MMM"):date.ToString())+(risk==""?"":" !"),FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,3,0)});
        line.Children.Add(new TextBlock{Text=Core.Money(bal),TextAlignment=TextAlignment.Right,TextTrimming=TextTrimming.CharacterEllipsis,
            FontWeight=FontWeights.SemiBold,Foreground=bal<0?Appearance.Get("Danger"):bal<limit?Appearance.Get("Warning"):primary});
        cell.Children.Add(line);
        int visible=SharedDates&&scenarioDays.Length<=14?10:1;
        if(events.Length>0&&events.Length<=visible){
          foreach(var item in Core.Arr(day["events"]).Select(Core.Dict)){
            // Reserve the signed amount first. Ellipsise the payee, never the cents.
            var detail=new DockPanel{Tag=item};
            var amount=new TextBlock{Text=Core.Money(item["cents"]),FontSize=DesktopType.Helper,Margin=new Thickness(3,0,0,0)};
            amount.Foreground=Appearance.Get(Core.Num(item["cents"])<0?"Danger":"SliceGreen");
            DockPanel.SetDock(amount,Dock.Right);
            detail.Children.Add(amount);
            string name=(string)item["name"];
            if(name.StartsWith("Estimated net pay · "))name="Est. net pay";
            bool roomy=SharedDates&&scenarioDays.Length<=14;
            detail.Margin=new Thickness(0,roomy?4:0,0,0);
            detail.Children.Add(new TextBlock{Text=name,FontSize=DesktopType.Helper,
                TextWrapping=roomy?TextWrapping.Wrap:TextWrapping.NoWrap,MaxHeight=roomy?34:18,
                TextTrimming=TextTrimming.CharacterEllipsis});
            cell.Children.Add(detail);
          }
        }else if(events.Length>1){
            var changes=Core.Arr(day["events"]).Select(x=>Core.Num(Core.Dict(x)["cents"])).ToArray();
            var details=new WrapPanel();
            int income=changes.Count(x=>x>0),expenses=changes.Count(x=>x<0);
            if(income>0)details.Children.Add(CaptionText("+"+income+" in   ","SliceGreen",12,true));
            if(expenses>0)details.Children.Add(CaptionText("−"+expenses+" out","Danger",12,true));
            cell.Children.Add(details);
        }
        var b=new Button{Content=cell,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            VerticalContentAlignment=VerticalAlignment.Stretch,Padding=new Thickness(0),BorderBrush=border,
            Background=risk!=""?Appearance.Get("WarningPaper"):Appearance.Get(future?"Stripe":"Paper")};
        if(muted){
            b.Content=CaptionText("  "+date+"   "+(future?"Forecast":"Posted"),"Muted",12);
            b.Background=Appearance.Get("Chrome");
        }else if(future)EnableDatePreview(b,index);
        string description=day["date"]+" closing "+Core.Money(bal)+(risk.Length>0?", "+risk:"");
        if(events.Length>0)description+="\n"+String.Join("\n",events);
        bool movable=future&&!muted&&Core.Arr(day["events"]).Any(x=>Core.Num(Core.Dict(x)["cents"])<0);
        string drag=movable?"Drag a payment to preview another date.":"";
        b.ToolTip=movable?description+"\n"+drag:description;
        AutomationProperties.SetName(b,description);
        AutomationProperties.SetHelpText(b,"Arrows move by day or week. Shift+arrows or Shift+click select dates. Esc clears. "+drag);
        b.Tag=index;
        b.Click+=(s,e)=>graph.Choose(index,(Keyboard.Modifiers&ModifierKeys.Shift)!=0);
        b.PreviewKeyDown+=(s,e)=>{if(CalendarKey(index,e.Key,Keyboard.Modifiers))e.Handled=true;};
        return b;
    }

    bool CalendarKey(int index,Key key,ModifierKeys mods){
        if(mods==ModifierKeys.None&&(key==Key.PageUp||key==Key.PageDown)){
            Safe(()=>{ShiftMonth(key==Key.PageUp?-1:1);if(selectedCell!=null)selectedCell.Focus();});return true;
        }
        if(key==Key.Escape||key==Key.Z||key==Key.D0||key==Key.NumPad0)return graph.Navigate(key,mods);
        if(mods!=ModifierKeys.None&&mods!=ModifierKeys.Shift)return false;
        int delta=key==Key.Left?-1:key==Key.Right?1:key==Key.Up?-7:key==Key.Down?7:0;
        if(delta==0)return false;
        if(index+delta>=0&&index+delta<scenarioDays.Length){
            graph.Choose(index+delta,mods==ModifierKeys.Shift);selectedCell.Focus();
        }
        return true;
    }

    string CashRisk(long close){return close<0?"Negative closing balance":close<limit?"Below cash buffer":"";}

    void Explain(Dictionary<string,object> d){
        long close=Core.Num(d["balance"]);
        var events=Core.Arr(d["events"]);
        long previous=close-events.Sum(o=>Core.Num(Core.Dict(o)["cents"]));
        bool recorded=String.CompareOrdinal((string)d["date"],calendarCutoff)<=0;
        string state=budgetCalendar.IsChecked!=true?"Manual forecast":
            recorded?(events.Length==0?"Posted balance carried forward":"Recorded"):"Projected";
        explanation.Text=d["date"]+"    ·    "+state+"    ·    Opening "+Core.Money(previous)+"    ·    Closing "+Core.Money(close)+
            (CashRisk(close)==""?"":"    ·    "+CashRisk(close))+"\n"+
            (events.Length==0?"No movements on this day":String.Join("    ·    ",events.Select(EventDescription)));
        var host=explanation.Parent as ScrollViewer;
        if(host!=null)host.ScrollToTop();
    }
 }
}
