using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    sealed partial class Programme {
        void InstallDayMenu(DataGrid grid){
            SelectContextRow(grid);
            var menu=new ContextMenu();grid.ContextMenu=menu;
            host.ContextItem(menu,"Show on _programme",BackToChart);
            host.ContextItem(menu,grid==days?"See cash _movements":"See _daily balance",()=>{
                SelectGridDate();
                tabs.SelectedIndex=grid==days?1:2;
            });
            menu.Items.Add(new Separator());
            host.ContextItem(menu,"_Help with balances",()=>host.ShowGuide(this,GuideTopic.Daily));
            grid.ContextMenuOpening+=(s,e)=>{if(grid.SelectedIndex<0)e.Handled=true;};
        }
        void PopulateMenu(){
            var menu=plot.ContextMenu;menu.Items.Clear();
            Action<string,Action,bool> add=(text,action,enabled)=>{
                var item=new MenuItem{Header=text,IsEnabled=enabled};
                item.Click+=(s,e)=>Attempt(action);menu.Items.Add(item);
            };
            if(plot.Activity!=null){
                var current=plot.Activity;long id=Core.Num(current["id"]);
                var items=Maps(draft["items"]);int index=items.IndexOf(current);
                add("_Edit activity…",Edit,true);
                add("Add _linked activity…",()=>Activity(null,false,id),!(bool)current["excluded"]);
                if((string)current["kind"]=="Project"){
                    add("Find earliest _start…",Solve,schedule.IsEnabled);
                    var search=(MenuItem)menu.Items[menu.Items.Count-1];
                    ToolTipService.SetShowOnDisabled(search,true);search.ToolTip=schedule.ToolTip;
                }
                add((bool)current["fixed"]?"_Unlock start":"_Lock start",()=>{
                    EnsureApplied();
                    var next=Copy(draft);var row=Item(next,id);
                    row["fixed"]=!(bool)row["fixed"];
                    if((bool)row["fixed"])row["scheduled"]=plot.Current.Span["start"];
                    Change(next);
                },true);
                add((bool)current["excluded"]?"_Include in programme":"E_xclude from programme",()=>{
                    EnsureApplied();
                    var next=Copy(draft);Item(next,id)["excluded"]=!(bool)current["excluded"];Change(next);
                },true);
                Action<int> move=step=>{
                    EnsureApplied();
                    var next=Copy(draft);var all=Maps(next["items"]);var item=all[index];
                    all.RemoveAt(index);all.Insert(index+step,item);next["items"]=all.ToArray();
                    Change(next);plot.SelectItem(id);
                };
                menu.Items.Add(new Separator());
                add("Move row _up",()=>move(-1),index>0);
                add("Move row _down",()=>move(1),index>=0&&index+1<items.Count);
                add("_Remove activity",Remove,true);
                menu.Items.Add(new Separator());
            }else if(plot.Occurrence!=null){
                var bill=plot.Occurrence;
                add("_Move this payment…",Edit,true);
                add("_Restore date",()=>{EnsureApplied();Change(Shift(bill,(string)bill["original"]));},!Equals(bill["original"],bill["day"]));
                menu.Items.Add(new Separator());
            }
            add("_Add activity…",()=>Activity(null),true);
            add("Project _wizard…",()=>Activity(null,true),true);
            menu.Items.Add(new Separator());
            add("Cash movements for "+ComparisonDay.Full(plot.Date),plot.Inspect,true);
            add("Daily _balance for "+ComparisonDay.Full(plot.Date),()=>tabs.SelectedIndex=2,true);
            var topic=plot.Activity!=null?GuideTopic.Links:plot.Occurrence!=null?GuideTopic.Bills:GuideTopic.Chart;
            add(plot.Activity!=null?"_Help with dependencies":plot.Occurrence!=null?"_Help with payments":"_Help with the chart",()=>host.ShowGuide(this,topic),true);
        }
        DispatcherTimer refreshDrag;
        Map dragPlan;
        bool computing;
        async void PreviewDrag(object sender,EventArgs args){
            if(computing)return;
            refreshDrag.Stop();
            var next=dragPlan;
            if(next==null)return;
            computing=true;
            try{
                // Keep at most one read in flight. Discard results from an
                // earlier pointer position, a cancelled gesture or a closed file.
                var path=Core.Db;
                var result=Core.Dict(await Task.Run(()=>Core.PreviewProgramme(path,account,next)));
                if(next!=dragPlan||path!=Core.Db)return;
                plot.Preview(result);
                var low=Core.Arr(result["future_low"]);
                Message("Preview     •     Lowest close "+Core.Money(low[0])+" on "+ComparisonDay.Full(low[1])+"     •     Release to apply or Esc to cancel.");
            }catch(Exception error){
                if(next==dragPlan){plot.Preview(null);Message(error.Message,true);}
            }finally{computing=false;}
        }
        void OnDrag(ProgrammePlot.Move move,bool commit){
            if(refreshDrag==null){
                refreshDrag=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(32)};
                refreshDrag.Tick+=PreviewDrag;
                Closed+=(s,e)=>{refreshDrag.Stop();dragPlan=null;};
            }
            if(commit||move==null||move.Delta==0)refreshDrag.Stop();
            dragPlan=null;
            if(move==null||move.Delta==0){
                plot.Preview(null);
                if(move==null)Message("Draft unchanged.");
                return;
            }
            try{
                if(pending)throw new Exception("Apply the pending dates and reserve first.");
                if(move.Bill!=null){
                    dragPlan=Shift(move.Bill,Iso(Day(move.Bill["day"]).AddDays(move.Delta)));
                }else{
                    var next=Copy(draft);var lane=move.Row;var a=Item(next,Core.Num(lane.Item["id"]));
                    int n=move.Delta;
                    if(move.Part=="payment"){
                        var stage=Maps(a["payments"])[move.Stage];
                        int day=move.Initial+n-lane.Start;
                        stage["offset"]=day==lane.End-lane.Start?-1:day;
                    }else{
                        if(move.Part!="end"){a["start"]=Iso(Day(lane.Span["start"]).AddDays(n));a["scheduled"]=null;}
                        if(move.Part!="middle")a["duration"]=Core.Num(a["duration"])+(move.Part=="end"?n:-n);
                    }
                    dragPlan=next;
                }
                if(commit){
                    plot.Preview(null);Change(dragPlan);dragPlan=null;
                    if(move.Bill!=null)plot.Go(Iso(Day(move.Bill["day"]).AddDays(move.Delta)));
                    else if(move.Part=="payment")plot.Choose(move.Initial+move.Delta);
                    else plot.SelectItem(Core.Num(move.Row.Item["id"]));
                }else if(!refreshDrag.IsEnabled)refreshDrag.Start();
            }catch(Exception error){dragPlan=null;plot.Preview(null);Message(error.Message,true);if(App.Smoke)throw;}
        }

        sealed partial class ProgrammePlot {
            internal sealed class Move {
                public string Part;
                public Lane Row;
                public Map Bill;
                public int Delta,Stage,Initial;
            }
            internal Action<Move,bool> Drag;
            Move drag;
            bool split,pan;
            Point anchor;
            int origin;
            int RowAt(double y){
                if(y<Header||y>=Divider)return -1;
                int i=(int)((y-Header)/Row)+TopRow;
                return i<Math.Min(TopRow+Capacity,lines.Count)?i:-1;
            }
            int DayAt(double x){return Math.Max(Offset,Math.Min(Offset+VisibleDays-1,Offset+(int)Math.Floor((x-Left)/Step)));}
            Map Near(Lane lane,double x){
                return lane.Points.Where(m=>Math.Abs(Centre(At(m["day"]))-x)<=Math.Max(6,Math.Min(15,Step/2)))
                    .OrderBy(m=>Math.Abs(Centre(At(m["day"]))-x)).FirstOrDefault();
            }
            Move Hit(Lane lane,double x){
                if(lane==null||lane.Header||x<Left||x>Right)return null;
                if(lane.Item==null){
                    var bill=Near(lane,x);
                    return bill==null||bill["key"]==null?null:new Move{Row=lane,Part="bill",Bill=bill};
                }
                if((bool)lane.Item["excluded"])return null;
                var point=Near(lane,x);
                if(point!=null&&point.ContainsKey("stage")&&At(point["day"])>actualEnd&&
                    (Keyboard.Modifiers==ModifierKeys.Control||
                     (At(point["day"])>lane.Start&&At(point["day"])<lane.End&&Math.Abs(Centre(At(point["day"]))-x)<5)))
                    return new Move{Row=lane,Part="payment",Stage=(int)Core.Num(point["stage"]),Initial=At(point["day"])};
                if((bool)lane.Item["fixed"]||lane.Start<=actualEnd)return null;
                double a=X(lane.Start),b=X(lane.End+1);
                if(x<a-3||x>b+3)return null;
                string part="middle";
                if((string)lane.Item["kind"]!="Milestone"&&b-a>12){
                    if(x<=a+5)part="start";else if(x>=b-5)part="end";
                }
                return new Move{Row=lane,Part=part};
            }
            internal void Down(Point pos,int clicks){
                anchor=pos;origin=Offset;
                if(pos.Y>=Divider&&pos.Y<=Divider+Split){split=true;return;}
                int i=RowAt(pos.Y);
                if(i>=0){
                    var lane=lines[i];
                    if(lane.Header&&pos.X<Left){Toggle(lane);return;}
                    if(!lane.Header){
                        SelectLane(i,pos.X<Left);
                        if(pos.X>=Left){
                            Choose(DayAt(pos.X));
                            var point=Near(lane,pos.X);
                            if(lane.Item==null){
                                marker=point==null?null:point["key"] as string;
                                if(point!=null)Choose(At(point["day"]));else Update();
                            }
                        }
                        if(clicks==2){if(Activity!=null||Occurrence!=null)Edit();else Inspect();return;}
                        drag=Hit(lane,pos.X);
                    }
                }
                if(pos.X>=Left&&drag==null){
                    if(i<0&&Occurrence!=null){marker=null;Update();}
                    Choose(DayAt(pos.X));pan=MaxDay>0;
                    if(clicks==2){pan=false;Inspect();}
                }
            }
            internal void MoveTo(Point pos){
                if(split){
                    ratio=Math.Min(.84,Math.Max(.26,pos.Y/ActualHeight));Scroll(TopRow);return;
                }
                int delta=(int)Math.Round((pos.X-anchor.X)/Step);
                if(pan){Pan(origin-delta);return;}
                if(drag!=null){
                    var l=drag.Row;int from=l.Start,to=l.End;
                    if(drag.Bill!=null)from=to=At(drag.Bill["day"]);
                    int min=drag.Part=="end"?from-to:actualEnd+1-from;
                    int max=drag.Part=="start"?to-from:values.Length-1-to;
                    if(drag.Part=="payment"){
                        min=Math.Max(actualEnd+1,from)-drag.Initial;max=to-drag.Initial;from=drag.Initial;
                    }
                    delta=Math.Max(min,Math.Min(max,delta));
                    if(drag.Delta==delta)return;
                    drag.Delta=delta;hover=drag.Part=="end"?to+delta:from+delta;
                    ToolTip=null;Drag(drag,false);Update();return;
                }
                int row=RowAt(pos.Y);
                Lane lane=row<0?null:lines[row];
                var hit=Hit(lane,pos.X);
                Cursor=pos.Y>=Divider&&pos.Y<=Divider+Split?Cursors.SizeNS:
                    hit!=null?(hit.Part=="middle"||hit.Part=="bill"?Cursors.SizeAll:Cursors.SizeWE):
                    pos.X<Left&&row>=0?Cursors.Hand:pos.X>=Left?Cursors.Cross:Cursors.Arrow;
                int h=pos.X<Left||pos.X>Right?-1:DayAt(pos.X);
                if(h!=hover){hover=h;Update();}
                if(lane!=null&&!lane.Header){
                    var m=Near(lane,pos.X);
                    ToolTip=lane.Title+"    "+lane.Caption+"\n"+ComparisonDay.Full(values[lane.Start][0])+
                        (lane.End==lane.Start?"":" – "+ComparisonDay.Full(values[lane.End][0]))+
                        (m==null?"":"\n"+(m.ContainsKey("label")?m["label"]:m["kind"])+"    "+ComparisonDay.Full(m["day"])+"    "+Core.SignedMoney(m["amount"]))+
                        (hit==null?"":hit.Part=="bill"?"\nDrag this occurrence only.":hit.Part=="payment"?"\nDrag this payment within the project.":
                        "\nDrag to move or resize. Ctrl+drag a payment diamond to move it.");
                }else ToolTip=h<0?null:Description;
            }
            internal void EndMove(bool accept){
                var move=drag;drag=null;split=pan=false;hover=-1;
                if(move!=null&&move.Delta!=0)Drag(accept?move:null,true);
                Update();
            }
            internal void SelectContext(Point p){
                int i=RowAt(p.Y);
                if(i>=0)SelectLane(i,p.X<Left);
                else {active=-1;marker=null;Update();}
                if(p.X>=Left){
                    Choose(DayAt(p.X));
                    if(i>=0&&Activity==null){
                        var point=Near(lines[i],p.X);
                        marker=point==null?null:point["key"] as string;
                        if(point!=null)Choose(At(point["day"]));else Update();
                    }
                }
            }
            protected override void OnMouseRightButtonDown(MouseButtonEventArgs e){
                base.OnMouseRightButtonDown(e);Focus();SelectContext(e.GetPosition(this));
            }
            protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){
                base.OnMouseLeftButtonDown(e);Focus();Down(e.GetPosition(this),e.ClickCount);
                if(drag!=null||split||pan)CaptureMouse();
                e.Handled=true;
            }
            protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);MoveTo(e.GetPosition(this));}
            protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){
                base.OnMouseLeftButtonUp(e);EndMove(true);if(IsMouseCaptured)ReleaseMouseCapture();e.Handled=true;
            }
            protected override void OnLostMouseCapture(MouseEventArgs e){
                base.OnLostMouseCapture(e);if(drag!=null||pan||split)EndMove(false);
            }
            protected override void OnMouseLeave(MouseEventArgs e){
                base.OnMouseLeave(e);if(!IsMouseCaptured){hover=-1;Update();}
            }
            protected override void OnMouseWheel(MouseWheelEventArgs e){
                int dir=e.Delta>0?-1:1;
                if(Keyboard.Modifiers==ModifierKeys.Control)ChangeZoom(-dir);
                else if(Keyboard.Modifiers==ModifierKeys.Shift)Pan(Offset+dir*7);
                else Scroll(TopRow+dir*3);
                e.Handled=true;
            }
            protected override void OnKeyDown(KeyEventArgs e){
                switch(e.Key){
                    case Key.Escape:EndMove(false);ReleaseMouseCapture();break;
                    case Key.Down:SelectLane(Math.Min(lines.Count-1,active+1),true);break;
                    case Key.Up:SelectLane(Math.Max(0,active-1),true);break;
                    case Key.Home:Choose(0);break;
                    case Key.End:Choose(values.Length-1);break;
                    case Key.Left:case Key.Right:case Key.PageUp:case Key.PageDown:
                        Choose(Index+(e.Key==Key.Left?-1:e.Key==Key.Right?1:e.Key==Key.PageUp?-7:7));
                        break;
                    case Key.Enter:if(Current!=null&&Current.Header)Toggle(Current);else Edit();break;
                    case Key.Space:Inspect();break;
                    default:base.OnKeyDown(e);return;
                }
                e.Handled=true;
            }
        }
    }
 }
}
