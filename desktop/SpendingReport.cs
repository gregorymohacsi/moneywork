using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    class SpendLine : CategoryGridRow {
        public string Category{get;set;} public decimal Spent{get;set;} public decimal? Planned{get;set;} public decimal? Remaining{get;set;}
        public List<BudgetPosting> Postings;
        public string TargetNote{get;set;}
    }
    string spendFrom,spendThrough,spendCategory,spendMonth;
    long spendAccount;bool refreshingSpending;
    DataGrid spendGrid,spendEntries;ListBox spendBars;Button spendOpen,filtersForSpending;
    readonly TextBlock spendCaption=new TextBlock(),spendTitle=new TextBlock(),spendPlan=new TextBlock(),spendDetail=new TextBlock();
    readonly SpendingRing spendRing=new SpendingRing();
    readonly TextBlock[] flowLabels={new TextBlock(),new TextBlock(),new TextBlock()};
    readonly Border[] flowBars={new Border(),new Border(),new Border()};
    FrameworkElement ReportFlow(){
        var stack=new StackPanel{Margin=new Thickness(8,0,14,0),VerticalAlignment=VerticalAlignment.Center};
        var names=new[]{"Received","Spent","Net"};
        for(int i=0;i<3;i++){
            var line=new DockPanel{Margin=new Thickness(0,1,0,1)};
            line.Children.Add(new TextBlock{Text=names[i],Width=64,FontWeight=FontWeights.SemiBold});
            var label=flowLabels[i];label.MinWidth=86;label.TextAlignment=TextAlignment.Right;
            DockPanel.SetDock(label,Dock.Right);line.Children.Add(label);
            var track=new Border{Background=Appearance.Get("Header"),Width=94,Height=8,Child=flowBars[i]};
            flowBars[i].HorizontalAlignment=HorizontalAlignment.Left;
            line.Children.Add(track);stack.Children.Add(line);
        }
        stack.ToolTip="Posted amounts for these filters. Net is received less spent. Transfers are excluded.";
        return stack;
    }
    void BindFlow(Dictionary<string,object> report){
        var values=new[]{Core.Num(report["received"]),Core.Num(report["spent"]),Core.Num(report["net"])};
        long scale=Math.Max(1,Math.Max(values[0],values[1]));
        for(int i=0;i<3;i++){
            var bar=flowBars[i];var label=flowLabels[i];
            var ink=Appearance.Get(Appearance.ResultTone(values[i]));
            label.Text=i==2?Core.SignedMoney(values[i]):Core.Money(values[i]);
            if(i==2){label.Foreground=ink;label.FontWeight=FontWeights.Bold;}
            bar.Width=Math.Abs((double)values[i])/scale*94;
            bar.Background=i==2?ink:Appearance.Get(i==0?"SliceBlue":"ChartPlan");
        }
    }
    static decimal? ReportMoney(object value){return value==null?(decimal?)null:Core.Num(value)/100m;}
    static string ReportDollars(decimal amount){return amount.ToString("C2",Core.MoneyCulture);}
    UIElement SpendingSection(){
        var root=new DockPanel{Margin=new Thickness(3,4,3,6)};
        var head=DesktopChrome.Bar();
        var analyse=DesktopChrome.Tool(Btn("Group / compare...",()=>OpenActivity("Category","Expenses",false,spendCategory,true)),DesktopChrome.Chart,"Analyse this report by parent, payee, account or month");
        DockPanel.SetDock(analyse,Dock.Right);head.Children.Add(analyse);
        var filters=filtersForSpending=DesktopChrome.Tool(Btn("_Filters...",SpendingFilters),DesktopChrome.Filter,"Filter dates, account and category");DockPanel.SetDock(filters,Dock.Right);head.Children.Add(filters);
        DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
        spendCaption.TextWrapping=TextWrapping.Wrap;spendCaption.Margin=new Thickness(8,3,6,3);
        spendCaption.VerticalAlignment=VerticalAlignment.Center;head.Children.Add(spendCaption);
        var totals=new DockPanel{Margin=new Thickness(5,0,0,4)};
        var flow=ReportFlow();DockPanel.SetDock(flow,Dock.Right);totals.Children.Add(flow);
        var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        spendTitle.Style=DesktopType.Role("MWTitle");spendTitle.Margin=new Thickness(0,3,0,1);labels.Children.Add(spendTitle);spendPlan.TextWrapping=TextWrapping.Wrap;labels.Children.Add(spendPlan);
        totals.Children.Add(labels);DockPanel.SetDock(totals,Dock.Top);root.Children.Add(totals);
        var layout=new Grid();layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(3,GridUnitType.Star),MinHeight=85});
        layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(5)});layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(2,GridUnitType.Star),MinHeight=88});root.Children.Add(layout);
        var upper=new Grid();
        upper.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star),MinWidth=466});
        upper.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(10)});
        upper.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        layout.Children.Add(upper);
        var table=new DockPanel();var heading=DesktopChrome.Section("Categories");DockPanel.SetDock(heading,Dock.Top);table.Children.Add(heading);
        spendGrid=GridBase();spendGrid.Name="SpendingCategories";spendGrid.AutoGenerateColumns=false;AddColumn(spendGrid,"Category","Category",new DataGridLength(1,DataGridLengthUnitType.Star),false);spendGrid.Columns[0].MinWidth=170;spendGrid.HeadersVisibility=DataGridHeadersVisibility.Column;spendGrid.EnableColumnVirtualization=false;
        AddColumn(spendGrid,"Spent","Spent",80,true);AddColumn(spendGrid,"Monthly target","Planned",104,true);AddColumn(spendGrid,"Remaining","Remaining",90,true);
        var names=new Style(typeof(TextBlock),DesktopType.Role("MWCellText"));
        names.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
        names.Setters.Add(new Setter(ToolTipProperty,new System.Windows.Data.Binding("Category")));
        ((DataGridTextColumn)spendGrid.Columns[0]).ElementStyle=names;
        ApplyLedgerSurface(spendGrid);InstallCategoryLayout(spendGrid);CategoryText(spendGrid,"Category");
        spendGrid.SizeChanged+=(s,e)=>FitReportColumns();
        spendGrid.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>{
            if(e.ViewportWidthChange!=0)FitReportColumns();
            if(e.ViewportHeightChange!=0)RevealSpendingSelection();
        }));
        var targetColumn=(DataGridTextColumn)spendGrid.Columns[2];
        var targetStyle=new Style(typeof(TextBlock),targetColumn.ElementStyle);
        targetStyle.Setters.Add(new Setter(ToolTipProperty,new System.Windows.Data.Binding("TargetNote")));targetColumn.ElementStyle=targetStyle;
        table.Children.Add(spendGrid);upper.Children.Add(table);
        var chart=new DockPanel();Grid.SetColumn(chart,2);upper.Children.Add(chart);
        var chartTitle=DesktopChrome.Section("Spending share");
        DockPanel.SetDock(chartTitle,Dock.Top);chart.Children.Add(chartTitle);
        var graphArea=new Grid{Background=Appearance.Get("Paper")};
        chart.Children.Add(new Border{BorderThickness=new Thickness(1),BorderBrush=Appearance.Get("Line"),Child=graphArea});
        graphArea.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        graphArea.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star),MinWidth=202});
        graphArea.Children.Add(spendRing);
        spendBars=new ListBox{Name="SpendingBars",HorizontalContentAlignment=HorizontalAlignment.Stretch,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(1,2,4,2),BorderThickness=new Thickness(0)};
        ScrollViewer.SetCanContentScroll(spendBars,true);
        VirtualizingPanel.SetScrollUnit(spendBars,ScrollUnit.Item);
        spendBars.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>{
            if(e.ViewportHeightChange!=0)RevealSpendingSelection();
        }));
        spendBars.SizeChanged+=(s,e)=>Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(RevealSpendingSelection));
        spendBars.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=FindResource("MWLedgerScroll");
        ScrollViewer.SetHorizontalScrollBarVisibility(spendBars,ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(spendBars,"Spending legend in "+Core.Unit+", largest first");
        Grid.SetColumn(spendBars,1);graphArea.Children.Add(spendBars);
        spendRing.Picked+=index=>spendBars.SelectedIndex=index;
        spendRing.Inspect+=FocusReportPostings;
        spendBars.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter&&spendBars.SelectedIndex>=0){FocusReportPostings();e.Handled=true;}};
        var splitter=new GridSplitter{Height=5,HorizontalAlignment=HorizontalAlignment.Stretch,ResizeDirection=GridResizeDirection.Rows,ResizeBehavior=GridResizeBehavior.PreviousAndNext};Grid.SetRow(splitter,1);layout.Children.Add(splitter);
        var evidence=new DockPanel();Grid.SetRow(evidence,2);layout.Children.Add(evidence);
        var line=DesktopChrome.Bar();spendOpen=DesktopChrome.Tool(Btn("Open in _register",OpenReportPosting),DesktopChrome.Open,"Open this posting in Banking (Enter)");DockPanel.SetDock(spendOpen,Dock.Right);line.Children.Add(spendOpen);
        spendDetail.Margin=new Thickness(8,5,2,4);spendDetail.VerticalAlignment=VerticalAlignment.Center;spendDetail.FontWeight=FontWeights.SemiBold;spendDetail.TextWrapping=TextWrapping.Wrap;line.Children.Add(spendDetail);DockPanel.SetDock(line,Dock.Top);evidence.Children.Add(line);
        spendEntries=PostingGrid("SpendingPostings",false,OpenReportPosting);ApplyLedgerSurface(spendEntries);evidence.Children.Add(spendEntries);
        spendGrid.SelectionChanged+=(s,e)=>{if(!refreshingSpending)ShowReportContributions();};
        spendBars.SelectionChanged+=(s,e)=>{
            var bar=spendBars.SelectedItem as ListBoxItem;
            if(!refreshingSpending&&bar!=null)spendGrid.SelectedItem=bar.Tag;
        };
        OpenRowOnActivate(spendGrid,FocusReportPostings);
        spendEntries.SelectionChanged+=(s,e)=>spendOpen.IsEnabled=spendEntries.SelectedItem!=null;
        spendGrid.ContextMenu=new ContextMenu();ContextItem(spendGrid.ContextMenu,"Show contributing postings",FocusReportPostings);
        ContextItem(spendGrid.ContextMenu,"Edit baseline target in Budget...",OpenReportTarget);SelectContextRow(spendGrid);
        spendGrid.ContextMenu.Opened+=(s,e)=>{((MenuItem)spendGrid.ContextMenu.Items[1]).IsEnabled=spendGrid.SelectedItem!=null&&spendMonth!=null;};
        return root;
    }
    void RevealSpendingSelection(){
        if(refreshingSpending||spendGrid.SelectedItem==null)return;
        if(spendGrid.SelectedIndex<0)return;
        ((SpendLine)spendGrid.SelectedItem).Reveal();spendGrid.ScrollIntoView(spendGrid.SelectedItem);
        RevealItem(spendBars,spendBars.SelectedIndex);
    }
    void FitReportColumns(){
        if(spendGrid.ActualWidth<1)return;
        var scroll=VisualControls<ScrollViewer>(spendGrid).FirstOrDefault();
        double bar=scroll!=null&&scroll.ComputedVerticalScrollBarVisibility==Visibility.Visible?SystemParameters.VerticalScrollBarWidth:0;
        double space=spendGrid.ActualWidth-bar-3-spendGrid.Columns.Skip(1).Where(c=>c.Visibility==Visibility.Visible).Sum(c=>c.Width.Value);
        var category=spendGrid.Columns[0];
        if(!category.Width.IsAbsolute||Math.Abs(category.Width.Value-Math.Max(category.MinWidth,space))>.5)category.Width=Math.Max(category.MinWidth,space);
    }
    static Dictionary<string,object> ReadSpending(string from,string through,long account,string category){
        return Core.Dict(AccountAction(account,"spending_report","from",from,"through",through,"category",category)["report"]);
    }
    void RefreshSpending(){DisplaySpending(ReadSpending(spendFrom,spendThrough,spendAccount,spendCategory));}
    void DisplaySpending(Dictionary<string,object> report){
        var keep=spendGrid.SelectedItem as SpendLine;
        var rows=Core.Arr(report["categories"]).Select(Core.Dict).Select(r=>new SpendLine{Category=(string)r["category"],Spent=Core.Num(r["spent"])/100m,Planned=ReportMoney(r["planned"]),Remaining=ReportMoney(r["remaining"]),TargetNote=r["target_source"]==null?"No category target in this scope":Basis((string)r["target_source"]),
            Postings=BudgetPosting.Read(r["postings"])}).ToList();
        spendMonth=(string)report["baseline_month"];
        spendCaption.Text=ReportSpan(BudgetDate(report["from"]),BudgetDate(report["through"]))+"    ·    "+(report["account_name"]??"All accounts")+
            (report["category"]==null?"":"    ·    "+report["category"]);
        DesktopChrome.Help(spendCaption,(report["category"]==null?"All categories. ":"")+"Posted "+Core.Unit+" amounts, excluding linked transfers.");
        spendTitle.Text=Core.Money(report["spent"])+" spent";BindFlow(report);
        string caption="";
        if(spendMonth!=null){
            string month=DateTime.ParseExact(spendMonth,"yyyy-MM-dd",CultureInfo.InvariantCulture).ToString("MMM");
            string target=report["planned"]==null?"unset":Core.Money(report["planned"]);
            caption=month+" baseline "+(spendCategory==null?"plan ":"target ")+target+(report["unallocated"]!=null&&Core.Num(report["unallocated"])!=0?"    ·    Unallocated "+Core.Money(report["unallocated"]):"");
        }
        spendPlan.Text=caption;spendPlan.Foreground=Appearance.Get("Muted");
        spendPlan.Visibility=caption==""?Visibility.Collapsed:Visibility.Visible;
        spendTitle.ToolTip="Posted amounts in "+Core.Unit+". Linked transfers excluded.";
        AutomationProperties.SetHelpText(spendTitle,(string)spendTitle.ToolTip);
        DesktopChrome.Active(filtersForSpending,spendAccount!=0||spendCategory!=null||spendMonth==null);
        refreshingSpending=true;
        try {
            spendGrid.Columns[2].Visibility=spendGrid.Columns[3].Visibility=spendMonth==null?Visibility.Collapsed:Visibility.Visible;
            var ordered=rows.GroupBy(x=>HeadingPath(x.Category),StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group=>group.Sum(x=>x.Spent)).SelectMany(group=>group).ToList();
            CategoryLayout(spendGrid,ordered,x=>x.Category,(root,part)=>new CategoryBand(spendGrid,root,false,part.Sum(x=>x.Spent)));
            spendBars.Items.Clear();FitReportColumns();
            var chartRows=rows.Where(row=>row.Spent>0).ToList();
            spendRing.SetRows(chartRows,Core.Num(report["spent"])/100m);
            spendRing.Visibility=chartRows.Count>0?Visibility.Visible:Visibility.Collapsed;
            Grid.SetColumn(spendBars,chartRows.Count>0?1:0);Grid.SetColumnSpan(spendBars,chartRows.Count>0?1:2);
            for(int i=0;i<chartRows.Count;i++)spendBars.Items.Add(SpendingLegend(chartRows[i],i));
            if(chartRows.Count==0)spendBars.Items.Add(new ListBoxItem{Content="No posted spending in this scope.",Focusable=false,IsEnabled=false});
            spendGrid.SelectedItem=rows.FirstOrDefault(r=>keep!=null&&String.Equals(r.Category,keep.Category,StringComparison.OrdinalIgnoreCase))??rows.FirstOrDefault();
        }finally{refreshingSpending=false;}
        ShowReportContributions();
    }
    ListBoxItem SpendingLegend(SpendLine row,int index){
        var item=new ListBoxItem{Tag=row,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(4,2,4,2)};
        string money=ReportDollars(row.Spent),share=spendRing.Share(index);
        item.ToolTip=row.Category+"   "+money+"   "+share;AutomationProperties.SetName(item,item.ToolTip.ToString());
        var body=new DockPanel();
        var badge=new TextBlock{Text=(index+1).ToString(),FontWeight=FontWeights.SemiBold,
            Foreground=Appearance.Get("SliceInk"),Background=SpendingRing.Hue(index),
            TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            MinWidth=23,Padding=new Thickness(2),Margin=new Thickness(1,0,7,0)};
        body.Children.Add(badge);
        var labels=new StackPanel();
        labels.Children.Add(new TextBlock{Text=row.Category,TextTrimming=TextTrimming.CharacterEllipsis});
        var detail=new DockPanel();var proportion=new TextBlock{Text=share,Margin=new Thickness(5,0,1,0)};
        DockPanel.SetDock(proportion,Dock.Right);detail.Children.Add(proportion);
        detail.Children.Add(new TextBlock{Text=money,FontWeight=FontWeights.SemiBold});labels.Children.Add(detail);
        body.Children.Add(labels);item.Content=body;return item;
    }
    void ShowReportContributions(){
        var row=spendGrid.SelectedItem as SpendLine;
        refreshingSpending=true;
        try{spendBars.SelectedItem=spendBars.Items.OfType<ListBoxItem>().FirstOrDefault(b=>row!=null&&b.Tag==row);}finally{refreshingSpending=false;}
        spendRing.Select(spendBars.SelectedIndex);
        RevealSpendingSelection();
        var keep=spendEntries.SelectedItem as BudgetPosting;spendEntries.ItemsSource=row==null?null:row.Postings;
        if(row!=null)spendEntries.SelectedItem=row.Postings.FirstOrDefault(p=>keep!=null&&keep.Id==p.Id&&keep.Category==p.Category)??row.Postings.FirstOrDefault();
        spendDetail.Text=row==null?"No matching transactions":row.Category+"    ·    "+ReportDollars(row.Spent)+"   ·   "+row.Postings.Count+(row.Postings.Count==1?" posting":" postings");
        spendOpen.IsEnabled=spendEntries.SelectedItem!=null;
    }
    void FocusReportPostings(){if(spendEntries.Items.Count>0){spendEntries.SelectedIndex=Math.Max(0,spendEntries.SelectedIndex);spendEntries.Focus();FocusManager.SetFocusedElement(this,spendEntries);}}
    void OpenReportPosting(){var p=spendEntries.SelectedItem as BudgetPosting;if(p!=null)RevealPosting(p.AccountId,p.Id);}
    void OpenReportTarget(){
        var row=spendGrid.SelectedItem as SpendLine;if(row==null||spendMonth==null)throw new Exception("Choose a household monthly report and an expense category.");
        tabs.SelectedIndex=0;GoToBudgetMonth(DateTime.ParseExact(spendMonth,"yyyy-MM-dd",CultureInfo.InvariantCulture));SelectBudgetPlan(null);branch="";RefreshBudget();
        var target=categoryRows.FirstOrDefault(r=>r.Flow=="Expense"&&String.Equals(r.Name,row.Category,StringComparison.OrdinalIgnoreCase));
        if(target!=null){categoriesGrid.SelectedItem=target;EditTarget(false);}
        else EditTarget(true,row.Category);
    }
    void SpendingFilters(){
        var f=new EntryForm("Spending report filters","Choose the posted date range, account and exact category.");
        var from=new DateInput{Name="ReportFrom",Text=spendFrom};var through=new DateInput{Name="ReportThrough",Text=spendThrough};f.Field("_From ("+Core.Formats.Hint+")",from);f.Field("_Through ("+Core.Formats.Hint+")",through);
        var ids=new List<long>{0};var names=new List<string>{"All accounts"};foreach(var a in accounts){ids.Add(a.Id);names.Add(a.Name);}
        var account=new ComboBox{Name="ReportAccount",ItemsSource=names,SelectedIndex=Math.Max(0,ids.IndexOf(spendAccount))};f.Field("_Account",account);
        var category=new ComboBox{Name="ReportCategory",IsEditable=true,ItemsSource=Categories.Concat(spendGrid.Items.Cast<SpendLine>().Select(r=>r.Category)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s=>s).ToList(),Text=spendCategory??""};
        f.Field("_Category",category);f.Detail(new TextBlock{Text="Leave category blank for all categories. Household targets cover the full month when the report starts on its first day.",TextWrapping=TextWrapping.Wrap});
        f.Finish("Apply filters",()=>{string start=InputDate(from),end=InputDate(through);
            if(String.CompareOrdinal(start,end)>0)throw new Exception("The through date precedes the start date.");
            long id=ids[account.SelectedIndex];string cat=String.IsNullOrWhiteSpace(category.Text)?null:category.Text.Trim();
            var report=ReadSpending(start,end,id,cat);
            return ()=>{spendFrom=start;spendThrough=end;spendAccount=id;spendCategory=cat;DisplaySpending(report);spendGrid.Focus();};});Present(f);
    }
 }
}
