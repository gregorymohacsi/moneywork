using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    readonly RowDefinition inspectorRow=new RowDefinition{Height=new GridLength(0)};
    readonly RowDefinition inspectorDivider=new RowDefinition{Height=new GridLength(0)};
    readonly ContentControl inspectorHost=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    readonly TextBlock categoryDetail=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4)};
    readonly TextBlock reviewCount=new TextBlock{VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock paydaySignal=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(2,0,12,0)};
    readonly Dictionary<long,string> paydays=new Dictionary<long,string>();
    string inspectorMode="";
    double inspectorHeight=185;

    sealed class WorkflowMenuItem : MenuItem { public void InvokeItem(){OnClick();Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));} }
    RoutedUICommand newPosting,moveCash,editBudgetTarget;
    WorkflowMenuItem WorkflowItem(string title,RoutedUICommand command,string gesture){
        // WPF looks up implicit styles by exact type, so the subclass needs the MenuItem style explicitly.
        return new WorkflowMenuItem{Header=title,Command=command,CommandTarget=this,InputGestureText=gesture,
            Style=(Style)FindResource(typeof(MenuItem))};
    }
    MenuItem Group(Menu menu,string title){
        var group=new MenuItem{Header=title};menu.Items.Add(group);return group;
    }
    void InstallWorkspaceMenus(Menu menu){
        var bank=Group(menu,"_Banking");
        AddMenu(bank,"Manage categories...",ManageCategories);
        Shortcut("Transfer",Key.T,Transfer);
        var bindings=InputBindings.OfType<KeyBinding>();
        newPosting=(RoutedUICommand)bindings.Single(b=>b.Key==Key.N && b.Modifiers==ModifierKeys.Control).Command;
        moveCash=(RoutedUICommand)bindings.Single(b=>b.Key==Key.T && b.Modifiers==ModifierKeys.Control).Command;
        editBudgetTarget=new RoutedUICommand("Edit target","EditTarget",typeof(MainWindow));
        CommandBindings.Add(new CommandBinding(editBudgetTarget,(s,e)=>Safe(()=>{if(inAnnual)EditAnnualTarget(false);else EditTarget(false);}),
            (s,e)=>e.CanExecute=tabs.SelectedIndex==0&&(inAnnual?CanEditAnnual:categoriesGrid!=null&&categoriesGrid.SelectedItem!=null)));
        bank.Items.Add(WorkflowItem("_New transaction...",newPosting,"Ctrl+N"));AddMenu(bank,"Full transaction _form...",FullEntry);bank.Items.Add(WorkflowItem("_Transfer...",moveCash,"Ctrl+T"));
        editRegisterRow=new RoutedUICommand("Edit selected row","EditRegisterRow",typeof(MainWindow));
        CommandBindings.Add(new CommandBinding(editRegisterRow,(s,e)=>Safe(EditRegisterRow),
            (s,e)=>e.CanExecute=tabs.SelectedIndex==1&&register!=null&&register.SelectedItems.Count==1&&inlineDraft==null));
        bank.Items.Add(WorkflowItem("_Edit selected row",editRegisterRow,"F2"));
        bank.Items.Add(new Separator());
        AddMenu(bank,"_Weekly review…",OpenWeeklyReview);
        AddMenu(bank,"Statement review _inbox...",OpenInbox);
        AddMenu(bank,"Transaction ru_les…",OpenTransactionRules);
        if(Core.IsNZ&&!demo)AddMenu(bank,"Refresh _ASB…",RefreshAsb);
        AddMenu(bank,"_Import statement...",()=>{Import();RefreshBudget();});
        AddMenu(bank,"Capture receipt or invoice...",()=>ReceiptWindow().ShowDialog());AddMenu(bank,"Review register",()=>OpenBudgetRegister("",false));
        AddMenu(bank,"_Reconcile statement...",CheckBalance);AddMenu(bank,"Statement history...",()=>HistoryWindow().ShowDialog());AddMenu(bank,"Undo latest import...",()=>UndoLatest(this));
        bank.Items.Add(new Separator());
        AddMenu(bank,"Categorise postings...",Categorise,"Ctrl+Shift+K");AddMenu(bank,"Split posting...",()=>SplitWindow().ShowDialog());
        AddMenu(bank,"Match imported transfer...",()=>TransferReviewWindow().ShowDialog());AddMenu(bank,"Allocate loan payment...",OpenLoanAllocation);
        AddMenu(bank,"Transaction evidence...",ViewEvidence);AddMenu(bank,"Payee category suggestions...",()=>PayeeWindow().ShowDialog());
        bank.Items.Add(new Separator());
        AddMenu(bank,PaydownTitle,OpenCardPaydown);
        AddMenu(bank,"Credit limit...",EditCreditLimit);AddMenu(bank,"Account _details...",AccountDetails);AddMenu(bank,"Add account...",NewAccount);AddMenu(bank,"Account setup _wizard...",()=>SetupWindow().ShowDialog());
        var budget=Group(menu,"B_udget");
        AddMenu(budget,"Manage _categories...",ManageCategories);
        AddMenu(budget,"Working budget...",WorkingBudget);
        BudgetViewCommands(budget);
        AddMenu(budget,"_Year review...",OpenYearReview);
        Action<string,Action> monthly=(name,command)=>AddMenu(budget,name,()=>WithMonthly(command));
        monthly("_Budget scenarios…",OpenBudgetPlansFromMenu);monthly("Jump to _month…",()=>{tabs.SelectedIndex=0;JumpMonth(MonthDate(budgetMonth.Text),d=>true,GoToBudgetMonth);});
        monthly("_Category inspector",()=>ShowInspector("Category"));budget.Items.Add(WorkflowItem("Edit _target...",editBudgetTarget,"F2"));monthly("Set category target...",OpenBudgetSetup);monthly("_Import targets...",ImportTargets);monthly("Edit spending group _cap...",()=>EditGroupCap());
        monthly("_Period and buffer",()=>ViewOptions(false));monthly("Cash-flow _scenario comparison",()=>ShowInspector("Scenario"));
        monthly("_Data status",()=>ShowInspector("Data status"));monthly("_Review budget",()=>ShowInspector("Review"));monthly("Before _payday",()=>ShowInspector("Payday"));
        AddMenu(budget,"Savings _goal...",OpenSavingsGoal);
        monthly("What changed...",()=>ChangesWindow().ShowDialog());
        monthly("Copy missing targets from prior month",CopyTargets);
        monthly("Save view",RememberBudget);monthly("Cash-flow _calendar",BudgetCalendarOpen);
        var cal=Group(menu,"_Calendar");AddMenu(cal,"Cash _flow forecast...",OpenCashPlanner);
        AddMenu(cal,"Cash Flow _Programme...",()=>OpenProgramme(this,null));
        AddMenu(cal,"_What-if workbench...",OpenWorkbench);AddMenu(cal,"Forecast _settings...",()=>ViewOptions(true));AddMenu(cal,"Manage saved scenarios",()=>WithMonthly(()=>ShowInspector("Scenario")));
        var bills=Group(menu,"Bi_lls");AddMenu(bills,"_Upcoming bills…",UpcomingBills);
        AddMenu(bills,"Bills and deposits...",()=>{ManageSchedules();RefreshBudget();});
        AddMenu(bills,"Review due occurrences...",()=>OccurrenceWindow().ShowDialog());
        var analysis=Group(menu,"_Analysis");AddMenu(analysis,"_Compare budgets...",OpenBudgetComparison);
        var reports=Group(menu,"_Reports");
        InstallReportLibrary(reports);
        AddMenu(reports,"Budget by group...",WorkingBudget);
        AddMenu(reports,"Income and spending...",()=>OpenActivity("Category","All"));
        AddMenu(reports,"Spending by payee...",()=>OpenActivity("Payee","Expenses"));
        AddMenu(reports,"Monthly income and expenses...",()=>OpenActivity("Month","All"));
        AddMenu(reports,"Compare periods...",()=>OpenActivity("Category","All",true));
        AddMenu(reports,"_Assets and liabilities",()=>{if(tabs.SelectedIndex==6)ShowAssets();else tabs.SelectedIndex=6;});
        AddMenu(reports,"Net _worth over time",()=>OpenWorthHistory());
        AddMenu(reports,"Manage categories...",ManageCategories);
        AddMenu(reports,"_Monthly budget",()=>OpenMonthly(false));AddMenu(reports,"A_nnual budget",OpenAnnual);
        AddMenu(reports,"_Budget check...",OpenBudgetCheck);AddMenu(reports,"Spending by _category",OpenSpendingReport);AddMenu(reports,"Spending report _filters...",()=>{OpenSpendingReport();SpendingFilters();});AddMenu(reports,"Balances on date...",BalanceDateForm);AddMenu(reports,"Account _values...",OpenAccountValues);AddMenu(reports,"Forecast vs _Actual",OpenForecastReport);AddMenu(reports,"Fixed-rate loan estimate...",LoanAssumptions);
    }
    void CopyTargets(){
        if(FixedBudget)throw new Exception("Choose calendar months to copy monthly targets.");
        if(PlanId()!=0)throw new Exception("Select Baseline to copy baseline targets from another month.");
        var d=Core.Dict(Core.Call(Core.Req("carry_targets","month",BudgetFirst())));RefreshBudget();
        fileStatus.Content="Copied "+d["copied"]+" missing targets from "+((string)d["source"]).Substring(0,7)+(demo?"   |   Fictional household sample":"");
    }
    void ContextItem(ContextMenu menu,string title,Action command){
        var i=new MenuItem{Header=title};i.Click+=(s,e)=>Safe(command);menu.Items.Add(i);
    }
    static void SelectContextRow(DataGrid grid){
        grid.PreviewMouseRightButtonDown+=(s,e)=>{
            var origin=e.OriginalSource as DependencyObject;
            var row=origin==null?null:ItemsControl.ContainerFromElement(grid,origin) as DataGridRow;
            if(row!=null && !row.IsSelected){grid.SelectedItem=row.Item;row.Focus();}
        };
    }
    void InstallRegisterCommands(){
        SelectContextRow(register);
        var m=new ContextMenu();register.ContextMenu=m;
        InstallReviewCommands(m);
        var edit=WorkflowItem("Edit selected row",editRegisterRow,"F2");m.Items.Add(edit);
        m.Opened+=(s,e)=>{
            var row=register.SelectedItem as Row;
            edit.Visibility=row!=null&&row.Cleared!=null?Visibility.Collapsed:Visibility.Visible;
        };
        m.Items.Add(WorkflowItem("New transaction...",newPosting,"Ctrl+N"));m.Items.Add(WorkflowItem("Transfer...",moveCash,"Ctrl+T"));
        InstallPayeeCommands(m);
        ContextItem(m,"Create rule from this transaction…",CreateTransactionRule);ContextItem(m,"Split...",()=>SplitWindow().ShowDialog());
        ContextItem(m,"Review transfer...",()=>TransferReviewWindow().ShowDialog());
        ContextItem(m,"Allocate loan payment...",OpenLoanAllocation);ContextItem(m,"Transaction evidence...",ViewEvidence);
    }
    void InstallCategoryCommands(){
        SelectContextRow(categoriesGrid);
        var m=new ContextMenu();categoriesGrid.ContextMenu=m;
        m.Items.Add(WorkflowItem("Edit target...",editBudgetTarget,"F2"));ContextItem(m,"Inspect category",()=>ShowInspector("Category"));ContextItem(m,"Show recorded postings",ShowCategoryPostings);
        var actualColumn=categoriesGrid.Columns.Single(c=>Equals(c.Header,"Actual"));
        actualColumn.Header=new TextBlock{Text="Actual",ToolTip="Double-click an actual amount or press Enter in its cell to see the recorded postings."};
        var plannedColumn=categoriesGrid.Columns.Single(c=>Equals(c.Header,"Plan"));
        categoriesGrid.AddHandler(Button.ClickEvent,new RoutedEventHandler((sender,e)=>{
            var button=e.OriginalSource as Button;
            if(button==null||button.Name!="EditPlanAmount")return;
            e.Handled=true;
            var row=button.DataContext as BudgetCategory;
            if(row==null||!categoriesGrid.Items.Contains(row))return;
            categoriesGrid.SelectedItem=row;
            categoriesGrid.CurrentCell=new DataGridCellInfo(row,plannedColumn);
            Safe(()=>EditTarget(false));
        }));
        categoriesGrid.PreviewTextInput+=(s,e)=>{
            if(categoriesGrid.CurrentCell.Column!=plannedColumn||categoriesGrid.SelectedItem==null||!BudgetKeystroke(e))return;
            e.Handled=true;Safe(()=>EditTarget(false,null,e.Text));
        };
        Action inspect=()=>{if(categoriesGrid.CurrentCell.Column==actualColumn)ShowCategoryPostings();
            else if(categoriesGrid.CurrentCell.Column==plannedColumn&&categoriesGrid.SelectedItem!=null)EditTarget(false);
            else ShowInspector("Category");
        };
        categoriesGrid.MouseDoubleClick+=(s,e)=>{
            var cell=AnnualCellAt(e.OriginalSource as DependencyObject);
            if(cell!=null&&cell.Column!=plannedColumn)Safe(inspect);
        };
        categoriesGrid.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F2){e.Handled=true;if(editBudgetTarget.CanExecute(null,this))editBudgetTarget.Execute(null,this);}else if(e.Key==Key.Enter){e.Handled=true;Safe(inspect);}};
        inspectorHost.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;HideInspector();categoriesGrid.Focus();}};
    }
    void UpdateCategoryDetail(){
        var r=categoriesGrid.SelectedItem as BudgetCategory;
        if(r==null){categoryDetail.Text="Choose a category or enter a new monthly target.";return;}
        categoryDetail.Text=r.Name+"    "+r.TargetBasis+(r.Observed?"    Actual "+Core.Money(r.Actual*100)+(r.Source=="unset"?"    No target set":"    Remaining "+Core.Money(r.Remaining*100)):"    Actuals unavailable")+
            "    Forecast "+Core.Money(r.Projected*100)+(r.Source=="unset"?"":"    "+(r.Flow=="Income"?"Forecast less target ":"Target less forecast ")+Core.Money((r.Flow=="Income"?-r.Available:r.Available)*100));
    }
    void ShowCategoryPostings(){
        var r=categoriesGrid.SelectedItem as BudgetCategory;
        if(r==null)throw new Exception("Select a category in the budget grid.");ShowBudgetPostings(r.Name,r.Flow,false);
    }
    void HideInspector(){
        if(inspectorMode!="" && inspectorMode!="Payday" && inspectorRow.ActualHeight>100)inspectorHeight=inspectorRow.ActualHeight;
        inspectorMode="";inspectorHost.Content=null;inspectorRow.MinHeight=0;inspectorRow.Height=new GridLength(0);inspectorDivider.Height=new GridLength(0);
    }
    void ShowInspector(string mode){
        RequireAccount();tabs.SelectedIndex=0;inspectorMode=mode;inspectorRow.MinHeight=115;
        inspectorRow.Height=new GridLength(mode=="Payday"?Math.Min(282,Math.Max(222,ActualHeight*0.4)):Math.Min(inspectorHeight,Math.Max(135,ActualHeight*0.36)));inspectorDivider.Height=new GridLength(5);
        RenderInspector();
        if(mode=="Payday"){
            var end=Controls<TextBox>(inspectorHost).FirstOrDefault(x=>x.Name=="NextPayday");
            if(end!=null){end.Focus();end.SelectAll();return;}
        }
        inspectorHost.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
    static void Detach(UIElement element){
        var parent=VisualTreeHelper.GetParent(element) as Panel;if(parent!=null)parent.Children.Remove(element);
        else {parent=LogicalTreeHelper.GetParent(element) as Panel;if(parent!=null)parent.Children.Remove(element);}
    }
    void RenderInspector(){
        var root=new DockPanel{LastChildFill=true};var head=new DockPanel{Background=Appearance.Get("Chrome")};
        var close=Btn("Close pane",()=>{HideInspector();categoriesGrid.Focus();});DockPanel.SetDock(close,Dock.Right);head.Children.Add(close);
        if(inspectorMode=="Data status"){
            var inbox=Btn("Statement review inbox…",OpenInbox);
            var period=Btn("Period and buffer…",()=>ViewOptions(false));
            DockPanel.SetDock(inbox,Dock.Right);DockPanel.SetDock(period,Dock.Right);
            head.Children.Add(inbox);head.Children.Add(period);
        }
        head.Children.Add(Label(inspectorMode=="Payday"?"Before payday":inspectorMode=="Postings"?"Recorded postings":inspectorMode=="Data status"?"Data status and household totals":inspectorMode+" details"));DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
        var body=new StackPanel{Margin=new Thickness(4)};var line=new WrapPanel();body.Children.Add(line);
        if(inspectorMode=="Postings"){root.Children.Add(BudgetPostingContent());}
        else if(inspectorMode=="Payday"){root.Children.Add(PaydayContent(HideInspector,true));}
        else {
            if(inspectorMode=="Data status"){
                Detach(cashText);body.Children.Insert(0,cashText);
            }else if(inspectorMode=="Category"){
                line.Children.Add(Btn("Edit target...",()=>EditTarget(false)));
                line.Children.Add(Btn("Show recorded postings",ShowCategoryPostings));
                Detach(categoryDetail);UpdateCategoryDetail();body.Children.Add(categoryDetail);
            }else if(inspectorMode=="Scenario"){
                Detach(budgetVariant);line.Children.Add(Label("Dated cash-flow scenario"));line.Children.Add(budgetVariant);
                line.Children.Add(Btn("New...",()=>{ScenarioEditor(null).ShowDialog();RefreshBudget();}));
                line.Children.Add(Btn("Edit...",()=>{ScenarioEditor(EditableVariant()).ShowDialog();RefreshBudget();}));
                line.Children.Add(Btn("Delete...",DeleteScenario));line.Children.Add(Btn("Open calendar",BudgetCalendarOpen));
                line.Children.Add(Btn("What-if workbench...",OpenWorkbench));
            }else{
                Detach(budgetWarnings);budgetWarnings.TextWrapping=TextWrapping.Wrap;body.Children.Add(budgetWarnings);
                line.Children.Add(Btn("Review register",()=>OpenBudgetRegister("",true)));line.Children.Add(Btn("What changed...",()=>ChangesWindow().ShowDialog()));
                line.Children.Add(Btn("Review due...",()=>OccurrenceWindow().ShowDialog()));line.Children.Add(Btn("Reconcile...",CheckBalance));
            }
            root.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        }
        inspectorHost.Content=root;
    }
    void RefreshPaydaySignal(string cutoff){
        paydayCutoff=cutoff;paydaySignal.Text="";paydaySignal.ToolTip=null;
        string end;if(!paydays.TryGetValue(Selected.Id,out end))return;
        if(String.CompareOrdinal(end,cutoff)<=0){paydaySignal.Text="Choose a payday after "+cutoff;return;}
        try{SetPaydaySignal(ReadPayday(cutoff,end,cashBuffer.Text));}
        catch(Exception ex){paydaySignal.Text=ex.Message;}
    }
 }
}
