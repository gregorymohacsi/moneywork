using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace Moneywork {
 partial class MainWindow {
    bool detailedHome;
    Map IncomeOutlook(string cut){
        return Core.Dict(Core.Call(Core.Req("income_outlook","id",Selected.Id,"cut",cut,"scenario_id",CurrentVariant==null?0:CurrentVariant.Id)));
    }
    static string IncomeNote(Map income){
        if(income==null)return "";
        string source=(string)income["status"];
        if(source=="none")return "";
        string date=income["date"]==null?"":BudgetDate((string)income["date"]).ToString("d MMM");
        if(source=="review")return "Review possible pay deposits. No extra pay added.";
        if(income["net_cents"]==null)return "Pay amount unknown"+(date==""?"":" for "+date)+". Income excluded.";
        string label=source=="estimated"?"Estimated net pay":source=="model"?"Modelled net pay":source=="posted"?"Posted pay":source=="scenario"?"Scenario pay":"Scheduled pay";
        return label+" "+Core.Money(income["net_cents"])+"  ·  "+date;
    }
    bool MissingIncome(Map income){
        return Equals(income["status"],"unknown") ||
            (income["net_cents"]==null && accounts.Any(a=>a.Type=="Mortgage"));
    }
    bool IncompletePlan(){
        return Selected!=null&&CashKind(Selected.Type)&&MissingIncome(IncomeOutlook(asOf.Text));
    }
    static TextBlock CaptionText(string value,string tone="Muted",double size=13,bool bold=false){
        return new TextBlock{Text=value,Foreground=Appearance.Get(tone),FontSize=size,
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,1,0,1)};
    }
    static Border Surface(UIElement content){
        return new Border{Background=Appearance.Get("Paper"),BorderBrush=Appearance.Get("Line"),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(7),Margin=new Thickness(4),Padding=new Thickness(14,10,14,10),Child=content};
    }
    Button DashboardLink(string title,string value,string note,Action open,UIElement plot=null,string tone="Ink",bool mismatchMarked=false){
        var panel=new StackPanel();
        var top=new DockPanel();var arrow=DesktopChrome.Symbol(DesktopChrome.Forward,12);arrow.Foreground=primary;
        DockAt(top,arrow,Dock.Right);
        if(mismatchMarked){
            var flag=DesktopChrome.Symbol("\uE7BA",14);flag.Foreground=Appearance.Get("Danger");
            flag.Margin=new Thickness(0,0,6,0);DockAt(top,flag,Dock.Left);
        }
        top.Children.Add(CaptionText(title,plot==null?"Muted":"Ink",plot==null?13:15,true));panel.Children.Add(top);
        if(value!="")panel.Children.Add(CaptionText(value,tone,plot==null?22:16,true));
        if(plot!=null)panel.Children.Add(plot);
        if(!String.IsNullOrEmpty(note))panel.Children.Add(CaptionText(note,"Muted",12));
        var b=Btn("",open);b.Content=panel;b.Margin=new Thickness(4);b.Padding=new Thickness(13,9,13,10);
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.VerticalContentAlignment=VerticalAlignment.Top;
        if(mismatchMarked){b.ToolTip="Includes a bank balance mismatch.";note="Bank mismatch. "+note;}
        AutomationProperties.SetName(b,title+". "+value+". "+note);return b;
    }
    static FrameworkElement Trend(decimal?[] values,string first,string last,string tone,string[] captions){
        var block=new StackPanel();
        block.Children.Add(new TrendLine(values,captions,tone));
        var labels=new DockPanel();DockAt(labels,CaptionText(last,"Muted",12),Dock.Right);
        labels.Children.Add(CaptionText(first,"Muted",12));block.Children.Add(labels);
        return block;
    }
    static FrameworkElement BudgetBars(Map data){
        var panel=new StackPanel{Margin=new Thickness(0,5,0,3)};
        var allocation=Core.Dict(data["allocation"]);
        bool hasTargets=Core.Num(allocation["expense_plan"])>0;
        var caps=Core.Arr(allocation["groups"]).Select(Core.Dict).Where(g=>g["cap"]!=null).ToArray();
        bool observed=!Equals(data["actual_status"],"missing")&&!Equals(data["actual_status"],"future");
        var rows=caps.Select(g=>new Map{{"category",g["category"]},{"planned",g["cap"]},{"actual",g["actual"]}})
            .Concat(Core.Arr(data["rows"]).Select(Core.Dict).Where(d=>Equals(d["flow"],"Expense")&&
                !caps.Any(g=>InBranch((string)d["category"],(string)g["category"]))))
            .Where(r=>Core.Num(r["planned"])>0||observed&&Core.Num(r["actual"])>0)
            .OrderByDescending(r=>Math.Max(Core.Num(r["actual"]),Core.Num(r["planned"]))).Take(4);
        foreach(var r in rows){
            long actual=Core.Num(r["actual"]),plan=Core.Num(r["planned"]);
            var line=new DockPanel{Margin=new Thickness(0,3,0,1)};
            DockAt(line,CaptionText(!observed?Core.Money(plan):Core.Money(actual)+(plan>0?" / "+Core.Money(plan):hasTargets?"  ·  no target":""),"Muted",12),Dock.Right);
            var name=CaptionText(((string)r["category"]).Split('/').Last().Trim(),"Ink",12);
            name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;line.Children.Add(name);panel.Children.Add(line);
            if(plan<=0||!observed){line.Margin=new Thickness(0,7,0,4);continue;}
            var track=new Grid{Height=5,Background=Appearance.Get("Header")};
            var fill=new Border{Background=Appearance.Get(actual>plan?"SliceOrange":"SliceTeal"),HorizontalAlignment=HorizontalAlignment.Left};
            track.SizeChanged+=(s,e)=>fill.Width=track.ActualWidth*Math.Max(0,Math.Min(1,actual/(double)Math.Max(1,plan)));
            track.Children.Add(fill);panel.Children.Add(track);
        }
        return panel;
    }
    void ArrangeDashboard(int start,string cut,Map budget,bool bankWarning){
        bool funding=CashKind(Selected.Type);
        var outlook=funding&&!detailedHome?IncomeOutlook(cut):null;
        bool incomplete=outlook!=null&&MissingIncome(outlook);
        var previous=home.Children.OfType<FrameworkElement>().Skip(start).ToList();
        foreach(var element in previous)home.Children.Remove(element);
        if(!detailedHome){
            var summary=new UniformGrid{Columns=4};
            var figures=new UniformGrid{Columns=3};
            home.Children.Add(summary);home.Children.Add(figures);
            var end=BudgetDate(cut);var from=new DateTime(end.Year,end.Month,1);
            var position=Core.Dict(AccountAction(0,"accounts","through",cut)["position"]);
            var net=ReportMoney(position["worth"]);var cash=ReportMoney(position["posted_cash"]);
            Func<string,Map,decimal?,Action,Button> total=(title,coverage,value,open)=>{
                bool marked=bankWarning&&funding&&Core.Num(coverage["mismatch"])==1;
                return DashboardLink(title,WorthMoney(value),PositionStatus(coverage,cut,marked),open,mismatchMarked:marked);
            };
            summary.Children.Add(total("Cash on hand",Core.Dict(position["cash_coverage"]),cash,()=>{InitialiseReportFile();reportThrough=cut;OpenBalanceReport();}));
            bool chosen=homeBillCheck!=null&&Equals(homeBillCheck["basis"],"chosen");
            bool scenarioPay=funding&&CurrentVariant!=null&&CurrentVariant.Id!=0&&outlook["net_cents"]!=null;
            string day=scenarioPay?(string)outlook["date"]:chosen?(string)homeBillCheck["next_payday"]:funding&&!incomplete?NextPay(cut):null;
            summary.Children.Add(DashboardLink("Until payday",incomplete&&!chosen?"Unconfirmed":day==null?"Choose account":(BudgetDate(day)-end).Days+" days",
                day==null?"":OverviewDate(day,"ddd d MMM")+(scenarioPay?"  ·  forecast":chosen?"":automaticCutoffs.ContainsKey(Selected.Id)?"  ·  estimate":""),
                ()=>{if(funding)PaydayWindow().ShowDialog();else tabs.SelectedIndex=0;}));
            var spent=ReadSpending(Iso(from),cut,0,null);
            long margin=Core.Num(spent["received"])-Core.Num(spent["spent"]);
            summary.Children.Add(DashboardLink(margin<0?"Monthly shortfall":"Monthly surplus",Core.SignedMoney(margin),from.ToString("MMMM")+" to date",()=>{
                OpenActivity("Category","All");ApplyActivity(new ActivityFilter{From=Iso(from),Through=cut});},null,Appearance.ResultTone(margin)));
            summary.Children.Add(total("Net worth",Core.Dict(position["worth_coverage"]),net,()=>OpenWorthHistory(cut)));
            try{
                if(!funding)throw new InvalidOperationException("Select an everyday, savings or cash account.");
                if(homeBillCheck!=null&&!Equals(homeBillCheck["status"],"calculated"))
                    throw new InvalidOperationException("Check the imported debit.");
                long pay=0; // Automatic. A positive schedule can also be interest or a refund.
                var scope=new Map{{"cut",cut},{"period",90},{"work",0},{"left",0},{"right",CurrentVariant==null?0:CurrentVariant.Id},{"pay",pay},{"buffer",cashBuffer.Text},{"accounts",new[]{Selected.Id}}};
                var flow=Core.Dict(Core.Call(Core.Req("cash_project","id",Selected.Id,"scope",scope)));
                var points=Core.Arr(flow["days"]).Select(Core.Arr).ToList();var active=Core.Dict(flow["active"]);
                var income=Core.Dict(active["income"]);
                string note=IncomeNote(income);
                bool missingPay=MissingIncome(income);
                string cashTitle=missingPay?"Pay excluded · amount unknown":"Low "+Core.Money(active["low"]);
                if(Equals(income["status"],"review"))cashTitle="Check deposits · no extra pay added";
                figures.Children.Add(DashboardLink("Cash flow  ·  90 days",cashTitle,
                    missingPay||Equals(income["status"],"review")?"":note,OpenCashPlanner,
                    Trend(points.Select(p=>ReportMoney(p[2])).ToArray(),OverviewDate((string)points.First()[0],"d MMM"),OverviewDate((string)points.Last()[0],"d MMM"),"SliceBlue",points.Select(p=>OverviewDate((string)p[0],"d MMM")).ToArray())));
            }catch(Exception ex){figures.Children.Add(DashboardLink("Cash flow  ·  90 days","Forecast unavailable",ex.Message,OpenCashPlanner));}
            var current=FixedBudget?BudgetData():budget;
            var alloc=Core.Dict(current["allocation"]);
            string plan=Core.Num(alloc["expense_plan"])==0?"  ·  no target":" of "+Core.Money(alloc["expense_plan"]);
            bool missing=Equals(current["actual_status"],"missing")||Equals(current["actual_status"],"future");
            figures.Children.Add(DashboardLink("Spending vs budget",missing?(Core.Num(alloc["expense_plan"])==0?"No targets":Core.Money(alloc["expense_plan"])+" planned"):Core.Money(alloc["expense_actual"])+plan,
                (FixedBudget?BudgetSpan(Core.Dict(current["period"])):MonthDate(budgetMonth.Text).ToString("MMMM yyyy"))+"  ·  "+(missing?"No actuals yet":current["actual_status"]),()=>OpenMonthly(false),BudgetBars(current)));
            var history=Core.Arr(Core.Call(Core.Req("worth_history","from",Iso(from.AddMonths(-11)),"through",cut,"interval","Monthly","accounts",null)))
                .Skip(1).Select(Core.Dict).Select(p=>ReportMoney(p["total"])).ToArray();
            figures.Children.Add(DashboardLink("Net worth  ·  12 months","",history.Any(n=>n==null)?"Incomplete history":"",
                ()=>OpenWorthHistory(cut),Trend(history,from.AddMonths(-11).ToString("MMM yy"),end.ToString("MMM yy"),"SliceTeal",Enumerable.Range(0,history.Length).Select(i=>from.AddMonths(i-11).ToString("MMM yyyy")).ToArray())));
        }
        foreach(var element in previous){
            if(!detailedHome)element.Visibility=Visibility.Collapsed;
            home.Children.Add(element);
        }
        if(!detailedHome){
            var review=new DockPanel{Margin=new Thickness(9,2,6,2)};
            var startReview=DesktopChrome.Tool(Btn("Monthly review",()=>OpenMonthReview()),"\uE9D5");
            startReview.Foreground=primary;startReview.Background=Brushes.Transparent;startReview.BorderThickness=new Thickness(0);
            startReview.FontWeight=FontWeights.SemiBold;DockAt(review,startReview,Dock.Right);
            Func<object,string> date=v=>OverviewDate((string)v,BudgetDate((string)v).Year==BudgetDate(cut).Year?"d MMM":"d MMM yyyy");
            var posted=budget["latest_posting"];
            var reconciled=budget["statement_end"];
            var line=reconciled==null?"Unreconciled":"Reconciled through "+date(reconciled);
            if(posted==null||!Equals(posted,cut))line=(posted==null?"No postings":"Last posting "+date(posted))+"    ·    "+line;
            review.Children.Add(CaptionText(line,"Muted",12));home.Children.Add(review);
        }
    }
 }
}
