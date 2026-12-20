using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    sealed partial class Programme {
        // One date transform and one cursor for all lanes, the calendar ruler
        // and the cash chart. Only the vertical list of lanes scrolls.
        sealed partial class ProgrammePlot:FrameworkElement {
            internal sealed class Lane {
                public bool Header;
                public string Title,Group,Tone,Key,Caption;
                public int Start,End;
                public Map Item,Span,Reference;
                public List<Map> Points=new List<Map>();
            }
            readonly List<Lane> lanes=new List<Lane>(),lines=new List<Lane>();
            readonly HashSet<string> collapsed=new HashSet<string>();
            object[][] values=new object[0][],preview;
            readonly Dictionary<string,int> indices=new Dictionary<string,int>();
            readonly Dictionary<long,Map> previewSpans=new Dictionary<long,Map>();
            long threshold;
            int size,hover=-1,actualEnd=-1,selected,active=-1;
            string marker;
            double ratio=.61;
            const double Header=44,Split=6;
            static readonly double Row=DesktopType.Row;
            double Left{get{return Math.Max(315,Math.Min(390,Math.Round(ActualWidth*.294)));}}
            double Right{get{return Math.Max(Left+1,ActualWidth-5);}}
            double Divider{get{return Math.Max(Header+Row*3,Math.Min(ActualHeight-170,Math.Round(ActualHeight*ratio)));}}
            double Step{get{return (Right-Left)/Math.Max(1,VisibleDays);}}
            public int Capacity{get{return Math.Max(1,(int)Math.Floor((Divider-Header)/Row));}}
            public int MaxRow{get{return Math.Max(0,lines.Count-Capacity);}}
            public int TopRow{get;private set;}
            public int Offset{get;private set;}
            public int VisibleDays{get{return size==0?values.Length:Math.Min(values.Length,size);}}
            public int MaxDay{get{return values.Length-VisibleDays;}}
            public int Index{get{return selected;}}
            public string Date{get{return (string)values[Index][0];}}
            public Action Changed,RangeChanged,Edit,Inspect;
            public Action<int> ChangeZoom;
            internal Lane Current{get{return active>=0&&active<lines.Count?lines[active]:null;}}
            public Map Activity{get{return Current==null?null:Current.Item;}}
            public Map Occurrence{get{return Current==null||Activity!=null?null:Current.Points.FirstOrDefault(m=>Equals(m["key"],marker)&&marker!=null);}}
            int CursorDay{get{return hover>=0?hover:selected;}}
            public string Description{
                get{
                    if(values.Length==0)return "";
                    var d=(preview??values)[CursorDay];
                    string prefix=Current==null||Current.Header?"":Current.Title+"    ·    ";
                    return prefix+ComparisonDay.Full(d[0])+"     "+(d[3]!=null?"Posted  ":"B  ")+Core.Money(d[2])+"     A  "+Core.Money(d[1])+
                        "     Change  "+Core.SignedMoney(d[4])+"     "+(Core.Num(d[5])<0?"Below reserve  ":"Headroom  ")+Core.SignedMoney(d[5]);
                }
            }
            public ProgrammePlot(){
                Focusable=true;ClipToBounds=true;SnapsToDevicePixels=true;
                AutomationProperties.SetHelpText(this,"Up or Down selects an activity. Left or Right selects a day. Enter edits it. Space shows cash movements.");
                SizeChanged+=(s,e)=>{Scroll(TopRow);};
                IsKeyboardFocusedChanged+=(s,e)=>InvalidateVisual();
            }
            protected override AutomationPeer OnCreateAutomationPeer(){return new FrameworkElementAutomationPeer(this);}
            public void Reset(){
                hover=active=-1;selected=Offset=TopRow=0;marker=null;collapsed.Clear();
            }
            int At(object day){return indices[(string)day];}
            internal double X(int i){return Left+(i-Offset)*Step;}
            internal double Centre(int i){return X(i)+Step*.5;}
            internal double Y(int row){return Header+(row-TopRow+.5)*Row;}
            internal int FindLane(string name){return lines.FindIndex(l=>l.Title==name);}
            internal int Find(long id){return lines.FindIndex(l=>l.Item!=null&&Core.Num(l.Item["id"])==id);}
            public void Bind(Map plan,Map result,object[][] rows){
                string previous=Current==null?null:Current.Key;
                values=rows;preview=null;previewSpans.Clear();indices.Clear();
                for(int i=0;i<rows.Length;i++)indices.Add((string)rows[i][0],i);
                actualEnd=Array.FindLastIndex(rows,d=>d[3]!=null);
                selected=Math.Min(selected,values.Length-1);hover=-1;
                threshold=Core.Num(result["reserve"]);
                lanes.Clear();
                var items=Maps(plan["items"]).ToDictionary(a=>Core.Num(a["id"]));
                var baseline=Maps(result["reference"]).ToDictionary(a=>Core.Num(a["id"]));
                foreach(var span in Maps(result["spans"])){
                    long id=Core.Num(span["id"]);var item=items[id];string kind=(string)item["kind"];
                    Map prior;baseline.TryGetValue(id,out prior);
                    if(prior!=null&&!Equals(prior["identity"],item["name"]))prior=null;
                    lanes.Add(new Lane{Title=(string)item["name"],Group="Programme activities",Key="item"+id,
                        Tone=(bool)item["excluded"]?"Muted":kind=="Income"?"SliceGreen":kind=="Expense"?"SliceOrange":kind=="Milestone"?"SliceViolet":"SliceBlue",
                        Start=At(span["start"]),End=At(span["finish"]),Item=item,Span=span,Reference=prior,
                        Caption=(bool)item["excluded"]?"Excluded":kind=="Milestone"?"Milestone":Core.SignedMoney(span["total"]),
                        Points=Maps(span["points"])});
                }
                string[] groups={"Income","Bills & commitments","Budget allowances","Posted transactions"};
                var movement=Maps(result["lines"]);
                Func<Map,string> group=m=>(bool)m["posted"]?groups[3]:(string)m["kind"]=="Budget"?groups[2]:Core.Num(m["amount"])>0?groups[0]:groups[1];
                foreach(string section in groups){
                    var records=movement.Where(m=>group(m)==section).GroupBy(m=>m["group"] as string??
                        String.Join("|",new object[]{m["account"],m["kind"],m["category"],section==groups[2]?"":m["name"]}));
                    foreach(var series in records.OrderBy(s=>s.Min(x=>At(x["day"])))){
                        var points=series.OrderBy(x=>At(x["day"])).ToList();
                        var m=points[0];string label=(string)m[section==groups[2]?"category":"name"];
                        long n=Core.Num(m["amount"]);
                        lanes.Add(new Lane{Title=label,Key=series.Key,Group=section,Tone=section==groups[3]?"SliceTeal":
                            section==groups[2]?"SliceViolet":n>0?"SliceGreen":"SliceOrange",Start=At(m["day"]),End=At(points.Last()["day"]),
                            Caption=points.All(p=>Core.Num(p["amount"])==n)?Core.SignedMoney(n):"Varies",Points=points});
                    }
                }
                RefreshRows(previous);
                if(active<0&&lanes.Count>0)active=lines.IndexOf(lanes[0]);
                Offset=Math.Min(Offset,MaxDay);
                SelectOccurrence();
                Update();
            }
            public void Preview(Map result){
                previewSpans.Clear();
                preview=result==null?null:Core.Arr(result["days"]).Select(Core.Arr).ToArray();
                if(result!=null)foreach(var span in Maps(result["spans"]))previewSpans.Add(Core.Num(span["id"]),span);
                Update();
            }
            void RefreshRows(string previous){
                lines.Clear();
                foreach(var group in lanes.GroupBy(l=>l.Group)){
                    lines.Add(new Lane{Header=true,Key=group.Key,Title=group.Key,Group=group.Key,Caption=group.Count().ToString()});
                    if(!collapsed.Contains(group.Key))lines.AddRange(group);
                }
                active=lines.FindIndex(l=>l.Key==previous);
                TopRow=Math.Min(TopRow,MaxRow);
                if(RangeChanged!=null)RangeChanged();Update();
            }
            void Toggle(Lane row){
                if(!collapsed.Remove(row.Group))collapsed.Add(row.Group);
                RefreshRows(row.Group);
            }
            void Update(){
                if(values.Length!=0){
                    AutomationProperties.SetName(this,"Cash Flow Programme. "+Description);
                    if(Changed!=null)Changed();
                }
                InvalidateVisual();
            }
            public void Zoom(int count){size=count;Pan(selected-VisibleDays/2);}
            public void Pan(int index){Offset=Math.Max(0,Math.Min(MaxDay,index));if(RangeChanged!=null)RangeChanged();Update();}
            public void Scroll(int index){TopRow=Math.Max(0,Math.Min(MaxRow,index));if(RangeChanged!=null)RangeChanged();InvalidateVisual();}
            public void Go(object date){Choose(At(date));}
            void SelectOccurrence(){
                var payment=Current==null||Activity!=null?null:Current.Points.FirstOrDefault(p=>Equals(p["day"],Date));
                marker=payment==null?null:payment["key"] as string;
            }
            public void Choose(int index){
                hover=-1;selected=Math.Max(0,Math.Min(values.Length-1,index));
                SelectOccurrence();
                if(selected<Offset||selected>=Offset+VisibleDays)Pan(selected-VisibleDays/2);
                Update();
            }
            public void SelectItem(long id){
                if(collapsed.Remove("Programme activities"))RefreshRows(null);
                SelectLane(Find(id),true);
            }
            void SelectLane(int i,bool focus){
                if(i<0||i>=lines.Count)return;
                active=i;marker=null;
                if(i<TopRow||i>=TopRow+Capacity)Scroll(i-Capacity/2);
                if(Current.Points.Count>0&&Activity==null)marker=Current.Points[0]["key"] as string;
                if(focus&&!Current.Header)Choose(Current.Start);else Update();
            }

            static Brush B(string tone){return Appearance.Get(tone);}
            static Pen Pen(string tone,double width=1,DashStyle dash=null){
                var pen=new Pen(B(tone),width);if(dash!=null)pen.DashStyle=dash;return pen;
            }
            static void Fill(DrawingContext dc,string tone,double x,double y,double width,double height,double opacity=1){
                if(width<=0||height<=0)return;
                if(opacity<1)dc.PushOpacity(opacity);
                dc.DrawRectangle(B(tone),null,new Rect(x,y,width,height));
                if(opacity<1)dc.Pop();
            }
            static void Rule(DrawingContext dc,string tone,double x1,double y1,double x2,double y2,double w=1,DashStyle dash=null){
                dc.DrawLine(Pen(tone,w,dash),new Point(x1,y1),new Point(x2,y2));
            }
            void Label(DrawingContext dc,string text,string role,double x,double mid,double max,bool bold=false,bool right=false,double font=0){
                if(max<6||String.IsNullOrEmpty(text))return;
                var t=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,bold?DesktopType.Strong:DesktopType.Regular,
                    font==0?DesktopType.Helper:font,B(role),VisualTreeHelper.GetDpi(this).PixelsPerDip);
                t.MaxLineCount=1;t.Trimming=TextTrimming.CharacterEllipsis;t.MaxTextWidth=max;
                if(right)t.TextAlignment=TextAlignment.Right;
                dc.DrawText(t,new Point(x,Math.Round(mid-t.Height/2)));
            }
            static void Diamond(DrawingContext dc,double x,double y,string tone,double radius,bool hollow=false){
                var shape=new StreamGeometry();
                using(var g=shape.Open()){
                    g.BeginFigure(new Point(x-radius,y),true,true);
                    g.LineTo(new Point(x,y-radius),true,false);g.LineTo(new Point(x+radius,y),true,false);g.LineTo(new Point(x,y+radius),true,false);
                }
                dc.DrawGeometry(B(hollow?"Paper":tone),Pen(hollow?tone:"Paper",1.3),shape);
            }
            protected override void OnRender(DrawingContext dc){
                base.OnRender(dc);
                Fill(dc,"Paper",0,0,ActualWidth,ActualHeight);
                if(values.Length==0||ActualWidth<500||ActualHeight<220)return;
                Fill(dc,"Header",0,0,ActualWidth,Header);
                Label(dc,Left<345?"Activity":"Activity / commitment","Ink",10,Header/2,Left-196,true,false,DesktopType.Body);
                Label(dc,"Start","Muted",Left-172,Header/2,64,true);
                Label(dc,"Cash ("+Core.Unit+")","Muted",Left-111,Header/2,100,true,true);
                if(lines.Count==0)Label(dc,"Add an activity to start planning.","Muted",14,Header+27,Left-24);
                for(int j=TopRow;j<Math.Min(lines.Count,TopRow+Capacity);j++){
                    var lane=lines[j];double y=Y(j);
                    if(lane.Header)Fill(dc,"Header",0,y-Row/2,Right,Row);
                    else if(j==active){
                        Fill(dc,"Editor",Left,y-Row/2,Right-Left,Row);
                        Fill(dc,"Selection",0,y-Row/2,Left,Row);
                    }else if(j%2==0)Fill(dc,"Stripe",0,y-Row/2,Right,Row);
                }
                Calendar(dc);
                dc.PushClip(new RectangleGeometry(new Rect(Left,Header,Right-Left,Capacity*Row)));
                DrawLinks(dc);
                dc.Pop();
                for(int j=TopRow;j<Math.Min(lines.Count,TopRow+Capacity);j++)DrawLane(dc,j);
                Rule(dc,"Line",Left,0,Left,Divider);
                Rule(dc,"Line",0,Header,Right,Header);
                Fill(dc,"Header",0,Divider,Right,Split);
                Rule(dc,"Line",0,Divider,Right,Divider);
                Fill(dc,"Muted",Right/2-17,Divider+2,34,2);
                Chart(dc);
                if(CursorDay>=Offset&&CursorDay<Offset+VisibleDays){
                    double mark=Centre(CursorDay);
                    Rule(dc,"ChartPlan",mark,Header,mark,Divider,1.1,DashStyles.Dash);
                    double pos=Math.Max(Left,Math.Min(Right-68,mark-34));
                    Fill(dc,"ChartPlan",pos,Header-21,68,21);
                    Label(dc,ComparisonDay.Short(values[CursorDay][0]),"SliceInk",pos+12,Header-11,54,true);
                }
                if(IsKeyboardFocused)dc.DrawRectangle(null,Pen("Accent",1),new Rect(.5,.5,ActualWidth-1,ActualHeight-1));
            }
            readonly List<int> ticks=new List<int>();
            void Calendar(DrawingContext dc){
                ticks.Clear();
                if(actualEnd>=Offset){
                    double edge=Math.Min(Right,X(actualEnd+1));
                    Fill(dc,"SliceTeal",Left,Header,edge-Left,Divider-Header,.055);
                    Rule(dc,"SliceTeal",edge,Header,edge,Divider,1.3,DashStyles.Dash);
                }
                var start=Day(values[Offset][0]);
                bool years=VisibleDays>365;
                double last=-100;
                for(int i=Offset;i<Offset+VisibleDays;i++){
                    var d=start.AddDays(i-Offset);double x=X(i);
                    if(i==Offset||(years?d.DayOfYear==1:d.Day==1)){
                        var next=years?new DateTime(d.Year+1,1,1):new DateTime(d.Year,d.Month,1).AddMonths(1);
                        var end=Math.Min(Right,X(i+(next-d).Days));
                        Fill(dc,"LedgerBand",x,0,end-x,22);
                        Rule(dc,"Line",x,0,x,Divider);
                        if(end-x>40)Label(dc,d.ToString(years?"yyyy":end-x<99?"MMM":"MMMM yyyy",CultureInfo.InvariantCulture),"LedgerBandInk",x+7,11,end-x-10,true);
                    }
                    if(Step>=12&&(d.DayOfWeek==DayOfWeek.Saturday||d.DayOfWeek==DayOfWeek.Sunday))
                        Fill(dc,"Muted",x,Header,Step,Divider-Header,.07);
                    bool tick=Step>=26||i==Offset||(Step>=7?d.DayOfWeek==Core.Formats.FirstDay:Step>=2?d.Day==1||d.Day==15:d.Day==1);
                    if(!tick||x-last<(Step>=26?24:Step>=2?49:44)||Right-x<(Step>=26?20:47))continue;
                    last=x;ticks.Add(i);
                    var fmt=Step>=26?"dd":Step<2?"MMM":"d MMM";
                    if(Math.Abs(x+18-Centre(CursorDay))>54)
                        Label(dc,d.ToString(fmt,CultureInfo.InvariantCulture),"Muted",x+4,33,Math.Min(Right-x-4,Step>=26?Step-5:52));
                    dc.PushOpacity(.38);Rule(dc,"Line",x,22,x,Divider);dc.Pop();
                }
            }
            Map Span(Lane l){
                Map s;
                return l.Item!=null&&previewSpans.TryGetValue(Core.Num(l.Item["id"]),out s)?s:l.Span;
            }
            void DrawLinks(DrawingContext dc){
                for(int i=0;i<lines.Count;i++){
                    var l=lines[i];if(l.Item==null)continue;
                    foreach(var dep in Maps(l.Item["depends"])){
                        int j=Find(Core.Num(dep["from"]));if(j<0)continue;
                        string type=(string)dep["relation"];var prev=Span(lines[j]);var next=Span(l);
                        double x1=type[0]=='F'?X(At(prev["finish"])+1):X(At(prev["start"]));
                        double x2=type[1]=='S'?X(At(next["start"])):X(At(next["finish"])+1);
                        double y1=Y(j),y2=Y(i),turn=x1+(type[0]=='F'?7:-7),elbow=x2+(type[1]=='S'?-9:9);
                        double mid=y1+(j<i?1:-1)*(Row/2-1);
                        string col=i==active||j==active?"Accent":"Muted";
                        Rule(dc,col,x1,y1,turn,y1);Rule(dc,col,turn,y1,turn,mid);Rule(dc,col,turn,mid,elbow,mid);
                        Rule(dc,col,elbow,mid,elbow,y2);Rule(dc,col,elbow,y2,x2,y2);
                        double dx=type[1]=='S'?-4:4;
                        Rule(dc,col,x2+dx,y2-3,x2,y2,1.4);Rule(dc,col,x2+dx,y2+3,x2,y2,1.4);
                    }
                }
            }
            void DrawLane(DrawingContext dc,int index){
                var l=lines[index];var y=Y(index);bool chosen=index==active;
                if(l.Header){
                    Label(dc,(collapsed.Contains(l.Group)?"▸  ":"▾  ")+l.Title+"   ("+l.Caption+")","Accent",8,y,Left-15,true,false,DesktopType.Body);
                    if(chosen)Rule(dc,"Accent",1,y-9,1,y+9,3);
                    return;
                }
                var s=Span(l);bool custom=l.Item!=null;
                int from=custom?At(s["start"]):l.Start,to=custom?At(s["finish"]):l.End;
                var points=custom&&preview!=null?Maps(s["points"]):l.Points;
                string tone=chosen?"SelectedInk":"Ink";
                if(custom&&((bool)l.Item["fixed"]||(bool)l.Item["excluded"]))Diamond(dc,12,y,chosen?"SelectedInk":"Muted",4,true);
                else Fill(dc,chosen?"SelectedInk":l.Tone,9,y-5,5,10);
                Label(dc,l.Title,tone,22,y,Left-201,custom,false,DesktopType.Body);
                Label(dc,ComparisonDay.Short(values[from][0]),chosen?tone:"Muted",Left-172,y,62);
                Label(dc,l.Caption,chosen?tone:custom?l.Tone:"Ink",Left-111,y,100,custom,true);
                dc.PushClip(new RectangleGeometry(new Rect(Left,y-Row/2,Right-Left,Row)));
                double x=X(from),width=X(to+1)-x;
                if(l.Reference!=null){
                    int a=At(l.Reference["start"]),b=At(l.Reference["finish"]);
                    Fill(dc,"Muted",X(a),y+8,Math.Max(3,X(b+1)-X(a)),2.5,.75);
                }
                if(custom){
                    bool excluded=(bool)l.Item["excluded"],milestone=(string)l.Item["kind"]=="Milestone";
                    if(excluded)dc.PushOpacity(.45);
                    if(milestone)Diamond(dc,Centre(from),y,l.Tone,7);
                    else{
                        double height=chosen?14:12;
                        var bar=new Rect(x,y-height/2,Math.Max(3,width),height);
                        dc.DrawRoundedRectangle(B(l.Tone),Pen(l.Tone),bar,2,2);
                        double labelAt=x+12;
                        foreach(var p in points){
                            double px=Centre(At(p["day"]));
                            if(px+7>labelAt&&px-7<labelAt+48)labelAt=px+8;
                        }
                        if(x+width-labelAt>=52)Label(dc,(to-from+1)+" days","SliceInk",labelAt,y-1,x+width-labelAt-5,true);
                        if(chosen&&width>22&&!(bool)l.Item["fixed"])
                            foreach(double handle in new[]{x+3,x+width-3})Rule(dc,"SliceInk",handle,y-4,handle,y+4,1.6);
                        foreach(var m in points)Diamond(dc,Centre(At(m["day"])),y,l.Tone,5.1,true);
                    }
                    if(excluded)dc.Pop();
                    if(x+width+78<Right&&to>=Offset)
                        Label(dc,milestone?l.Title:ComparisonDay.Short(values[to][0]),l.Tone,x+width+10,y,Math.Min(140,Right-x-width-12),true);
                }else{
                    if(points.Count>1)Fill(dc,l.Tone,Centre(from),y-2,Centre(to)-Centre(from),4,.26);
                    foreach(var m in points){
                        int d=At(m["day"]);if(d<Offset||d>=Offset+VisibleDays)continue;
                        double cx=Centre(d);
                        if((bool)m["posted"])dc.DrawRectangle(B(l.Tone),null,new Rect(cx-3.5,y-3.5,7,7));
                        else if(m["key"]==null)dc.DrawEllipse(B(l.Tone),null,new Point(cx,y),3.1,3.1);
                        else Diamond(dc,cx,y,l.Tone,chosen&&Equals(m["key"],marker)?7:5.6,!Equals(m["day"],m["original"]));
                        if(points.Count==1)Label(dc,Core.SignedMoney(m["amount"]),l.Tone,cx+10,y,Math.Min(120,Right-cx-12),true);
                    }
                }
                if(drag!=null&&drag.Row==l&&drag.Delta!=0){
                    double left=X(l.Start),right=X(l.End+1);
                    if(drag.Bill!=null)Diamond(dc,Centre(At(drag.Bill["day"])+drag.Delta),y,"Accent",7,true);
                    else if(drag.Part=="payment")Diamond(dc,Centre(drag.Initial+drag.Delta),y,"Accent",7,true);
                    else{
                        dc.DrawRectangle(null,Pen("Ink",1,DashStyles.Dash),new Rect(left,y-9,right-left,18));
                        double dest=left+(drag.Part=="end"?0:drag.Delta*Step);
                        double finish=right+(drag.Part=="start"?0:drag.Delta*Step);
                        Fill(dc,l.Tone,dest,y-8,finish-dest,16,.24);
                        dc.DrawRectangle(null,Pen("Accent",1.4),new Rect(dest,y-8,finish-dest,16));
                    }
                }
                dc.Pop();
            }
        }
    }
 }
}
