using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 // Preview, committed cursor and viewport have separate lifetimes. Only a
 // viewport change invalidates the cached series while inspecting a month.
 sealed partial class ForecastPlot {
    int firstVisible,lastVisible,hover=-1,anchor=-1,pressed=-1;
    double downX;
    bool extend,dragging;
    public int FirstVisible {get{return firstVisible;}}
    public int LastVisible {get{return lastVisible;}}
    public int PreviewIndex {get{return hover;}}
    public int Anchor {get{return anchor;}}
    public bool Zoomed {get{return dates.Length>0&&(firstVisible>0||lastVisible<dates.Length-1);}}
    public event Action<int,int> Committed;
    public event Action<int> PreviewChanged;
    public event Action ViewChanged;

    void ResetInput(){
        pressed=anchor=hover=-1;dragging=false;
        if(IsMouseCaptured)ReleaseMouseCapture();
        firstVisible=0;lastVisible=dates.Length-1;
        if(ViewChanged!=null)ViewChanged();
    }
    void Preview(int i){
        if(hover==i)return;
        hover=i;InvalidateVisual();
        if(PreviewChanged!=null)PreviewChanged(i);
    }
    public void ResetZoom(){
        if(!Zoomed)return;
        Window(0,dates.Length-1);
    }
    void Window(int a,int b){
        Preview(-1);
        firstVisible=Math.Min(a,b);lastVisible=Math.Max(a,b);
        series=null;denseImage=null;InvalidateVisual();
        if(ViewChanged!=null)ViewChanged();
    }
    public void Select(int i,int start=-1){
        if(i<0||i>=dates.Length)return;
        Preview(-1);
        if(i<firstVisible||i>lastVisible||start>=0&&(start<firstVisible||start>lastVisible))ResetZoom();
        selected=i;anchor=start;InvalidateVisual();
    }
    public void Choose(int i,bool shift){
        if(i<0||i>=dates.Length)return;
        Commit(i,shift?(anchor<0?selected:anchor):-1);
    }
    void Commit(int i,int start){
        Select(i,start);
        if(Committed!=null)Committed(i,start);
    }
    internal bool Navigate(Key key,ModifierKeys mods){
        if(dates.Length==0)return false;
        if(key==Key.Escape){
            if(pressed>=0){CancelPointer();if(IsMouseCaptured)ReleaseMouseCapture();}
            else if(anchor>=0)Choose(selected,false);
            else if(Zoomed)ResetZoom();
            else return false;
            return true;
        }
        if(mods==ModifierKeys.Control&&(key==Key.D0||key==Key.NumPad0)){ResetZoom();return true;}
        if(mods!=ModifierKeys.None&&mods!=ModifierKeys.Shift)return false;
        int next=selected;
        switch(key){
            case Key.Left:next--;break;
            case Key.Right:next++;break;
            case Key.Home:next=firstVisible;break;
            case Key.End:next=lastVisible;break;
            case Key.Z:
                if(anchor<0||anchor==selected)return false;
                Window(anchor,selected);return true;
            default:return false;
        }
        Choose(Math.Max(0,Math.Min(dates.Length-1,next)),mods==ModifierKeys.Shift);
        return true;
    }
    protected override void OnKeyDown(KeyEventArgs e){
        if(Navigate(e.Key,Keyboard.Modifiers))e.Handled=true;
        else base.OnKeyDown(e);
    }
    double WidthBetweenDates {get{return Math.Max(1,ActualWidth-left-40)/Math.Max(1,lastVisible-firstVisible);}}
    internal double X(int i){return left+(i-firstVisible)*WidthBetweenDates;}
    int Hit(double x){
        return Math.Max(firstVisible,Math.Min(lastVisible,firstVisible+(int)Math.Round((x-left)/WidthBetweenDates)));
    }
    // Zoom the retained drawing about the pointed day, independent of the
    // register's shared date filter. Keep an inclusive selection intact.
    internal void WheelZoom(double x,int direction){
        if(dates.Length<2||pressed>=0||direction==0)return;
        int n=lastVisible-firstVisible+1;
        int width=direction>0?Math.Max(2,(int)Math.Ceiling(n*2.0/3)):Math.Min(dates.Length,Math.Max(n+1,(int)Math.Round(n*1.5)));
        int day=Hit(x);
        if(anchor>=0)width=Math.Max(width,Math.Abs(anchor-selected)+1);
        int a=day-(int)Math.Round((day-firstVisible)*(width-1.0)/Math.Max(1,n-1));
        if(anchor>=0)a=Math.Max(Math.Max(anchor,selected)-width+1,Math.Min(a,Math.Min(anchor,selected)));
        a=Math.Max(0,Math.Min(dates.Length-width,a));
        if(firstVisible==a&&lastVisible==a+width-1)return;
        Window(a,a+width-1);
        if(selected<a||selected>=a+width)Choose(day,false);
    }
    int wheelDelta;
    protected override void OnMouseWheel(MouseWheelEventArgs e){
        if(Keyboard.Modifiers!=ModifierKeys.Control){base.OnMouseWheel(e);return;}
        wheelDelta+=e.Delta;
        while(Math.Abs(wheelDelta)>=120){
            int direction=Math.Sign(wheelDelta);wheelDelta-=direction*120;
            WheelZoom(e.GetPosition(this).X,direction);
        }
        e.Handled=true;
    }
    internal void PointerDown(double x,bool shift){
        if(dates.Length==0)return;
        downX=x;pressed=Hit(x);extend=shift;dragging=false;Preview(pressed);
    }
    internal void PointerMove(double x){
        if(dates.Length==0)return;
        int index=Hit(x);
        if(pressed>=0&&index!=pressed&&Math.Abs(x-downX)>=SystemParameters.MinimumHorizontalDragDistance)
            dragging=true;
        Preview(index);
    }
    internal void PointerUp(double x){
        if(pressed<0)return;
        PointerMove(x);
        int a=pressed,b=Hit(x);bool span=dragging&&a!=b;
        CancelPointer();
        if(!span){Choose(b,extend);return;}
        if(extend){Commit(b,a);return;}
        Window(a,b);
        // Zoom retains an in-window selection. A partial selection is replaced
        // with the release date so totals never refer to an invisible endpoint.
        if(selected<firstVisible||selected>lastVisible||anchor>=0&&(anchor<firstVisible||anchor>lastVisible))Choose(b,false);
    }
    internal void CancelPointer(){
        pressed=-1;dragging=false;Preview(-1);InvalidateVisual();
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){
        base.OnMouseLeftButtonDown(e);if(dates.Length==0)return;
        Focus();CaptureMouse();PointerDown(e.GetPosition(this).X,(Keyboard.Modifiers&ModifierKeys.Shift)!=0);e.Handled=true;
    }
    protected override void OnMouseMove(MouseEventArgs e){
        base.OnMouseMove(e);PointerMove(e.GetPosition(this).X);
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){
        base.OnMouseLeftButtonUp(e);if(pressed<0)return;
        PointerUp(e.GetPosition(this).X);if(IsMouseCaptured)ReleaseMouseCapture();e.Handled=true;
    }
    protected override void OnMouseLeave(MouseEventArgs e){
        base.OnMouseLeave(e);if(!IsMouseCaptured)CancelPointer();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e){
        base.OnLostMouseCapture(e);CancelPointer();
    }
    void DrawTracking(DrawingContext dc){
        int a=dragging?pressed:anchor,b=dragging?hover:selected;
        if(a>=0&&b>=0){
            double pad=Math.Min(WidthBetweenDates*.49,26);
            double start=Math.Max(left,X(Math.Min(a,b))-pad);
            double end=Math.Min(X(lastVisible),X(Math.Max(a,b))+pad);
            var band=new Rect(start,21,end-start,ActualHeight-42);
            dc.PushOpacity(.14);dc.DrawRectangle(projected.Brush,null,band);dc.Pop();
            dc.DrawRectangle(null,Stroke(projected.Brush,1.3,dragging?DashStyles.Dash:null),band);
            dc.DrawRectangle(projected.Brush,null,new Rect(X(a)-3,18,6,6));
        }
        double x=X(selected);
        dc.DrawLine(guide,new Point(x,22),new Point(x,ActualHeight-22));
        dc.DrawGeometry(recorded.Brush,null,Triangle(x,ActualHeight-21,4));
        if(hover<0)return;
        x=X(hover);
        dc.DrawLine(Stroke(recorded.Brush,1,null),new Point(x,22),new Point(x,ActualHeight-22));
        foreach(long amount in new[]{baseline[hover],scenario[hover]}){
            dc.DrawEllipse(Appearance.Snapshot("Paper"),Stroke(recorded.Brush,1.7,null),new Point(x,ordinate(amount)),4,4);
        }
    }
    Func<long,double> ordinate;
 }
}
