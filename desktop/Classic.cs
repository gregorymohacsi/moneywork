using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;

namespace Moneywork {
 // The workspace uses command buttons in place of a TabPanel. Expose
 // the active visual children directly to Windows accessibility clients.
 sealed class WorkspaceTabs : TabControl {
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer(){
        return new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);
    }
 }
 partial class MainWindow {
    // The page IDs are also used by existing keyboard, drill-through and return commands.
    readonly Dictionary<int,Button> navigation=new Dictionary<int,Button>();
    readonly ContextMenu pageMenu=new ContextMenu();
    Button pageMenuButton;
    readonly TextBlock planContext=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(12,0,8,0)};
    readonly TextBlock netFigure=new TextBlock{FontWeight=FontWeights.SemiBold};
    readonly ContentControl holdings=new ContentControl(),debts=new ContentControl(),allEntries=new ContentControl();
    readonly ColumnDefinition accountWidth=new ColumnDefinition{Width=new GridLength(230),MinWidth=175,MaxWidth=370};
    readonly Stack<Action> previousPages=new Stack<Action>();
    Button backLink,collapseLink;
    bool historyReady,navigating,collapsed;
    double expandedWidth=230;
    int currentPage=0;

    void InstallClassic(DockPanel root){
        tabs.Template=(ControlTemplate)FindResource("WorkspacePages");
        tabs.Items.Add(new TabItem{Header="Investing",Content=holdings});
        tabs.Items.Add(new TabItem{Header="Property & Debt",Content=debts});
        tabs.Items.Add(new TabItem{Header="All Transactions",Content=allEntries});
        var menu=root.Children.OfType<Menu>().Single();
        var headerRow=new DockPanel{Name="MenuBar",Background=Appearance.Get("Chrome")};
        var tools=new StackPanel{Name="MenuShortcuts",Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,7,0)};
        root.Children.Remove(menu);DockPanel.SetDock(headerRow,Dock.Top);root.Children.Insert(0,headerRow);
        DockAt(headerRow,tools,Dock.Right);
        menu.VerticalAlignment=VerticalAlignment.Center;menu.Background=Brushes.Transparent;headerRow.Children.Add(menu);
        Func<string,string,Action,Button> icon=(glyph,hint,action)=>{
            var b=Btn("",action);DesktopChrome.Icon(b,glyph,hint);
            b.Foreground=Appearance.Get("Muted");b.Content=DesktopChrome.Symbol(glyph,14);
            b.Margin=new Thickness(1,0,1,0);b.MinHeight=28;b.Width=31;
            tools.Children.Add(b);return b;
        };
        backLink=icon(DesktopChrome.Back,"Back  (Alt+Left)",BackPage);backLink.IsEnabled=false;
        icon(DesktopChrome.Refresh,"Refresh  (F5)",RefreshWorkspace);
        tools.Children.Add(DesktopChrome.Divider());
        icon(DesktopChrome.Add,"New transaction  (Ctrl+N)",NewEntry);
        icon("\uE898","Import statement",()=>{Import();RefreshWorkspace();});
        icon(DesktopChrome.Inbox,"Statement review inbox",OpenInbox);
        icon("\uE721","Search Moneywork  (Ctrl+K)",SearchMoneywork);
        planContext.Foreground=Appearance.Get("Muted");
        root.Children.OfType<System.Windows.Controls.Primitives.StatusBar>().Single().Items.Add(planContext);
        var layout=new Grid();
        var savedLayout=RestoreDesktop();
        layout.ColumnDefinitions.Add(accountWidth);layout.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(4)});layout.ColumnDefinitions.Add(new ColumnDefinition());
        var left=new DockPanel{Background=Appearance.Get("Chrome")};
        var split=new GridSplitter{Width=4,HorizontalAlignment=HorizontalAlignment.Stretch,ResizeBehavior=GridResizeBehavior.PreviousAndNext,Background=Appearance.Get("Line")};
        var pages=new DockPanel();Grid.SetColumn(pages,2);Grid.SetColumn(split,1);
        layout.Children.Add(left);layout.Children.Add(split);layout.Children.Add(pages);root.Children.Add(layout);
        var title=new DockPanel{Background=Appearance.Get("LedgerBand"),Height=38};
        DockAt(left,title,Dock.Top);
        var body=new DockPanel();left.Children.Add(body);
        Action<bool> fold=hide=>{
            if(collapsed==hide)return;
            if(hide&&accountWidth.ActualWidth>=175)expandedWidth=accountWidth.ActualWidth;
            collapsed=hide;accountWidth.MinWidth=hide?32:175;accountWidth.Width=new GridLength(hide?32:expandedWidth);
            split.IsEnabled=!hide;body.Visibility=hide?Visibility.Collapsed:Visibility.Visible;
            collapseLink.Content=hide?"▶":"▼    ACCOUNTS";collapseLink.ToolTip=hide?"Show accounts":"Hide accounts";
        };
        collapseLink=NavButton("▼    ACCOUNTS",()=>fold(!collapsed));
        collapseLink.HorizontalContentAlignment=HorizontalAlignment.Left;
        collapseLink.Padding=new Thickness(8,2,0,2);
        var add=NavButton("+",NewAccount);add.ToolTip="Add account";add.FontSize=19;add.Width=32;
        DockAt(title,add,Dock.Right);title.Children.Add(collapseLink);
        layout.SizeChanged+=(s,e)=>{
            if(e.NewSize.Width<1070&&(e.PreviousSize.Width>=1070||e.PreviousSize.Width==0))fold(true);
            if(e.NewSize.Width>=1070&&e.PreviousSize.Width<1070)fold(savedLayout.Folded);
            add.Visibility=collapsed?Visibility.Collapsed:Visibility.Visible;
        };
        collapseLink.Click+=(s,e)=>{add.Visibility=collapsed?Visibility.Collapsed:Visibility.Visible;savedLayout.Folded=collapsed;};
        var all=Btn("All Transactions",()=>tabs.SelectedIndex=7);
        all.HorizontalContentAlignment=HorizontalAlignment.Left;all.BorderThickness=new Thickness(0);all.Foreground=primary;
        all.Background=Brushes.Transparent;all.FontWeight=FontWeights.SemiBold;DockAt(body,all,Dock.Top);
        var footer=new DockPanel();DockAt(footer,netFigure,Dock.Right);footer.Children.Add(new TextBlock{Text="Net worth",FontWeight=FontWeights.SemiBold});
        var worth=Btn("",()=>OpenWorthHistory(asOf.Text));worth.Content=footer;worth.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        worth.Padding=new Thickness(8,8,8,8);worth.Background=Appearance.Get("Header");DockAt(body,worth,Dock.Bottom);
        list.Background=Appearance.Get("Paper");list.BorderThickness=new Thickness(0);
        list.ItemTemplate=(DataTemplate)FindResource("MWAccountRow");list.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(list,"Accounts, posted balances and asset values");body.Children.Add(list);
        list.PreviewMouseLeftButtonDown+=(s,e)=>{
            var item=ItemsControl.ContainerFromElement(list,e.OriginalSource as DependencyObject) as ListBoxItem;
            if(item==null)return;
            e.Handled=true;Safe(()=>OpenAccount((Account)item.DataContext));
        };
        list.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter&&Selected!=null){e.Handled=true;OpenAccount(Selected);}};
        var band=new StackPanel{Orientation=Orientation.Horizontal,Background=Appearance.Get("Navigation"),Height=38};
        var nav=new DockPanel{Background=Appearance.Get("Navigation")};
        DockAt(pages,nav,Dock.Top);
        pageMenuButton=NavButton("Actions   ⌄",()=>{
            pageMenu.PlacementTarget=pageMenuButton;pageMenu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
            pageMenu.IsOpen=true;
        });
        pageMenuButton.Margin=new Thickness(2,2,6,2);
        pageMenuButton.Padding=new Thickness(10,0,10,0);
        DockAt(nav,pageMenuButton,Dock.Right);nav.Children.Add(band);
        var names=new[]{"Planning","Spending","Bills & Income","Reports","Home","Investing","Property & Debt"};
        foreach(int n in new[]{4,1,2,0,5,6,3}){
            var b=NavButton(names[n],()=>{if(n==3)OpenReportCentre();else tabs.SelectedIndex=n;});navigation[n]=b;
            b.Margin=new Thickness(3,4,0,4);band.Children.Add(b);
        }
        band.SizeChanged+=(s,e)=>{
            var pad=e.NewSize.Width<680?3:e.NewSize.Width<795?6:14;
            foreach(var b in navigation.Values)b.Padding=new Thickness(pad,2,pad,2);
        };
        Action compactHeader=()=>{
            bool compact=root.ActualHeight<710;
            title.Height=band.Height=compact?32:38;
            foreach(var b in navigation.Values)b.Margin=new Thickness(3,0,0,0);
        };
        root.SizeChanged+=(s,e)=>{if(e.HeightChanged)compactHeader();};
        pages.Children.Add(tabs);
        InstallFullScreen(root,layout,nav,left,split,savedLayout);
        PreviewKeyDown+=(s,e)=>{if(currentPage!=0&&currentPage!=2&&e.SystemKey==Key.Left&&Keyboard.Modifiers==ModifierKeys.Alt){e.Handled=true;Safe(BackPage);}};
        tabs.SelectedIndex=0;ChangePage();
    }
    Button NavButton(string name,Action action){
        var b=Btn(name,action);b.Background=Brushes.Transparent;b.BorderThickness=new Thickness(0);b.Margin=new Thickness(0);
        b.FontSize=DesktopType.Body;b.FontWeight=FontWeights.SemiBold;b.Foreground=Appearance.Get("NavInk");
        b.Style=DesktopType.Role("NavigationButton");return b;
    }
    void RefreshBar(){
        var context=new List<string>();
        if(activePlan!=null)context.Add(activePlan.Name);
        if(currentPage==0||FixedBudget)context.Add((FixedBudget?"Pay cycle ":"")+budgetMonth.Text);
        if(currentPage!=2&&CurrentVariant!=null&&CurrentVariant.Id!=0)context.Add(CurrentVariant.Name);
        planContext.Text=String.Join("    ·    ",context);
        bool historical=currentPage==6 && assetDay!=null && assetFile==Core.Db;
        string cutoff=historical?assetDay:asOf.Text;
        if(historical)planContext.Text="Account values through "+cutoff+"    ·    "+Core.Unit;
        planContext.ToolTip=historical?planContext.Text:(activePlan==null?"Baseline":activePlan.Name)+"  ·  "+budgetMonth.Text+"  ·  "+(CurrentVariant==null?"Baseline":CurrentVariant.Name)+"  ·  "+Core.Unit;
        if(Selected==null||cutoff.Length!=10){netFigure.Text="-";return;}
        var pos=Core.Dict(AccountAction(0,"accounts","through",cutoff)["position"]);
        var visible=Core.Arr(pos["balances"]).Select(Core.Dict).ToDictionary(r=>Core.Num(r["id"]));
        foreach(var item in accounts){
            string value=null,summary=null;
            if(historical||item.Type=="Property"||item.Type=="Investment"){
                value=visible.ContainsKey(item.Id)?(visible[item.Id]["worth_cents"]==null?"Missing":Core.Money(visible[item.Id]["worth_cents"])):"—";
            }
            if(item.Type=="Investment"){
                Dictionary<string,object> line;
                summary=visible.TryGetValue(item.Id,out line)
                    ?InvestmentSummary(line,cutoff):"Account not open on "+cutoff;
            }
            item.ShowBalance(value,summary);
        }
        ShowRegisterInvestment(Selected);
        netFigure.Text=pos["worth"]==null?"Missing value":Core.Money(pos["worth"]);
        var sources=Core.Arr(pos["balances"]).Select(Core.Dict).Select(r=>{
            var proof=Core.Dict(r["worth_evidence"]);
            return r["name"]+"    "+(r["worth_cents"]==null?"Missing value":Core.Money(r["worth_cents"]))+"    "+proof["status"]+" "+proof["as_of"];
        });
        netFigure.ToolTip="Through "+cutoff+"\n"+String.Join("\n",sources)+(Core.Num(pos["transit"])==0?"":"\nLinked transfers in transit    "+Core.Money(pos["transit"]));
    }
    void RememberPage(){
        if(navigating||!historyReady)return;
        int page=currentPage;long id=Selected==null?0:Selected.Id,variant=CurrentVariant==null?0:CurrentVariant.Id;
        var annual=page==0&&inAnnual&&annualMonths.Length==12?SelectedMonth:null;
        var line=annual!=null?SelectedLine:null;
        var scope=registerScope;string text=search.Text,day=selectedDate;
        var item=register.SelectedItem as Row;
        var scroll=page==1?VisualControls<ScrollViewer>(register).FirstOrDefault():page==4?((TabItem)tabs.Items[4]).Content as ScrollViewer:null;
        double offset=scroll==null?0:scroll.VerticalOffset;
        previousPages.Push(()=>{
            var account=accounts.FirstOrDefault(a=>a.Id==id);
            if(account!=null&&Selected!=account){list.SelectedItem=account;LoadVariants(variant);}
            tabs.SelectedIndex=page;
            if(annual!=null)RefreshAnnual(annual.Date,line);
            if(page==1){
                SetRegisterScope(scope,text);
                if(item!=null)register.SelectedItem=register.Items.Cast<Row>().FirstOrDefault(r=>r.Id==item.Id);
                register.Focus();
            }
            if(page==2&&day!=null){int i=Array.FindIndex(scenarioDays,d=>Equals(Core.Dict(d)["date"],day));if(i>=0)SelectCalendarDay(i);}
            if(scroll!=null)Dispatcher.BeginInvoke(new Action(()=>scroll.ScrollToVerticalOffset(offset)));
        });
        backLink.IsEnabled=true;
    }
    void BackPage(){
        if(previousPages.Count==0)return;
        navigating=true;
        try{previousPages.Pop()();}finally{navigating=false;backLink.IsEnabled=previousPages.Count>0;}
    }
    void OpenAccount(Account account){
        RememberPage();navigating=true;
        try{list.SelectedItem=account;tabs.SelectedIndex=1;list.ScrollIntoView(account);register.Focus();}
        finally{navigating=false;}
    }
    void CommandLink(string label,Action action){
        ContextItem(pageMenu,label,action);
    }
    void ChangePage(){
        if(currentPage!=tabs.SelectedIndex)RememberPage();
        currentPage=tabs.SelectedIndex;
        planContext.Visibility=currentPage==3||currentPage==4?Visibility.Collapsed:Visibility.Visible;
        foreach(var pair in navigation){
            bool on=pair.Key==(currentPage==7?1:currentPage);
            pair.Value.Foreground=Appearance.Get("NavInk");pair.Value.Background=Brushes.Transparent;
            pair.Value.BorderBrush=on?Appearance.Get("NavInk"):Brushes.Transparent;
            pair.Value.BorderThickness=new Thickness(0,0,0,3);
            AutomationProperties.SetItemStatus(pair.Value,on?"Selected":"");
        }
        pageMenu.Items.Clear();
        pageMenuButton.Visibility=currentPage==3?Visibility.Collapsed:Visibility.Visible;
        switch(currentPage){
            case 0:
                CommandLink("Groups",ToggleBudgetTree);CommandLink("Year Review",OpenYearReview);
                CommandLink("Period & buffer",()=>ViewOptions(false));CommandLink("Compare budgets",OpenBudgetComparison);
                CommandLink("Scenarios",OpenBudgetPlansFromMenu);CommandLink("Savings goal",OpenSavingsGoal);break;
            case 1:case 7:
                if(currentPage==7){
                    CommandLink("Register",()=>tabs.SelectedIndex=1);CommandLink("Transfer",Transfer);
                    CommandLink("Rules",OpenTransactionRules);ShowAllEntries();break;
                }
                CommandLink("Transfer",Transfer);
                CommandLink("Split",()=>SplitWindow().ShowDialog());CommandLink("Match transfer",()=>TransferReviewWindow().ShowDialog());
                CommandLink("Rules",OpenTransactionRules);CommandLink("Layout",RegisterLayout);CommandLink("History",()=>HistoryWindow().ShowDialog());
                break;
            case 2:
                CommandLink("Upcoming",UpcomingBills);CommandLink("Schedules",()=>{ManageSchedules();RefreshForecast();});
                CommandLink("Match bills",()=>OccurrenceWindow().ShowDialog());CommandLink("Projected balances",OpenCashPlanner);
                CommandLink("Programme",()=>OpenProgramme(this,null));CommandLink("What if",OpenWorkbench);break;
            case 4:
                if(Selected!=null)CommandLink("Upcoming bills and income",UpcomingBills);
                CommandLink("Monthly review",()=>OpenMonthReview());
                CommandLink("Switch dashboard / detailed Home",()=>{detailedHome=!detailedHome;BuildHome();});
                CommandLink("Customise Home",()=>{detailedHome=true;BuildHome();CustomizeOverview();});CommandLink("Weekly review",OpenWeeklyReview);
                if(Selected!=null&&CashKind(Selected.Type))CommandLink("Before payday",()=>PaydayWindow().ShowDialog());CommandLink("Projected balances",OpenCashPlanner);
                CommandLink("Data status",()=>WithMonthly(()=>ShowInspector("Data status")));break;
            case 6:
                CommandLink(PaydownTitle,OpenCardPaydown);
                CommandLink("Mortgage dashboard",()=>OpenMortgage(assetDay??asOf.Text));
                CommandLink("Net worth history",()=>OpenWorthHistory(assetDay??asOf.Text));
                CommandLink("Loan payment",OpenLoanAllocation);
                CommandLink("Loan estimate",LoanAssumptions);
                CommandLink("Account values",OpenAccountValues);
                ShowAssets();return;
            case 5:
                CommandLink("Account values",OpenAccountValues);CommandLink("Net worth history",()=>OpenWorthHistory(asOf.Text));
                CommandLink("Add investment",NewInvestment);
                if(investingFile!=Core.Db){investingFile=Core.Db;investingId=0;}
                if(Selected!=null&&Selected.Type=="Investment")investingId=Selected.Id;
                RefreshBar();ShowInvestments();return;
        }
        RefreshBar();
    }
    sealed class AllRow{
        public Account Owner;public long Id;public string Memo;
        public string AccountName{get{return Owner.Name;}} public string Date{get;set;}public string Payee{get;set;}public string Category{get;set;}
        public decimal? Payment{get;set;}public decimal? Deposit{get;set;}public decimal Balance{get;set;}
    }
    IEnumerable<AllRow> AllEntries(){
        foreach(var a in accounts){
            var data=Core.Dict(Core.Call(Core.Req("register","id",a.Id)));
            foreach(var d in Core.Arr(data["rows"]).Select(Core.Dict).Where(d=>Core.Num(d["Id"])!=0)){
                long debit=Core.Num(d["Payment"]),credit=Core.Num(d["Deposit"]);
                yield return new AllRow{Owner=a,Id=Core.Num(d["Id"]),Payee=(string)d["Payee"],Memo=(string)d["Memo"],Date=(string)d["Date"],Category=(string)d["Category"],
                    Payment=debit==0?(decimal?)null:debit/100m,Deposit=credit==0?(decimal?)null:credit/100m,Balance=Core.Num(d["Balance"])/100m};
            }
        }
    }
    void ShowAllEntries(){
        var panel=new DockPanel{Margin=new Thickness(6)};var rows=AllEntries();
        var text=Label("All Transactions   ·   "+String.Join(", ",accounts.Select(a=>a.Name)));text.TextWrapping=TextWrapping.Wrap;DockAt(panel,text,Dock.Top);
        var grid=GridBase();grid.HeadersVisibility=DataGridHeadersVisibility.Column;grid.AutoGenerateColumns=false;
        InstallRegisterWheel(grid);
        AddColumn(grid,"Date","Date",95,false);AddColumn(grid,"Account","AccountName",145,false);AddColumn(grid,"Payee","Payee",new DataGridLength(1,DataGridLengthUnitType.Star),false);
        AddColumn(grid,"Category","Category",176,false);AddColumn(grid,"Payment","Payment",98,true);AddColumn(grid,"Deposit","Deposit",98,true);AddColumn(grid,"Acct balance","Balance",112,true);
        grid.ItemsSource=rows.OrderByDescending(r=>r.Date).ThenByDescending(r=>r.Id).ToList();
        Action open=()=>{var r=grid.SelectedItem as AllRow;if(r!=null){OpenAccount(r.Owner);RevealPosting(r.Owner.Id,r.Id);}};
        grid.MouseDoubleClick+=(s,e)=>Safe(open);grid.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Safe(open);}};
        panel.Children.Add(grid);allEntries.Content=panel;
    }
 }
}
