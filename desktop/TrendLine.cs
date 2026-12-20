using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    // A static vector layer and a separate pointer layer. No layout or queries on hover.
    sealed class TrendLine:FrameworkElement {
        readonly decimal?[] values;
        readonly string[] captions;
        readonly string tone;
        readonly decimal min,max;
        readonly bool hasData;
        DrawingGroup scene;
        Size size;
        int palette=-1,hover=-1;
        double scale;
        public TrendLine(decimal?[] points,string[] labels,string color){
            values=points;captions=labels;tone=color;
            var known=values.Where(v=>v.HasValue).Select(v=>v.Value).ToArray();
            hasData=known.Length>0;
            if(hasData){min=known.Min();max=known.Max();}
            Height=116;Margin=new Thickness(3,10,3,2);ClipToBounds=true;
        }
        double X(int i){return 5+(ActualWidth-10)*i/Math.Max(1,values.Length-1);}
        double Y(int i){return min==max?ActualHeight/2:6+(ActualHeight-12)*(double)((max-values[i].Value)/(max-min));}
        FormattedText Label(string value,string brush){
            return new FormattedText(value,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,DesktopType.Strong,12,
                Appearance.Snapshot(brush),VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            if(!hasData||ActualWidth<=10)return;
            int i=(int)Math.Round((e.GetPosition(this).X-5)*(values.Length-1)/(ActualWidth-10));
            i=Math.Max(0,Math.Min(values.Length-1,i));
            if(i!=hover){hover=i;InvalidateVisual();}
        }
        protected override void OnMouseLeave(MouseEventArgs e){base.OnMouseLeave(e);hover=-1;InvalidateVisual();}
        void DrawSeries(){
            size=RenderSize;palette=Appearance.Revision;scale=VisualTreeHelper.GetDpi(this).PixelsPerDip;
            scene=new DrawingGroup();
            var color=Appearance.Snapshot(tone);
            using(var dc=scene.Open()){
                var grid=new Pen(Appearance.Snapshot("Line"),1);
                dc.PushOpacity(.65);
                for(int j=0;j<=3;j++){
                    double y=6+j*(ActualHeight-12)/3;
                    dc.DrawLine(grid,new Point(0,y),new Point(ActualWidth,y));
                }
                dc.Pop();
                var path=new StreamGeometry();
                using(var g=path.Open()){
                    for(int i=0;i<values.Length;i++){
                        if(!values[i].HasValue)continue;
                        var p=new Point(X(i),Y(i));
                        bool first=i==0||!values[i-1].HasValue;
                        if(first)g.BeginFigure(p,false,false);else g.LineTo(p,true,true);
                        if(first||i+1==values.Length||!values[i+1].HasValue||values.Length<=14)dc.DrawEllipse(color,null,p,3.5,3.5);
                    }
                }
                path.Freeze();
                dc.DrawGeometry(null,new Pen(color,2.4){LineJoin=PenLineJoin.Round},path);
            }
            scene.Freeze();
        }
        protected override void OnRender(DrawingContext dc){
            if(ActualWidth<=10||ActualHeight<20)return;
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
            if(!hasData){dc.DrawText(Label("No dated balances","Warning"),new Point());return;}
            if(scene==null||size!=RenderSize||palette!=Appearance.Revision||scale!=VisualTreeHelper.GetDpi(this).PixelsPerDip)DrawSeries();
            dc.DrawDrawing(scene);
            if(hover<0)return;
            var pen=new Pen(Appearance.Get(tone),1.5);
            double x=X(hover);
            dc.DrawLine(pen,new Point(x,4),new Point(x,ActualHeight-4));
            if(values[hover].HasValue)dc.DrawEllipse(Appearance.Get("Paper"),pen,new Point(x,Y(hover)),4.5,4.5);
            var tag=Label(captions[hover]+"   "+(values[hover].HasValue?WorthMoney(values[hover]):"No balance"),"Ink");
            double width=tag.Width+16;
            double top=values[hover].HasValue&&Y(hover)<ActualHeight/2?ActualHeight-tag.Height-12:2;
            double start=Math.Max(0,Math.Min(ActualWidth-width-1,x-width/2));
            dc.DrawRoundedRectangle(Appearance.Get("Paper"),new Pen(Appearance.Get("Line"),1),
                new Rect(start,top,width,tag.Height+9),5,5);
            dc.DrawText(tag,new Point(start+8,top+4));
        }
    }
 }
}
