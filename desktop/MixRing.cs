using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    sealed class MixSlice {
        public string Category,Share;
        public long Cents;
        public List<BudgetPosting> Postings;
        public bool Income;
        public int Number;
        public double Start,End;
        public string Description{get{return (Income?"Income":"Spending")+"   ·   "+Category+"   "+Core.Money(Cents)+"   "+Share;}}
        public string Key{get{return (Income?"+":"-")+Category;}}
        public Brush Colour{get{
            int[] hues=Income?credits:debits;
            return SpendingRing.Hue(hues[(Number-1)%hues.Length]);
        }}
        static readonly int[] credits={2,0,5,7,3,6,4,1},debits={1,3,0,6,4,5,7,2};
    }

    abstract class MixPlot:FrameworkElement {
        public readonly List<MixSlice> Slices=new List<MixSlice>();
        public MixSlice Selected;
        public Action<MixSlice> Choose;
        public Action Inspect;
        public readonly string Net,State;
        protected readonly string tone;
        protected const double Turn=2*Math.PI;
        protected MixPlot(Dictionary<string,object> model,string help){
            Append(model,"income","received",true);
            Append(model,"expenses","spent",false);
            object n=model["net"];
            Net=n==null?"—":Core.SignedMoney(n);
            State=n==null?"No data":Core.Num(n)==0?"Even":Core.Num(n)>0?"Surplus":"Shortfall";
            tone=Appearance.ResultTone(n);
            Cursor=Cursors.Arrow;
            Focusable=Slices.Count>0;
            AutomationProperties.SetName(this,State+" "+Net);
            AutomationProperties.SetHelpText(this,help+" Arrows choose a category. Enter opens postings.");
            IsKeyboardFocusedChanged+=(s,e)=>InvalidateVisual();
        }
        protected override AutomationPeer OnCreateAutomationPeer(){return new FrameworkElementAutomationPeer(this);}
        void Append(Dictionary<string,object> data,string key,string total,bool income){
            decimal cumulative=0;
            int i=0;
            foreach(var obj in Core.Arr(data[key])){
                var d=Core.Dict(obj);long cents=Core.Num(d["cents"]);
                decimal sum=Core.Num(data[total]);
                var s=new MixSlice{Category=(string)d["category"],Cents=cents,Income=income,Share=(string)d["share"],
                    Number=++i,Postings=BudgetPosting.Read(d["postings"]),Start=Turn*(double)(cumulative/sum)};
                cumulative+=cents;s.End=Turn*(double)(cumulative/sum);Slices.Add(s);
            }
        }
        public void Select(MixSlice s){
            Selected=s;
            AutomationProperties.SetName(this,State+" "+Net+". "+s.Description);
            InvalidateVisual();
        }
        public abstract Point Sample(MixSlice s);
        protected abstract MixSlice Hit(Point p);
        public bool Pick(Point p){
            var slice=Hit(p);if(slice==null)return false;
            Choose(slice);return true;
        }
        protected override void OnMouseMove(MouseEventArgs e){
            var s=Hit(e.GetPosition(this));
            Cursor=s==null?Cursors.Arrow:Cursors.Hand;
            ToolTip=s==null?null:s.Description+"\nOpen postings (Enter)";
        }
        MixSlice pressed;
        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e){Pick(e.GetPosition(this));}
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){
            if(!Pick(e.GetPosition(this)))return;
            Focus();pressed=Selected;CaptureMouse();e.Handled=true;
        }
        protected override void OnLostMouseCapture(MouseEventArgs e){pressed=null;base.OnLostMouseCapture(e);}
        public void ActivateAt(Point point,MixSlice start){
            if(start!=null&&Hit(point)==start){Choose(start);Inspect();}
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){
            if(pressed==null)return;
            var start=pressed;ReleaseMouseCapture();e.Handled=true;
            ActivateAt(e.GetPosition(this),start);
        }
        protected override void OnKeyDown(KeyEventArgs e){
            if(Slices.Count==0)return;
            int i=Slices.IndexOf(Selected);
            switch(e.Key){
                case Key.Up:case Key.Left:i=(i+Slices.Count-1)%Slices.Count;break;
                case Key.Down:case Key.Right:i=(i+1)%Slices.Count;break;
                case Key.Home:i=0;break;
                case Key.End:i=Slices.Count-1;break;
                case Key.Enter:case Key.Space:Inspect();e.Handled=true;return;
                default:base.OnKeyDown(e);return;
            }
            Choose(Slices[i]);e.Handled=true;
        }
    }

    // Both rings span a full turn and each has its own denominator.
    sealed class MixRing:MixPlot {
        readonly double hole;
        const double Track=15,Gap=4;
        public MixRing(Dictionary<string,object> model):base(model,"Inner income, outer spending. Each ring is 100% of its own total."){
            hole=Math.Max(46,Math.Max(Text(Net,DesktopType.Figure,tone).Width,Text(State,DesktopType.Body,"Ink").Width)/2+7);
            Width=Height=2*(hole+2*Track+Gap+7);
        }
        Point Centre{get{return new Point(Width/2,Height/2);}}
        double Radius(bool income){return hole+Track/2+(income?0:Track+Gap);}
        Point At(double a,double r){return Centre+new Vector(Math.Sin(a)*r,-Math.Cos(a)*r);}
        public override Point Sample(MixSlice s){return At((s.Start+s.End)/2,Radius(s.Income));}
        protected override MixSlice Hit(Point p){
            Vector v=p-Centre;double a=Math.Atan2(v.X,-v.Y);if(a<0)a+=Turn;
            foreach(var s in Slices)
                if(Math.Abs(v.Length-Radius(s.Income))<=Track/2&&a>=s.Start&&a<s.End)return s;
            return null;
        }
        FormattedText Text(string s,double size,string role){
            return new FormattedText(s,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,DesktopType.Strong,
                size,Appearance.Get(role),VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        static void DrawText(DrawingContext dc,Point p,FormattedText t){
            dc.DrawText(t,new Point(p.X-t.Width/2,p.Y-t.Height/2));
        }
        void Arc(DrawingContext dc,Pen pen,double r,double a,double b){
            if(b-a>=Turn-1e-12){dc.DrawEllipse(null,pen,Centre,r,r);return;}
            var arc=new StreamGeometry();
            using(var g=arc.Open()){
                g.BeginFigure(At(a,r),false,false);
                g.ArcTo(At(b,r),new Size(r,r),0,b-a>Math.PI,SweepDirection.Clockwise,true,false);
            }
            dc.DrawGeometry(null,pen,arc);
        }
        protected override void OnRender(DrawingContext dc){
            dc.DrawRectangle(Appearance.Get("Paper"),null,new Rect(0,0,Width,Height));
            foreach(bool income in new[]{true,false}){
                double r=Radius(income);
                dc.DrawEllipse(null,new Pen(Appearance.Get("Stripe"),Track),Centre,r,r);
                foreach(var s in Slices){
                    if(s.Income!=income)continue;
                    double gap=s.End-s.Start==Turn?0:Math.Min(.8/r,(s.End-s.Start)*.08);
                    Arc(dc,new Pen(s.Colour,Track),r,s.Start+gap,s.End-gap);
                    if(s==Selected)Arc(dc,new Pen(Appearance.Get("Ink"),2),r+Track/2+2,s.Start,s.End);
                    var label=Text(s.Number.ToString(),DesktopType.Helper,"SliceInk");
                    if((s.End-s.Start)*(r-Track/2)>label.Width+10&&s.Number<100)DrawText(dc,Sample(s),label);
                }
            }
            DrawText(dc,Centre+new Vector(0,-11),Text(State,DesktopType.Body,"Ink"));
            DrawText(dc,Centre+new Vector(0,10),Text(Net,DesktopType.Figure,tone));
            if(IsKeyboardFocused)dc.DrawRectangle(null,new Pen(Appearance.Get("Ink"),1){DashStyle=DashStyles.Dash},new Rect(1,1,Width-2,Height-2));
        }
    }
 }
}
