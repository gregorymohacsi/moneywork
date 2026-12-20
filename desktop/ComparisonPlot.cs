using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 // Each horizontal interval represents one end-of-day close. An absent
 // observation starts a new subpath, even between two identical balances.
 sealed class ComparisonPlot : FrameworkElement {
    IList<ComparisonDay> days=new ComparisonDay[0];
    int selected=-1,hover=-1;
    double left=68,step=1;
    const double Top=40,Right=19;
    static readonly Typeface normal=DesktopType.Regular;
    static readonly Typeface bold=DesktopType.Strong;
    public event Action<int> DayChosen;
    public event Action Inspect;
    public int SelectedIndex {get{return selected;}}
    public int PostedRuns {get; private set;}

    public long? Threshold {get;set;}
    readonly bool scenarios;
    public ComparisonPlot(bool scenarios=false){
        this.scenarios=scenarios;
        Focusable=true;ClipToBounds=true;Cursor=Cursors.Cross;
        AutomationProperties.SetHelpText(this,"Use Left and Right to change day, Home and End for the bounds, and Enter for the day's sources.");
        IsKeyboardFocusedChanged+=(s,e)=>InvalidateVisual();
    }
    public void SetDays(IList<ComparisonDay> items){
        days=items;selected=-1;hover=-1;ToolTip=null;PostedRuns=0;
        Select(0);InvalidateVisual();
    }
    protected override AutomationPeer OnCreateAutomationPeer(){
        return new FrameworkElementAutomationPeer(this);
    }
    string DayText(ComparisonDay d){
        if(scenarios)return ComparisonDay.Full(d.Date)+"   ·   "+Core.Unit+" projected\nA "+Core.Money(d.SavedCents)+"\nB "+Core.Money(d.PostedCents)+"\nB less A "+ComparisonDay.Signed(d.GapCents);
        return ComparisonDay.Full(d.Date)+"   ·   "+Core.Unit+"\nSaved "+Core.Money(d.SavedCents)+"\n"+
            (d.PostedCents.HasValue?"Posted "+Core.Money(d.PostedCents)+"\nDifference "+ComparisonDay.Signed(d.GapCents):"No actual close");
    }
    public void Select(int index){
        if(index<0 || index>=days.Count || index==selected)return;
        selected=index;
        AutomationProperties.SetName(this,"Daily closing balances. "+DayText(days[index]));
        InvalidateVisual();
    }
    void Choose(int index){
        if(days.Count==0)return;
        Select(Math.Max(0,Math.Min(index,days.Count-1)));
        if(DayChosen!=null)DayChosen(selected);
    }
    protected override void OnKeyDown(KeyEventArgs e){
        switch(e.Key){
            case Key.Left: Choose(selected-1);break;
            case Key.Right: Choose(selected+1);break;
            case Key.PageUp: Choose(selected-7);break;
            case Key.PageDown: Choose(selected+7);break;
            case Key.Home: Choose(0);break;
            case Key.End: Choose(days.Count-1);break;
            case Key.Enter: if(Inspect!=null)Inspect();break;
            default: base.OnKeyDown(e);return;
        }
        e.Handled=true;
    }
    int HitDay(double x){return Math.Max(0,Math.Min(days.Count-1,(int)Math.Floor((x-left)/step)));}
    internal void ChooseAt(double x){Choose(HitDay(x));}
    internal void HoverAt(Point point){
        int next=days.Count==0||point.Y<Top-6||point.X<left||point.X>ActualWidth-Right?-1:HitDay(point.X);
        if(hover==next)return;
        hover=next;ToolTip=next<0?null:DayText(days[next]);
    }
    protected override void OnMouseMove(MouseEventArgs e){
        base.OnMouseMove(e);HoverAt(e.GetPosition(this));
    }
    internal double Center(int i){return left+(i+0.5)*step;}
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){
        base.OnMouseLeftButtonDown(e);
        var point=e.GetPosition(this);
        if(point.Y<Top-6||point.X<left||point.X>ActualWidth-Right)return;
        Focus();ChooseAt(point.X);e.Handled=true;
    }
    FormattedText Text(string s,Brush brush,bool strong=false,double size=0){
        return new FormattedText(s,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            strong?bold:normal,size==0?DesktopType.Helper:size,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }
    void Label(DrawingContext dc,string s,Brush brush,double x,double y,bool strong=false){
        dc.DrawText(Text(s,brush,strong),new Point(x,y));
    }
    static Pen Stroke(Brush brush,double thickness,DashStyle dash=null){
        var pen=new Pen(brush,thickness);
        if(dash!=null)pen.DashStyle=dash;
        return pen;
    }
    static decimal Tick(decimal target){
        decimal scale=1;
        while(10m*scale<target)scale*=10;
        return target<=scale?scale:target<=2m*scale?2m*scale:target<=5m*scale?5m*scale:10m*scale;
    }
    static string Axis(decimal cents,decimal tick){
        return (cents<0?"−"+Core.Symbol:Core.Symbol)+(Math.Abs(cents)/100m).ToString(tick>=100?"N0":"N2",Core.MoneyCulture);
    }
    int DrawSteps(DrawingContext dc,Pen pen,Func<ComparisonDay,long?> value,Func<decimal,double> y){
        var shape=new StreamGeometry();int runs=0;
        using(var g=shape.Open()){
            long? previous=null;
            for(int i=0;i<days.Count;i++){
                var n=value(days[i]);
                if(!n.HasValue){previous=null;continue;}
                double x=left+i*step,top=y(n.Value);
                if(!previous.HasValue){g.BeginFigure(new Point(x,top),false,false);runs++;}
                else if(previous!=n)g.LineTo(new Point(x,top),true,false);
                g.LineTo(new Point(x+step,top),true,false);
                previous=n;
            }
        }
        shape.Freeze();dc.DrawGeometry(null,pen,shape);return runs;
    }
    void Legend(DrawingContext dc,Pen saved,Pen posted,Brush ink,Brush muted,Brush line){
        Label(dc,"Daily close  ·  "+Core.Unit,ink,14,9,true);
        dc.DrawLine(saved,new Point(154,17),new Point(184,17));
        Label(dc,scenarios?"A   forecast":"Saved forecast",ink,191,9);
        dc.DrawLine(posted,new Point(301,17),new Point(331,17));
        dc.DrawEllipse(posted.Brush,null,new Point(316,17),3.5,3.5);
        Label(dc,scenarios?"B   forecast":"Posted",ink,338,9);
        if(Threshold.HasValue){
            var marker=Stroke(Appearance.Get("Danger"),1.5,DashStyles.Dash);
            dc.DrawLine(marker,new Point(435,17),new Point(460,17));
            Label(dc,"Buffer  "+Core.Money(Threshold.Value),muted,467,9);
        }
        if(days.Any(d=>!d.PostedCents.HasValue)){
            dc.DrawRectangle(Appearance.Get("Header"),Stroke(line,1),new Rect(409,11,17,12));
            Label(dc,"No actuals",muted,433,9);
        }
        var point=days[selected];
        var label=Text(point.Caption+"    "+(point.PostedCents.HasValue?
            ComparisonDay.Signed(point.GapCents)+(scenarios?" B − A":" vs saved"):"No actuals"),ink,true,13);
        if(ActualWidth-label.Width>(Threshold.HasValue?610:525))dc.DrawText(label,new Point(ActualWidth-label.Width-16,7));
    }
    protected override void OnRender(DrawingContext dc){
        var paper=Appearance.Get("Paper");var ink=Appearance.Get("Ink");var muted=Appearance.Get("Muted");
        var accent=Appearance.Get("Accent");var line=Appearance.Get("Line");
        dc.DrawRectangle(paper,null,new Rect(RenderSize));
        if(days.Count==0 || ActualHeight<120 || ActualWidth<525)return;
        var saved=Stroke(muted,2,new DashStyle(new double[]{4,3},0));
        var posted=Stroke(accent,2.8);
        Legend(dc,saved,posted,ink,muted,line);
        decimal min=days.Min(d=>Math.Min(d.SavedCents,d.PostedCents??d.SavedCents));
        decimal max=days.Max(d=>Math.Max(d.SavedCents,d.PostedCents??d.SavedCents));
        if(Threshold.HasValue){min=Math.Min(min,Threshold.Value);max=Math.Max(max,Threshold.Value);}
        double bottom=ActualHeight-30;
        decimal tick=Tick((max-min)/Math.Max(3,(int)Math.Round((bottom-Top)/29)));
        if(min==max)tick=Math.Max(1,Tick(Math.Abs(min)/50));
        // Keep small negative lows visible when a large deposit dominates the
        // month. Padding the data range avoids wasting an entire extra tick.
        decimal padding=min==max?tick*1.4m:Math.Max((max-min)/9,tick/5);
        decimal lo=min-padding,hi=max+padding;
        decimal firstTick=Math.Ceiling(lo/tick)*tick,lastTick=Math.Floor(hi/tick)*tick;
        Func<decimal,double> y=n=>Top+(bottom-Top)*(double)((hi-n)/(hi-lo));
        left=18+Math.Max(Text(Axis(firstTick,tick),muted).Width,Text(Axis(lastTick,tick),muted).Width);
        step=(ActualWidth-left-Right)/days.Count;
        for(int i=0;i<days.Count;i++){
            double x=left+i*step;
            if(!days[i].PostedCents.HasValue){
                dc.DrawRectangle(Appearance.Get("Header"),null,new Rect(x,Top,step,bottom-Top));
                continue;
            }
            // Subtle variance bands. Position, line style and text carry the meaning.
            double p=y(days[i].PostedCents.Value),s=y(days[i].SavedCents);
            dc.PushOpacity(0.085);
            dc.DrawRectangle(p>s?Appearance.Get("Danger"):accent,null,new Rect(x,Math.Min(p,s),step,Math.Abs(p-s)));
            dc.Pop();
        }
        var guide=Stroke(line,0.8);
        for(decimal value=firstTick;value<=lastTick;value+=tick){
            var text=Text(Axis(value,tick),muted);
            double py=y(value);
            dc.DrawText(text,new Point(left-9-text.Width,py-text.Height/2));
            dc.PushOpacity(value==0?0.95:0.54);
            dc.DrawLine(value==0?Stroke(muted,1.1):guide,new Point(left,py),new Point(ActualWidth-Right,py));dc.Pop();
        }
        int stride=Math.Max(1,(int)Math.Ceiling(74/step));
        for(int i=0;i<days.Count;i+=stride){
            bool crossesYear=days[0].Day.Year!=days[days.Count-1].Day.Year;
            var label=Text(days[i].Day.ToString(crossesYear?"d MMM yy":"d MMM",CultureInfo.InvariantCulture),muted);
            double x=Math.Min(ActualWidth-label.Width-3,Center(i)-label.Width/2);
            dc.DrawText(label,new Point(x,bottom+6));
        }
        if(Threshold.HasValue){
            double limit=y(Threshold.Value);
            dc.DrawLine(Stroke(Appearance.Get("Danger"),1.3,DashStyles.Dash),new Point(left,limit),new Point(ActualWidth-Right,limit));
        }
        if(scenarios&&min<0&&max>=0){
            dc.PushOpacity(0.09);
            dc.DrawRectangle(Appearance.Get("Danger"),null,new Rect(left,y(0),ActualWidth-Right-left,bottom-y(0)));
            dc.Pop();
        }
        PostedRuns=DrawSteps(dc,posted,d=>d.PostedCents,y);
        DrawSteps(dc,saved,d=>d.SavedCents,y);
        double cx=Center(selected);
        dc.DrawLine(Stroke(muted,1,DashStyles.Dot),new Point(cx,Top),new Point(cx,bottom));
        if(scenarios){
            int low=0;
            for(int i=1;i<days.Count;i++)if(days[i].PostedCents<days[low].PostedCents)low=i;
            var n=days[low].PostedCents.Value;
            var color=n<(Threshold??0)?Appearance.Get("Danger"):accent;
            double lx=Center(low),ly=y(n);
            var flag=Text("B low  "+Core.Money(n),color,true);
            double x=Math.Min(ActualWidth-Right-flag.Width-6,Math.Max(left+5,lx-flag.Width/2));
            double ty=ly-Top>26?ly-24:ly+5;
            dc.DrawRectangle(paper,null,new Rect(x-3,ty-1,flag.Width+6,flag.Height+2));
            dc.DrawText(flag,new Point(x,ty));dc.DrawEllipse(paper,Stroke(color,2),new Point(lx,ly),6,6);
        }
        var current=days[selected];
        dc.DrawRectangle(paper,Stroke(muted,1.8),new Rect(cx-4,y(current.SavedCents)-4,8,8));
        if(current.PostedCents.HasValue)
            dc.DrawEllipse(accent,Stroke(paper,1.5),new Point(cx,y(current.PostedCents.Value)),5,5);
        if(IsKeyboardFocused)dc.DrawRectangle(null,Stroke(accent,2),new Rect(1,1,ActualWidth-2,ActualHeight-2));
    }
 }
}
