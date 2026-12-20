using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Web.Script.Serialization;

namespace Moneywork {
 partial class MainWindow {
    void ExerciseRange(string folder){
        var root=(FrameworkElement)Content;
        var snapshot=Digest();
        Action<string,int,int,int> shot=(name,width,height,dpi)=>
            RenderElement(root,Path.Combine(folder,name+".png"),width,height,dpi);
        Action<int,int,bool> drag=(a,b,shift)=>{
            graph.PointerDown(graph.X(a-1),shift);graph.PointerMove(graph.X(b-1));
            graph.PointerUp(graph.X(b-1));root.UpdateLayout();
        };
        Action<int,bool> click=(d,shift)=>drag(d,d,shift);
        Func<string[]> cells=()=>rangeTable.Children.OfType<TextBlock>().Select(t=>t.Text).ToArray();
        ChooseDay(IsoDay(16));
        // Render once after the appearance sweep restored the user's palette.
        shot("121-calendar-selected",1180,760,96);
        var committed=graph.ContextMenu;var proof=explanation.Text;
        var selected=selectedCell;int builds=graph.SceneBuilds;
        double offset=calendarScroll.VerticalOffset;
        graph.PointerMove(graph.X(19));
        shot("121-calendar-preview",1180,760,96);
        Check(graph.PreviewIndex==19&&markedDays[19].Hovering&&selectedCell==selected&&graph.SelectedIndex==15&&
            graph.ContextMenu==committed&&committed!=null&&explanation.Text==proof&&calendarScroll.VerticalOffset==offset&&
            hoverDetail.Text.Contains("2027-01-20")&&hoverDetail.Text.Contains("Baseline $2,700.00")&&
            hoverDetail.Text.Contains("What-if -$2,300.00")&&graph.SceneBuilds==builds,"Preview changed selection, scroll or scene: "+graph.PreviewIndex+" / "+offset+" to "+calendarScroll.VerticalOffset+" / "+builds+" to "+graph.SceneBuilds+" / "+hoverDetail.Text);
        graph.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.MouseLeaveEvent});
        Check(graph.PreviewIndex==-1&&!markedDays.Any(m=>m.Hovering)&&hoverDetail.Visibility==Visibility.Collapsed&&
            graph.ContextMenu==committed&&selectedDate==IsoDay(16),"Exit retained preview or lost evidence.");
        click(20,false);
        Check(selectedDate==IsoDay(20)&&explanation.Text.Contains("Loan repayment")&&graph.ContextMenu==null,"Chart click missed projected day.");
        drag(24,15,false);
        Check(graph.Zoomed&&graph.FirstVisible==14&&graph.LastVisible==23&&resetChart.IsEnabled&&graph.SelectedIndex==19,"Reversed drag changed in-view date.");
        ChooseDay(IsoDay(17));click(18,false);
        Check(graph.Zoomed&&selectedCell==markedDays[17].Cell&&explanation.Text.Contains("Salary delayed"),"In-window click lost zoom.");
        ChooseDay(IsoDay(29));root.UpdateLayout();
        Check(!graph.Zoomed&&graph.SelectedIndex==28&&graph.FirstVisible==0&&graph.LastVisible==30,"Off-zoom calendar date was left hidden.");
        drag(16,20,false);
        Check(graph.Zoomed&&selectedDate==IsoDay(20),"Zoom must select the release date if old date falls outside.");
        Activate(resetChart);root.UpdateLayout();
        Check(!graph.Zoomed&&selectedDate==IsoDay(20),"Reset changed committed selection.");
        click(20,true);
        Check(graph.Anchor==19&&markedDays.Count(m=>m.Included)==1&&cells().Contains("20 Jan  ·  1 day")&&
            cells().Contains("-$350.00"),"Single-day inclusion failed.");
        Activate(clearSpan);
        Check(!markedDays.Any(m=>m.Included)&&rangePanel.Visibility==Visibility.Collapsed,"Clear range left markers behind.");
        drag(20,16,true);
        var reverse=cells();
        Check(!graph.Zoomed&&selectedDate==IsoDay(16)&&graph.ContextMenu!=null&&graph.Anchor==19&&
            markedDays.Count(m=>m.Included)==5,"Reverse shift-drag lost posted start or bill end.");
        ChooseDay(IsoDay(16));
        Check(CalendarKey(15,Key.Right,ModifierKeys.Shift)&&graph.Anchor==15&&selectedDate==IsoDay(17),"Calendar range keyboard failed.");
        for(int i=0;i<3;i++)Check(graph.Navigate(Key.Right,ModifierKeys.Shift),"Plot did not accept Shift+Right.");
        Check(graph.SelectedIndex==19&&markedDays[15].Included&&markedDays[19].Included&&
            markedDays.Count(m=>m.Included)==5&&reverse.SequenceEqual(cells()),"Direction or keyboard changed inclusive totals.");
        Check(cells().Skip(7).SequenceEqual(new[]{
            "Posted to 17 Jan","$700.00","$0.00","$250.00","-$250.00","$450.00","$450.00  /  16 Jan",
            "Baseline · full","$700.00","$5,000.00","$3,000.00","+$2,000.00","$2,700.00","$450.00  /  16 Jan",
            "What-if · full","$700.00","$5,000.00","$8,000.00","-$3,000.00","-$2,300.00","-$2,300.00  /  20 Jan"
        })&&rangeNote.Text.Contains("$5,000.00 out"),"Wrong cutoff-crossing totals: "+String.Join("|",cells()));
        var agent=Core.Dict(Assistant("calendar_range","from",IsoDay(20),"through",IsoDay(16),"scenario_id",CurrentVariant.Id,"as_of",IsoDay(17))["calendar"]);
        var json=new JavaScriptSerializer();
        Check(json.Serialize(agent["totals"])==json.Serialize(calendarRanges[IsoDay(16)+"/"+IsoDay(20)]),"Direct agent span differs from rendered index.");
        File.WriteAllText(Path.Combine(folder,"calendar-range-native.json"),json.Serialize(new{account=Selected.Id,scenario=CurrentVariant.Id,totals=agent["totals"],display=cells()}));
        foreach(int dpi in new[]{96,120,144}){
            shot("122-calendar-range-"+dpi,1100,690,dpi);
            Check(graph.SceneFits&&rangeTable.Children.OfType<TextBlock>().All(t=>t.ActualWidth+1>=t.DesiredSize.Width)&&
                rangeTable.ActualWidth<=rangePanel.ActualWidth+1&&graph.ActualHeight>=140,"Range figures clipped at "+dpi+" plot "+graph.SceneFits+" table "+rangeTable.ActualWidth+"/"+rangePanel.ActualWidth);
        }
        Press(graph,Key.Z,Keyboard.KeyDownEvent);
        Check(graph.FirstVisible==15&&graph.LastVisible==19&&graph.Anchor==15,"Range zoom missed its endpoints.");
        shot("123-calendar-zoom-96",956,586,96);
        shot("123-calendar-zoom",956,586,144);
        double bottom=selectedCell.TranslatePoint(new Point(0,selectedCell.ActualHeight),calendar).Y-calendarScroll.VerticalOffset;
        Check(graph.SceneFits&&bottom<=calendarScroll.ViewportHeight+1&&graph.ActualHeight>=140&&calendarScroll.ViewportHeight>=115&&
            rangeTable.ActualWidth<=rangePanel.ActualWidth+1&&selectedCell.ActualHeight>=45,"Short calendar lost active rows "+bottom+" / "+calendarScroll.ViewportHeight+" at "+calendarScroll.VerticalOffset);
        graph.Navigate(Key.D0,ModifierKeys.Control);root.UpdateLayout();
        Check(!graph.Zoomed&&graph.Anchor==15&&selectedDate==IsoDay(20),"Keyboard reset changed range.");
        // Bounds remain correct even while the entire month cannot fit.
        graph.PointerDown(graph.X(22),false);graph.PointerMove(graph.X(24));graph.CancelPointer();
        Check(graph.Anchor==15&&graph.SelectedIndex==19&&!graph.Zoomed,"Cancelled drag committed a viewport or date.");
        calendarScroll.ScrollToEnd();root.UpdateLayout();offset=calendarScroll.VerticalOffset;
        Check(offset>0,"No scrollable area for hover regression.");
        graph.PointerMove(graph.X(0));root.UpdateLayout();
        Check(calendarScroll.VerticalOffset==offset&&reverse.SequenceEqual(cells()),"Hover scrolled short calendar or replaced committed totals.");
        graph.CancelPointer();Press(graph,Key.Escape,Keyboard.KeyDownEvent);
        Check(graph.Anchor==-1&&selectedDate==IsoDay(20)&&snapshot.SequenceEqual(Digest()),"Range inspection changed money or lost cursor.");
        var originalMonth=budgetMonth.Text;var cutoff=asOf.Text;
        foreach(var size in new[]{7,14,30}){
            string label="Next "+size+" days";
            var dates=RegisterDatesFor(label,new DateTime(2027,1,18));
            ApplyDates(label,Iso(dates[0]),Iso(dates[1]));
            Check(scenarioDays.Length==size&&registerScope.Through==Iso(dates[0].AddDays(size-1)),"Shared preset lost a day.");
        }
        ChooseDates("Custom dates…");
        Field(openEntry,"RangeStart").Text="2027-01-28";Field(openEntry,"RangeEnd").Text="2027-02-10";
        Click(openEntry,"Apply dates");
        Check(scenarioDays.Length==14&&registerScope.From=="2027-01-28"&&registerScope.Through=="2027-02-10","Custom range.");
        shot("calendar-two-weeks",1180,760,96);
        ShiftMonth(1);
        Check(registerScope.From=="2027-02-11"&&registerScope.Through=="2027-02-24","Shift by full span.");
        ApplyDates("","2027-01-01","2027-03-31");ShowSpan(true,16,55);
        Check(rangeTable.Children.Count>0&&scenarioDays.Length==90,"Long range details.");
        ChooseDates("All dates");
        Check(budgetMonth.Text==originalMonth&&asOf.Text==cutoff&&snapshot.SequenceEqual(Digest()),"Filtering altered financial context.");
    }
 }
}
