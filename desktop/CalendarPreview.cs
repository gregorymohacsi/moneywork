using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
namespace Moneywork {
 partial class MainWindow {
    ComboBox dayMode;
    TextBlock calendarNotice;
    int draggedDay=-1;
    bool FutureDay(Dictionary<string,object> day){
        return calendarCutoff==null||String.CompareOrdinal((string)day["date"],calendarCutoff)>0;
    }
    static long[] PreviewCloses(long[] original,int from,int to,long payment){
        if(from<0||to<0||from>=original.Length||to>=original.Length||payment>=0)throw new ArgumentException("Select a forecast expense and destination.");
        var result=(long[])original.Clone();
        for(int i=Math.Min(from,to);i<Math.Max(from,to);i++)
            result[i]=checked(from<to?original[i]-payment:original[i]+payment);
        return result;
    }
    int liveTarget=-1,dragExpense=-1,liveFrom,liveThrough;
    object[] dragSnapshot;
    void ClearPaymentPreview(){
        if(liveTarget<0)return;
        if(liveTarget<markedDays.Count)markedDays[liveTarget].Hover(false);
        for(int i=liveFrom;i<liveThrough&&i<markedDays.Count;i++)markedDays[i].Moving(null,limit);
        liveThrough=0;
        liveTarget=-1;graph.PreviewPayment(null);hoverDetail.Visibility=Visibility.Collapsed;
    }
    void LiveMove(int source,int target,int expense){
        if(liveTarget==target)return;
        ClearPaymentPreview();
        if(source==target||source<0||target<0||source>=scenarioDays.Length||target>=scenarioDays.Length)return;
        var from=Core.Dict(scenarioDays[source]);var to=Core.Dict(scenarioDays[target]);
        if(!FutureDay(from)||!FutureDay(to))return;
        var charges=Core.Arr(from["events"]).Where(x=>Core.Num(Core.Dict(x)["cents"])<0).ToArray();
        if(charges.Length==0)return;
        PreviewDay(-1);liveTarget=target;markedDays[target].Hover(true);hoverDetail.Visibility=Visibility.Visible;
        if(expense<0||expense>=charges.Length){
            hoverDetail.Text="Several payments on "+CycleDay(from["date"])+". Release on "+CycleDay(to["date"])+" to choose one for the preview.";
            return;
        }
        var old=scenarioDays.Select(o=>Core.Num(Core.Dict(o)["balance"])).ToArray();
        long[] next;
        try{next=PreviewCloses(old,source,target,Core.Num(Core.Dict(charges[expense])["cents"]));}
        catch(OverflowException){hoverDetail.Text="Amount outside the supported range.";return;}
        int start=Array.FindIndex(scenarioDays,o=>FutureDay(Core.Dict(o)));
        long low=next.Skip(start).Min();
        int i=Array.IndexOf(next,low,start);
        liveFrom=Math.Min(source,target);liveThrough=Math.Max(source,target);
        for(int j=liveFrom;j<liveThrough;j++)markedDays[j].Moving(next[j],limit);
        graph.PreviewPayment(next);
        hoverDetail.Text="Preview only    ·    "+EventDescription(charges[expense])+"    "+CycleDay(from["date"])+" → "+CycleDay(to["date"])+
            "\nForecast low    "+Core.Money(old.Skip(start).Min())+" → "+Core.Money(low)+" on "+CycleDay(Core.Dict(scenarioDays[i])["date"])+
            "     ·     Days below buffer    "+old.Skip(start).Count(n=>n<limit)+" → "+next.Skip(start).Count(n=>n<limit);
    }
    void EnableDatePreview(Button button,int index){
        var data=scenarioDays;
        button.AllowDrop=true;
        Func<bool> allowed=()=>draggedDay>=0&&draggedDay!=index&&scenarioDays==dragSnapshot;
        button.DragOver+=(s,e)=>{
            if(allowed())LiveMove(draggedDay,index,dragExpense);else ClearPaymentPreview();
            e.Effects=allowed()?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;
        };
        button.DragLeave+=(s,e)=>{if(liveTarget==index)ClearPaymentPreview();};
        button.Drop+=(s,e)=>{
            e.Handled=true;e.Effects=DragDropEffects.None;
            if(!allowed())return;
            int source=draggedDay,choice=dragExpense;var snapshot=dragSnapshot;e.Effects=DragDropEffects.Copy;
            Dispatcher.BeginInvoke(new Action(()=>{if(scenarioDays==snapshot)Safe(()=>DatePreview(source,index,choice).ShowDialog());}));
        };
        var payments=Core.Arr(Core.Dict(data[index])["events"]).Where(x=>Core.Num(Core.Dict(x)["cents"])<0).ToArray();
        if(payments.Length==0)return;
        Point origin=new Point();
        button.PreviewMouseLeftButtonDown+=(s,e)=>{
            origin=e.GetPosition(button);dragExpense=payments.Length==1?0:-1;
            for(var node=e.OriginalSource as DependencyObject;node is System.Windows.Media.Visual&&node!=button;node=System.Windows.Media.VisualTreeHelper.GetParent(node)){
                var row=node as DockPanel;
                if(row!=null&&row.Tag!=null){
                    dragExpense=Array.IndexOf(payments,row.Tag);
                    if(dragExpense<0)dragExpense=-2;
                    break;
                }
            }
        };
        button.PreviewMouseMove+=(s,e)=>{
            if(dragExpense==-2||!button.IsPressed||e.LeftButton!=MouseButtonState.Pressed||Keyboard.Modifiers!=ModifierKeys.None||draggedDay>=0||index>=markedDays.Count||markedDays[index].Cell!=button)return;
            var diff=e.GetPosition(button)-origin;
            if(Math.Abs(diff.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(diff.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            dragSnapshot=scenarioDays;draggedDay=index;button.ReleaseMouseCapture();
            try{DragDrop.DoDragDrop(button,new DataObject("Moneywork.Preview","day"),DragDropEffects.Copy);}
            finally{ClearPaymentPreview();draggedDay=dragExpense=-1;dragSnapshot=null;}
        };
    }
    EntryForm DatePreview(int source,int target,int expense){
        var days=scenarioDays.Select(Core.Dict).ToArray();
        if(!FutureDay(days[source])||!FutureDay(days[target]))throw new Exception("Choose two forecast dates.");
        var payments=Core.Arr(days[source]["events"]).Where(x=>Core.Num(Core.Dict(x)["cents"])<0).ToArray();
        var form=new EntryForm("Preview payment date",Selected.Name+"   ·   "+days[source]["date"]+"  →  "+days[target]["date"]+"\nClosing this preview leaves the schedule and balances unchanged.");
        if(IsLoaded)form.Owner=this;
        var chooser=Choice("PreviewExpense",payments.Select(EventDescription).ToArray(),EventDescription(payments.First()));
        chooser.SelectedIndex=expense>=0&&expense<payments.Length?expense:-1;
        form.Field("Payment",chooser);
        var old=days.Select(d=>Core.Num(d["balance"])).ToArray();int start=Array.FindIndex(days,FutureDay);
        var summary=CaptionText("","Ink",14,true);var detail=CaptionText("");
        form.Detail(summary);form.Detail(detail);
        Action update=()=>{
            if(chooser.SelectedIndex<0){summary.Text="Choose a payment to preview.";detail.Text="";return;}
            var simulated=PreviewCloses(old,source,target,Core.Num(Core.Dict(payments[chooser.SelectedIndex])["cents"]));
            long low=simulated.Skip(start).Min();int i=Array.IndexOf(simulated,low,start);
            summary.Text="Forecast low in view    "+Core.Money(old.Skip(start).Min())+"  →  "+Core.Money(low)+"  on "+days[i]["date"];
            summary.Foreground=Appearance.Get(CashRisk(low)==""?"Accent":"Warning");
            detail.Text=String.Join("\n",new[]{source,target}.OrderBy(n=>n).Select(n=>days[n]["date"]+"    "+Core.Money(old[n])+"  →  "+Core.Money(simulated[n])))+
                "\nDays below buffer    "+old.Skip(start).Count(n=>n<limit)+"  →  "+simulated.Skip(start).Count(n=>n<limit);
        };
        chooser.SelectionChanged+=(s,e)=>update();update();form.CloseOnly();return form;
    }
 }
}
