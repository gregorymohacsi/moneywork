using System;
using System.Collections.Generic;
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
    // Indices follow the positive allocations in the Rust report, never the
    // user's table sort. Angles are for display only, not amount calculations.
    sealed class SpendingRing:FrameworkElement {
        const double Turn=2*Math.PI;
        public event Action<int> Picked;
        public event Action Inspect;
        public int Selected{get;private set;}
        public int Count{get{return rows.Count;}}
        List<SpendLine> rows=new List<SpendLine>();
        double[] ends=new double[0];
        double radius,inner;
        Point center;
        static readonly string[] palette={"SliceBlue","SliceOrange","SliceGreen","SliceViolet","SlicePink","SliceTeal","SliceGold","SliceIndigo"};
        public static Brush Hue(int i){return Appearance.Get(palette[i%palette.Length]);}
        public SpendingRing(){
            Focusable=true;ClipToBounds=true;Cursor=Cursors.Hand;Selected=-1;
            AutomationProperties.SetHelpText(this,"Choose a spending category with the arrow keys. Enter shows the posted shares.");
            IsKeyboardFocusedChanged+=(s,e)=>InvalidateVisual();
        }
        protected override AutomationPeer OnCreateAutomationPeer(){return new FrameworkElementAutomationPeer(this);}
        public void SetRows(List<SpendLine> positive,decimal total){
            rows=positive;ends=new double[rows.Count];
            decimal amount=0;
            for(int i=0;i<rows.Count;i++){
                amount+=rows[i].Spent;
                ends[i]=Turn*(double)(amount/total);
            }
            Focusable=rows.Count>0;Select(-1);
        }
        double Start(int i){return i==0?0:ends[i-1];}
        double Middle(int i){return (Start(i)+ends[i])/2;}
        public string Share(int i){
            double percent=(ends[i]-Start(i))*100/Turn;
            return percent<.05?"<0.1%":percent>99.95&&Count>1?">99.9%":percent.ToString("0.#",CultureInfo.InvariantCulture)+"%";
        }
        string Describe(int i){return rows[i].Category+"   "+ReportDollars(rows[i].Spent)+"   "+Share(i);}
        public void Select(int i){
            Selected=i;
            AutomationProperties.SetName(this,i>=0?Describe(i):Count>0?"Share of spending. No slice selected.":"No posted spending.");
            InvalidateVisual();
        }
        Point At(double angle,double r){return new Point(center.X+Math.Sin(angle)*r,center.Y-Math.Cos(angle)*r);}
        public Point Sample(int i){return At(Middle(i),(radius+inner)/2);}
        int Hit(Point p){
            var delta=p-center;
            if(delta.Length<inner||delta.Length>radius+4)return -1;
            double a=Math.Atan2(delta.X,-delta.Y);if(a<0)a+=Turn;
            for(int i=0;i<Count;i++)if(a<ends[i])return i;
            return -1;
        }
        public void Pick(Point point){
            int i=Hit(point);
            if(i>=0&&Picked!=null)Picked(i);
        }
        protected override void OnMouseMove(MouseEventArgs e){
            int i=Hit(e.GetPosition(this));ToolTip=i<0?null:Describe(i);
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){
            var point=e.GetPosition(this);if(Hit(point)<0)return;
            Focus();Pick(point);if(e.ClickCount==2&&Inspect!=null)Inspect();e.Handled=true;
        }
        protected override void OnKeyDown(KeyEventArgs e){
            if(Count==0)return;
            int next=Selected;
            switch(e.Key){
                case Key.Up:case Key.Left:next--;break;
                case Key.Down:case Key.Right:next++;break;
                case Key.Home:next=0;break;
                case Key.End:next=Count-1;break;
                case Key.Enter:if(Selected>=0&&Inspect!=null)Inspect();break;
                default:base.OnKeyDown(e);return;
            }
            if(e.Key!=Key.Enter&&Picked!=null)Picked(Math.Max(0,Math.Min(Count-1,next)));
            e.Handled=true;
        }
        void Label(DrawingContext dc,string text,Point p,double size,Brush ink){
            var type=DesktopType.Strong;
            var run=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,type,size,ink,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(run,new Point(p.X-run.Width/2,p.Y-run.Height/2));
        }
        protected override void OnRender(DrawingContext dc){
            radius=Math.Min(ActualWidth,ActualHeight)/2-12;
            if(Count==0||radius<25)return;
            center=new Point(ActualWidth/2,ActualHeight/2);inner=radius*.56;
            var paper=Appearance.Get("Paper");var ink=Appearance.Get("Ink");
            var rule=new Pen(paper,2);
            for(int i=0;i<Count;i++){
                double r=radius+(i==Selected?4:0),a=Start(i),b=ends[i];
                if(Count==1)dc.DrawEllipse(Hue(i),null,center,r,r);
                else{
                    var segment=new StreamGeometry();
                    using(var g=segment.Open()){
                        g.BeginFigure(At(a,r),true,true);
                        g.ArcTo(At(b,r),new Size(r,r),0,b-a>Math.PI,SweepDirection.Clockwise,true,false);
                        g.LineTo(At(b,inner),true,false);
                        g.ArcTo(At(a,inner),new Size(inner,inner),0,b-a>Math.PI,SweepDirection.Counterclockwise,true,false);
                    }
                    dc.DrawGeometry(Hue(i),rule,segment);
                }
                if((b-a)*inner>20&&radius>52&&i<99)
                    Label(dc,(i+1).ToString(),Sample(i),12,Appearance.Get("SliceInk"));
            }
            dc.DrawEllipse(paper,null,center,inner,inner);
            if(Selected>=0){
                double a=Start(Selected),b=ends[Selected],r=radius+7;
                var mark=new Pen(ink,2);
                if(Count==1)dc.DrawEllipse(null,mark,center,r,r);
                else{
                    var arc=new StreamGeometry();
                    using(var g=arc.Open()){
                        g.BeginFigure(At(a,r),false,false);
                        g.ArcTo(At(b,r),new Size(r,r),0,b-a>Math.PI,SweepDirection.Clockwise,true,false);
                    }
                    dc.DrawGeometry(null,mark,arc);
                }
                if(inner>26)Label(dc,Share(Selected),center,Math.Min(20,inner*.43),ink);
            }
            if(IsKeyboardFocused)dc.DrawRectangle(null,new Pen(ink,1){DashStyle=DashStyles.Dash},new Rect(2,2,ActualWidth-4,ActualHeight-4));
        }
    }
 }
}
