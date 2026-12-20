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
    // All values and differences come from one compare_budgets response.
    sealed class BudgetTrace {
        static readonly string[] colours={"SliceBlue","SliceOrange","SliceGreen","SliceViolet","SliceTeal","SlicePink","SliceGold","SliceIndigo"};
        static readonly double[][] strokes={new double[0],new double[]{5,2},new double[]{1,2},new double[]{5,2,1,2},new double[]{9,2},new double[]{3,2},new double[]{1,1},new double[]{7,2,2,2,2,2}};
        public int Style;
        public string Key;
        public long Id;
        public string Name;
        public int Notes;
        public Dictionary<string,object>[] Points;
        public Brush Ink{get{return Appearance.Get(colours[Style%colours.Length]);}}
        public DoubleCollection Pattern{get{return new DoubleCollection(strokes[Style%strokes.Length]);}}
        public long? Value(int i){return Points[i]["cumulative"]==null?(long?)null:Core.Num(Points[i]["cumulative"]);}
        public string Exact(int i){return Value(i).HasValue?Core.SignedMoney(Value(i)):"Unavailable";}
    }

    sealed class BudgetCurves:FrameworkElement {
        BudgetTrace[] lines=new BudgetTrace[0];
        BudgetTrace active;
        string[] ends;
        int selected;
        double left,step;
        public event Action<int> Choose;
        public event Action Inspect;
        public BudgetCurves(){
            Focusable=true;ClipToBounds=true;Cursor=Cursors.Cross;
            AutomationProperties.SetHelpText(this,"Monthly cumulative planned income less expenses. Left and Right change month. Home and End jump. Enter inspects the category amounts.");
            IsKeyboardFocusedChanged+=(s,e)=>InvalidateVisual();
        }
        protected override AutomationPeer OnCreateAutomationPeer(){return new FrameworkElementAutomationPeer(this);}
        public void Show(BudgetTrace[] visible,BudgetTrace focus,int month,string[] dates){
            lines=visible;active=focus;selected=month;ends=dates;ToolTip=null;
            AutomationProperties.SetName(this,lines.Length==0?"No comparable budgets":Describe(selected));
            InvalidateVisual();
        }
        string Describe(int i){
            return "Cumulative planned surplus through "+ends[i]+" (NZD)\n"+
                String.Join("\n",lines.Select(t=>t.Name+"   "+t.Exact(i)));
        }
        protected override void OnKeyDown(KeyEventArgs e){
            if(lines.Length==0){base.OnKeyDown(e);return;}
            int i=selected;
            switch(e.Key){
                case Key.Left:i--;break;
                case Key.Right:i++;break;
                case Key.Home:i=0;break;
                case Key.End:i=11;break;
                case Key.Enter:if(Inspect!=null)Inspect();e.Handled=true;return;
                default:base.OnKeyDown(e);return;
            }
            if(Choose!=null)Choose(Math.Max(0,Math.Min(i,11)));e.Handled=true;
        }
        internal double Center(int i){return left+i*step;}
        int Index(double x){return Math.Max(0,Math.Min(11,(int)Math.Round((x-left)/step)));}
        internal void Pick(double x){
            if(lines.Length!=0&&step>0&&Choose!=null)Choose(Index(x));
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){
            base.OnMouseLeftButtonDown(e);Focus();Pick(e.GetPosition(this).X);e.Handled=true;
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            if(lines.Length>0&&step>0)ToolTip=Describe(Index(e.GetPosition(this).X));
        }
        FormattedText Text(string s,Brush b,bool bold=false){
            return new FormattedText(s,CultureInfo.GetCultureInfo("en-NZ"),FlowDirection.LeftToRight,
                bold?DesktopType.Strong:DesktopType.Regular,DesktopType.Helper,b,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        static decimal Interval(decimal target){
            decimal k=1;
            while(10*k<target)k*=10;
            return target<=k?k:target<=2*k?2*k:target<=5*k?5*k:10*k;
        }
        protected override void OnRender(DrawingContext dc){
            var paper=Appearance.Get("Paper");var ink=Appearance.Get("Ink");var muted=Appearance.Get("Muted");
            var accent=Appearance.Get("Accent");var rule=Appearance.Get("Line");
            dc.DrawRectangle(paper,null,new Rect(RenderSize));
            if(ActualWidth<320||ActualHeight<110)return;
            var values=lines.SelectMany(l=>Enumerable.Range(0,12).Select(i=>l.Value(i))).Where(x=>x.HasValue).Select(x=>(decimal)x.Value).ToList();
            if(values.Count==0){
                dc.DrawText(Text(lines.Length==0?"Save a calendar budget in Budget → Year review.":"No cumulative result. Check January income and expense targets.",ink),new Point(18,22));
                return;
            }
            values.Add(0);
            double top=18,bottom=ActualHeight-32;
            decimal tick=Interval(Math.Max(2,values.Max()-values.Min())/(decimal)Math.Max(2,Math.Floor((bottom-top)/31)));
            decimal lo=Math.Floor(values.Min()/tick)*tick,hi=Math.Ceiling(values.Max()/tick)*tick;
            if(hi==lo){lo-=tick;hi+=tick;}
            Func<decimal,double> y=v=>bottom-(double)((v-lo)/(hi-lo))*(bottom-top);
            Func<decimal,string> label=v=>(v<0?"-$":"$")+(Math.Abs(v)/100m).ToString(tick>=100?"N0":"N2",CultureInfo.GetCultureInfo("en-NZ"));
            left=Math.Max(Text(label(hi),ink).Width,Text(label(lo),ink).Width)+24;
            step=(ActualWidth-left-28)/11;
            double cursor=Center(selected);
            dc.DrawRectangle(Appearance.Get("Header"),null,new Rect(cursor-step*.31,top-7,step*.62,bottom-top+14));
            for(decimal v=lo;v<=hi;v+=tick){
                var t=Text(label(v),v==0?ink:muted,v==0);
                dc.DrawText(t,new Point(left-12-t.Width,y(v)-t.Height/2));
                dc.DrawLine(new Pen(v==0?ink:rule,v==0?1.4:.55),new Point(left,y(v)),new Point(Center(11),y(v)));
            }
            dc.DrawLine(new Pen(accent,1){DashStyle=DashStyles.Dot},new Point(cursor,top-6),new Point(cursor,bottom+7));
            for(int i=0;i<12;i++){
                var t=Text(CultureInfo.GetCultureInfo("en-NZ").DateTimeFormat.GetAbbreviatedMonthName(i+1),selected==i?accent:muted,selected==i);
                dc.DrawText(t,new Point(Center(i)-t.Width/2,bottom+10));
                if(selected==i)dc.DrawLine(new Pen(accent,2),new Point(cursor-14,ActualHeight-4),new Point(cursor+14,ActualHeight-4));
            }
            // Place the chosen line on top. Concentric markers keep coincident
            // month ends discoverable. The table retains every exact value.
            int n=lines.Length;
            foreach(var l in lines.OrderBy(r=>r==active)){
                bool focus=l==active;var pen=new Pen(l.Ink,focus?2.85:2);
                if(l.Pattern.Count!=0)pen.DashStyle=new DashStyle(l.Pattern,0);
                var geometry=new StreamGeometry();
                using(var ctx=geometry.Open()){
                    bool started=false;
                    for(int i=0;i<12;i++){
                        var value=l.Value(i);if(!value.HasValue){started=false;continue;}
                        var p=new Point(Center(i),y(value.Value));
                        if(!started)ctx.BeginFigure(p,false,false);else ctx.LineTo(p,true,false);
                        started=true;
                    }
                }
                dc.PushOpacity(focus||SystemParameters.HighContrast?1:.70);
                dc.DrawGeometry(null,pen,geometry);dc.Pop();
                for(int i=0;i<12;i++){
                    var v=l.Value(i);if(!v.HasValue)continue;
                    if(!focus&&i!=selected&&i!=11)continue;
                    var p=new Point(Center(i),y(v.Value));
                    double r=i==selected?4+Math.Min(n-1,3)*2.5:focus?3:4;
                    dc.DrawEllipse(i==selected&&focus?l.Ink:paper,new Pen(l.Ink,focus?2.3:1.6),p,r,r);
                }
                n--;
            }
            if(IsKeyboardFocused)dc.DrawRectangle(null,new Pen(accent,2),new Rect(1,1,ActualWidth-2,ActualHeight-2));
        }
    }
}
