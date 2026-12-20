using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    readonly UniformGrid householdTotals=new UniformGrid{Rows=1,Margin=new Thickness(3,4,3,8)};
    readonly TextBlock cashText=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6,4,6,6)};
    Button dataStatus,reviewLink;

    UIElement BudgetSummary(){
        AutomationProperties.SetName(householdTotals,"Household surplus and selected account cash low");
        return householdTotals;
    }

    void ClearBudgetSummary(){
        householdTotals.Children.Clear();
        householdTotals.Children.Add(Label("Use Banking → Add account to start a household budget."));
        cashText.Text="";
        dataStatus.Visibility=reviewLink.Visibility=Visibility.Collapsed;
    }

    void BudgetFigure(string label,string value,bool scenario){
        var lines=new StackPanel{Margin=new Thickness(8,1,8,2)};
        var caption=new TextBlock{Text=label,Foreground=Appearance.Get(scenario?"Accent":"Muted"),
            FontWeight=scenario?FontWeights.SemiBold:FontWeights.Normal};
        var figure=DesktopType.Text("MWFigure",value);
        if(scenario)figure.FontWeight=FontWeights.Bold;
        lines.Children.Add(caption);lines.Children.Add(figure);
        var column=new Border{Child=lines,BorderBrush=Appearance.Get("Line"),
            BorderThickness=new Thickness(householdTotals.Children.Count==0?0:1,0,0,0)};
        AutomationProperties.SetName(column,label+" "+value);
        householdTotals.Children.Add(column);
    }

    void CashLow(Dictionary<string,object> summary,bool scenario){
        string label=scenario?"Scenario low":FixedBudget?"Cycle low":"Baseline low";
        if(summary["low"]==null){BudgetFigure(label,"No forecast days",scenario);return;}
        var day=DateTime.ParseExact((string)summary["low_date"],"yyyy-MM-dd",CultureInfo.InvariantCulture);
        BudgetFigure(label+" · "+day.ToString("d MMM"),Core.Money(summary["low"]),scenario);
    }

    string ShowBudgetSummary(Dictionary<string,object> data,Dictionary<string,object> allocation,bool comparing){
        dataStatus.Visibility=reviewLink.Visibility=Visibility.Visible;
        var income=categoryRows.Where(x=>x.Flow=="Income");
        var expenses=categoryRows.Where(x=>x.Flow=="Expense");
        Func<decimal,string> money=n=>n.ToString("C2",CultureInfo.GetCultureInfo("en-NZ"));
        var totals=Core.Dict(data["totals"]);
        var result=Core.Dict(totals["surplus"]);
        decimal earned=Core.Num(Core.Dict(totals["income"])["actual"])/100m,spent=Core.Num(Core.Dict(totals["expenses"])["actual"])/100m;
        string planned=result["planned"]==null?"Unset":money(Core.Num(result["planned"])/100m);
        var baseline=Core.Dict(data["baseline_summary"]);var scenario=Core.Dict(data["scenario_summary"]);
        householdTotals.Children.Clear();
        BudgetFigure(monthlyCoverage=="partial"?"Actual surplus · partial":"Actual surplus",
            ObservedMonth?money(Core.Num(result["actual"])/100m):UnobservedReason,false);
        if(!comparing)BudgetFigure("Planned surplus",planned,false);
        BudgetFigure("Baseline surplus",money(income.Sum(x=>x.Baseline)-expenses.Sum(x=>x.Baseline)),false);
        CashLow(baseline,false);
        if(comparing){
            BudgetFigure("Scenario surplus",money(income.Sum(x=>x.Projected)-expenses.Sum(x=>x.Projected)),true);
            CashLow(scenario,true);
        }

        var freshness=Core.Dict(data["freshness"]);
        var flags=new List<string>();
        if(Equals(freshness["status"],"stale"))flags.Add("Stale data");
        if(Equals(freshness["status"],"no_dated_activity"))flags.Add("No dated activity");
        string closing="No dated bank balance through this cutoff.";
        if(freshness["bank"]!=null){
            var bank=Core.Dict(freshness["bank"]);
            closing="Bank "+Core.Money(bank["cents"])+" on "+bank["date"];
            if(bank["difference_cents"]==null)closing+="    ·    Register balance unavailable";
            else{
                long gap=Core.Num(bank["difference_cents"]);
                closing+="    ·    Register "+Core.Money(bank["register_cents"])+"    ·    Difference "+Core.Money(gap);
                if(bank.ContainsKey("after_export"))closing+="    ·    Later entries account for the difference. Awaiting statement.";
                else if(gap!=0)flags.Add("Bank mismatch "+Core.Money(gap));
            }
        }
        var issue=String.Join("    ·    ",flags);
        dataStatus.Content=(issue.Length>0?"!   "+issue+"    ·    ":"")+"Data status…";
        dataStatus.Foreground=Appearance.Get(issue.Length>0?"Danger":"Accent");
        dataStatus.FontWeight=issue.Length>0?FontWeights.SemiBold:FontWeights.Normal;
        AutomationProperties.SetName(dataStatus,"Data status and household totals. "+issue);
        string imported="No import batch recorded";
        if(freshness["last_import"]!=null){
            var last=Core.Dict(freshness["last_import"]);
            imported="Latest file import    ·    "+last["count"]+" entries dated "+last["first_date"]+" to "+last["last_date"];
        }
        Func<Dictionary<string,object>,string> low=d=>d["low"]==null?"no remaining forecast dates":Core.Money(d["low"])+" on "+d["low_date"];
        string actuals=ObservedMonth?"Income "+money(earned)+"    ·    Expenses "+money(spent)+
            (monthlyCoverage=="partial"?"    ·    Partial coverage":""):"Actuals unavailable · "+UnobservedReason;
        cashText.Text="Household "+(FixedBudget?periodLabel:budgetMonth.Text)+"    ·    Cutoff "+data["as_of"]+"    ·    "+actuals+"    ·    Planned surplus "+planned+
            "\n"+Selected.Name+"    ·    Last posting "+(data["latest_posting"]??"none")+"    ·    "+
            (data["statement_end"]==null?"No completed statement":"Reconciled through "+data["statement_end"])+
            "\n"+imported+"\n"+closing+
            "\nBaseline low "+low(baseline)+(comparing?"    ·    "+CurrentVariant.Name+" low "+low(scenario):"");
        return issue;
    }
 }
}
