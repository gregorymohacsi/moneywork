using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    Window checkReport;
    sealed class ExpenseCheck {
        public Dictionary<string,object> Data;
        public string Name{get{return (string)Data["category"];}}
        public string Finding{get{
            switch((string)Data["state"]){
                case "recurring_gap":return "Recurring · no target";
                case "explicit_zero":return "Zero target";
                case "over_target":return "Over target";
                case "over_forecast":return "Forecast over target";
                case "group_cap":return "Group cap";
                case "no_target":return "No target";
                default:return "Planned";
            }
        }}
        decimal? Value(string field){return Data[field]==null?(decimal?)null:Core.Num(Data[field])/100m;}
        public decimal? Plan{get{return Value("target");}}
        public decimal? Actual{get{return Value("actual");}}
        public decimal? Projected{get{return Value("projected");}}
        public decimal? Suggested{get{return Value("suggestion");}}
        public string Frequency{get;set;}
    }
    void OpenBudgetCheck(){
        RequireAccount();
        string month=BudgetFirst();long plan=FixedBudget?0:PlanId();
        var report=Core.Dict(AccountAction(0,"budget_check","month",month,"as_of",asOf.Text,
            "forecast_account_id",Selected.Id,"anchor_day",budgetDay,"plan_id",plan,
            "scenario_id",CurrentVariant==null?0:CurrentVariant.Id)["check"]);
        var w=new Window{Title="Budget check",Width=922,Height=532,MinWidth=745,MinHeight=435,
            Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        DesktopType.WindowText(w);if(IsLoaded)w.Owner=this;
        var body=new DockPanel();w.Content=new Border{Child=body,Padding=new Thickness(10),Background=Appearance.Get("Chrome")};
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);body.Children.Add(top);
        var bar=DesktopChrome.Bar();var period=BudgetSpan(Core.Dict(report["period"]));
        var label=DesktopChrome.Section("Household expenses     ·     "+period+"     ·     "+(WorkingPlan==null?"Baseline":WorkingPlan.Name)+"     ·     "+Core.Unit);
        label.TextWrapping=TextWrapping.Wrap;bar.Children.Add(label);top.Children.Add(bar);
        string status;
        switch((string)report["actual_status"]){
            case "future":status="Future period";break;
            case "missing":status="No actuals coverage";break;
            case "partial":status="Partial actuals";break;
            default:status="Actuals";break;
        }
        var comparable=Core.Num(report["comparable"]);
        var periods=Core.Arr(report["history"]).Select(Core.Dict).ToArray();
        var info=Label(status+" through "+report["as_of"]+"     ·     "+report["unreviewed"]+" to review this period     ·     "+
            comparable+" of "+periods.Length+" prior periods comparable"+(CurrentVariant!=null&&CurrentVariant.Id!=0?"     ·     Forecast: "+CurrentVariant.Name:""));
        info.Name="BudgetCheckCoverage";info.TextWrapping=TextWrapping.Wrap;
        info.ToolTip=String.Join("\n",periods.Select(x=>BudgetSpan(x)+"   ·   "+x["evidence"]));
        AutomationProperties.SetHelpText(info,(string)info.ToolTip);top.Children.Add(info);

        var footer=new DockPanel{Margin=new Thickness(0,6,0,0)};DockPanel.SetDock(footer,Dock.Bottom);body.Children.Add(footer);
        var close=Btn("Close",w.Close);close.IsCancel=true;DockPanel.SetDock(close,Dock.Right);footer.Children.Add(close);
        var layout=new Grid();body.Children.Add(layout);
        layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        var grid=GridBase();ApplyLedgerSurface(grid);grid.AutoGenerateColumns=false;grid.Name="CheckFindings";
        grid.HeadersVisibility=DataGridHeadersVisibility.Column;layout.Children.Add(grid);
        AutomationProperties.SetName(grid,"Budget check. Enter moves to posting evidence.");
        AddColumn(grid,"Category","Name",new DataGridLength(1,DataGridLengthUnitType.Star),false);
        grid.Columns[0].MinWidth=142;
        AddColumn(grid,"Review","Finding",147,false);
        foreach(var item in new[]{new[]{"Target","Plan"},new[]{"Posted","Actual"},new[]{"Forecast","Projected"},new[]{"Periods","Frequency"},new[]{"Suggestion","Suggested"}}){
            bool money=item[1]!="Frequency";
            AddColumn(grid,item[0],item[1],DataGridLength.Auto,money);
            grid.Columns.Last().MinWidth=money?88:66;
            if(!money)grid.Columns.Last().HeaderStyle=DesktopType.Role("MWNumberHeader");
            if(!money)((DataGridTextColumn)grid.Columns.Last()).ElementStyle=DesktopType.Role("MWCellMoney");
            if(money)((System.Windows.Data.Binding)((DataGridTextColumn)grid.Columns.Last()).Binding).TargetNullValue="—";
        }
        var hint=Label("");hint.TextWrapping=TextWrapping.Wrap;hint.Margin=new Thickness(4,7,3,5);
        Grid.SetRow(hint,1);layout.Children.Add(hint);
        DataGrid evidence=null;
        Action open=()=>{
            var r=evidence.SelectedItem as BudgetPosting;
            if(r==null)return;
            w.Close();RevealPosting(r.AccountId,r.Id);
        };
        evidence=PostingGrid("CheckEvidence",false,open);ApplyLedgerSurface(evidence);
        Grid.SetRow(evidence,2);layout.Children.Add(evidence);
        var registerButton=Btn("Open in _register",open);registerButton.IsEnabled=false;
        DockPanel.SetDock(registerButton,Dock.Right);footer.Children.Add(registerButton);
        evidence.SelectionChanged+=(s,e)=>registerButton.IsEnabled=evidence.SelectedItem!=null;
        var target=Btn("_Review target...",()=>{
            var row=grid.SelectedItem as ExpenseCheck;if(row==null)return;
            w.Close();tabs.SelectedIndex=0;
            if(inAnnual)ReturnMonthly();
            budgetMonth.Text=month.Substring(0,7);RefreshBudget();
            if((FixedBudget?0:PlanId())!=plan)throw new Exception("The plan changed. Reopen Budget check.");
            EditTarget(true,row.Name);
        });
        target.IsEnabled=false;DockPanel.SetDock(target,Dock.Right);footer.Children.Add(target);
        var note=Label("Suggested amounts average the comparable periods.");
        note.TextWrapping=TextWrapping.Wrap;footer.Children.Add(note);
        grid.SelectionChanged+=(s,e)=>{
            var row=grid.SelectedItem as ExpenseCheck;target.IsEnabled=row!=null;
            evidence.ItemsSource=null;if(row==null)return;
            var data=row.Data;
            var prior=Core.Arr(data["history"]).Select(Core.Dict).Select(x=>BudgetSpan(x)+"   "+Core.Money(x["spent"])).ToList();
            hint.Text=row.Name+"     ·     "+(prior.Count==0?"No prior spending in comparable periods":String.Join("      |      ",prior));
            if(data["parent_cap"]!=null)hint.Text+="     ·     Group cap: "+data["parent_cap"];
            evidence.ItemsSource=BudgetPosting.Read(data["postings"]);
            if(evidence.Items.Count!=0)evidence.SelectedIndex=0;
        };
        OpenRowOnActivate(grid,()=>{if(evidence.Items.Count!=0){evidence.Focus();evidence.SelectedIndex=0;evidence.ScrollIntoView(evidence.Items[0]);}});
        grid.ItemsSource=Core.Arr(report["rows"]).Select(Core.Dict).Select(d=>new ExpenseCheck{Data=d,
            Frequency=comparable==0?"—":d["occurrences"]+" / "+comparable}).ToList();
        if(grid.Items.Count>0)grid.SelectedIndex=0;
        else hint.Text="No classified expenses or targets for this period.";
        FocusManager.SetFocusedElement(w,grid);
        if(App.Smoke)checkReport=w;else w.ShowDialog();
    }
 }
}