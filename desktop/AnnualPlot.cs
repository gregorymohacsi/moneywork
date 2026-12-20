using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    AnnualPlot annualPlot;
    Button chartToggle;
    readonly RoutedUICommand annualChartCommand=new RoutedUICommand("Annual category chart","AnnualChart",typeof(MainWindow));

    ScrollContentPresenter annualViewport;
    void FitAnnualChart(){
        if(annualViewport==null){
            annualViewport=VisualControls<ScrollContentPresenter>(annualGrid).FirstOrDefault();
            if(annualViewport==null)return;
            annualViewport.SizeChanged+=(s,e)=>{if(e.HeightChanged)FitAnnualChart();};
        }
        if(!inAnnual||annualPlot.Visibility!=Visibility.Visible||annualViewport.ActualHeight<=0)return;
        // Share the leftover space with the plot. The measured scrolling
        // surface excludes both the two-line headings and the horizontal bar.
        double room=annualViewport.ActualHeight+annualPlot.ActualHeight;
        if(annualPlot.ActualHeight<=0||room<170)return;
        double pitch=annualGrid.RowHeight;
        double rows=Math.Max(1,Math.Ceiling((room-(room<330?158:195))/pitch));
        double height=room-rows*pitch;
        if(Math.Abs(height-annualPlot.Height)>.5)annualPlot.Height=height;
    }
    void AddAnnualChart(DockPanel head,DockPanel panel){
        annualPlot=new AnnualPlot{Height=195,Margin=new Thickness(0,4,0,3),Visibility=Visibility.Collapsed};
        annualPlot.SizeChanged+=(s,e)=>{if(e.HeightChanged&&annualGrid!=null)FitAnnualChart();};
        annualPlot.MonthChosen+=i=>{
            var selected=SelectedLine;
            if(selected!=null){SelectMonthCell(selected,i);annualPlot.Focus();}
        };
        annualPlot.GotFocus+=(s,e)=>{if(inAnnual)AnnualSelectionChanged();};
        annualPlot.LostFocus+=(s,e)=>{if(inAnnual)AnnualSelectionChanged();};
        annualPlot.Dismiss+=ToggleAnnualChart;
        annualPlot.Inspect+=()=>Safe(()=>OpenMonthly(FixedBudget&&CanInspectAnnual));
        DockPanel.SetDock(annualPlot,Dock.Bottom);panel.Children.Add(annualPlot);
        chartToggle=ContextButton("ToggleAnnualChart","Show or hide the selected row chart (Ctrl+G)",ToggleAnnualChart);
        chartToggle.ToolTip="Show or hide the selected row chart (Ctrl+G). Use the arrow keys or Home and End to select a month. Enter or double-click opens Monthly with cycle postings when available. Esc closes the chart.";
        chartToggle.Content="Chart";DesktopChrome.Tool(chartToggle,DesktopChrome.Chart);DockPanel.SetDock(chartToggle,Dock.Right);head.Children.Add(chartToggle);
        var command=annualChartCommand;
        CommandBindings.Add(new CommandBinding(command,(s,e)=>Safe(ToggleAnnualChart),(s,e)=>e.CanExecute=inAnnual));
        InputBindings.Add(new KeyBinding(command,Key.G,ModifierKeys.Control));
    }
    void ToggleAnnualChart(){
        if(!inAnnual)return;
        if(annualPlot.Visibility==Visibility.Visible){
            annualPlot.Visibility=Visibility.Collapsed;DesktopChrome.Active(chartToggle,false);FocusAnnual();AnnualSelectionChanged();return;
        }
        if(SelectedLine==null)throw new Exception("Select the budget row to chart.");
        annualPlot.Visibility=Visibility.Visible;DesktopChrome.Active(chartToggle,true);
        annualPlot.Show(SelectedLine,annualMonths,annualIndex);
        annualGrid.UpdateLayout();RevealYearCell();annualPlot.Focus();
        FocusManager.SetFocusedElement(this,annualPlot);
    }

    // Geometry only. The chart uses the exact same row and nulls as the grid.
    sealed class AnnualPlot:FrameworkElement {
        public event Action<int> MonthChosen;
        public event Action Dismiss, Inspect;
        public int Index{get;private set;}
        public AnnualLine Line{get;private set;}
        AnnualMonth[] months;
        double left,spacing;
        readonly Typeface normal=DesktopType.Regular;
        readonly Typeface strong=DesktopType.Strong;
        public AnnualPlot(){
            Focusable=true;ClipToBounds=true;Cursor=Cursors.Hand;
            AutomationProperties.SetHelpText(this,"Left and Right select a month. Home and End go to January and December. Enter opens Monthly with cycle postings when available. Escape closes the chart.");
            IsKeyboardFocusedChanged+=(s,e)=>InvalidateVisual();
        }
        protected override AutomationPeer OnCreateAutomationPeer(){return new FrameworkElementAutomationPeer(this);}
        string Description(int i){return Line.Cells[i].Hint+"\n"+months[i].Explain;}
        public void Show(AnnualLine line,AnnualMonth[] periods,int selected){
            Line=line;months=periods;Index=selected;
            AutomationProperties.SetName(this,"Annual budget, NZ dollars. "+Description(selected));
            InvalidateVisual();
        }
        void Choose(int i){
            if(Line!=null&&MonthChosen!=null)MonthChosen(Math.Max(0,Math.Min(11,i)));
        }
        protected override void OnKeyDown(KeyEventArgs e){
            switch(e.Key){
                case Key.Left:Choose(Index-1);break;
                case Key.Right:Choose(Index+1);break;
                case Key.Home:Choose(0);break;
                case Key.End:Choose(11);break;
                case Key.Escape:if(Dismiss!=null)Dismiss();break;
                case Key.Enter:if(Inspect!=null)Inspect();break;
                default:base.OnKeyDown(e);return;
            }
            e.Handled=true;
        }
        int MonthAt(Point point){
            if(spacing<=0||point.Y<28||point.X<left||point.X>=left+12*spacing)return -1;
            return (int)Math.Floor((point.X-left)/spacing);
        }
        public void Pick(Point point,bool inspect=false){
            int i=MonthAt(point);if(i<0)return;
            Choose(i);
            if(inspect&&Inspect!=null)Inspect();
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){
            Focus();Pick(e.GetPosition(this),e.ClickCount==2);e.Handled=true;
        }
        protected override void OnMouseMove(MouseEventArgs e){
            int i=MonthAt(e.GetPosition(this));ToolTip=i<0?null:Description(i);
        }
        FormattedText Caption(string text,string tone,bool bold=false,double size=0){
            return new FormattedText(text,CultureInfo.GetCultureInfo("en-NZ"),FlowDirection.LeftToRight,
                bold?strong:normal,size==0?DesktopType.Helper:size,Appearance.Get(tone),VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        static double Tick(double extent){
            double unit=Math.Pow(10,Math.Floor(Math.Log10(extent)));
            double scaled=extent/unit;
            return (scaled<=1?1:scaled<=2?2:scaled<=2.5?2.5:scaled<=5?5:10)*unit;
        }
        static string Dollars(double n){
            if(Math.Abs(n)>=1000000000)return (n/1000000000).ToString("0.###",CultureInfo.InvariantCulture)+"B";
            if(Math.Abs(n)>=1000000)return (n/1000000).ToString("0.###",CultureInfo.InvariantCulture)+"M";
            return n.ToString("#,##0.##",CultureInfo.GetCultureInfo("en-NZ"));
        }
        public double Center(int i){return left+(i+.5)*spacing;}
        protected override void OnRender(DrawingContext dc){
            if(Line==null||ActualWidth<430||ActualHeight<120)return;
            var muted=Appearance.Get("Muted");var ink=Appearance.Get("Accent");
            var outline=new Pen(muted,1.3);
            var planned=new Pen(Appearance.Get(Line.Total.Result?"Ink":"ChartPlan"),1.7);
            var accent=new Pen(ink,1.6);
            var grid=new Pen(Appearance.Get("Line"),.7);
            dc.DrawRectangle(Appearance.Get("Paper"),grid,new Rect(.5,.5,ActualWidth-1,ActualHeight-1));
            var title=Caption((months[Index].Fixed?months[Index].Display+"   ·   "+Line.Title:Line.Title+"   ·   "+months[0].Date.Year)+"   ·   NZD","Ink",true,DesktopType.Pane);
            title.MaxLineCount=1;title.MaxTextWidth=ActualWidth-420;title.Trimming=TextTrimming.CharacterEllipsis;
            dc.DrawText(title,new Point(10,5));
            double legend=ActualWidth-385;
            dc.DrawRectangle(null,planned,new Rect(legend,10,12,9));
            dc.DrawText(Caption("Plan","Ink"),new Point(legend+18,5));
            dc.DrawRectangle(Line.Total.Result?Appearance.Get("Ink"):ink,null,new Rect(legend+71,10,12,9));
            dc.DrawText(Caption("Posted","Ink"),new Point(legend+89,5));
            Partial(dc,new Rect(legend+157,9,12,11),Line.Total.Result?Appearance.Get("Ink"):ink);
            dc.DrawText(Caption("Partial","Ink"),new Point(legend+175,5));
            dc.DrawText(Caption("—   Unavailable","Muted"),new Point(legend+262,5));
            var values=Line.Cells.SelectMany(v=>new[]{v.Planned,v.Actual}).Where(v=>v!=null)
                .Select(v=>Core.Num(v)/100.0).Concat(new[]{0.0}).ToArray();
            double min=values.Min(),max=values.Max();
            if(min==0&&max==0)max=1;
            double tick=Math.Max(.01,Tick((max-min)/4));
            int low=(int)Math.Floor(min/tick),high=(int)Math.Ceiling(max/tick);
            double top=38,bottom=ActualHeight-36;
            left=Math.Max(58,Math.Max(Caption(Dollars(low*tick),"Muted").Width,Caption(Dollars(high*tick),"Muted").Width)+24);
            spacing=(ActualWidth-left-9)/12;
            double width=Math.Min(19,spacing*.25);
            Func<double,double> y=n=>bottom-(n/tick-low)*(bottom-top)/(high-low);
            dc.DrawRectangle(Appearance.Get("Header"),null,new Rect(left+Index*spacing+1,top-7,spacing-2,ActualHeight-top+5));
            for(int j=low;j<=high;j++){
                var label=Caption(Dollars(j*tick),"Muted");
                dc.DrawText(label,new Point(left-label.Width-10,y(j*tick)-label.Height/2));
                dc.DrawLine(j==0?outline:grid,new Point(left,y(j*tick)),new Point(left+spacing*12,y(j*tick)));
            }
            for(int i=0;i<12;i++){
                double x=Center(i);
                var cell=Line.Cells[i];
                foreach(bool actual in new[]{false,true}){
                    var raw=actual?cell.Actual:cell.Planned;
                    double start=x+(actual?2:-width-2);
                    if(raw==null){
                        var dash=Caption("—","Muted",true);
                        dc.DrawText(dash,new Point(start+(width-dash.Width)/2,y(0)-dash.Height-1));continue;
                    }
                    double value=Core.Num(raw)/100.0;
                    double height=Math.Abs(y(value)-y(0));
                    var bounds=new Rect(start,value>=0?y(0)-Math.Max(2,height):y(0),width,Math.Max(2,height));
                    var brush=cell.Result?Appearance.Get(Appearance.ResultTone(raw)):ink;
                    if(!actual)dc.DrawRectangle(null,cell.Result?new Pen(brush,1.7):planned,bounds);
                    else if(months[i].Status=="partial")Partial(dc,bounds,brush);
                    else dc.DrawRectangle(brush,null,bounds);
                }
                var month=Caption(months[i].Axis+(months[i].Plan==null?"":" *"),i==Index?"Accent":"Ink",i==Index,13);
                if(months[i].Fixed){
                    var interval=Caption(months[i].ShortRange,i==Index?"Accent":"Ink",i==Index,13);
                    if(interval.Width<spacing-5)month=interval;
                }
                dc.DrawText(month,new Point(x-month.Width/2,ActualHeight-26));
            }
            dc.DrawLine(accent,new Point(left+Index*spacing+2,ActualHeight-3),new Point(left+(Index+1)*spacing-2,ActualHeight-3));
            if(IsKeyboardFocused)dc.DrawRectangle(null,new Pen(ink,1){DashStyle=DashStyles.Dash},new Rect(3,3,ActualWidth-6,ActualHeight-6));
        }
        static void Partial(DrawingContext dc,Rect rect,Brush brush=null){
            var pen=new Pen(brush??Appearance.Get("Accent"),1.35);
            dc.DrawRectangle(Appearance.Get("Paper"),pen,rect);
            dc.PushClip(new RectangleGeometry(rect));
            for(double y=rect.Top;y<rect.Bottom+rect.Width;y+=5)
                dc.DrawLine(pen,new Point(rect.Left,y),new Point(rect.Right,y-rect.Width));
            dc.Pop();
        }
    }
 }
}
