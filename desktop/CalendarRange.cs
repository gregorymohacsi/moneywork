using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    Dictionary<string,object> calendarRanges;
    object[] calendarPostings=new object[0];
    readonly Grid rangeTable=new Grid{Background=Appearance.Get("Header")};
    readonly StackPanel rangePanel=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(0,4,0,1)};
    readonly TextBlock rangeNote=new TextBlock{Margin=new Thickness(5,1,4,2),TextWrapping=TextWrapping.Wrap};
    readonly TextBlock hoverDetail=new TextBlock{Margin=new Thickness(6,4,6,4),TextWrapping=TextWrapping.Wrap,
        Background=Appearance.Get("Header"),Visibility=Visibility.Collapsed};
    readonly Button resetChart=new Button{Content="Reset zoom",ToolTip="Show all selected dates (Ctrl+0)",Padding=new Thickness(7,3,7,3)};
    readonly Button clearSpan=new Button{Content="Clear range",ToolTip="Keep just the selected date (Esc)",Padding=new Thickness(7,3,7,3)};
    readonly List<MarkedDay> markedDays=new List<MarkedDay>();
    int priorHover=-1;

    // Request just the displayed days. Fetch totals on selection and verify
    // both paths against the displayed snapshot before showing a range.
    void ReadCalendar(DateTime month,bool ledger){
        string from=ForecastDate(month),through=ForecastDate(month.AddMonths(1).AddDays(-1));
        if(ledger&&SharedDates){from=registerScope.From;through=registerScope.Through;}
        object manual=ledger?null:new {start=start.Text,opening_cents=ParseCents(opening.Text)};
        var data=Core.Dict(Assistant("calendar_range","from",from,"through",through,
            "as_of",ledger?asOf.Text:null,"manual",manual,"include_ranges",false,
            "scenario_id",CurrentVariant==null?0:CurrentVariant.Id)["calendar"]);
        calendarCutoff=(string)data["as_of"];
        var income=Core.Dict(data["income"]);
        bool missingPay=MissingIncome(income);
        var payDate=(string)income["date"];
        bool inRange=payDate==null||(String.CompareOrdinal(from,payDate)<=0&&String.CompareOrdinal(payDate,through)<=0);
        var note=IncomeNote(income);
        if(missingPay&&!Equals(income["status"],"review"))
            note="Pay excluded · amount unknown"+(payDate==null?"":" for "+OverviewDate(payDate,"d MMM"));
        calendarNotice.Text=ledger&&inRange&&String.CompareOrdinal(through,calendarCutoff)>0?note:"";
        calendarNotice.Foreground=Appearance.Get(missingPay?"Warning":"Muted");
        calendarNotice.Visibility=calendarNotice.Text==""?Visibility.Collapsed:Visibility.Visible;
        calendarCoverage=ledger?Core.Dict(data["coverage"]):null;
        calendarPostings=Core.Arr(data["postings"]);
        calendarRanges=data.ContainsKey("ranges")?Core.Dict(data["ranges"]):null;
        baseDays=Core.Arr(data["baseline"]);scenarioDays=Core.Arr(data["scenario"]);
        PaintCalendar(month);
    }

    void CalendarTools(StackPanel summary,DockPanel shell){
        var scroll=new ScrollViewer{HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false,Content=rangeTable};
        rangePanel.Children.Add(scroll);rangePanel.Children.Add(rangeNote);
        summary.Children.Add(rangePanel);summary.Children.Add(graph);
        var line=new DockPanel{Background=Appearance.Get("Header"),Height=49};
        var controls=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        DesktopChrome.Tool(resetChart,DesktopChrome.Reset);
        DesktopChrome.Tool(clearSpan,DesktopChrome.Close);
        resetChart.Margin=clearSpan.Margin=new Thickness(2,0,5,0);
        clearSpan.Visibility=resetChart.Visibility=Visibility.Collapsed;resetChart.IsEnabled=false;
        controls.Children.Add(clearSpan);controls.Children.Add(resetChart);
        DockAt(line,controls,Dock.Right);
        clearSpan.Click+=(s,e)=>{graph.Choose(graph.SelectedIndex,false);graph.Focus();};
        resetChart.Click+=(s,e)=>{graph.ResetZoom();graph.Focus();};
        AutomationProperties.SetAcceleratorKey(resetChart,"Ctrl+0");
        AutomationProperties.SetAcceleratorKey(clearSpan,"Esc");
        var view=new Grid();
        explanation.Margin=new Thickness(6,4,6,4);explanation.TextWrapping=TextWrapping.Wrap;
        view.Children.Add(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=explanation,Focusable=false});
        view.Children.Add(hoverDetail);line.Children.Add(view);summary.Children.Add(line);
        shell.SizeChanged+=(s,e)=>{if(e.HeightChanged)graph.Height=e.NewSize.Height<610?142:177;};
        calendarScroll.ScrollChanged+=(s,e)=>{
            if(e.ViewportHeightChange!=0||e.ViewportWidthChange!=0)RevealCalendarCursor();
        };
        graph.Cursor=Cursors.Cross;
        graph.ToolTip="Ctrl + wheel or drag to zoom the chart. Ctrl + 0 resets zoom. Shift + click selects a range.";
        graph.Committed+=ApplyCalendarChoice;graph.PreviewChanged+=PreviewDay;
        graph.ViewChanged+=()=>{
            resetChart.IsEnabled=graph.Zoomed;
            resetChart.Visibility=graph.Zoomed?Visibility.Visible:Visibility.Collapsed;
        };
        AutomationProperties.SetName(graph,"Daily cash balances. Arrows select. Shift+arrows extend a range. Z zooms the range. Ctrl+0 resets zoom.");
    }

    sealed class MarkedDay {
        public readonly Button Cell;
        readonly UIElement body;
        internal bool Included {get{return fill.Visibility==Visibility.Visible;}}
        internal bool Hovering {get{return preview.Visibility==Visibility.Visible;}}
        readonly Border fill=new Border{Background=Appearance.Get("Accent"),Opacity=.13,IsHitTestVisible=false};
        readonly Border rule=new Border{BorderBrush=Appearance.Get("Accent"),IsHitTestVisible=false};
        readonly System.Windows.Shapes.Rectangle preview=new System.Windows.Shapes.Rectangle{
            IsHitTestVisible=false,Margin=new Thickness(1),Stroke=Appearance.Get("Ink"),
            StrokeThickness=2,StrokeDashArray=new DoubleCollection{2,1},Visibility=Visibility.Collapsed};
        public MarkedDay(Button cell){
            Cell=cell;body=(UIElement)cell.Content;cell.Content=null;
            var layers=new Grid();layers.Children.Add(fill);layers.Children.Add(rule);
            layers.Children.Add(body);layers.Children.Add(preview);cell.Content=layers;
        }
        public void Hover(bool active){preview.Visibility=active?Visibility.Visible:Visibility.Collapsed;}
        TextBlock move;
        public void Moving(long? close,long buffer){
            if(!close.HasValue){if(move!=null)move.Visibility=Visibility.Collapsed;return;}
            // The original close stays above the what-if. Compact cells
            // without spare space use the chart and the summary alone.
            if(Cell.ActualHeight<78||body.DesiredSize.Height+29>Cell.ActualHeight)return;
            if(move==null){
                move=new TextBlock{FontSize=12,FontWeight=FontWeights.SemiBold,
                    VerticalAlignment=VerticalAlignment.Bottom,IsHitTestVisible=false,
                    Margin=new Thickness(4,0,4,5),Padding=new Thickness(3,2,3,2),
                    TextAlignment=TextAlignment.Center,Background=Appearance.Get("Header")};
                ((Grid)Cell.Content).Children.Insert(3,move);
            }
            move.Text="→  "+Core.Money(close.Value);
            move.Foreground=Appearance.Get(close<0?"Danger":close<buffer?"Warning":"SliceBlue");
            move.Visibility=Visibility.Visible;
        }
        int flags=-1;
        public void Mark(bool included,bool start,bool end,bool selected){
            int next=(selected?1:0)|(included?2:0)|(start?4:0)|(end?8:0);
            if(next==flags)return;
            flags=next;
            fill.Visibility=included?Visibility.Visible:Visibility.Collapsed;
            rule.BorderThickness=included?new Thickness(start?3:0,0,end?3:0,3):new Thickness(0);
            AutomationProperties.SetItemStatus(Cell,(selected?"Selected. ":"")+
                (included?(start&&end?"Single day range":start?"Range start":end?"Range end":"In range"):""));
        }
    }
    void PreviewDay(int i){
        if(priorHover>=0&&priorHover<markedDays.Count)markedDays[priorHover].Hover(false);
        priorHover=i;
        if(i<0){
            hoverDetail.Visibility=Visibility.Collapsed;hoverDetail.Text="";return;
        }
        markedDays[i].Hover(true);
        var day=Core.Dict(scenarioDays[i]);var date=(string)day["date"];
        string label=calendarCutoff==null?"Manual forecast":String.CompareOrdinal(date,calendarCutoff)<=0?"Posted":"Projected";
        bool isPosted=label=="Posted";
        if(isPosted&&Core.Arr(day["events"]).Length==0)label="Ledger carry-forward";
        string values=isPosted?"Close "+Core.Money(day["balance"]):
            "Baseline "+Core.Money(Core.Dict(baseDays[i])["balance"])+
            (CurrentVariant!=null&&CurrentVariant.Id!=0?"    ·    What-if "+Core.Money(day["balance"]):"");
        var events=Core.Arr(day["events"]);
        string evidence=events.Length==0?"No movements":events.Length==1?EventDescription(events[0]):events.Length+" movements";
        hoverDetail.Text="Preview    "+date+"    ·    "+label+"    ·    "+values+"    ·    Buffer "+Core.Money(limit)+
            "\n"+(CashRisk(Core.Num(day["balance"]))==""?"":CashRisk(Core.Num(day["balance"]))+"    ·    ")+evidence;
        hoverDetail.Visibility=Visibility.Visible;
    }

    void ApplyCalendarChoice(int i,int anchor){
        if(i<0||i>=markedDays.Count)return;
        int lo=anchor<0?i:Math.Min(i,anchor),hi=anchor<0?i:Math.Max(i,anchor);
        for(int j=0;j<markedDays.Count;j++){
            var item=markedDays[j];bool active=j==i;
            item.Cell.IsTabStop=active;
            item.Cell.BorderBrush=active?Appearance.Get("Accent"):border;
            item.Cell.BorderThickness=new Thickness(active?2:1);
            item.Mark(anchor>=0&&j>=lo&&j<=hi,j==lo,j==hi,active);
        }
        selectedCell=markedDays[i].Cell;
        var day=Core.Dict(scenarioDays[i]);selectedDate=(string)day["date"];
        graph.ContextMenu=selectedCell.ContextMenu;
        Explain(day);
        // An explicit range can require a new read. A busy file or a closed
        // account must not leave the previous selection's figures in view.
        try{ShowSpan(anchor>=0,lo,hi);}
        catch(Exception ex){
            if(App.Smoke)throw;
            rangeTable.Children.Clear();
            rangeNote.Text="Range totals unavailable. Refresh the calendar. "+ex.Message;
        }
        RevealCalendarCursor();
    }
    void RevealCalendarCursor(){
        if(selectedCell==null||!calendar.Children.Contains(selectedCell)||selectedCell.ActualHeight<=0)return;
        double height=calendarScroll.ViewportHeight,width=calendarScroll.ViewportWidth;
        if(height<=0||width<=0)return;
        var pos=selectedCell.TranslatePoint(new Point(),calendar);
        double y=pos.Y,bottom=y+selectedCell.ActualHeight;
        if(graph.Anchor>=0&&graph.Anchor<markedDays.Count){
            var other=markedDays[graph.Anchor].Cell;
            double y2=other.TranslatePoint(new Point(),calendar).Y;
            if(Math.Max(bottom,y2+other.ActualHeight)-Math.Min(y,y2)<=height){
                y=Math.Min(y,y2);bottom=Math.Max(bottom,y2+other.ActualHeight);
            }
        }
        if(y<calendarScroll.VerticalOffset)calendarScroll.ScrollToVerticalOffset(y);
        else if(bottom>calendarScroll.VerticalOffset+height)calendarScroll.ScrollToVerticalOffset(bottom-height);
        if(pos.X<calendarScroll.HorizontalOffset)calendarScroll.ScrollToHorizontalOffset(pos.X);
        else if(pos.X+selectedCell.ActualWidth>calendarScroll.HorizontalOffset+width)
            calendarScroll.ScrollToHorizontalOffset(pos.X+selectedCell.ActualWidth-width);
    }
    void ShowSpan(bool active,int lo,int hi){
        rangeTable.Children.Clear();rangeTable.RowDefinitions.Clear();
        rangeTable.ColumnDefinitions.Clear();rangeNote.Text="";
        rangePanel.Visibility=clearSpan.Visibility=active?Visibility.Visible:Visibility.Collapsed;
        forecastSummary.Visibility=active?Visibility.Collapsed:Visibility.Visible;
        if(!active){AutomationProperties.SetItemStatus(graph,explanation.Text);return;}
        string from=(string)Core.Dict(baseDays[lo])["date"],through=(string)Core.Dict(baseDays[hi])["date"];
        if(calendarRanges==null)calendarRanges=new Dictionary<string,object>();
        string key=from+"/"+through;
        if(!calendarRanges.ContainsKey(key)){
            object manual=calendarCutoff!=null?null:new {start=start.Text,opening_cents=ParseCents(opening.Text)};
            var window=Core.Dict(Assistant("calendar_range","from",from,"through",through,
                "as_of",calendarCutoff,"manual",manual,"scenario_id",CurrentVariant==null?0:CurrentVariant.Id)["calendar"]);
            var json=new System.Web.Script.Serialization.JavaScriptSerializer();
            int count=hi-lo+1;
            if(json.Serialize(window["baseline"])!=json.Serialize(baseDays.Skip(lo).Take(count).ToArray())||
               json.Serialize(window["scenario"])!=json.Serialize(scenarioDays.Skip(lo).Take(count).ToArray())){
                rangeNote.Text="The account changed. Refresh the calendar before comparing dates.";
                return;
            }
            calendarRanges[key]=window["totals"];
        }
        var span=Core.Dict(calendarRanges[key]);
        string dates=from==through?DayCaption(from):(from.Substring(0,7)==through.Substring(0,7)?from.Substring(8):DayCaption(from))+"–"+DayCaption(through);
        double[] widths={159,104,101,101,102,108,160};
        foreach(double size in widths)rangeTable.ColumnDefinitions.Add(new ColumnDefinition{
            Width=new GridLength(size,GridUnitType.Star),MinWidth=size});
        RangeLine(true,dates+"  ·  "+(hi-lo+1)+(lo==hi?" day":" days"),"Opening","Gross in","Gross out","Net","Closing","Lowest close  /  date");
        bool posted=span["posted"]!=null;
        bool future=!posted||String.CompareOrdinal(through,calendarCutoff)>0;
        if(posted)RangeMoney(future?"Posted to "+DayCaption(calendarCutoff):"Posted",Core.Dict(span["posted"]));
        if(future){
            RangeMoney(posted?"Baseline · full":"Baseline",Core.Dict(span["baseline"]));
            if(span["scenario"]!=null)RangeMoney(posted?"What-if · full":"What-if",Core.Dict(span["scenario"]));
        }
        var notes=new List<string>();
        if(posted&&future)notes.Add(span["scenario"]==null?"Full totals include posted days":"Posted days are included in both totals");
        else if(future)notes.Add(calendarCutoff==null?"Manual forecast":"Projected days");
        else notes.Add("Posted ledger only");
        var changes=new List<string>();
        if(Core.Num(span["adjustment_in_cents"])>0)changes.Add(Core.Money(span["adjustment_in_cents"])+" in");
        if(Core.Num(span["adjustment_out_cents"])>0)changes.Add(Core.Money(span["adjustment_out_cents"])+" out");
        if(changes.Count>0)notes.Add("What-if includes adjustments of "+String.Join(" and ",changes));
        if(Core.Num(Core.Dict(span["baseline"])["event_count"])==0&&
            (span["scenario"]==null||Core.Num(Core.Dict(span["scenario"])["event_count"])==0))notes.Add("Carried forward · no movements");
        if(calendarCoverage!=null&&Core.Num(calendarCoverage["later_postings"])>0)notes.Add("Later postings · review cutoff");
        rangeNote.Text=String.Join("    ·    ",notes);
        AutomationProperties.SetItemStatus(graph,explanation.Text+"\n"+String.Join(" ",rangeTable.Children.OfType<TextBlock>().Select(t=>t.Text))+" "+rangeNote.Text);
    }
    static string DayCaption(string iso){
        return DateTime.ParseExact(iso,"yyyy-MM-dd",CultureInfo.InvariantCulture).ToString("d MMM",CultureInfo.InvariantCulture);
    }
    void RangeMoney(string title,Dictionary<string,object> result){
        RangeLine(false,title,Core.Money(result["opening_cents"]),Core.Money(result["inflow_cents"]),
            Core.Money(result["outflow_cents"]),Core.SignedMoney(result["net_cents"]),Core.Money(result["closing_cents"]),
            Core.Money(result["low_cents"])+"  /  "+DayCaption((string)result["low_date"]));
    }
    void RangeLine(bool header,params string[] values){
        int row=rangeTable.RowDefinitions.Count;
        rangeTable.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        for(int col=0;col<values.Length;col++){
            var text=DesktopType.Text(col==0?"MWCellText":"MWCellMoney",values[col]);
            if(header||col==0||col>=5)text.FontWeight=FontWeights.SemiBold;
            text.Margin=new Thickness(1,1,1,1);
            if(!header&&col>=4&&values[col].StartsWith("-"))text.Foreground=Appearance.Get("Danger");
            text.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            var column=rangeTable.ColumnDefinitions[col];
            column.MinWidth=Math.Max(column.MinWidth,Math.Ceiling(text.DesiredSize.Width)+3);
            Grid.SetRow(text,row);Grid.SetColumn(text,col);rangeTable.Children.Add(text);
        }
    }
 }
}
