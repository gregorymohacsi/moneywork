using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    // The Rust summaries decide the scope, minimum, evidence dates and eligibility.
    // Shape the same data for the compact card, F4 and assistive technology.
    sealed class BalanceCard {
        public string Value,Summary,Details,Tone,Day;
        public OverviewTrend Plot;
    }
    static string PositionStatus(Dictionary<string,object> c,string cutoff,bool mismatchMarked=false){
        var parts=new List<string>();
        long n=Core.Num(c["accounts"]),opening=Core.Num(c["opening_only"]);
        if(n==0)return "No accounts";
        if(!mismatchMarked&&Core.Num(c["mismatch"])>0)parts.Add("Bank mismatch");
        if(!mismatchMarked&&c.ContainsKey("awaiting_statement")&&Core.Num(c["awaiting_statement"])>0)parts.Add("Awaiting statement");
        if(Core.Num(c["missing"])>0)parts.Add("Missing valuation");
        if(Core.Num(c["stale"])>0)parts.Add("Stale evidence "+OverviewDate((string)c["oldest_stale"],"d MMM yyyy"));
        if(opening>0)parts.Add(opening==n?"Opening only":opening+" opening only");
        if(Core.Num(c["partial"])>0)parts.Add("Partial coverage");
        return parts.Count==0&&!mismatchMarked?"As at "+OverviewDate(cutoff,"d MMM yyyy"):String.Join("   \u00b7   ",parts);
    }
    static string SourceLabel(Dictionary<string,object> item){
        var source=(string)item["source"];
        if(item["as_of"]==null)return source=="opening"?"opening only":"missing valuation";
        var status=(string)item["status"];
        return source+" "+item["as_of"]+(status=="stale"?" (stale)":status=="carried"?" (carried)":status=="partial_coverage"?" (partial)":"");
    }
    static BalanceCard PositionCard(Dictionary<string,object> p){
        var cash=Core.Dict(p["cash_coverage"]);var net=Core.Dict(p["worth_coverage"]);
        var rows=Core.Arr(p["balances"]).Select(Core.Dict).ToList();
        string cutoff=(string)p["through"];
        string bookStatus=PositionStatus(cash,cutoff),worthStatus=PositionStatus(net,cutoff);
        if(Core.Num(Core.Dict(p["value_status"])["check"])>0)worthStatus="Check negative value   "+worthStatus;
        bool opening=Core.Num(cash["opening_only"])==Core.Num(cash["accounts"]);
        string value=p["posted_cash"]==null?"No cash accounts":opening?"No dated cash balance":Core.Money(p["posted_cash"])+" posted cash";
        string worth=Core.Num(net["opening_only"])==rows.Count||p["worth"]==null?"unavailable":Core.Money(p["worth"]);
        var text=new List<string>();
        if(p["posted_cash"]!=null)text.Add("Cash   "+bookStatus);
        text.Add("Net worth   "+worth+(worthStatus==bookStatus&&p["posted_cash"]!=null?"":"   \u00b7   "+worthStatus));
        if(worthStatus==bookStatus&&p["posted_cash"]!=null){
            text[0]=bookStatus;
            if(!opening)text.Reverse();
        }
        var loans=rows.Where(b=>new[]{"Credit card","Mortgage","Loan","Revolving credit"}.Contains((string)b["kind"])).ToList();
        if(loans.Count!=0){
            var debt="Debt owing "+Core.Money(loans.Sum(b=>Math.Max(0,-Core.Num(b["balance"]))));
            if(loans.Any(b=>b["undrawn"]!=null))debt+="   \u00b7   Undrawn credit "+Core.Money(loans.Where(b=>b["undrawn"]!=null).Sum(b=>Core.Num(b["undrawn"])));
            text.Add(debt);
        }
        var details=rows.Select(r=>{
            string a=SourceLabel(Core.Dict(r["register_evidence"])),b=SourceLabel(Core.Dict(r["worth_evidence"]));
            return r["name"]+"   "+(a==b?a:"register "+a+", net worth "+b);
        });
        string summary=String.Join("\n",text);
        return new BalanceCard{Value=value,Summary=summary,Details=summary+"\n"+String.Join("\n",details),
            Tone=Core.Num(cash["stale"])+Core.Num(cash["mismatch"])>0||opening?"Warning":null};
    }

    static BalanceCard LowCard(Dictionary<string,object> data,string model,long buffer){
        var stats=Core.Dict(data["scenario_summary"]);var fresh=Core.Dict(data["freshness"]);
        string day=(string)stats["low_date"],first=(string)stats["from"],last=(string)stats["through"];
        string status=(string)stats["projection_status"];
        bool negative=stats["negative"]!=null,quiet=Core.Num(stats["event_count"])==0;
        var card=new BalanceCard{Day=day};
        if(day==null){
            card.Value="No remaining forecast days";card.Summary=model+"   \u00b7   Through "+data["as_of"];
            card.Details=card.Summary;return card;
        }
        bool eligible=status=="projected";
        bool show=eligible||negative;
        var notes=new List<string>();
        string range=OverviewDate(first,"%d")+"\u2013"+OverviewDate(last,"d MMM yyyy");
        if(show){
            notes.Add(first==last?OverviewDate(day,"d MMM yyyy"):range);
            card.Value=(eligible?"":"Unverified  ")+Core.Money(stats["low"])+" on "+OverviewDate(day,"d MMM yyyy");
            card.Tone=negative?"Danger":stats["below_buffer"]!=null?"Warning":null;
            if(model!="Baseline"||stats["below_buffer"]==null)notes.Add(model);
            if(negative)notes.Add("Negative balance");
            else notes.Add((stats["below_buffer"]!=null?"Below buffer ":"Buffer ")+Core.Money(buffer));
            var points=Core.Arr(data["scenario"]).Select(Core.Dict)
                .Where(d=>String.CompareOrdinal((string)d["date"],first)>=0&&String.CompareOrdinal((string)d["date"],last)<=0).ToArray();
            card.Plot=new OverviewTrend(points,day,negative);
        }else{
            card.Value=quiet?"No scheduled activity":"Projection unavailable";
            card.Tone=status=="no_scheduled_activity"?null:"Warning";
            notes.Add(OverviewDate(first,"d MMM")+" to "+OverviewDate(last,"d MMM yyyy"));
        }
        if(status=="stale_ledger")notes.Add("Stale balance "+OverviewDate((string)fresh["evidence_date"],"d MMM yyyy"));
        else if(status=="no_dated_activity")notes.Add(Core.Dict(data["coverage"])["cutoff_close"]==null?"Not open at cutoff":"Opening balance only");
        else if(status=="awaiting_statement")notes.Add("Awaiting statement");
        else if(status=="bank_mismatch")notes.Add("Bank mismatch");
        else if(status=="review_later_postings")notes.Add("Check later postings");
        else if(Equals(fresh["status"],"partial_coverage"))notes.Add("Partial coverage");
        else if(!show)notes.Add("Reconciled "+fresh["evidence_date"]);
        card.Summary=String.Join("   \u00b7   ",notes);
        card.Details=card.Summary+"\n"+model+"   \u00b7   Daily closing balances "+first+" to "+last+"   \u00b7   Buffer "+Core.Money(buffer);
        if(show)card.Details+="\n"+(eligible?"Lowest projected balance ":"Unverified balance ")+Core.Money(stats["low"])+" on "+day;
        if(fresh["evidence_date"]!=null)card.Details+="\n"+(Equals(fresh["evidence_date"],fresh["reconciled_through"])?"Reconciled ":"Last posting ")+fresh["evidence_date"];
        return card;
    }

    // Only forecast closes are plotted. The earlier actual trough cannot take
    // the marker. The labelled endpoints are the actual inclusive bounds.
    sealed class OverviewTrend:FrameworkElement {
        readonly string[] dates;
        readonly long[] values;
        readonly int mark;
        readonly bool negative;
        public bool AxesDrawn{get;private set;}
        public string LowDate{get{return dates[mark];}}
        public long LowCents{get{return values[mark];}}
        public OverviewTrend(Dictionary<string,object>[] points,string day,bool risk){
            dates=points.Select(p=>(string)p["date"]).ToArray();
            values=points.Select(p=>Core.Num(p["balance"])).ToArray();
            mark=Array.IndexOf(dates,day);negative=risk;
            Height=Math.Max(62,DesktopType.Helper*5.2);Margin=new Thickness(8,0,9,1);
            AutomationProperties.SetName(this,"Projected daily closing balances, "+dates.First()+" to "+dates.Last()+". Lowest "+Core.Money(LowCents)+" on "+day);
        }
        FormattedText Label(string text,bool emphasis=false){
            return new FormattedText(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                emphasis?DesktopType.Strong:DesktopType.Regular,DesktopType.Helper,
                Appearance.Get(emphasis?(negative?"Danger":"Accent"):"Muted"),VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        protected override void OnRender(DrawingContext dc){
            AxesDrawn=false;
            var hi=values.Max();var lo=values.Min();
            var top=Label(Core.Money(hi));var bottom=Label(Core.Money(lo));
            var first=Label(OverviewDate(dates.First(),"d MMM"));var last=Label(OverviewDate(dates.Last(),"d MMM"));
            double left=Math.Max(first.Width/2,Math.Ceiling(Math.Max(top.Width,bottom.Width))+10),right=ActualWidth-last.Width/2-2;
            double y0=top.Height/2+1,y1=ActualHeight-last.Height-bottom.Height/2-3;
            if(right-left<first.Width+last.Width+10||y1-y0<top.Height)return;
            double span=right-left;
            Func<int,double> x=i=>dates.Length==1?left+span/2:left+span*i/(dates.Length-1);
            Func<long,double> y=n=>hi==lo?(y1+y0)/2:y0+(double)(((decimal)hi-n)/((decimal)hi-lo))*(y1-y0);
            var grid=new Pen(Appearance.Get("Line"),1);
            Action<long,FormattedText> tick=(n,label)=>{
                dc.DrawText(label,new Point(left-9-label.Width,y(n)-label.Height/2));
                dc.DrawLine(grid,new Point(left-4,y(n)),new Point(right,y(n)));
            };
            tick(hi,top);if(lo!=hi)tick(lo,bottom);
            if(negative&&hi>0)dc.DrawLine(new Pen(Appearance.Get("Muted"),1){DashStyle=DashStyles.Dot},new Point(left,y(0)),new Point(right,y(0)));
            var stroke=new Pen(Appearance.Get("Accent"),1.8);
            for(int i=1;i<values.Length;i++){
                var bend=new Point(x(i),y(values[i-1]));
                dc.DrawLine(stroke,new Point(x(i-1),y(values[i-1])),bend);
                dc.DrawLine(stroke,bend,new Point(x(i),y(values[i])));
            }
            double labelY=ActualHeight-last.Height;
            if(dates.Length==1)dc.DrawText(first,new Point(x(0)-first.Width/2,labelY));
            else{
                // The marker keeps its own date, even one day from an endpoint.
                var tag=Label(OverviewDate(LowDate,"d MMM"),true);
                double start=Math.Min(ActualWidth-tag.Width,x(mark)-tag.Width/2);
                if(start>left+first.Width/2+10)dc.DrawText(first,new Point(left-first.Width/2,labelY));
                if(start+tag.Width+10<right-last.Width/2)dc.DrawText(last,new Point(right-last.Width/2,labelY));
                dc.DrawText(tag,new Point(start,labelY));
            }
            var point=new Point(x(mark),y(LowCents));
            dc.DrawLine(new Pen(Appearance.Get("Muted"),1){DashStyle=DashStyles.Dot},point,new Point(point.X,labelY));
            dc.DrawEllipse(Appearance.Get(negative?"Danger":"Accent"),new Pen(Appearance.Get("Paper"),1.4),point,5,5);
            AxesDrawn=true;
        }
    }
 }
}
