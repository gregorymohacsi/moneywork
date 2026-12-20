using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Moneywork {
 partial class MainWindow {
    DispatcherTimer calendarWheel;
    int wheelTicks,wheelRemainder,wheelIndex;
    bool changingExtent;
    void StopCalendarWheel(){
        if(calendarWheel!=null)calendarWheel.Stop();
        wheelTicks=wheelRemainder=0;
    }
    void CalendarWheel(object sender,MouseWheelEventArgs e){
        var mods=Keyboard.Modifiers;
        if(mods!=ModifierKeys.Control&&mods!=ModifierKeys.Shift||draggedDay>=0||
            budgetCalendar.IsChecked!=true||markedDays.Count==0)return;
        if(calendarWheel==null){
            calendarWheel=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(44)};
            calendarWheel.Tick+=(o,args)=>{
                int ticks=wheelTicks;bool zoom=changingExtent;int index=wheelIndex;
                StopCalendarWheel();
                if(tabs.SelectedIndex!=2||ticks==0||index>=markedDays.Count||draggedDay>=0)return;
                Safe(()=>{if(zoom)ZoomCalendar(index,ticks);else ShiftMonth(-ticks);});
            };
        }
        if(changingExtent!=(mods==ModifierKeys.Control))StopCalendarWheel();
        changingExtent=mods==ModifierKeys.Control;
        wheelIndex=Math.Max(0,graph.SelectedIndex);
        var node=e.OriginalSource as DependencyObject;
        while(node is Visual&&node!=calendarScroll){
            var cell=node as Button;
            if(cell!=null&&cell.Tag is int){wheelIndex=(int)cell.Tag;break;}
            node=VisualTreeHelper.GetParent(node);
        }
        e.Handled=true;
        wheelRemainder+=e.Delta;
        wheelTicks=Math.Max(-4,Math.Min(4,wheelTicks+wheelRemainder/120));
        wheelRemainder%=120;
        if(wheelTicks!=0&&!calendarWheel.IsEnabled)calendarWheel.Start();
    }
    void ZoomCalendar(int index,int ticks){
        if(index<0||index>=scenarioDays.Length||ticks==0)return;
        var date=BudgetDate(Core.Dict(scenarioDays[index])["date"]);
        // The ledger may begin inside the chosen period. Zoom the requested
        // extent, even when there are fewer daily closes than selected dates.
        int period=SharedDates?(BudgetDate(registerScope.Through)-BudgetDate(registerScope.From)).Days+1:
            DateTime.DaysInMonth(date.Year,date.Month);
        int days=period;
        for(int i=0;i<Math.Abs(ticks);i++){
            if(ticks>0)days=days>90?90:days>31?31:days>14?14:Math.Min(days,7);
            else days=days<7?7:days<14?14:days<28?31:days<90?90:days<365?365:days;
        }
        if(days==period)return;
        var first=days==31?new DateTime(date.Year,date.Month,1):date.AddDays(-(days-1)/2);
        var last=days==31?first.AddMonths(1).AddDays(-1):first.AddDays(days-1);
        selectedDate=Iso(date);
        ApplyDates("",Iso(first),Iso(last));
    }
 }
}
