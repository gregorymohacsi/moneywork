using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    static string ForecastDate(DateTime value){return value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}
    static TextBlock ForecastNote(string text){
        return new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap};
    }
    void NewForecast(){
        var account=comparisonAccount.SelectedItem as Account;
        if(account==null)return;
        var variants=new List<Variant>{new Variant{Name="Baseline"}};
        variants.AddRange(Core.Arr(AccountAction(account.Id,"scenario_options")["variants"])
            .Select(Core.Dict).Select(v=>new Variant{Id=Core.Num(v["id"]),Name=(string)v["name"]}));
        var f=new EntryForm("Save a forecast",account.Name+"   ·   "+Core.Unit+"\nChoose a ledger cutoff. The forecast starts the next day.");
        var cutoff=AkahuReader.Today;
        if(ComparisonDay.Parse(earliestCutoff)>cutoff)cutoff=ComparisonDay.Parse(earliestCutoff);
        var asAt=new DateInput{Name="ForecastAsOf",Text=ForecastDate(cutoff)};
        var last=new DateInput{Name="ForecastThrough",Text=ForecastDate(cutoff.AddDays(30))};
        var variant=new ComboBox{Name="ForecastScenario",DisplayMemberPath="Name",ItemsSource=variants,SelectedIndex=0};
        f.Field("_Cutoff ("+Core.Formats.Hint+")",asAt);
        f.Field("_Through ("+Core.Formats.Hint+")",last);
        f.Field("_Scenario",variant);
        f.Detail(ForecastNote("Earliest cutoff "+earliestCutoff+". Choose up to 366 days. The next step shows the opening balance and scheduled changes for review."));
        f.Finish("Review forecast",()=>{
            var response=AccountAction(account.Id,"forecast_preview","as_of",InputDate(asAt),
                "through",InputDate(last),"scenario_id",((Variant)variant.SelectedItem).Id);
            var snapshot=Core.Dict(response["snapshot"]);
            return ()=>Safe(()=>ReviewForecast(account,snapshot));
        });
        Present(f);
    }
    void ReviewForecast(Account account,Dictionary<string,object> snapshot){
        var ctx=Core.Dict(snapshot["context"]);
        var original=Core.Dict(ctx["coverage"]);
        var days=Core.Arr(snapshot["days"]).Select(Core.Dict).ToList();
        var rows=days.SelectMany(d=>Core.Arr(d["occurrences"]).Select(Core.Dict)).Select(e=>new {
            Date=(string)e["date"],Item=(string)e["name"],Source=(string)e["source"]=="once"?"One-time":(string)e["source"]=="scenario"?"Scenario":"Recurring",Amount=Core.Num(e["cents"])/100m
        }).ToList();
        var f=new EntryForm("Review forecast",account.Name+"   ·   "+ctx["scenario_name"]+"   ·   "+ctx["currency"]+
            "\n"+ComparisonDay.Full(ctx["from"])+" to "+ComparisonDay.Full(ctx["through"]));
        var headline=ForecastNote("Opening "+Core.Money(ctx["opening_cents"])+" on "+ComparisonDay.Short(ctx["as_of"])+
            "     Closing "+Core.Money(days.Last()["close_cents"]));
        headline.FontWeight=FontWeights.SemiBold;f.Detail(headline);
        var status=ForecastNote((original["last_posting"]==null?"Opening balance only":"Last posting "+original["last_posting"])+
            (original["reconciled_through"]==null?"     No completed statement":"     Reconciled through "+original["reconciled_through"]));
        status.Foreground=Appearance.Get("Muted");f.Detail(status);
        if(rows.Count!=0){
            var items=ComparisonGrid("ForecastReview","Scheduled movements to save");
            items.Height=Math.Min(190,36+rows.Count*24);
            AddColumn(items,"Date","Date",96,false);
            AddColumn(items,"Item","Item",new DataGridLength(1,DataGridLengthUnitType.Star),false);
            items.Columns[1].MinWidth=148;
            AddColumn(items,"Source","Source",82,false);AddColumn(items,"Amount","Amount",100,true);
            items.ItemsSource=rows;f.Detail(items);
        }else{
            var flat=ForecastNote("No scheduled movements. The opening balance will carry forward on every date.");
            flat.Foreground=Appearance.Get("Warning");f.Detail(flat);
        }
        f.Detail(ForecastNote("Save this version permanently in the money file. Later schedule edits leave it unchanged. No transactions will be posted."));
        f.Finish("Save forecast",()=>{
            var result=AccountAction(account.Id,"save_forecast","reviewed",snapshot,"approve",true);
            long id=Core.Num(result["snapshot_id"]);
            return ()=>Safe(()=>{LoadForecastHistory(id);comparisonPlot.Focus();});
        });
        Present(f);
    }
    void ZoomForecast(){
        if(comparison==null)return;
        var f=new EntryForm("Dates to compare","Choose dates within "+comparison.From+" to "+comparison.Through+
            ". Both lows use only dates with an actual close in this range.");
        var from=new DateInput{Name="ZoomFrom",Text=comparison.WindowFrom};
        var through=new DateInput{Name="ZoomThrough",Text=comparison.WindowThrough};
        f.Field("_From ("+Core.Formats.Hint+")",from);f.Field("_Through ("+Core.Formats.Hint+")",through);
        f.Detail(ForecastNote("Daily differences still include earlier movements since the saved opening."));
        f.Finish("Apply dates",()=>{
            var data=ReadForecast(InputDate(from),InputDate(through));
            return ()=>{DisplayForecast(data);comparisonPlot.Focus();};
        });
        Present(f);
    }
    void ForecastDetails(){
        if(comparison==null)return;
        var f=new EntryForm("Saved forecast details",comparison.Provenance);
        f.Detail(ForecastNote("Compared "+comparison.WindowFrom+" to "+comparison.WindowThrough+". "+comparison.Coverage));
        f.Detail(ForecastNote("Posted closes use the register. A day without postings counts only within a completed statement period. Lows use dates with both values."));
        f.Detail(ForecastNote("Timing comes from explicit bill matches. Unlinked includes remaining forecast and posting differences. Gap change shows each item's effect on that day."));
        f.CloseOnly();Present(f);
    }
    void ForecastSourceDetails(){
        var row=ChosenSource;if(row==null)return;
        var f=new EntryForm("Forecast source",row.Description);
        f.Detail(ForecastNote("Amount "+ComparisonDay.Signed(row.Amount*100m)+
            (row.Effect.HasValue?"     Change in gap "+ComparisonDay.Signed(row.Effect.Value*100m):"")));
        f.CloseOnly();Present(f);
    }
 }
}
