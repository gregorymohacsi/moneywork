using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Moneywork {
 // Presentation only. The saved curve, closes, links, variance attribution and
 // comparable lows all come from forecast_vs_actual, including for date zooms.
 sealed class ComparisonDay {
    public string Date {get; private set;}
    public DateTime Day {get; private set;}
    public string Caption {get {return Day.ToString("ddd d MMM",CultureInfo.InvariantCulture);}}
    public long SavedCents {get; private set;}
    public long? PostedCents {get; private set;}
    public long? GapCents {get; private set;}
    public decimal Saved {get {return SavedCents/100m;}}
    public decimal? Posted {get {return PostedCents/100m;}}
    public decimal? Gap {get {return GapCents/100m;}}
    public string Coverage {get; private set;}
    public string Breakdown {get; private set;}
    public List<ComparisonSource> Sources {get; private set;}

    public static DateTime Parse(string value){
        return DateTime.ParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture);
    }
    public static string Short(object value){
        return value==null?"—":Parse((string)value).ToString("d MMM",CultureInfo.InvariantCulture);
    }
    public static string Full(object value){
        return Parse((string)value).ToString("d MMM yyyy",CultureInfo.InvariantCulture);
    }
    static long? Amount(object value){return value==null?(long?)null:Core.Num(value);}
    public static string Signed(object value){
        if(value==null)return "—";
        long amount=Core.Num(value);
        return (amount>0?"+":amount<0?"−":"")+Math.Abs(amount/100m).ToString("C2",CultureInfo.GetCultureInfo("en-NZ"));
    }
    // The shared plot accepts either a saved/posted pair or two projected series.
    public ComparisonDay(string date,long first,long second,long difference){
        Date=date;Day=Parse(Date);SavedCents=first;PostedCents=second;GapCents=difference;
    }
    public ComparisonDay(Dictionary<string,object> row,long openingChange){
        Date=(string)row["date"];Day=Parse(Date);
        SavedCents=Core.Num(row["saved_cents"]);
        PostedCents=Amount(row["posted_cents"]);GapCents=Amount(row["variance_cents"]);
        Coverage=(string)row["coverage"];
        Sources=Core.Arr(row["evidence"]).Select(Core.Dict)
            .Select(source=>new ComparisonSource(source)).ToList();
        Breakdown=PostedCents.HasValue?
            "Timing "+Signed(row["timing_cents"])+"     Unlinked "+Signed(row["unlinked_cents"])+
            (openingChange==0?"":"     Opening "+Signed(openingChange)):
            "No posting or completed statement for this date.";
    }
 }

 sealed class ComparisonSource {
    public long EntryId {get; private set;}
    public string OccurrenceId {get; private set;}
    public string Item {get; private set;}
    public string Due {get; private set;}
    public string Posted {get; private set;}
    public decimal Amount {get; private set;}
    public decimal? Effect {get; private set;}
    public string Description {get; private set;}
    public string ActiveFrom,ActiveThrough;
    public bool ActiveOn(string date){
        return String.CompareOrdinal(date,ActiveFrom)>=0&&String.CompareOrdinal(date,ActiveThrough)<=0;
    }
    public ComparisonSource(Dictionary<string,object> row){
        var due=Core.Dict(row["occurrence"]);
        var posting=Core.Dict(row["posting"]);
        EntryId=posting==null?0:Core.Num(posting["entry_id"]);
        OccurrenceId=due==null?null:(string)due["occurrence_id"];
        Due=due==null?"—":ComparisonDay.Short(due["date"]);
        Posted=posting==null?"—":ComparisonDay.Short(posting["date"]);
        Item=posting==null?(string)due["name"]:(string)posting["payee"];
        Amount=Core.Num((posting??due)["cents"])/100m;
        Effect=row["change_cents"]==null?(decimal?)null:Core.Num(row["change_cents"])/100m;
        var details=new List<string>();
        if(due!=null)details.Add("Saved "+due["date"]+"   "+due["name"]+"   "+due["category"]+"   ("+due["source"]+")");
        if(posting!=null)details.Add("Posted "+posting["date"]+"   "+Item+"   "+posting["category"]+"   #"+EntryId);
        if(due!=null)details.Add("Occurrence "+OccurrenceId);
        Description=String.Join("\n",details);
    }
 }

 sealed class SavedForecast {
    public long Id {get; private set;}
    public string Caption {get; private set;}
    public SavedForecast(Dictionary<string,object> row){
        Id=Core.Num(row["snapshot_id"]);
        Caption="#"+Id+"   "+row["scenario_name"]+"   ·   Cutoff "+ComparisonDay.Full(row["as_of"])+"   ·   Through "+ComparisonDay.Full(row["through"]);
    }
 }

 sealed class ComparisonReport {
    public string From,Through,WindowFrom,WindowThrough,Headline,Lows,Coverage,Provenance,LowDate;
    public int Observed;
    public List<ComparisonDay> Days;
    public List<ComparisonSource> Drivers;
    public ComparisonReport(Dictionary<string,object> report){
        var context=Core.Dict(report["context"]);
        var coverage=Core.Dict(report["current_coverage"]);
        var low=Core.Dict(report["lows"]);
        var original=Core.Dict(context["coverage"]);
        long openingChange=Core.Num(report["opening_difference_cents"]);
        From=(string)context["from"];Through=(string)context["through"];
        WindowFrom=(string)report["window_from"];WindowThrough=(string)report["window_through"];
        Days=Core.Arr(report["days"]).Select(Core.Dict).Select(row=>new ComparisonDay(row,openingChange)).ToList();
        Drivers=Core.Arr(report["drivers"]).Select(Core.Dict).Select(d=>new ComparisonSource(Core.Dict(d["evidence"])){
            ActiveFrom=(string)d["from"],ActiveThrough=(string)d["through"]
        }).ToList();
        Observed=(int)Core.Num(report["observed_days"]);
        if(low==null){
            Headline="Waiting for actuals";
            Lows="No postings or completed statements cover these dates.";
        }else{
            long diff=Core.Num(low["difference_cents"]),move=Core.Num(low["days_moved"]);
            LowDate=(string)low["posted_date"];
            string amount=Math.Abs(diff/100m).ToString("C2",CultureInfo.GetCultureInfo("en-NZ"));
            string distance=Math.Abs(move)+(Math.Abs(move)==1?" day":" days");
            Headline=(diff==0?"Lowest balance unchanged":"Lowest balance "+(diff<0?"fell by ":"rose by ")+amount)+
                (move==0?"":"  ·  "+distance+(move<0?" earlier":" later"));
            Lows="Saved low  "+Core.Money(low["saved_cents"])+" on "+ComparisonDay.Short(low["saved_date"])+
                 "      Posted low  "+Core.Money(low["posted_cents"])+" on "+ComparisonDay.Short(low["posted_date"]);
        }
        Coverage=(Days.Count==1?(Observed==1?"1 date compared":"No comparable dates"):Observed+" of "+Days.Count+" dates compared")+"    ·    "+
            (coverage["reconciled_through"]==null?"No completed statement":"Reconciled through "+ComparisonDay.Full(coverage["reconciled_through"]))+
            (openingChange==0?"":"    ·    Opening changed "+ComparisonDay.Signed(openingChange));
        string stamp=DateTimeOffset.Parse((string)report["saved_at"],CultureInfo.InvariantCulture).ToLocalTime()
            .ToString("d MMM yyyy, h:mm tt zzz",CultureInfo.InvariantCulture);
        Provenance=context["account_name"]+"   ·   "+context["currency"]+"   ·   "+context["scenario_name"]+
            (Core.Num(context["scenario_id"])==0?"":" (revision "+context["scenario_revision"]+")")+
            "\nSaved "+stamp+
            "\nCutoff "+context["as_of"]+"   ·   Opening "+Core.Money(context["opening_cents"])+
            "\nLedger revision "+original["ledger_revision"]+" at capture, now "+coverage["ledger_revision"]+
            "\nLast posting at capture "+(original["last_posting"]??"none")+
            "\nBank date at capture "+(original["bank_date"]??"none")+
            "\nLast reconciliation at capture "+(original["reconciled_through"]??"none")+
            "\nCurrent posted opening "+Core.Money(report["posted_opening_cents"]);
    }
 }
}
