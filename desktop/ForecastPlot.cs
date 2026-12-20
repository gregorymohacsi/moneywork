using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Moneywork {
 sealed partial class ForecastPlot : FrameworkElement {
    DateTime[] dates=new DateTime[0];
    long[] baseline=new long[0],scenario=new long[0];
    long buffer;
    long[] paymentPreview;
    internal bool MovingPayment{get{return paymentPreview!=null;}}
    internal void PreviewPayment(long[] path){
        if(path!=null&&path.Length!=dates.Length)throw new ArgumentException("Payment days differ.");
        if(paymentPreview==path)return;
        paymentPreview=path;series=null;denseImage=null;InvalidateVisual();
    }
    string currency; bool carriedBalance;
    int actualEnd,low,selected;
    double left;
    DrawingGroup series;
    Size sceneSize;
    internal bool SceneFits {get{return series!=null&&sceneSize==RenderSize;}}
    RenderTargetBitmap denseImage;
    double imageDpi,sceneDpi;

    public int SelectedIndex {get{return selected;}}
    public int LowIndex {get{return low;}}
    public long Buffer {get{return buffer;}}
    public int SceneBuilds {get;private set;}
    Pen recorded,projected,variant,reserve,guide,grid;
    int paletteRevision=-1;
    void RefreshPens(){
        recorded=Stroke(Appearance.Snapshot("Ink"),2.6,null);projected=Stroke(Appearance.Snapshot("Accent"),2.2,new DashStyle(new double[]{7,2},0));
        variant=Stroke(Appearance.Snapshot("Danger"),2,DashStyles.Dash);reserve=Stroke(Appearance.Snapshot("Warning"),1.3,DashStyles.DashDot);
        guide=Stroke(Appearance.Snapshot("Muted"),1,DashStyles.Dot);grid=Stroke(Appearance.Snapshot("Line"),1,null);
        paletteRevision=Appearance.Revision;series=null;denseImage=null;
    }
    public static readonly DependencyProperty SurfaceProperty=DependencyProperty.Register("Surface",typeof(Brush),typeof(ForecastPlot),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.AffectsRender));
    static Pen Stroke(Brush b,double width,DashStyle pattern){var p=new Pen(b,width);if(pattern!=null)p.DashStyle=pattern;p.Freeze();return p;}
    public ForecastPlot(){
        SetResourceReference(SurfaceProperty,"MWPaper");Focusable=true;ClipToBounds=true;AutomationProperties.SetName(this,"Daily cash forecast. Use left and right arrows to inspect dates.");
    }
    public void Clear(){paymentPreview=null;dates=new DateTime[0];ResetInput();series=null;denseImage=null;InvalidateVisual();}
    public void SetDays(DateTime[] timeline,long[] values,long[] compared,long threshold,DateTime? through,string iso,bool carried=false){
        carriedBalance=carried;
        if(timeline.Length!=values.Length||values.Length!=compared.Length)throw new ArgumentException("Daily series length differs.");
        paymentPreview=null;dates=timeline;baseline=values;scenario=compared;currency=iso;buffer=threshold;
        actualEnd=through.HasValue?Array.FindLastIndex(dates,d=>d<=through.Value):-1;
        int first=actualEnd+1<dates.Length?actualEnd+1:0;low=first;
        for(int i=first;i<dates.Length;i++){if(scenario[i]<scenario[low])low=i;}
        selected=low;ResetInput();series=null;denseImage=null;InvalidateVisual();
    }
    FormattedText Text(string s){return new FormattedText(s,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,DesktopType.Regular,DesktopType.Helper,recorded.Brush,VisualTreeHelper.GetDpi(this).PixelsPerDip);}
    void Label(DrawingContext dc,string s,double x,double y){dc.DrawText(Text(s),new Point(x,y));}
    protected override void OnRender(DrawingContext dc){
        if(paletteRevision!=Appearance.Revision)RefreshPens();
        dc.DrawRectangle((Brush)GetValue(SurfaceProperty),null,new Rect(RenderSize));
        if(dates.Length==0||ActualWidth<200||ActualHeight<100)return;
        // A retained DrawingGroup may survive an offscreen remeasure between
        // two renders. Never draw a cursor against the previous axis geometry.
        var dpi=VisualTreeHelper.GetDpi(this);
        if(!SceneFits||sceneDpi!=dpi.PixelsPerDip){denseImage=null;sceneDpi=dpi.PixelsPerDip;BuildScene();sceneSize=RenderSize;}
        if((RenderOptions.ProcessRenderMode==System.Windows.Interop.RenderMode.SoftwareOnly||RenderCapability.Tier<0x20000)
            &&lastVisible-firstVisible+1>2*ActualWidth*dpi.DpiScaleX){
            // Dense daily steps are static while the cursor moves. Rasterize once at this control's device scale.
            if(denseImage==null||imageDpi!=dpi.PixelsPerDip){
                imageDpi=dpi.PixelsPerDip;var visual=new DrawingVisual();using(var drawing=visual.RenderOpen())drawing.DrawDrawing(series);
                denseImage=new RenderTargetBitmap((int)Math.Ceiling(ActualWidth*dpi.DpiScaleX),(int)Math.Ceiling(ActualHeight*dpi.DpiScaleY),
                    dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);denseImage.Render(visual);denseImage.Freeze();
            }
            dc.DrawImage(denseImage,new Rect(0,0,denseImage.Width,denseImage.Height));
        }else dc.DrawDrawing(series);
        DrawTracking(dc);
    }
    static StreamGeometry Triangle(double x,double y,double r){
        var g=new StreamGeometry();using(var ctx=g.Open()){ctx.BeginFigure(new Point(x,y-r),true,true);ctx.LineTo(new Point(x-r,y+r),true,false);ctx.LineTo(new Point(x+r,y+r),true,false);}g.Freeze();return g;
    }
    void Step(DrawingContext dc,long[] values,int start,int end,Pen pen,Func<long,double> y){
        if(start>end||start<0)return;
        // At subpixel spacing draw the complete high/low envelope of each
        // device column. This avoids thousands of overlapping stroke joins.
        // Cursor values, markers and zoom still use every original daily close.
        if(start<end&&WidthBetweenDates*sceneDpi<.8){
            var columns=new StreamGeometry{FillRule=FillRule.Nonzero};
            using(var ctx=columns.Open()){
                int i=start;long prior=values[start];
                while(i<=end){
                    double column=Math.Floor(X(i)*sceneDpi);
                    long a=prior,b=prior;
                    do{
                        prior=values[i++];a=Math.Min(a,prior);b=Math.Max(b,prior);
                    }while(i<=end&&Math.Floor(X(i)*sceneDpi)==column);
                    double x=column/sceneDpi,right=(column+1)/sceneDpi;
                    double top=y(b)-.7,bottom=y(a)+.7;
                    ctx.BeginFigure(new Point(x,top),true,true);
                    ctx.LineTo(new Point(right,top),false,false);
                    ctx.LineTo(new Point(right,bottom),false,false);
                    ctx.LineTo(new Point(x,bottom),false,false);
                }
            }
            columns.Freeze();dc.DrawGeometry(pen.Brush,null,columns);return;
        }
        // Dense dashed segments generate thousands of tiny strokes. Keep every
        // close and vertical bend, switching to a solid path below pixel scale.
        if((pen==projected||pen==variant)&&WidthBetweenDates*sceneDpi<1.5)
            pen=Stroke(pen.Brush,pen==variant?1.8:1.15,null);
        var g=new StreamGeometry();using(var ctx=g.Open()){
            ctx.BeginFigure(new Point(X(start),y(values[start])),false,false);
            for(int i=start+1;i<=end;i++){
                if(values[i]==values[i-1] && i<end)continue;
                ctx.LineTo(new Point(X(i),y(values[i-1])),true,false);
                if(values[i]!=values[i-1])ctx.LineTo(new Point(X(i),y(values[i])),true,false);
            }
        }g.Freeze();dc.DrawGeometry(null,pen,g);
        if(start==end)dc.DrawEllipse(pen.Brush,null,new Point(X(start),y(values[start])),2.5,2.5);
    }
    void BuildScene(){
        SceneBuilds++;series=new DrawingGroup();
        int first=firstVisible,last=lastVisible;
        long min=buffer,max=buffer;bool different=false;
        for(int i=first;i<=last;i++){
            min=Math.Min(min,Math.Min(baseline[i],scenario[i]));
            max=Math.Max(max,Math.Max(baseline[i],scenario[i]));
            if(baseline[i]!=scenario[i])different=true;
            if(paymentPreview!=null){min=Math.Min(min,paymentPreview[i]);max=Math.Max(max,paymentPreview[i]);}
        }
        decimal target=Math.Max(1m,((decimal)max-min)/3m),unit=1m;
        while(unit*10<=target)unit*=10;
        decimal step=(target<=unit?1:target<=unit*2?2:target<=unit*5?5:10)*unit;
        decimal bottom=Math.Floor(min/step)*step,top=Math.Ceiling(max/step)*step;
        if(top==bottom){bottom-=step;top+=step;}
        double h=ActualHeight;
        Func<decimal,string> tick=n=>currency+" "+(n/100m).ToString("#,##0.##",CultureInfo.InvariantCulture);
        left=Math.Max(Text(tick(bottom)).Width,Text(tick(top)).Width)+12;
        Func<long,double> y=n=>28+(double)((top-n)/(top-bottom))*(h-58);ordinate=y;
        using(var dc=series.Open()){
            for(decimal n=top;n>=bottom;n-=step){double py=28+(h-58)*(double)((top-n)/(top-bottom));
                Label(dc,tick(decimal.Round(n,0)),2,py-8);dc.DrawLine(grid,new Point(left,py),new Point(X(last),py));}
            double by=y(buffer);dc.DrawLine(reserve,new Point(left,by),new Point(X(last),by));
            double legend=left;Action<Pen,string> key=(p,s)=>{dc.DrawLine(p,new Point(legend,10),new Point(legend+18,10));Label(dc,s,legend+22,2);legend+=Text(s).Width+36;};
            if(actualEnd>=first)key(recorded,carriedBalance?"Ledger carry-forward":"Posted to "+dates[Math.Min(last,actualEnd)].ToString("d MMM"));
            if(actualEnd<last)key(projected,carriedBalance?"No scheduled movements":"Baseline");
            if(different)key(variant,"What-if");
            Pen moving=null;
            if(paymentPreview!=null){moving=Stroke(Appearance.Snapshot("SliceBlue"),2.8,null);key(moving,"Preview");}
            key(reserve,"Buffer "+tick(buffer));
            if(actualEnd>=first){
                Step(dc,baseline,first,Math.Min(actualEnd,last),recorded,y);
                if(actualEnd<last){
                    double cutoff=X(actualEnd);
                    dc.DrawLine(guide,new Point(cutoff,19),new Point(cutoff,h-20));
                }
            }
            if(actualEnd<last){
                int from=Math.Max(first,actualEnd);Step(dc,baseline,from,last,projected,y);
                if(different)Step(dc,scenario,from,last,variant,y);
            }
            if(moving!=null){
                for(int i=first;i<=last;i++){
                    if(scenario[i]==paymentPreview[i])continue;
                    int a=i;while(i<last&&scenario[i+1]!=paymentPreview[i+1])i++;
                    dc.PushOpacity(.1);dc.DrawRectangle(moving.Brush,null,new Rect(X(a),20,Math.Max(1,X(Math.Min(i+1,last))-X(a)),h-40));dc.Pop();
                    Step(dc,paymentPreview,Math.Max(a-1,first),Math.Min(i+1,last),moving,y);
                }
            }
            var shown=paymentPreview??scenario;
            int at=actualEnd<last?Math.Max(first,actualEnd+1):first,breach=-1;
            for(int i=at;i<=last;i++){
                if(shown[i]<shown[at])at=i;
                if(breach<0&&shown[i]<buffer)breach=i;
            }
            double lx=X(at),ly=y(shown[at]);dc.DrawEllipse(Appearance.Snapshot("Paper"),variant,new Point(lx,ly),4,4);
            // Keep the low label out of the step lines and the cursor band.
            string lowLabel=(moving!=null?"Preview low ":carriedBalance?"Carry-forward ":actualEnd<last?"Projected low ":"Posted low ")+tick(shown[at])+"  /  "+dates[at].ToString("d MMM");
            if((moving!=null||Zoomed)&&legend+Text(lowLabel).Width+19<ActualWidth){
                dc.DrawEllipse(Appearance.Snapshot("Paper"),variant,new Point(legend+4,10),3.5,3.5);
                Label(dc,lowLabel,legend+14,2);legend+=Text(lowLabel).Width+28;
            }
            if(breach>=0)dc.DrawGeometry(variant.Brush,null,Triangle(X(breach),y(shown[breach]),4));
            int count=Math.Min(last-first+1,Math.Max(2,Math.Min(6,(int)((ActualWidth-left)/85))));
            for(int k=0;k<count;k++){int i=first+(int)Math.Round(k*(last-first)/(double)Math.Max(1,count-1));
                string date=dates[i].ToString((dates[last]-dates[first]).TotalDays>160?"MMM yy":"d MMM",CultureInfo.InvariantCulture);Label(dc,date,X(i)-Text(date).Width/2,h-17);}
        }
        series.Freeze();
    }
 }
}
