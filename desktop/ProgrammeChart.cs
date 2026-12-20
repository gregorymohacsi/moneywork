using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    sealed partial class Programme {
        sealed partial class ProgrammePlot {
            void Chart(DrawingContext dc){
                var series=preview??values;
                var d=series[CursorDay];
                double top=Divider+Split,bottom=ActualHeight-24;
                var view=series.Skip(Offset).Take(VisibleDays).ToList();
                double max=Math.Max(threshold,view.Max(r=>Math.Max(Core.Num(r[1]),Core.Num(r[2]))));
                double min=Math.Min(threshold,view.Min(r=>Math.Min(Core.Num(r[1]),Core.Num(r[2]))));
                // Scale the visible range, with a little space above each step.
                double range=Math.Max(Math.Max(100,Math.Abs(max)*1e-10),max-min);
                max+=range*.12;min-=range*.1;
                double step=Math.Pow(10,Math.Floor(Math.Log10((max-min)/4)));
                double jump=new[]{1,2,2.5,5,10}.First(n=>step*n>=(max-min)/5)*step;
                Func<double,double> y=n=>top+7+(max-n)/(max-min)*(bottom-top-13);
                Fill(dc,"Paper",0,top,Right,ActualHeight-top);
                Fill(dc,"Stripe",0,top,Left-78,ActualHeight-top);
                Label(dc,"Daily cash balance","Ink",12,top+16,Left-105,true,false,DesktopType.Pane);
                Label(dc,ComparisonDay.Full(d[0]),"Accent",12,top+37,Left-106,true,false,DesktopType.Body);
                Action<int,string,string,object,DashStyle> key=(row,role,text,value,dash)=>{
                    double cy=top+62+row*Math.Min(25,(ActualHeight-top-73)/4);
                    Rule(dc,role,13,cy,35,cy,2,dash);
                    Label(dc,text,"Muted",42,cy,Left-246);
                    Label(dc,value==null?"—":Core.Money(value),role,Left-200,cy,110,true,true,DesktopType.Body);
                };
                key(0,"Muted",Left<341?"A   Base":"A   Reference",d[1],DashStyles.Dash);
                key(1,"SliceTeal","Actual",d[3],null);
                key(2,"SliceBlue",Left<341?"B   Plan":"B   Programme",d[2],null);
                key(3,"Danger","Reserve",threshold,DashStyles.Dash);
                Rule(dc,"Line",Left-78,top,Left-78,ActualHeight);
                double reserveY=y(threshold);
                Fill(dc,"DangerPaper",Left,reserveY,Right-Left,bottom-reserveY,.65);
                for(int n=0;n<view.Count;n++){
                    if(Core.Num(view[n][5])<0){
                        double x=X(Offset+n);bool shortfall=Core.Num(view[n][2])<0;
                        Fill(dc,shortfall?"Danger":"SliceOrange",x,top,Step,bottom-top,shortfall?.14:.08);
                        Fill(dc,shortfall?"Danger":"SliceOrange",x,bottom-3,Step,3);
                    }
                }
                foreach(int tick in ticks){
                    var day=Day(values[tick][0]);double x=X(tick);
                    string fmt=VisibleDays>365?"MMM yy":Step>=26?"dd":"d MMM";
                    Label(dc,day.ToString(fmt,CultureInfo.InvariantCulture),"Muted",x+3,bottom+12,Math.Min(Right-x-3,Step>=26?Step-4:54));
                    dc.PushOpacity(.32);Rule(dc,"Line",x,top,x,bottom);dc.Pop();
                }
                for(double tick=Math.Ceiling(min/jump)*jump;tick<=max;tick+=jump){
                    string label=(tick<0?"−"+Core.Symbol:Core.Symbol)+(Math.Abs(tick)/100).ToString(jump>=100?"N0":"N2",CultureInfo.InvariantCulture);
                    Label(dc,label,"Muted",Left-76,y(tick),70,false,true);
                    dc.PushOpacity(.56);Rule(dc,"Line",Left,y(tick),Right,y(tick));dc.Pop();
                }
                Rule(dc,"Line",Left,top,Left,bottom);Rule(dc,"Line",Left,bottom,Right,bottom);
                if(actualEnd>=Offset&&actualEnd<Offset+VisibleDays){
                    double x=X(actualEnd+1);
                    Fill(dc,"SliceTeal",Left,top,x-Left,bottom-top,.055);
                    Rule(dc,"SliceTeal",x,top,x,bottom,1,DashStyles.Dash);
                }
                dc.PushClip(new RectangleGeometry(new Rect(Left,top,Right-Left,bottom-top)));
                Action<int,int,int,Pen,bool> draw=(column,start,finish,pen,shade)=>{
                    if(finish<start)return;
                    var shape=new StreamGeometry();
                    using(var path=shape.Open()){
                        path.BeginFigure(new Point(X(start),y(Core.Num(series[start][column]))),shade,shade);
                        for(int j=start;j<=finish;j++){
                            double height=y(Core.Num(series[j][column]));
                            path.LineTo(new Point(X(j),height),true,false);
                            path.LineTo(new Point(X(j+1),height),true,false);
                        }
                        if(shade){path.LineTo(new Point(X(finish+1),reserveY),false,false);path.LineTo(new Point(X(start),reserveY),false,false);}
                    }
                    if(shade)dc.PushOpacity(.075);
                    dc.DrawGeometry(shade?B("SliceBlue"):null,shade?null:pen,shape);
                    if(shade)dc.Pop();
                };
                int last=Offset+VisibleDays-1;
                draw(2,Offset,last,null,true);
                draw(1,Offset,last,Pen("Muted",1.7,DashStyles.Dash),false);
                draw(2,Offset,last,Pen("SliceBlue",2.4),false);
                draw(3,Offset,Math.Min(last,actualEnd),Pen("SliceTeal",2.8),false);
                Rule(dc,"Danger",Left,reserveY,Right,reserveY,1.25,DashStyles.Dash);
                if(min<0&&max>0&&threshold>0)Rule(dc,"Danger",Left,y(0),Right,y(0),1);
                if(CursorDay>=Offset&&CursorDay<=last){
                    double x=Centre(CursorDay);
                    Rule(dc,"ChartPlan",x,top,x,bottom,1.15,DashStyles.Dash);
                    dc.DrawEllipse(B("Muted"),Pen("Paper",1),new Point(x,y(Core.Num(d[1]))),3.6,3.6);
                    dc.DrawEllipse(B(d[3]!=null?"SliceTeal":"SliceBlue"),Pen("Paper",1.3),new Point(x,y(Core.Num(d[2]))),4.7,4.7);
                }
                int low=Offset;
                for(int i=Offset+1;i<=last;i++)if(Core.Num(series[i][2])<Core.Num(series[low][2]))low=i;
                var amount=series[low][2];string lowTone=Core.Num(amount)<threshold?"Danger":"Accent";
                double lx=Centre(low),ly=y(Core.Num(amount)),labelX=lx+143<Right?lx+8:lx-141;
                dc.DrawEllipse(B("Paper"),Pen(lowTone,2),new Point(lx,ly),4.7,4.7);
                Fill(dc,"Paper",labelX,ly-22,128,18,.92);
                Label(dc,"Low  "+Core.Money(amount),lowTone,labelX+4,ly-13,124,true);
                dc.Pop();
            }
        }
    }
 }
}
