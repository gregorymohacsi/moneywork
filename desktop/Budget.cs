using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Moneywork {
 partial class MainWindow {
    class BudgetCategory : CategoryGridRow{
        public Dictionary<string,object> Layers;public string Source{get;set;}
        public bool InPlan,Observed;
        public bool IncomeFlag{get{return Flow=="Income";}}
        public string CategoryHint{get{return Name+" · "+Flow+" · "+TargetBasis;}}
        // Only compare posted activity to a real, positive target. Forecast
        // commitments belong in the two forecast columns.
        public bool ShowUsage{get{return Observed&&DisplayTarget>0&&Actual>=0;}}
        decimal Percentage{get{return ShowUsage?Actual*100m/Planned:0m;}}
        public double Usage{get{return (double)Math.Min(100m,Percentage);}}
        public bool OverBudget{get{return Observed&&Flow=="Expense"&&DisplayTarget.HasValue&&Actual>Planned;}}
        public string UsageLabel{get{
            if(!DisplayTarget.HasValue)return "No plan";
            if(!Observed)return "—";
            if(Actual<0)return Flow=="Expense"?"Net credit":"Net outflow";
            if(OverBudget)return "Over budget";
            if(Actual>Planned)return "Above plan";
            if(Planned==0)return "$0 planned";
            decimal pct=Percentage;
            string label=pct>0&&pct<1?"<1":pct>99&&pct<100?">99":pct.ToString("0",CultureInfo.InvariantCulture);
            return label+(Flow=="Income"?"% received":"% spent");
        }}
        public string UsageHint{get{
            if(!Observed)return "No recorded actuals for this period.";
            return Name+"   ·   Recorded "+Core.Money(Actual*100m)+(DisplayTarget.HasValue?"   ·   Planned "+PlanLabel:"   ·   No budget set");
        }}
        public decimal? DisplayActual{get{return Observed?(decimal?)Actual:null;}}
        public string TargetBasis{get{return Cycle&&Source=="this_month"?"This cycle":Cycle&&Source=="monthly_default"?"Shared default":InPlan&&Source=="monthly_default"?"Baseline default":InPlan&&Source=="this_month"?"Baseline month":Basis(Source);}}
        public decimal? DisplayTarget{get{return Source=="unset"?(decimal?)null:Planned;}}
        public string PlanLabel{get{return DisplayTarget.HasValue?Core.Money(Planned*100m):"Set amount";}}
        public string EditLabel{get{return "Edit "+Flow.ToLowerInvariant()+" budget for "+Name+" · "+PlanLabel+" · "+TargetBasis+" (F2)";}}
        public decimal? DisplayRemaining{get{return !Observed||Source=="unset"?(decimal?)null:Remaining;}}
        public decimal? DisplayAvailable{get{return Source=="unset"?(decimal?)null:Available;}}
        public bool Cycle{get;set;}public bool Overridden{get;set;}public string Name{get;set;}public string Flow{get;set;}public decimal Planned{get;set;}public decimal Actual{get;set;}
        public decimal Available{get{return Planned-Projected;}}public decimal Remaining{get;set;}public decimal Baseline{get;set;}public decimal Projected{get;set;}
    }
    readonly WrapPanel categoryCommands=new WrapPanel();
    bool allBudgetColumns;
    readonly TextBox findBudget=new TextBox{Name="FindBudget"};
    readonly TextBlock noBudgetMatch=new TextBlock{Text="No match",Visibility=Visibility.Collapsed,Foreground=Appearance.Get("Warning"),VerticalAlignment=VerticalAlignment.Center};
    TextBox budgetMonth=new TextBox{Width=72},asOf=new TextBox{Width=93},cashBuffer=new TextBox{Width=75,Text="500.00"};
    ComboBox budgetVariant=new ComboBox{MinWidth=135,DisplayMemberPath="Name"};
    readonly StackPanel emptyBudget=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(12,34,12,6),VerticalAlignment=VerticalAlignment.Top};
    readonly TextBlock emptyMessage=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Appearance.Get("Muted"),Margin=new Thickness(2,0,0,4)};
    TreeView categoryTree=new TreeView();DataGrid categoriesGrid;TextBlock budgetWarnings=new TextBlock();
    List<BudgetCategory> categoryRows=new List<BudgetCategory>();bool syncingBudget;string branch="";CheckBox budgetCalendar=new CheckBox{Content="Use budget actuals",Margin=new Thickness(5)};
    Dictionary<string,object> BudgetData(Dictionary<string,object> detail=null,bool calendar=false){
        return Core.Dict(Assistant("budget_plan_view","anchor_day",calendar?1:budgetDay,"include_history_revision",true,"month",BudgetFirst(),"plan_id",!calendar&&FixedBudget?0:PlanId(),"as_of",asOf.Text,"buffer",cashBuffer.Text,"scenario_id",CurrentVariant==null?0:CurrentVariant.Id,"detail",detail)["workspace"]);
    }
    string BudgetFirst(){return DateTime.ParseExact(budgetMonth.Text,"yyyy-MM",CultureInfo.InvariantCulture).ToString("yyyy-MM-dd");}
    void BudgetShift(int amount){GoToBudgetMonth(MonthDate(budgetMonth.Text).AddMonths(amount));}
    void BudgetCalendarOpen(){RequireAccount();budgetCalendar.IsChecked=true;tabs.SelectedIndex=2;RefreshForecast();}
    UIElement Budget(){
        budgetMonth.Text=demo?"2027-01":AkahuReader.Today.ToString("yyyy-MM");asOf.Text=demo?"2027-01-05":AkahuReader.Today.ToString("yyyy-MM-dd");
        var root=new DockPanel{Margin=new Thickness(5)};
        var strip=BudgetStrip();DockPanel.SetDock(strip,Dock.Top);root.Children.Add(strip);
        var summary=BudgetSummary();DockPanel.SetDock(summary,Dock.Top);root.Children.Add(summary);
        budgetVariant.SelectionChanged+=(s,e)=>{if(!syncingBudget && budgetVariant.SelectedItem!=null){variants.SelectedItem=budgetVariant.SelectedItem;Safe(RefreshBudget);}};
        var foot=new DockPanel{Margin=new Thickness(1,4,1,0)};
        DockPanel.SetDock(foot,Dock.Bottom);root.Children.Add(foot);
        dataStatus=ContextButton("BudgetDataStatus","Data status and household totals",()=>ShowInspector("Data status"));
        DesktopChrome.Tool(dataStatus,DesktopChrome.Info);DockPanel.SetDock(dataStatus,Dock.Right);foot.Children.Add(dataStatus);
        var statusLine=new WrapPanel();foot.Children.Add(statusLine);
        statusLine.Children.Add(paydaySignal);
        reviewCount.TextWrapping=TextWrapping.Wrap;
        reviewLink=ContextButton("ReviewBudget","Open budget review",()=>ShowInspector("Review"));
        reviewLink.Content=reviewCount;reviewLink.Foreground=Appearance.Get("Accent");
        statusLine.Children.Add(reviewLink);
        var body=new Grid();body.RowDefinitions.Add(new RowDefinition());body.RowDefinitions.Add(inspectorDivider);body.RowDefinitions.Add(inspectorRow);
        root.Children.Add(body);
        var handle=new GridSplitter{Height=5,HorizontalAlignment=HorizontalAlignment.Stretch,ResizeDirection=GridResizeDirection.Rows,ResizeBehavior=GridResizeBehavior.PreviousAndNext};
        Grid.SetRow(handle,1);body.Children.Add(handle);Grid.SetRow(inspectorHost,2);body.Children.Add(inspectorHost);
        var split=new Grid();split.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(158),MinWidth=100});split.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(5)});split.ColumnDefinitions.Add(new ColumnDefinition());
        budgetGroups=split;
        split.Children.Add(categoryTree);var splitter=new GridSplitter{Width=5,HorizontalAlignment=HorizontalAlignment.Stretch};Grid.SetColumn(splitter,1);split.Children.Add(splitter);
        ToggleBudgetTree();
        var categories=new DockPanel();Grid.SetColumn(categories,2);split.Children.Add(categories);body.Children.Add(split);
        var tools=new StackPanel{Margin=new Thickness(0,0,0,2)};
        tools.Children.Add(categoryCommands);
        DockPanel.SetDock(tools,Dock.Top);categories.Children.Add(tools);
        categoryCommands.Children.Add(DesktopChrome.Tool(Btn("Add to budget...",SetSelectedTarget),DesktopChrome.Add,"Choose or type a category and enter its amount"));
        categoryCommands.Children.Add(DesktopChrome.Tool(Btn("Categories",ManageCategories),DesktopChrome.Settings,"Create, rename or move categories without setting a target"));
        categoryCommands.Children.Add(DesktopChrome.Tool(Btn("Working budget",WorkingBudget),DesktopChrome.Chart,"Grouped totals and share of planned income"));
        Button columns=null;
        columns=DesktopChrome.Tool(Btn("More columns",()=>{
            allBudgetColumns=!allBudgetColumns;

            columns.Content=allBudgetColumns?"Fewer columns":"More columns";
            columns.ToolTip=allBudgetColumns?"Hide the flow and target basis columns":"Show the flow and target basis columns";
            System.Windows.Automation.AutomationProperties.SetHelpText(columns,(string)columns.ToolTip);
            BalanceBudgetColumns();
        }),"\uE8FD","Show the flow and target basis columns");
        columns.Name="BudgetColumns";categoryCommands.Children.Add(columns);
        categoryCommands.Children.Add(DesktopChrome.FindBox(findBudget,"Find category",167));
        categoryCommands.Children.Add(noBudgetMatch);
        findBudget.ToolTip="Enter finds the next match. Shift+Enter goes back. F2 edits the selected amount.";
        findBudget.TextChanged+=(s,e)=>FindBudgetCategory(0);
        findBudget.PreviewKeyDown+=(s,e)=>{
            if(e.Key==System.Windows.Input.Key.F2&&categoriesGrid.SelectedItem!=null&&findBudget.Text.Trim().Length>0&&
                ((BudgetCategory)categoriesGrid.SelectedItem).Name.IndexOf(findBudget.Text.Trim(),StringComparison.CurrentCultureIgnoreCase)>=0){
                e.Handled=true;Safe(()=>EditTarget(false));
            }
            if(e.Key==System.Windows.Input.Key.Escape){findBudget.Clear();categoriesGrid.Focus();e.Handled=true;}
            if(e.Key==System.Windows.Input.Key.Enter){
                FindBudgetCategory((System.Windows.Input.Keyboard.Modifiers&System.Windows.Input.ModifierKeys.Shift)!=0?-1:1);
                e.Handled=true;
            }
        };
        groupSummary.Margin=new Thickness(6,4,4,5);groupSummary.TextWrapping=TextWrapping.Wrap;tools.Children.Add(groupSummary);
        categoriesGrid=GridBase();ApplyLedgerSurface(categoriesGrid);categoriesGrid.HeadersVisibility=DataGridHeadersVisibility.Column;categoriesGrid.AutoGenerateColumns=false;
        var table=new Grid();table.Children.Add(categoriesGrid);BuildEmptyBudget();table.Children.Add(emptyBudget);categories.Children.Add(table);
        categoriesGrid.Columns.Add(new DataGridTemplateColumn{Header="Category",CellTemplate=(DataTemplate)FindResource("MWBudgetCategory"),
            SortMemberPath="Name",ClipboardContentBinding=new System.Windows.Data.Binding("Name")});
        AddColumn(categoriesGrid,"Flow","Flow",70,false);
        categoriesGrid.Columns.Add(new DataGridTemplateColumn{Header="Plan",CellTemplate=(DataTemplate)FindResource("MWPlanAmount"),
            HeaderStyle=DesktopType.Role("MWNumberHeader"),SortMemberPath="DisplayTarget",ClipboardContentBinding=new System.Windows.Data.Binding("DisplayTarget")});
        foreach(var col in new[]{new[]{"Actual","DisplayActual"},new[]{"Remaining","DisplayRemaining"},new[]{"Forecast","Baseline"},new[]{"Scenario","Projected"},new[]{"After forecast","DisplayAvailable"}})AddColumn(categoriesGrid,col[0],col[1],93,true);
        AddColumn(categoriesGrid,"Target basis","TargetBasis",105,false);categoriesGrid.Columns[8].DisplayIndex=5;
        // WPF auto widths grow to fit content. Set minimums once so the
        // largest previous window cannot pin the grid at desktop width.
        int[] minimum={195,60,102,74,80,74,76,93,100};
        for(int i=0;i<minimum.Length;i++){
            categoriesGrid.Columns[i].MinWidth=minimum[i];
            categoriesGrid.Columns[i].Width=DataGridLength.Auto;
        }
        categoriesGrid.Columns.Add(new DataGridTemplateColumn{Header="Actual / plan",MinWidth=130,Width=new DataGridLength(1,DataGridLengthUnitType.Star),CellTemplate=(DataTemplate)FindResource("BudgetUse")});
        categoriesGrid.FrozenColumnCount=1;InstallCategoryLayout(categoriesGrid);
        categoriesGrid.SizeChanged+=(s,e)=>BalanceBudgetColumns();

        categoriesGrid.SelectionChanged+=(s,e)=>UpdateCategoryDetail();
        categoryTree.SelectedItemChanged+=(s,e)=>{if(syncingBudget)return;var node=e.NewValue as TreeViewItem;branch=node==null?"":(string)node.Tag;FilterBudget();};
        InstallGroupCommands();InstallCategoryCommands();
        return BudgetSurfaces(root);
    }
    Grid budgetGroups;
    void ToggleBudgetTree(){
        bool visible=categoryTree.Visibility!=Visibility.Visible;
        categoryTree.Visibility=budgetGroups.Children[1].Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        budgetGroups.ColumnDefinitions[0].MinWidth=visible?100:0;
        budgetGroups.ColumnDefinitions[0].Width=new GridLength(visible?158:0);
        budgetGroups.ColumnDefinitions[1].Width=new GridLength(visible?5:0);
        if(!visible&&branch!=""){branch="";FilterBudget();}
    }
    void FilterBudget(){
        var shown=categoryRows.Where(x=>branch.Length==0||String.Equals(x.Name,branch,StringComparison.OrdinalIgnoreCase)||
            x.Name.StartsWith(branch+" / ",StringComparison.OrdinalIgnoreCase)).ToList();
        LayoutBudget(shown);
        findBudget.Clear();
        categoryCommands.Visibility=shown.Count==0?Visibility.Collapsed:Visibility.Visible;
        emptyBudget.Visibility=shown.Count==0?Visibility.Visible:Visibility.Collapsed;
        emptyMessage.Text=branch.Length==0?"No activity or targets in this period.":branch+" has no activity or targets in this period.";
        UpdateGroupSummary();
    }
    static IEnumerable<TreeViewItem> TreeItems(ItemsControl parent){foreach(var item in parent.Items.OfType<TreeViewItem>()){yield return item;foreach(var child in TreeItems(item))yield return child;}}
    void CategoryTree(){
        var expanded=new HashSet<string>(TreeItems(categoryTree).Where(n=>n.IsExpanded).Select(n=>(string)n.Tag),StringComparer.OrdinalIgnoreCase);
        categoryTree.Items.Clear();var all=new TreeViewItem{Header="All categories",Tag="",IsExpanded=true};categoryTree.Items.Add(all);
        var nodes=new Dictionary<string,TreeViewItem>(StringComparer.OrdinalIgnoreCase);nodes[""]=all;
        foreach(string path in categoryRows.Select(x=>x.Name).Concat(groups.Keys).Concat(Categories).Distinct().OrderBy(x=>x)){
            string key="";var parent=all;
            foreach(var part in path.Split(new[]{" / "},StringSplitOptions.None)){
                key=key.Length==0?part:key+" / "+part;TreeViewItem node;
                if(!nodes.TryGetValue(key,out node)){node=new TreeViewItem{Header=GroupHeader(key,part),Tag=key,IsExpanded=expanded.Contains(key)};nodes[key]=node;parent.Items.Add(node);}parent=node;
            }
        }
        if(!nodes.ContainsKey(branch))branch="";nodes[branch].IsSelected=true;
        for(var parent=nodes[branch].Parent as TreeViewItem;parent!=null;parent=parent.Parent as TreeViewItem)parent.IsExpanded=true;
    }
    void RememberBudget(){
        RequireAccount();RefreshBudget();Core.Call(Core.Req("remember_budget","id",Selected.Id,"month",BudgetFirst(),"as_of",asOf.Text,"buffer",ParseCents(cashBuffer.Text),"scenario_id",CurrentVariant==null?0:CurrentVariant.Id));
    }
    void RestoreBudget(){
        var obj=Core.Call(Core.Req("budget_view"));if(obj==null)return;var d=Core.Dict(obj);
        var acct=accounts.FirstOrDefault(x=>x.Id==Core.Num(d["account"]));if(acct==null)return;
        budgetMonth.Text=((string)d["month"]).Substring(0,7);asOf.Text=(string)d["as_of"];cashBuffer.Text=AmountText(Core.Num(d["buffer"]));list.SelectedItem=acct;
        LoadVariants(Core.Num(d["scenario_id"]));RefreshForecast();RefreshBudget();
    }
    Dictionary<string,object> workingTotals;
    // Find moves the selection only. Household totals and Save & next still use the full view.
    void FindBudgetCategory(int direction){
        var query=findBudget.Text.Trim();
        noBudgetMatch.Visibility=Visibility.Collapsed;
        if(query.Length==0||categoriesGrid==null)return;
        int n=categoriesGrid.Items.Count;
        int start=categoriesGrid.SelectedIndex;
        if(start<0||direction==0)start=direction<0?n-1:0;
        else start+=direction;
        for(int i=0;i<n;i++){
            int index=(start+(direction<0?-i:i)+n)%n;
            var row=categoriesGrid.Items[index] as BudgetCategory;
            if(row==null||row.Name.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)<0)continue;
            categoriesGrid.SelectedItem=row;
            categoriesGrid.CurrentCell=new DataGridCellInfo(row,categoriesGrid.Columns[2]);
            categoriesGrid.ScrollIntoView(row,categoriesGrid.Columns[2]);return;
        }
        noBudgetMatch.Visibility=Visibility.Visible;
    }
    void BalanceBudgetColumns(){
        if(categoriesGrid==null||categoriesGrid.Columns.Count<10||categoriesGrid.ActualWidth<1)return;
        var cols=categoriesGrid.Columns;
        cols[8].Visibility=cols[1].Visibility=allBudgetColumns?Visibility.Visible:Visibility.Collapsed;
        if(cols[0].Width.IsAuto)cols[0].Width=new DataGridLength(1.45,DataGridLengthUnitType.Star);
        cols[0].MaxWidth=400;
        // Leave room for the scrollbar as the scenario column appears. The
        // meter can contract before any amounts have to scroll out of view.
        double fixedWidth=cols.Take(9).Where(c=>c.Visibility==Visibility.Visible).Sum(c=>c.MinWidth);
        double room=categoriesGrid.ActualWidth-fixedWidth-SystemParameters.VerticalScrollBarWidth-4;
        cols[9].MinWidth=Math.Max(110,Math.Min(146,room));
    }
    void RefreshBudget(){
        if(categoriesGrid==null||syncingBudget)return;
        if(inAnnual&&Selected!=null){RefreshAnnual(SelectedMonth.Date,SelectedLine);return;}
        if(inAnnual)LeaveAnnual();
        syncingBudget=true;
        try{
            if(Selected!=null)ReadMonthPlans();UpdateStrip();budgetVariant.ItemsSource=variants.ItemsSource;budgetVariant.SelectedItem=CurrentVariant;
            if(Selected==null){categoryRows.Clear();categoryCommands.Visibility=emptyBudget.Visibility=Visibility.Collapsed;groups.Clear();groupSummary.Text="";categoriesGrid.ItemsSource=null;categoryTree.Items.Clear();ClearBudgetSummary();budgetWarnings.Text="";reviewCount.Text="";paydaySignal.Text="";HideInspector();return;}
            var keep=categoriesGrid.SelectedItem as BudgetCategory;
            var data=BudgetData();LabelBudgetPeriod(data);
            workingTotals=Core.Dict(data["totals"]);
            targetRevision=Core.Num(data["history_revision"]);
            monthlyCoverage=(string)data["actual_status"];
            var allocation=Core.Dict(data["allocation"]);ReadAllocation(allocation);
            categoryRows=Core.Arr(data["rows"]).Select(Core.Dict).Select(d=>new BudgetCategory{Observed=ObservedMonth,InPlan=WorkingPlan!=null,Cycle=FixedBudget,Source=(string)d["target_source"],Layers=Core.Dict(d["target_layers"]),Overridden=Equals(d["target_source"],"scenario"),Name=(string)d["category"],Flow=(string)d["flow"],Planned=Core.Num(d["planned"])/100m,Actual=Core.Num(d["actual"])/100m,Remaining=Core.Num(d["remaining"])/100m,Baseline=Core.Num(d["baseline"])/100m,Projected=Core.Num(d["projected"])/100m}).ToList();
            CategoryTree();FilterBudget();
            if(keep!=null)categoriesGrid.SelectedItem=categoriesGrid.Items.Cast<BudgetCategory>().FirstOrDefault(x=>x.Name==keep.Name&&x.Flow==keep.Flow);
            bool comparing=CurrentVariant!=null && CurrentVariant.Id!=0;
            categoriesGrid.Columns[6].Visibility=comparing?Visibility.Visible:Visibility.Collapsed;BalanceBudgetColumns();
            var expenses=categoryRows.Where(x=>x.Flow=="Expense");
            Func<decimal,string> money=n=>n.ToString("C2",CultureInfo.GetCultureInfo("en-NZ"));
            var sc=Core.Dict(data["scenario_summary"]);
            var status=ShowBudgetSummary(data,allocation,comparing);
            var alerts=new List<string>();if(Core.Num(data["unreviewed"])>0||Core.Num(data["unclassified"])>0)alerts.Add("Banking    ·    "+data["unreviewed"]+" imported pending review    ·    "+data["unclassified"]+" uncategorised");
            var over=expenses.Where(x=>x.Source!="unset"&&(x.Actual>x.Planned||x.Projected>x.Planned)).OrderByDescending(x=>x.Projected-x.Planned).FirstOrDefault();if(over!=null)alerts.Add(over.Name+"    ·    "+(over.Projected>over.Planned?"Forecast "+money(over.Projected-over.Planned):"Actual "+money(over.Actual-over.Planned))+" over plan.");
            if(status.Length>0)alerts.Insert(0,status+" — check Data status.");
            if(Core.Num(data["unchecked_due"])>0)alerts.Add("Review "+data["unchecked_due"]+" outflows due in the last 31 days.");
            if(sc["below_buffer"]!=null)alerts.Add("Check bills before the buffer breach on "+sc["below_buffer"]+".");
            if(data["statement_end"]==null||String.CompareOrdinal((string)data["statement_end"],(string)data["as_of"])<0)alerts.Add("Reconcile the cash account through "+data["as_of"]+".");
            if(Core.Num(data["later_entries"])>0)alerts.Add("Advance the cutoff to include "+data["later_entries"]+" later register entries; forecast assumptions apply after the cutoff.");
            budgetWarnings.Text=String.Join(Environment.NewLine,alerts);
            reviewCount.Text=alerts.Count==0?"No review items":"Review ("+alerts.Count+")"+(status.Length==0?"   ›   "+alerts[0]:"");
            if(alerts.Count>0&&status.Length==0&&alerts[0].StartsWith("Banking"))
                reviewCount.Text="Review ("+alerts.Count+")    ·    "+data["unreviewed"]+" pending    ·    "+data["unclassified"]+" uncategorised";
            reviewLink.ToolTip=alerts.Count==0?"No current budget alerts":budgetWarnings.Text;
            System.Windows.Automation.AutomationProperties.SetName(reviewLink,reviewCount.Text);
            var cashCutoff=(string)data["as_of"];
            if(FixedBudget){
                string calendarEnd=MonthDate(budgetMonth.Text).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                if(String.CompareOrdinal(cashCutoff,calendarEnd)>0)cashCutoff=calendarEnd;
            }
            RefreshPaydaySignal(cashCutoff);RefreshBar();
            if(inspectorMode=="Review"||inspectorMode=="Payday"||inspectorMode=="Data status")RenderInspector();
            if(inspectorMode=="Postings")HideInspector();
        }finally{syncingBudget=false;}
    }
 }
}
