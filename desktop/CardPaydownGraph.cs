using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    // Keep the graph on the WPF rendering path. Moving the pointer redraws
    // just the inspection overlay without recalculating either payment plan.
    sealed class CardGraph:FrameworkElement {
        readonly Func<long,string> money;
        readonly long[] usual,trial;
        readonly string[] dates;
        readonly long top;
        readonly bool costs;
        readonly int count;
        int hover=-1;
        DrawingGroup scene;
        Size size;
        double left,right,bottom;
        public CardGraph(Map a,Map b,string start,long owing,bool interest,Func<long,string> format){
            Height=166;ClipToBounds=true;costs=interest;money=format;
            var first=Core.Arr(a["rows"]).Select(Core.Dict).ToArray();
            var second=Core.Arr(b["rows"]).Select(Core.Dict).ToArray();
            count=Math.Max(first.Length,second.Length);
            dates=new[]{start}.Concat((first.Length>=second.Length?first:second).Select(r=>(string)r["date"])).ToArray();
            usual=Series(first,owing);trial=Series(second,owing-Core.Num(b["upfront"]));
            top=Math.Max(100,Math.Max(usual.Max(),trial.Max()));
            AutomationProperties.SetName(this,(costs?"Cumulative interest":"Balance remaining")+" comparison. Exact values are in Monthly schedule.");
        }
        long[] Series(Map[] rows,long opening){
            var points=new long[count+1];points[0]=costs?0:opening;
            for(int i=1;i<=count;i++){
                if(i>rows.Length)points[i]=costs?points[i-1]:0;
                else points[i]=costs?points[i-1]+Core.Num(rows[i-1]["interest"]):Core.Num(rows[i-1]["closing"]);
            }
            return points;
        }
        FormattedText Text(string text,string tone,bool strong=false){
            return new FormattedText(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,strong?DesktopType.Strong:DesktopType.Regular,
                12,Appearance.Snapshot(tone),VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        double X(int i){return left+(right-left)*i/Math.Max(1,count);}
        double Y(long value){return bottom-(bottom-10)*value/top;}
        void SeriesLine(DrawingContext dc,long[] values,string color,bool dashed){
            var brush=Appearance.Snapshot(color);
            var pen=new Pen(brush,dashed?2:2.8){LineJoin=PenLineJoin.Round};
            if(dashed)pen.DashStyle=new DashStyle(new double[]{4,2},0);
            var line=new StreamGeometry();
            using(var c=line.Open()){
                c.BeginFigure(new Point(left,Y(values[0])),false,false);
                for(int i=1;i<=count;i++)c.LineTo(new Point(X(i),Y(values[i])),true,true);
            }
            line.Freeze();dc.DrawGeometry(null,pen,line);
            int end=count;
            if(!costs)while(end>0&&values[end-1]==0)end--;
            dc.DrawEllipse(brush,new Pen(Appearance.Snapshot("Paper"),1),new Point(X(end),Y(values[end])),4.3,4.3);
        }
        void Build(){
            size=RenderSize;scene=new DrawingGroup();
            left=Text(money(top),"Ink").Width+16;right=ActualWidth-12;bottom=ActualHeight-27;
            using(var dc=scene.Open()){
                dc.DrawRectangle(Brushes.Transparent,null,new Rect(size));
                if(right<=left+80)return;
                var rule=new Pen(Appearance.Snapshot("SoftEdge"),1);
                for(int i=0;i<=4;i++){
                    long value=top*i/4;var label=Text(money(value),"Muted");double y=Y(value);
                    dc.DrawText(label,new Point(left-label.Width-9,y-label.Height/2));
                    dc.DrawLine(rule,new Point(left,y),new Point(right,y));
                }
                int ticks=Math.Max(1,Math.Min(count,(int)((right-left)/112)));
                for(int i=0;i<=ticks;i++){
                    int index=(int)Math.Round(count*i/(double)ticks);
                    var label=Text(i==0?"Today":BudgetDate(dates[index]).ToString("MMM yyyy",CultureInfo.InvariantCulture),"Muted");
                    dc.DrawText(label,new Point(Math.Max(left,Math.Min(right-label.Width,X(index)-label.Width/2)),bottom+6));
                }
                SeriesLine(dc,usual,"SliceOrange",true);SeriesLine(dc,trial,"Accent",false);
            }
            scene.Freeze();
        }
        protected override void OnRender(DrawingContext dc){
            if(scene==null||size!=RenderSize)Build();
            dc.DrawDrawing(scene);
            if(hover<0||right<=left+80)return;
            double x=X(hover);
            dc.DrawLine(new Pen(Appearance.Get("Muted"),1),new Point(x,8),new Point(x,bottom));
            var lines=new[]{Text(Core.DateText(dates[hover]),"Ink",true),Text("Usual    "+money(usual[hover]),"SliceOrange",true),
                Text("Trial      "+money(trial[hover]),"Accent",true)};
            double w=lines.Max(t=>t.Width)+24;
            double pos=x+w+12>right?Math.Max(0,x-w-10):x+10;
            dc.DrawRoundedRectangle(Appearance.Get("Paper"),new Pen(Appearance.Get("Line"),1),new Rect(pos,15,w,75),5,5);
            for(int i=0;i<3;i++)dc.DrawText(lines[i],new Point(pos+10,22+i*20));
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);if(right<=left)return;
            int next=Math.Max(0,Math.Min(count,(int)Math.Round(count*(e.GetPosition(this).X-left)/(right-left))));
            if(hover!=next){hover=next;InvalidateVisual();}
        }
        protected override void OnMouseLeave(MouseEventArgs e){base.OnMouseLeave(e);hover=-1;InvalidateVisual();}
    }
 }
}
