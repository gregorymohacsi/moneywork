using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    // Sankey with two independent sets of ribbons meeting a single neutral pool.
    // Only actual categories have a MixSlice, so a residual cannot open a posting.
    sealed class MoneyFlowPlot:MixPlot {
        sealed class Band {
            public MixSlice Slice;
            public decimal Cents;
            public double Y,Middle,Thickness,Row;
            public Brush Colour;
            public Geometry Ribbon;
            public Button Link;
            public Point Sample;
        }
        const double PoolHeight=104,VisibleHeight=360;
        static readonly string[] incomingTones={"SliceBlue","SliceTeal","SliceIndigo"};
        static readonly string[] outgoingTones={"SliceOrange","SliceViolet","SliceGold","SlicePink","SliceTeal"};
        static Brush BandColour(MixSlice s){
            var tones=s.Income?incomingTones:outgoingTones;
            return Appearance.Get(tones[(s.Number-1)%tones.Length]);
        }
        readonly List<Band> left=new List<Band>(),right=new List<Band>();
        readonly Dictionary<MixSlice,Band> bySlice=new Dictionary<MixSlice,Band>();
        readonly decimal pool;
        public decimal InputTotal{get{return left.Sum(b=>b.Cents);}}
        public decimal OutputTotal{get{return right.Sum(b=>b.Cents);}}
        public string DifferenceSide{get{return left.Any(b=>b.Slice==null)?"Shortfall":right.Any(b=>b.Slice==null)?"Surplus":null;}}
        public Button LinkFor(MixSlice s){return bySlice[s].Link;}

        public MoneyFlowPlot(Dictionary<string,object> model):base(model,"Money flow. Pooled totals only. Select a posted category for evidence."){
            if(model["net"]==null)return;
            foreach(var s in Slices){
                var band=new Band{Slice=s,Cents=s.Cents,Colour=BandColour(s)};
                (s.Income?left:right).Add(band);bySlice.Add(s,band);
            }
            decimal income=Core.Num(model["received"]),spent=Core.Num(model["spent"]),net=Core.Num(model["net"]);
            if(InputTotal!=income||OutputTotal!=spent)throw new InvalidOperationException("Category totals disagree with posted amounts.");
            if(net!=0)(net<0?left:right).Add(new Band{Cents=Math.Abs(net),Colour=Appearance.Get(tone)});
            pool=Math.Max(income,spent);
            if(InputTotal!=pool||OutputTotal!=pool)throw new InvalidOperationException("The cash flow does not balance.");
            if(pool==0)return;
            Height=PoolHeight+Math.Max(68,Math.Max(left.Count,right.Count)*(DesktopType.Row+4));
            Layout(left);Layout(right);
        }
        void Layout(List<Band> side){
            // Unweighted space is for labels only. Ribbon width always uses
            // the same cents-to-pixels ratio, including tiny categories.
            double gap=(Height-PoolHeight)/side.Count;
            double y=0,middle=(Height-PoolHeight)/2;
            foreach(var b in side){
                b.Thickness=PoolHeight*(double)(b.Cents/pool);
                b.Row=gap+b.Thickness;b.Y=y+b.Row/2;b.Middle=middle+b.Thickness/2;
                y+=b.Row;middle+=b.Thickness;
            }
        }
        static Grid Columns(){
            var columns=new Grid();
            foreach(int size in new[]{31,38,31})
                columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(size,GridUnitType.Star)});
            return columns;
        }
        static void Place(Grid g,UIElement e,int col){Grid.SetColumn(e,col);g.Children.Add(e);}
        static DockPanel Heading(string text,object value){
            var bar=new DockPanel{Margin=new Thickness(7,1,7,1)};
            var amount=DesktopType.Text("MWFigure",value==null?"—":Core.Money(value));
            DockPanel.SetDock(amount,Dock.Right);bar.Children.Add(amount);
            bar.Children.Add(DesktopType.Text("MWPaneTitle",text));return bar;
        }
        public FrameworkElement Surface(Dictionary<string,object> data){
            var panel=new StackPanel{Margin=new Thickness(6,4,6,5)};
            if(data["net"]==null){
                var missing=MixText("Check the period or import a statement.","Muted");
                missing.Margin=new Thickness(6,7,6,7);panel.Children.Add(missing);return panel;
            }
            var head=Columns();panel.Children.Add(head);
            head.ToolTip="Posted "+Core.Unit+" including returns. Linked transfers excluded.";
            Place(head,Heading("Income & refunds",data["received"]),0);
            Place(head,Heading("Spending",data["spent"]),2);
            var caption=MixText(pool==0?"No income or spending":Height>VisibleHeight?State+" "+Net:DifferenceSide==null?"Even · "+Net:"Pooled totals","Muted");
            caption.HorizontalAlignment=HorizontalAlignment.Center;
            caption.ToolTip="Each side groups posted totals. Individual deposits are not assigned to bills.";
            Place(head,caption,1);
            if(pool==0)return panel;
            var rows=Columns();Place(rows,this,1);
            Place(rows,Labels(left,true),0);Place(rows,Labels(right,false),2);
            var scroll=new ScrollViewer{Content=rows,MaxHeight=VisibleHeight,Focusable=false,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            scroll.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=Application.Current.FindResource("MWLedgerScroll");
            panel.Children.Add(scroll);
            return panel;
        }
        StackPanel Labels(List<Band> side,bool incoming){
            var labels=new StackPanel();
            // Drop a parent only if the remaining category is unique on this side.
            var names=new Dictionary<MixSlice,string>();
            foreach(var group in side.Where(b=>b.Slice!=null).Select(b=>b.Slice)
                    .GroupBy(s=>s.Category.Split(new[]{" / "},StringSplitOptions.None).Last(),StringComparer.OrdinalIgnoreCase)){
                bool unique=group.Count()==1;
                foreach(var s in group)names[s]=unique?group.Key:s.Category;
            }
            foreach(var b in side){
                var slice=b.Slice;
                var slot=new Grid{Height=b.Row};
                var row=new DockPanel{Margin=new Thickness(6,1,6,1)};
                var amount=MixText(slice==null?Net:Core.Money(slice.Cents),slice==null?tone:"Ink");
                amount.FontWeight=FontWeights.SemiBold;
                amount.Margin=new Thickness(6,0,0,0);DockPanel.SetDock(amount,Dock.Right);row.Children.Add(amount);
                var name=MixText(slice==null?State:names[slice],slice==null?tone:"Ink");
                name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
                row.Children.Add(name);
                if(slice==null){
                    name.FontWeight=FontWeights.Bold;row.Background=Appearance.Get("Stripe");
                    row.ToolTip=State+" "+Net+" · Difference between income and spending. No separate posting.";
                    row.Height=DesktopType.Row+2;row.VerticalAlignment=VerticalAlignment.Center;slot.Children.Add(row);
                }else{
                    var link=b.Link=new Button{Content=row,Tag=slice,Margin=new Thickness(1),MinHeight=DesktopType.Row,
                        Padding=new Thickness(0),VerticalAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                        Cursor=Cursors.Hand,Background=Brushes.Transparent,BorderThickness=new Thickness(0),ToolTip=slice.Description+"\nOpen postings (Enter)"};
                    AutomationProperties.SetName(link,"Open postings · "+slice.Description);
                    link.Click+=(s,e)=>{Choose(slice);Inspect();};
                    link.GotKeyboardFocus+=(s,e)=>Choose(slice);
                    link.PreviewMouseRightButtonDown+=(s,e)=>Choose(slice);
                    slot.Children.Add(link);
                }
                var edge=new Border{Background=b.Colour,Width=3,Height=DesktopType.Row-4,IsHitTestVisible=false,
                    HorizontalAlignment=incoming?HorizontalAlignment.Right:HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
                slot.Children.Add(edge);labels.Children.Add(slot);
            }
            return labels;
        }
        public void Highlight(MixSlice slice){
            foreach(var b in bySlice.Values)b.Link.Background=b.Slice==slice?Appearance.Get("Header"):Brushes.Transparent;
            if(IsKeyboardFocused)bySlice[slice].Link.BringIntoView();
        }
        public override Point Sample(MixSlice s){return bySlice[s].Sample;}
        protected override MixSlice Hit(Point point){
            foreach(var b in bySlice.Values)
                if(b.Ribbon!=null&&b.Ribbon.FillContains(point,0.01,ToleranceType.Absolute))return b.Slice;
            return null;
        }
        void PaintSide(DrawingContext dc,List<Band> bands,bool incoming){
            double x=incoming?0:ActualWidth,end=ActualWidth/2+(incoming?-6:6),mid=(x+end)/2;
            foreach(var b in bands){
                double a=b.Y,z=b.Middle,r=b.Thickness/2;
                var path=new StreamGeometry();
                using(var g=path.Open()){
                    g.BeginFigure(new Point(x,a-r),true,true);
                    g.BezierTo(new Point(mid,a-r),new Point(mid,z-r),new Point(end,z-r),true,false);
                    g.LineTo(new Point(end,z+r),true,false);
                    g.BezierTo(new Point(mid,z+r),new Point(mid,a+r),new Point(x,a+r),true,false);
                }
                path.Freeze();b.Ribbon=path;b.Sample=new Point(mid,(a+z)/2);
                bool selected=b.Slice!=null&&b.Slice==Selected;
                dc.PushOpacity(SystemParameters.HighContrast?1:selected ? .90 : .65);
                dc.DrawGeometry(b.Colour,null,path);dc.Pop();
                if(selected)dc.DrawGeometry(null,new Pen(Appearance.Get("Ink"),1.2),path);
            }
        }
        protected override void OnRender(DrawingContext dc){
            if(pool<=0||ActualWidth<18)return;
            dc.DrawRectangle(Appearance.Get("Paper"),null,new Rect(0,0,ActualWidth,Height));
            PaintSide(dc,left,true);PaintSide(dc,right,false);
            dc.DrawRectangle(Appearance.Get("Muted"),null,new Rect(ActualWidth/2-4,(Height-PoolHeight)/2,8,PoolHeight));
            if(IsKeyboardFocused)dc.DrawRectangle(null,new Pen(Appearance.Get("Ink"),1){DashStyle=DashStyles.Dash},
                new Rect(1,1,ActualWidth-2,Height-2));
        }
    }
 }
}
