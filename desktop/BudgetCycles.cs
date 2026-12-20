using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace Moneywork {
partial class MainWindow {
    // Calendar and Overview keep their original month key. Only Budget
    // resolves that key into a fixed interval, always supplied by Rust.
    int budgetDay=1;
    TextBlock basisCaption;
    bool FixedBudget{get{return budgetDay!=1;}}
    BudgetPlan WorkingPlan{get{return FixedBudget?null:activePlan;}}
    string periodLabel;
    static DateTime BudgetDate(object iso){
        return DateTime.ParseExact((string)iso,"yyyy-MM-dd",CultureInfo.InvariantCulture);
    }
    static string BudgetSpan(DateTime start,DateTime end){
        return start.ToString(start.Year==end.Year?"d MMM":"d MMM yyyy")+"–"+end.ToString("d MMM yyyy");
    }
    static string BudgetSpan(Dictionary<string,object> period){
        return BudgetSpan(BudgetDate(period["start"]),BudgetDate(period["end"]));
    }
    static Dictionary<string,object> BasisAt(string date,int? anchor){
        return Core.Dict(AccountAction(0,"budget_basis","date",date,"anchor_day",anchor)["basis"]);
    }
    static Dictionary<string,object> ForStartMonth(string month,int day){
        // The 28th belongs to the selected start month for every supported basis.
        return BasisAt(month.Substring(0,8)+"28",day);
    }
    void LabelBudgetPeriod(Dictionary<string,object> data){
        periodLabel=FixedBudget?BudgetSpan(Core.Dict(data["period"])):MonthDate(budgetMonth.Text).ToString("MMMM yyyy");
        monthButton.Content=periodLabel+"  ▾";
        AutomationProperties.SetName(monthButton,periodLabel+(FixedBudget?". Choose a start month or change budget basis.":". Choose a calendar month or change budget basis."));
    }
    void BudgetBasisForm(){
        RequireAccount();
        var month=inAnnual?SelectedMonth.Code:BudgetFirst();
        var form=new EntryForm("Household budget basis","Fixed periods stay on schedule even when pay arrives early.");
        var mode=Choice("BudgetBasis",new[]{"Calendar month","Fixed start day"},FixedBudget?"Fixed start day":"Calendar month");
        var days=Choice("BudgetAnchor",Enumerable.Range(2,27).Select(n=>n.ToString()).ToArray(),FixedBudget?budgetDay.ToString():"18");
        form.Field("_Period",mode);
        form.Field("_Starts on day",days);
        var range=new TextBlock{Name="BasisPreview",FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
        form.Detail(range);
        form.Detail(new TextBlock{Text="Defaults are shared. Overrides stay with each start day. Recurring changes and scenarios use calendar months.",TextWrapping=TextWrapping.Wrap});
        Func<int> anchor=()=>mode.SelectedIndex==0?1:days.SelectedIndex+2;
        Action update=()=>{
            form.ShowField(days,mode.SelectedIndex==1);
            range.Text=BudgetSpan(ForStartMonth(month,anchor()));
        };
        update();
        mode.SelectionChanged+=(s,e)=>Safe(update);
        days.SelectionChanged+=(s,e)=>Safe(update);
        int expected=budgetDay;
        form.Finish("Save basis",()=>{
            int day=anchor();
            AccountAction(0,"set_budget_basis","anchor_day",day,"expected_day",expected,"approve",true);
            return ()=>Safe(()=>{
                budgetDay=day;
                HideInspector();
                tabs.SelectedIndex=0;
                RefreshBudget();
                if(!inAnnual)monthButton.Focus();
            });
        });
        Present(form);
    }
}
}
