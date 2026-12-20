using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    string reportThrough,reportFile;
    static string ReportSpan(DateTime first,DateTime last){
        if(first==last)return first.ToString("d MMM yyyy");
        if(first.Year==last.Year&&first.Month==last.Month){
            if(first.Day==1&&last.Day==DateTime.DaysInMonth(first.Year,first.Month))return first.ToString("MMMM yyyy");
            return first.Day+"–"+last.ToString("d MMM yyyy");
        }
        return first.ToString(first.Year==last.Year?"d MMM":"d MMM yyyy")+" – "+last.ToString("d MMM yyyy");
    }
    readonly WorkspaceTabs reportSections=new WorkspaceTabs();
    class BalanceLine{
        public long Id;public decimal? Worth{get;set;}public string Basis{get;set;}
        public decimal? Limit{get;set;} public decimal? Undrawn{get;set;}
        public string Account{get;set;} public string Type{get;set;} public decimal Balance{get;set;}
    }
    DataGrid worthGrid;TextBlock reportTotals=new TextBlock();
    UIElement Reports(){
        reportSections.Template=(ControlTemplate)FindResource("WorkspacePages");
        reportSections.Items.Add(new TabItem{Header="Spending by category",Content=SpendingSection()});
        var balances=new DockPanel{Margin=new Thickness(6)};
        var bar=new DockPanel();
        var commands=DesktopChrome.Bar(false);DockPanel.SetDock(commands,Dock.Top);balances.Children.Add(commands);
        commands.Children.Add(DesktopChrome.Tool(Btn("Balance _date...",BalanceDateForm),DesktopChrome.Calendar));
        commands.Children.Add(DesktopChrome.Tool(Btn("Net _worth over time",()=>OpenWorthHistory(reportThrough??spendThrough)),DesktopChrome.Chart));
        commands.Children.Add(DesktopChrome.Tool(Btn("Account _values...",OpenAccountValues),DesktopChrome.History,"View or record a dated investment or savings value"));
        reportTotals.Margin=new Thickness(4,6,4,6);reportTotals.TextWrapping=TextWrapping.Wrap;bar.Children.Add(reportTotals);DockPanel.SetDock(bar,Dock.Top);balances.Children.Add(bar);
        worthGrid=GridBase();worthGrid.AutoGenerateColumns=false;ApplyLedgerSurface(worthGrid);
        worthGrid.HeadersVisibility=DataGridHeadersVisibility.Column;worthGrid.EnableColumnVirtualization=false;
        AddColumn(worthGrid,"Account","Account",198,false);AddColumn(worthGrid,"Type","Type",125,false);
        AddColumn(worthGrid,"Posted balance","Balance",130,true);AddColumn(worthGrid,"In net worth","Worth",124,true);
        AddColumn(worthGrid,"Value basis","Basis",181,false);
        AddColumn(worthGrid,"Credit limit","Limit",105,true);AddColumn(worthGrid,"Undrawn credit","Undrawn",118,true);
        worthGrid.SizeChanged+=(s,e)=>FitBalanceAccount();
        worthGrid.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter&&CanOpenValueRow()){e.Handled=true;Safe(OpenAccountValues);}};
        worthGrid.MouseDoubleClick+=(s,e)=>{if(CanOpenValueRow()&&ItemsControl.ContainerFromElement(worthGrid,e.OriginalSource as DependencyObject) is DataGridRow)Safe(OpenAccountValues);};
        balances.Children.Add(worthGrid);reportSections.Items.Add(new TabItem{Header="Account balances",Content=balances});
        reportSections.Items.Add(new TabItem{Header="Forecast vs Actual",Content=ForecastReportSection()});
        reportSections.Items.Add(new TabItem{Header="Income and spending",Content=ActivitySection()});
        reportSections.Items.Add(new TabItem{Header="Net worth over time",Content=WorthHistorySection()});
        reportSections.SelectionChanged+=(s,e)=>{if(e.OriginalSource==reportSections&&tabs.SelectedIndex==3)Safe(RefreshReport);};
        return ReportWorkspace();
    }
    void InitialiseReportFile(){
        if(reportFile!=Core.Db){
            activity=null;
            ResetWorthHistory();
            reportFile=Core.Db;reportThrough=null;spendAccount=0;spendCategory=null;
            comparisonAccountId=0;ClearComparison();
            var first=MonthDate(budgetMonth.Text);spendFrom=first.ToString("yyyy-MM-dd");spendThrough=first.AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd");
        }
    }
    void RefreshReport(){
        if(reportFile!=Core.Db&&reportSections.SelectedIndex==AnalysisIndex){
            analysisHost.Content=null;analysisPage=null;OpenReportCentre();return;
        }
        InitialiseReportFile();
        UpdateReportTitle();
        if(reportSections.SelectedIndex==CentreIndex){BuildReportCentre();return;}
        if(reportSections.SelectedIndex==AnalysisIndex){analysisHost.Content=null;analysisHost.Content=analysisPage();return;}
        if(reportSections.SelectedIndex==4){RefreshWorthHistory();return;}
        if(reportSections.SelectedIndex==3){RefreshActivity();return;}
        if(reportSections.SelectedIndex==2){RefreshForecastReport();return;}
        if(reportSections.SelectedIndex!=1){RefreshSpending();return;}
        string end=reportThrough??spendThrough;
        var data=Core.Dict(AccountAction(0,"household_report","month",end.Substring(0,7)+"-01","through",end)["report"]);
        BindValues(data);
        reportTotals.Text="Net worth "+WorthLabel(data)+"    ·    "+OverviewDate((string)data["through"],"d MMM yyyy")+
            "    ·    Posted balances "+Core.Money(data["recorded"])+(Core.Num(data["transit"])==0?"":"    ·    Linked transfers in transit "+Core.Money(data["transit"]))+
            "\nMonth to date    ·    Income "+Core.Money(data["received"])+"    ·    Spending "+Core.Money(data["spent"])+"    ·    Net "+Core.Money(data["net"]);
    }
    void OpenSpendingReport(){
        OpenReportSection(0);
    }
    void BalanceDateForm(){
        var f=new EntryForm("Account balances on date","Shows posted balances, dated account values and linked transfers in transit.");
        var date=new DateInput{Name="BalanceDate",Text=reportThrough??asOf.Text};f.Field("_Through ("+Core.Formats.Hint+")",date);
        f.Finish("Show balances",()=>{string end=InputDate(date);return ()=>{tabs.SelectedIndex=3;reportThrough=end;reportSections.SelectedIndex=1;RefreshReport();};});Present(f);
    }
    void EditCreditLimit(){
        RequireAccount();var acct=Selected;
        if(acct.Type!="Revolving credit"&&acct.Type!="Credit card")throw new Exception("Select a revolving credit or credit card account in Banking.");
        var f=new EntryForm("Credit limit",acct.Name+"   |   Statement limit in "+Core.Unit);
        var date=new DateInput{Name="LimitDate",Text=asOf.Text};var amount=new TextBox{Name="CreditLimit"};
        f.Field("_Effective date ("+Core.Formats.Hint+")",date);f.Field("_Limit ("+Core.Unit+")",amount);
        f.Finish("Save limit",()=>{string end=InputDate(date);decimal n=InputAmount(amount,true);Core.Call(Core.Req("set_credit_limit","id",acct.Id,"date",end,"amount",n.ToString("0.00",CultureInfo.InvariantCulture)));return ()=>{if(tabs.SelectedIndex==3)RefreshReport();};});Present(f);
    }
    void Shortcut(string name,Key key,Action action,ModifierKeys modifiers=ModifierKeys.Control){
        var command=new RoutedUICommand(name,name,typeof(MainWindow));
        CommandBindings.Add(new CommandBinding(command,(s,e)=>Safe(action),(s,e)=>e.CanExecute=true));
        InputBindings.Add(new KeyBinding(command,key,modifiers));
    }
    void InstallShortcuts(){
        Shortcut("Refresh",Key.F5,RefreshWorkspace,ModifierKeys.None);
        Shortcut("Find",Key.F,FindTransactions);
        Shortcut("RegisterFilters",Key.F,RegisterFilters,ModifierKeys.Control|ModifierKeys.Shift);
        Shortcut("Reports",Key.R,OpenReportCentre);
        Shortcut("SearchMoneywork",Key.K,SearchMoneywork);
        Shortcut("FullScreen",Key.F11,ToggleFullScreen,ModifierKeys.None);
        Shortcut("Categorise",Key.K,()=>{tabs.SelectedIndex=1;Categorise();},ModifierKeys.Control|ModifierKeys.Shift);
        Shortcut("Budget",Key.B,()=>tabs.SelectedIndex=0);
        Shortcut("NewTransaction",Key.N,NewEntry);
        Shortcut("OpenFile",Key.O,()=>OpenFile(false,false));
    }
    void ExerciseReport(string folder){
        var binding=InputBindings.OfType<KeyBinding>().Single(b=>b.Key==Key.R && b.Modifiers==ModifierKeys.Control);
        ((RoutedUICommand)binding.Command).Execute(null,this);
        if(tabs.SelectedIndex!=3)throw new Exception("Report shortcut did not select report.");
        SetReportScope("2027-01-01","2027-01-31",null,null);
        spendGrid.SelectedItem=spendGrid.Items.Cast<SpendLine>().Single(x=>x.Category=="Household / Groceries");
        OpenReportTarget();Field(openEntry,"TargetAmount").Text="30.00";Click(openEntry,"Save target");
        OpenSpendingReport();var row=spendGrid.Items.Cast<SpendLine>().Single(x=>x.Category=="Household / Groceries");
        Check(row.Remaining==5m&&row.Spent==25m,"Report differs from edited baseline or posted spending.");
        reportSections.SelectedIndex=1;Check(reportTotals.Text.Contains(Core.Symbol+"6,375.00"),"Household net worth differs.");
        reportSections.SelectedIndex=0;
        RenderTo(System.IO.Path.Combine(folder,"10-budget.png"));
        tabs.SelectedIndex=1;
        RenderElement((FrameworkElement)Content,System.IO.Path.Combine(folder,"11-register-125.png"),1090,650,120);
        RenderElement((FrameworkElement)Content,System.IO.Path.Combine(folder,"12-register-150.png"),1000,650,144);
    }
 }
}
