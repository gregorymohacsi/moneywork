using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Moneywork {
 partial class MainWindow {
    void DrawWorth(){
        if(worthOptions==null||worthSelected==null)return;
        bool table=worthOptions.View=="Table",bars=worthOptions.View=="Bars";
        worthTable.Visibility=table?Visibility.Visible:Visibility.Collapsed;
        worthPlot.Visibility=table?Visibility.Collapsed:Visibility.Visible;
        worthPlot.Children.Clear();
        if(table){worthTable.ScrollIntoView(worthSelected);return;}
        string series=worthOptions.Series;
        AutomationProperties.SetName(worthPlot,series+" at "+worthSelected.Date+" "+WorthMoney(worthSelected.Measure(series))+". Use left and right arrows to select periods.");
        double width=worthPlot.ActualWidth,height=worthPlot.ActualHeight;
        if(width<180||height<90)return;
        Action<FrameworkElement,double,double> put=(element,x,y)=>{
            Canvas.SetLeft(element,x);Canvas.SetTop(element,y);worthPlot.Children.Add(element);
        };
        Action<double,double,double,double,string,double> line=(a,b,c,d,tone,weight)=>
            worthPlot.Children.Add(new Line{X1=a,Y1=b,X2=c,Y2=d,Stroke=Appearance.Get(tone),StrokeThickness=weight});
        Action<string,double,double,double,string> label=(text,x,y,w,tone)=>
            put(new TextBlock{Text=text,FontSize=12,Foreground=Appearance.Get(tone),Width=w,
                TextAlignment=x==0?TextAlignment.Right:TextAlignment.Center},x,y);
        var data=worthPoints.Select(p=>p.Measure(series)).ToArray();
        var valid=data.Where(v=>v.HasValue).Select(v=>(double)v.Value).DefaultIfEmpty(0d).ToArray();
        double low=valid.Min(),high=valid.Max();
        if(bars){low=Math.Min(0,low);high=Math.Max(0,high);}
        if(high==low){double pad=Math.Max(1,Math.Abs(high)*.05);high+=pad;low-=pad;}
        double target=(high-low)/Math.Max(2,Math.Min(5,Math.Floor((height-40)/36)));
        double power=Math.Pow(10,Math.Floor(Math.Log10(target)));
        double step=power*new[]{1d,2d,2.5d,5d,10d}.First(n=>n*power>=target);
        low=Math.Floor(low/step)*step;high=Math.Ceiling(high/step)*step;
        double left=104,top=17,bottom=height-31,slot=(width-left-36)/data.Length;
        Func<double,double> yOf=v=>top+(high-v)*(bottom-top)/(high-low);
        Func<int,double> xOf=i=>left+(i+.5)*slot;
        var selected=worthPoints.IndexOf(worthSelected);
        put(new Rectangle{Width=Math.Max(2,slot),Height=bottom-top+10,Fill=Appearance.Get("Header")},xOf(selected)-slot/2,top-5);
        double scale=Math.Max(Math.Abs(low),Math.Abs(high));
        double unit=scale>=1e12?1e12:scale>=1e9?1e9:scale>=1e6?1e6:scale>=1e5?1e3:1;
        string suffix=unit==1e12?"T":unit==1e9?"B":unit==1e6?"M":unit==1e3?"k":"";
        if(step/unit<.001){unit=1;suffix="";}
        for(int t=0;t<=Math.Round((high-low)/step);t++){
            double amount=low+t*step,y=yOf(amount);
            bool zero=Math.Abs(amount)<step*.00001;
            if(zero||worthOptions.Grid)line(left,y,width-36,y,zero?"Muted":"Line",zero?1.3:.65);
            label((zero?Core.Symbol+"0":(amount<0?"−"+Core.Symbol:Core.Symbol)+(Math.Abs(amount)/unit).ToString("#,0.###",CultureInfo.InvariantCulture)+suffix),0,y-9,left-10,"Muted");
        }
        int stride=Math.Max(1,(int)Math.Ceiling(82/slot));
        for(int i=0;i<data.Length;i++){
            int index=i;var p=worthPoints[i];double x=xOf(i);
            bool active=i==selected;
            // Label the selected close even when the window only fits alternate dates.
            if(active||i%stride==0&&Math.Abs(i-selected)*slot>=77){
                var fmt=worthOptions.Interval=="Yearly"?"yyyy":worthOptions.Interval=="Weekly"?"d MMM":"MMM yy";
                label(BudgetDate(p.Date).ToString(fmt),x-38,bottom+8,76,active?"Ink":"Muted");
            }
            if(data[i]==null){
                // A cross at a numeric height can be mistaken for a real balance.
                if(i==0||data[i-1]!=null){
                    int last=i;
                    while(last+1<data.Length&&data[last+1]==null)last++;
                    double gap=(last-i+1)*slot;
                    put(new Rectangle{Width=gap,Height=bottom-top,Fill=Appearance.Get("WarningPaper"),Opacity=.55,IsHitTestVisible=false},x-slot/2,top);
                    if(gap>72&&gap<width-left-36){
                        string reason=worthPoints.Skip(i).Take(last-i+1).All(point=>point.Items.Count==0)?"Before opening":"Missing value";
                        label(gap<110?"No data":reason,x-slot/2,top+8,gap,"Warning");
                    }
                }
            }else{
                double y=yOf((double)data[i].Value);
                string tone=data[i]<0||series=="Debts"?"SliceOrange":series=="Assets"?"SliceGreen":"SliceTeal";
                if(bars){
                    double w=Math.Min(82,slot*.62),z=yOf(0);
                    put(new Rectangle{Width=w,Height=Math.Max(1.5,Math.Abs(y-z)),Fill=Appearance.Get(tone),
                        Opacity=active?1:.74,RadiusX=1.5,RadiusY=1.5},x-w/2,Math.Min(y,z));
                }else{
                    if(i>0&&data[i-1].HasValue)line(xOf(i-1),yOf((double)data[i-1].Value),x,y,tone,2.5);
                    double radius=active?6:Math.Min(3.5,slot*.4);
                    put(new Ellipse{Width=radius*2,Height=radius*2,Fill=Appearance.Get(tone),Stroke=Appearance.Get("Paper"),StrokeThickness=1},x-radius,y-radius);
                }
            }
            if(active)line(x-slot/2,bottom+3,x+slot/2,bottom+3,"Accent",3);
            var targetArea=new Border{Width=slot,Height=height,Background=Brushes.Transparent,
                Cursor=System.Windows.Input.Cursors.Hand,ToolTip=BudgetDate(p.Date).ToString("d MMM yyyy")+
                "\nNet worth    "+WorthMoney(p.Net)+"\nAssets    "+WorthMoney(p.Assets)+"\nDebts    "+WorthMoney(p.Debts)+
                "\nNet change    "+WorthMoney(p.Change)+"\n"+p.Status};
            ToolTipService.SetInitialShowDelay(targetArea,100);
            targetArea.MouseLeftButtonDown+=(s,e)=>{e.Handled=true;worthPlot.Focus();ChooseWorth(index);};
            put(targetArea,x-slot/2,0);
        }
        if(data.All(n=>n==null)){
            var message=new TextBlock{Text=worthPoints.All(p=>p.Items.Count==0)?"No accounts open in this range. Choose different dates.":"A dated valuation is needed for this range.",
                Background=Appearance.Get("Paper"),Padding=new Thickness(9),Foreground=Appearance.Get("Warning"),Width=width-left-36,TextAlignment=TextAlignment.Center,IsHitTestVisible=false};
            put(message,left,(top+bottom)/2-17);
        }
    }
 }
}
