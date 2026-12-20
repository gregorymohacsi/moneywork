using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    string selectedDate,calendarCutoff;
    Dictionary<string,object> calendarCoverage;
    Button selectedCell;

    bool calendarVisited;
    void EnterCalendar(){
        if(!calendarVisited){calendarVisited=true;if(budgetCalendar.IsChecked!=true){budgetCalendar.IsChecked=true;return;}}
        RefreshForecast();
    }
    void UpdateChartSelection(){
        var dates=scenarioDays.Select(o=>DateTime.ParseExact((string)Core.Dict(o)["date"],"yyyy-MM-dd",CultureInfo.InvariantCulture)).ToArray();
        bool usesLedger=budgetCalendar.IsChecked==true&&calendarCoverage!=null;
        bool carried=usesLedger&&Core.Num(calendarCoverage["posted_events"])==0&&Core.Num(calendarCoverage["forecast_events"])==0&&
            !scenarioDays.Select(Core.Dict).Any(d=>Core.Arr(d["events"]).Length!=0);
        graph.SetDays(dates,baseDays.Select(o=>Core.Num(Core.Dict(o)["balance"])).ToArray(),
            scenarioDays.Select(o=>Core.Num(Core.Dict(o)["balance"])).ToArray(),limit,
            budgetCalendar.IsChecked==true?(DateTime?)DateTime.ParseExact(asOf.Text,"yyyy-MM-dd",CultureInfo.InvariantCulture):null,"NZD",carried);
        var lowDay=Core.Dict(scenarioDays[graph.LowIndex]);long lowCash=Core.Num(lowDay["balance"]);
        bool historical=budgetCalendar.IsChecked==true && String.CompareOrdinal((string)Core.Dict(baseDays.Last())["date"],asOf.Text)<=0;
        var horizon=baseDays.Select(Core.Dict).Where(d=>historical||budgetCalendar.IsChecked!=true||String.CompareOrdinal((string)d["date"],asOf.Text)>0);
        var baseDay=horizon.OrderBy(d=>Core.Num(d["balance"])).First();long baseLow=Core.Num(baseDay["balance"]);
        forecastSummary.Text=(historical?"Recorded low ":"Baseline low ")+Core.Money(baseLow)+" · "+OverviewDate((string)baseDay["date"],"d MMM");
        if(!historical&&(CurrentVariant!=null&&CurrentVariant.Id!=0||!usesLedger))forecastSummary.Text+="    |    Scenario low "+Core.Money(lowCash)+" · "+OverviewDate((string)lowDay["date"],"d MMM");
        forecastSummary.Text+="    |    Closing "+Core.Money(Core.Dict(scenarioDays.Last())["balance"]);
        if(CurrentVariant!=null && CurrentVariant.Id!=0)forecastSummary.Text+="    |    Baseline close "+Core.Money(Core.Dict(baseDays.Last())["balance"]);
        if(lowCash<limit)forecastSummary.Text+="    |    Below buffer by "+(((decimal)limit-lowCash)/100m).ToString("C2",CultureInfo.GetCultureInfo("en-NZ"));
        var negative=scenarioDays.Select(Core.Dict).FirstOrDefault(d=>(historical||budgetCalendar.IsChecked!=true||String.CompareOrdinal((string)d["date"],asOf.Text)>0)&&Core.Num(d["balance"])<0);
        if(negative!=null)forecastSummary.Text+="    |    First negative "+OverviewDate((string)negative["date"],"d MMM");
        if(usesLedger){
            string latest=(string)calendarCoverage["last_posting"]??"none";string statement=(string)calendarCoverage["statement_end"]??"none";
            if(carried){
                forecastSummary.Text="Carried-forward ledger balance "+Core.Money(Core.Dict(baseDays.Last())["balance"])+
                    (historical?"    ·    No postings":"    ·    No income or bills scheduled")+
                    "    ·    Last posting "+latest+"    ·    Reconciled "+statement;
                if(lowCash<limit)forecastSummary.Text+="    ·    Below buffer";
            }else if(Core.Num(calendarCoverage["forecast_events"])==0&&!historical){forecastSummary.Text+="    |    No scheduled baseline activity";}
            if(Core.Num(calendarCoverage["later_postings"])>0)forecastSummary.Text+="    |    "+calendarCoverage["later_postings"]+" later postings · Check cutoff";
            if(calendarCoverage["cutoff_close"]!=null&&Core.Num(calendarCoverage["cutoff_close"])<limit&&String.CompareOrdinal(calendarCutoff,(string)Core.Dict(baseDays[0])["date"])>=0){
                forecastSummary.Text+="\nCutoff "+Core.Money(calendarCoverage["cutoff_close"])+" · "+(((decimal)limit-Core.Num(calendarCoverage["cutoff_close"]))/100m).ToString("C2",CultureInfo.GetCultureInfo("en-NZ"))+" below buffer.";
            }
        }
        forecastSummary.Text=forecastSummary.Text.Replace("    |    ","    ·    ");
        forecastSummary.Foreground=Appearance.Get(negative!=null?"Danger":carried||lowCash<limit?"Warning":"Ink");
        System.Windows.Automation.AutomationProperties.SetHelpText(graph,forecastSummary.Text);
        int keep=Array.FindIndex(scenarioDays,o=>Equals(Core.Dict(o)["date"],selectedDate));
        SelectCalendarDay(keep<0?graph.LowIndex:keep);
    }
    ContextMenu PostedItemsMenu(IEnumerable<Dictionary<string,object>> rows){
        var menu=new ContextMenu();long account=Selected.Id;
        foreach(var row in rows){
            long id=Core.Num(row["entry_id"]);
            var item=new MenuItem{Header="Open in register: "+row["name"]+"  "+Core.Money(row["cents"]),Tag=id};
            item.Click+=(s,e)=>Safe(()=>RevealPosting(account,id));menu.Items.Add(item);
        }
        return menu.Items.Count==0?null:menu;
    }
    void SelectCalendarDay(int i){graph.Choose(i,false);}
 }
}
