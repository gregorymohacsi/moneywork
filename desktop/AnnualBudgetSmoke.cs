using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    const string Cover="Transport / Insurance";
    const string Tuition="Education / School";
    const string BooksLine="Education / Books";
    static string DecimalText(long cents){return (cents/100m).ToString("0.00",CultureInfo.InvariantCulture);}
    void FixtureDefault(string flow,string category,string amount){
        InvokeMenu(this,"Set category target...");
        Combo(openEntry,"TargetFlow").SelectedItem=flow;Combo(openEntry,"TargetCategory").Text=category;
        Combo(openEntry,"TargetPeriod").SelectedIndex=1;Field(openEntry,"TargetAmount").Text=amount;
        Click(openEntry,"Save target");Check(openEntry==null,"Could not save monthly default for "+category);
    }
    void PrepareAnnual(){
        MakeCashAccount("2027-02-01","1700");
        long cash=Selected.Id;
        long savings=Core.Num(Core.Dict(Core.Call(Core.Req("new_account","name","Fictional holiday fund","kind","Savings","date","2027-02-01","amount","400")))["id"]);
        Func<string,string,string,long,long> post=(date,payee,category,cents)=>
            Core.Num(Core.Dict(Core.Call(Core.Req("add_entry","id",cash,"date",date,"payee",payee,"category",category,"amount",DecimalText(cents))))["id"]);
        var cleared=new List<long>();
        for(int i=3;i<=10;i++){
            var prefix="2027-"+i.ToString("00",CultureInfo.InvariantCulture)+"-";
            cleared.Add(post(prefix+"18","Sample employer","Income / Salary",350000));
            cleared.Add(post(prefix+"19","Sample rental","Home / Rent",-162500));
            cleared.Add(post(prefix+"20","Sample market","Household / Groceries",-46825-315*i));
            cleared.Add(post(prefix+"21","Sample power","Home / Power",-11240-423*i));
            cleared.Add(post(prefix+"22","Sample insurer",Cover,-9000));
            cleared.Add(post(prefix+"23","Sample bus","Transport / Fares",-7890));
        }
        Core.Call(Core.Req("finish_statement","id",cash,"start","2027-02-01","end","2027-10-31","opening","1700","closing","10319.84","cleared",cleared.ToArray()));
        Core.Call(Core.Req("finish_statement","id",savings,"start","2027-02-01","end","2027-10-31","opening","400","closing","400","cleared",new long[0]));
        post("2027-11-02","Sample market","Household / Groceries",-19835);
        Core.Call(Core.Req("transfer","from",cash,"to",savings,"date","2027-11-06","amount","200"));
        long split=post("2027-11-12","Sample stationery",Tuition,-2234);
        Core.Call(Core.Req("save_split","id",cash,"entry_id",split,"revision",0,"parts",new[]{new{category=Tuition,amount="12.34"},new{category=BooksLine,amount="10"}}));
        LoadAccounts();ChooseFixtureAccount("Fictional everyday");
        CalendarPeriod("2027-11","2027-11-15");tabs.SelectedIndex=0;
        CalendarBill("2027-11-18","Sample employer","3500","Income / Salary",true);
        foreach(var bill in new[]{new[]{"2027-11-18","Sample insurer","-90",Cover},new[]{"2027-11-19","Sample rental","-1625","Home / Rent"}}){
            var f=BillEditor(this,null);
            ((TextBox)f.FieldControl("Description")).Text=bill[1];((TextBox)f.FieldControl("First date")).Text=bill[0];
            ((TextBox)f.FieldControl("Amount (negative for bill)")).Text=bill[2];
            ((ComboBox)f.FieldControl("Budget category")).Text=bill[3];
            ((ComboBox)f.FieldControl("Frequency")).SelectedItem="monthly";Click(f,"_Save");
        }
        FixtureDefault("Income","Income / Salary","3500");FixtureDefault("Expense","Home / Rent","1625");
        FixtureDefault("Expense","Household / Groceries","520");FixtureDefault("Expense","Home / Power","150");
        FixtureDefault("Expense","Transport / Fares","85");FixtureDefault("Expense",Tuition,"60");
        FixtureDefault("Expense",BooksLine,"25");FixtureDefault("Expense","Home / Repairs","55");
        FixtureDefault("Expense",Cover,"90");
        InvokeMenu(this,"Save view");
        Check(budgetMonth.Text=="2027-11"&&Selected.Balance==989915,"Wrong November fixture.");
    }
    AnnualLine AnnualRow(string category){return annualGrid.Items.Cast<AnnualLine>().Single(r=>!r.IsGroup&&r.Category==category);}
    BudgetCategory MonthlyRow(string name){return categoryRows.Single(r=>r.Name==name);}
    void AssertCover(long nov,long dec,long total){
        var row=AnnualRow(Cover);
        Check(inAnnual&&row.Cells.Length==12&&Core.Num(row.Cells[10].Planned)==nov&&Core.Num(row.Cells[11].Planned)==dec&&Core.Num(row.Total.Planned)==total,"Unexpected insurance target or annual cents.");
        Check(row.Cells.Take(10).All(x=>x.Source=="monthly_default"&&Core.Num(x.Planned)==9000),"Other months changed.");
        Check(row.Cells[0].Actual==null&&row.Cells[1].Actual!=null&&Core.Num(row.Cells[1].Actual)==0&&row.Cells[11].Actual==null,
            "Missing, covered quiet or future month lost.");
        Check(Core.Num(AnnualRow("Income").Total.Actual)==2800000&&Core.Num(AnnualRow("Spending").Total.Actual)==1960085&&
            Core.Num(AnnualRow("Surplus").Total.Actual)==839915,"Annual household totals double-counted transfers or splits.");
        Check(annualMonths[0].Status=="missing"&&annualMonths[1].Status=="covered"&&annualMonths[10].Status=="partial"&&annualMonths[11].Status=="future","Wrong coverage.");
    }
    void AssertBillUntouched(){
        var due=Core.Arr(Assistant("bills_due","from","2027-11-01","through","2027-12-31")["events"]).Select(Core.Dict)
            .Where(x=>Equals(x["name"],"Sample insurer")).ToList();
        Check(due.Count==2&&due.All(d=>Core.Num(d["cents"])==-9000)&&Equals(due[0]["date"],"2027-11-18")&&Equals(due[1]["date"],"2027-12-18"),
            "Target edits changed a real commitment.");
        var register=Core.Dict(Core.Call(Core.Req("register","id",Selected.Id)));
        Check(Core.Num(register["balance"])==989915,"Budget edit posted cash.");
    }
    void AnnualShot(string folder,string file,int dpi=96,int width=1330){
        var surface=(FrameworkElement)Content;
        surface.Measure(new Size(width,765));surface.Arrange(new Rect(0,0,width,765));surface.UpdateLayout();
        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        RenderElement(surface,Path.Combine(folder,file+".png"),width,765,dpi);
        if(inAnnual){
            Check(annualGrid.FrozenColumnCount==2&&annualGrid.Columns.Count==14&&annualGrid.ActualHeight>=320,"Annual workspace crowded.");
            Check(annualGrid.Columns.Skip(2).All(c=>c.ActualWidth>=72),"A month was squeezed below its minimum.");
            var scope=new TextBlock{Text=annualScope.Text,FontSize=annualScope.FontSize,FontFamily=annualScope.FontFamily};
            scope.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            Check(scope.DesiredSize.Width<=annualScope.ActualWidth+1,"Household scope clipped in "+file);
            var cell=YearCell.Column.GetCellContent(SelectedLine);
            var point=cell.TranslatePoint(new Point(),annualGrid);
            Check(point.X>=annualGrid.Columns[0].ActualWidth+annualGrid.Columns[1].ActualWidth-1&&point.X+cell.ActualWidth<=annualGrid.ActualWidth+1&&
                point.Y>=0&&point.Y+cell.ActualHeight<=annualGrid.ActualHeight+1,
                file+" lost the selected "+SelectedMonth.Code+" cell at "+point+" / "+annualGrid.RenderSize);
            Check(annualGrid.ActualWidth-annualGrid.Columns.Sum(c=>c.ActualWidth)<23,"Unused annual workspace.");
            foreach(var label in VisualControls<TextBlock>(cell))Check(label.ActualHeight>10&&label.ActualWidth>25,"Amount not visible.");
        }
    }
    void AnnualContext(string name){
        var command=annualGrid.ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,name));
        var routed=command as WorkflowMenuItem;
        if(routed!=null)routed.InvokeItem();else command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
    void AnnualShortcut(Key key,ModifierKeys modifiers){
        var binding=InputBindings.OfType<KeyBinding>().Single(b=>b.Key==key&&b.Modifiers==modifiers);
        var command=(RoutedUICommand)binding.Command;
        Check(command.CanExecute(null,this),"Disabled annual shortcut "+key);
        command.Execute(null,this);
    }
    void CheckReviewFocus(){
        var button=FocusManager.GetFocusedElement(openEntry) as Button;
        Check(button!=null&&button.IsDefault&&button.IsEnabled&&Controls<Button>(openEntry).Any(b=>b.IsCancel),"Review lost keyboard approval or cancel.");
    }
    void AnnualRoundTrip(string folder){
        var before=Digest();InvokeMenu(this,"_Annual budget");AssertCover(9000,9000,108000);
        Check(annualIndex==10&&SelectedLine.Category==Cover,"Annual lost the selected month or category.");
        AnnualShot(folder,"87-annual-november");
        Activate(yearNext);Check(SelectedMonth.Code=="2028-11-01"&&AnnualRow(Cover).Total.Actual==null,"Annual year advance faked actuals.");
        AnnualShortcut(Key.Left,ModifierKeys.Alt);Check(SelectedMonth.Code=="2027-11-01"&&SelectedLine.Category==Cover,"Previous year shortcut lost the cell.");
        AnnualShortcut(Key.Right,ModifierKeys.Alt);Check(SelectedMonth.Code=="2028-11-01","Next year shortcut failed.");
        Activate(yearPicker);Field(openEntry,"AnnualYear").Text="0";Click(openEntry,"Go to year");
        Check(openEntry.HasProblem,"Invalid year accepted.");Field(openEntry,"AnnualYear").Text="2027";Click(openEntry,"Go to year");
        Check(SelectedMonth.Code=="2027-11-01","Year jump failed.");
        SelectMonthCell(AnnualRow(Cover),11);
        Press(annualGrid,Key.F2,Keyboard.PreviewKeyDownEvent);
        Check(FocusManager.GetFocusedElement(openEntry)==Field(openEntry,"TargetAmount"),"Annual amount did not have initial focus.");
        Check(Field(openEntry,"TargetAmount").SelectedText=="90.00","Typing did not replace the inherited target.");
        Field(openEntry,"TargetAmount").Text="-1";Click(openEntry,"Save target");
        Check(openEntry.HasProblem,"Negative target accepted.");Click(openEntry,"Cancel");
        Check(before.SequenceEqual(Digest())&&SelectedMonth.Code=="2027-12-01","Navigation or cancelled form wrote data.");
        Check(FocusManager.GetFocusedElement(this) is DataGridCell,"Cancel did not return focus to the selected month.");
        InvokeMenu(this,"Edit _target...");Field(openEntry,"TargetAmount").Text="118.37";
        CaptureEntry(openEntry,Path.Combine(folder,"88-annual-december-edit.png"));Click(openEntry,"Save target");
        AssertCover(9000,11837,110837);
        Check(annualIndex==11&&budgetMonth.Text=="2027-11","Editing a future month advanced the November context.");
        Press(annualGrid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(!inAnnual&&budgetMonth.Text=="2027-12"&&asOf.Text=="2027-11-15"&&MonthlyRow(Cover).Planned==118.37m&&MonthlyRow(Cover).DisplayActual==null&&
            categoriesGrid.SelectedItem==MonthlyRow(Cover),"Annual -> Monthly amount, cutoff or selected row failed.");
        AnnualShot(folder,"89-monthly-december",120,1190);
        TreeItems(categoryTree).Single(t=>Equals(t.Tag,"Transport")).IsSelected=true;
        Check(cashText.Text.Contains("After cutoff")&&groupSummary.Text.Contains("After cutoff")&&
            !cashText.Text.Contains("Expenses $0.00")&&!groupSummary.Text.Contains("Spent $0.00"),
            "A future month displayed zero spending in the group or data details.");
        TreeItems(categoryTree).Single(t=>Equals(t.Tag,"")).IsSelected=true;
        categoriesGrid.SelectedItem=MonthlyRow(Cover);
        Press(categoriesGrid,Key.F2,Keyboard.PreviewKeyDownEvent);Field(openEntry,"TargetAmount").Text="103.21";Click(openEntry,"Save target");
        Activate(annualButton);AssertCover(9000,10321,109321);AnnualShot(folder,"90-annual-return",120);
        Check(Core.Num(AnnualRow("Spending").Total.Planned)==3133321,"Wrong plan total after Monthly -> Annual.");
        AssertBillUntouched();
    }
    string AnnualCursor(){
        return "plot="+annualPlot.Index+" month="+annualIndex+" valid="+annualGrid.CurrentCell.IsValid+
            " column="+(annualGrid.CurrentColumn==null?"none":annualGrid.CurrentColumn.DisplayIndex.ToString())+
            " row="+(SelectedLine==null?"none":SelectedLine.Category)+" selection="+annualGrid.SelectedCells.Count+
            " focus="+(FocusManager.GetFocusedElement(this)==annualPlot?"chart":"grid");
    }
    void CheckAnnualBottom(string label){
        Check(annualViewport!=null,"Missing Annual viewport.");
        var line=AnnualRow("Surplus");
        var row=annualGrid.ItemContainerGenerator.ContainerFromItem(line) as DataGridRow;
        double y=row==null?-1:row.TranslatePoint(new Point(),annualViewport).Y;
        Check(row!=null&&y>=-.5&&y+row.ActualHeight<=annualViewport.ActualHeight+.5,
            label+" clipped Surplus. Top "+y+", viewport "+annualViewport.ActualHeight+", plot "+annualPlot.ActualHeight);
        CheckPinnedResult(label);
        var figures=VisualControls<TextBlock>(row).Where(t=>t.Text=="Posted"||t.Text==line.Cells[10].Bottom).ToArray();
        Check(figures.Length>=2&&figures.All(t=>t.TranslatePoint(new Point(0,t.ActualHeight),annualViewport).Y<=annualViewport.ActualHeight+.5),
            label+" hid a posted amount at the bottom of Annual. "+String.Join(", ",figures.Select(t=>t.Text+" at "+t.TranslatePoint(new Point(0,t.ActualHeight),annualViewport).Y))+" / "+annualViewport.ActualHeight);
    }
    void CheckPinnedResult(string label){
        Check(fullResult.Text=="+$10,680.00"&&postedResult.Text=="+$8,399.15"&&postedCutoff.Text=="Posted through 2027-11-15","Wrong year result in "+label);
        foreach(var v in new[]{fullResult,postedResult,postedCutoff}){
            var pt=v.TranslatePoint(new Point(),annualGrid);
            Check(pt.Y>=annualGrid.ActualHeight-.5&&pt.Y+v.ActualHeight<=annualPlot.TranslatePoint(new Point(),annualGrid).Y+.5&&
                pt.X>=0&&pt.X+v.DesiredSize.Width<=annualGrid.ActualWidth+.5&&v.ActualHeight>=15,"Pinned result clipped in "+label);
        }
    }
    void ShortAnnualCharts(string folder){
        var root=(FrameworkElement)Content;
        foreach(int dpi in new[]{96,120,144}){
            int width=dpi==96?1100:912,height=dpi==96?640:dpi==120?597:554;
            root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
            Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            Press(annualPlot,Key.End,Keyboard.KeyDownEvent);
            Press(annualPlot,Key.Left,Keyboard.KeyDownEvent);
            RenderElement(root,Path.Combine(folder,"111-annual-short-"+dpi+".png"),width,height,dpi);
            Check(annualIndex==10&&SelectedLine==AnnualRow("Surplus")&&annualPlot.Line==SelectedLine,
                "Keyboard selection lost the Surplus row.");
            CheckAnnualBottom("Short "+dpi);
            var scroll=VisualControls<ScrollViewer>(annualGrid).First();scroll.ScrollToTop();root.UpdateLayout();
            Check(scroll.VerticalOffset==0,"Cannot reach top of Annual.");
            CheckPinnedResult("Scrolled to top "+dpi);
            if(dpi==120)RenderElement(root,Path.Combine(folder,"112-annual-pinned.png"),width,height,dpi);
            scroll.ScrollToBottom();root.UpdateLayout();
        }
    }
    void CheckAnnualChart(string folder){
        var before=Digest();
        AnnualShortcut(Key.G,ModifierKeys.Control);
        AnnualShot(folder,"97-annual-chart",120);
        CheckAnnualBottom("Insurance selected at 1330x765");
        Check(FocusManager.GetFocusedElement(this)==annualPlot&&System.Windows.Automation.AutomationProperties.GetHelpText(annualPlot).Contains("Escape"),"Chart did not expose its keyboard controls.");
        Check(annualPlot.Visibility==Visibility.Visible&&annualPlot.Line==AnnualRow(Cover)&&annualPlot.Index==10&&
            System.Windows.Automation.AutomationProperties.GetName(annualPlot).Contains("$45.00"),"Chart selection did not use grid data.");
        Press(annualPlot,Key.Right,Keyboard.KeyDownEvent);
        Check(annualIndex==11&&SelectedLine.Category==Cover&&annualPlot.Index==11&&annualPlot.Line.Cells[11].Actual==null,
            "Chart arrow or missing month failed.");
        Press(annualPlot,Key.Right,Keyboard.KeyDownEvent);Check(annualIndex==11,"Chart moved beyond December.");
        Press(annualPlot,Key.Home,Keyboard.KeyDownEvent);Check(annualIndex==0,"Chart Home did not reach January.");
        Press(annualPlot,Key.Left,Keyboard.KeyDownEvent);Check(annualIndex==0,"Chart moved before January.");
        annualPlot.Pick(new Point(annualPlot.Center(1),70));
        Check(annualIndex==1&&annualPlot.Line.Cells[1].Actual!=null&&Core.Num(annualPlot.Line.Cells[1].Actual)==0,"Chart confused quiet February with missing January.");
        SelectMonthCell(AnnualRow("Surplus"),10);
        Check(annualPlot.Line==SelectedLine&&Core.Num(annualPlot.Line.Cells[10].Actual)==-22069,"Signed surplus chart changed the November result.");
        AnnualShot(folder,"98-annual-surplus",144,900);
        CheckAnnualBottom("Surplus selected at 900x765");
        ShortAnnualCharts(folder);
        SelectMonthCell(AnnualRow("Spending"),8);
        AnnualShot(folder,"99-spending-chart",96);
        annualPlot.Pick(new Point(annualPlot.Center(10),90));
        Check(annualIndex==10&&annualPlot.Index==10,"Pointer mapping did not select November.");
        SelectMonthCell(AnnualRow(Cover),10);
        RenderMatrix(folder,"annual-chart",(FrameworkElement)Content,1330,765);
        Press(annualPlot,Key.Escape,Keyboard.KeyDownEvent);
        Check(inAnnual&&annualPlot.Visibility==Visibility.Collapsed&&before.SequenceEqual(Digest()),"Chart navigation wrote data or left Annual.");
        Check(FocusManager.GetFocusedElement(this) is DataGridCell&&System.Windows.Automation.AutomationProperties.GetHelpText(annualGrid).Contains("F2"),"Chart did not return focus to the cell.");
        Activate(chartToggle);
        Check(annualPlot.Visibility==Visibility.Visible&&annualPlot.Index==10&&SelectedLine!=null&&SelectedLine.Category==Cover,
            "Reopening the chart lost the selected insurance row. "+AnnualCursor());
        Press(annualPlot,Key.End,Keyboard.KeyDownEvent);
        Check(annualIndex==11&&annualPlot.Index==11&&SelectedLine!=null&&SelectedLine.Category==Cover,
            "End did not select December insurance. "+AnnualCursor());
        Press(annualPlot,Key.Enter,Keyboard.KeyDownEvent);
        Check(!inAnnual&&budgetMonth.Text=="2027-12","Chart did not drill into the chosen month, inAnnual="+inAnnual+" month="+budgetMonth.Text);
        var focused=categoriesGrid.SelectedItem as BudgetCategory;
        Check(focused==MonthlyRow(Cover),"Chart lost the monthly category, got "+(focused==null?"none":focused.Name));
        AnnualShortcut(Key.B,ModifierKeys.Control|ModifierKeys.Shift);SelectMonthCell(AnnualRow(Cover),10);
        Check(before.SequenceEqual(Digest()),"Chart drill altered the money file.");
    }
    void AnnualMoveJourney(string folder){
        Check(budgetMonth.Text=="2027-12"&&asOf.Text=="2027-11-15"&&MonthlyRow(Cover).Planned==103.21m,"Reopening Monthly lost the dated amount or cutoff.");
        InvokeMenu(this,"_Annual budget");AssertCover(9000,10321,109321);
        SelectMonthCell(AnnualRow(Cover),11);
        Press(annualGrid,Key.F2,Keyboard.PreviewKeyDownEvent);Field(openEntry,"TargetAmount").Text="0";Click(openEntry,"Save target");
        AssertCover(9000,0,99000);Check(HasOverride(),"Zero should still be an override.");
        var digest=Digest();Press(annualGrid,Key.Delete,Keyboard.PreviewKeyDownEvent);CheckReviewFocus();
        Check(Controls<TextBlock>(openEntry).Any(t=>t.Text.Contains("$0.00")&&t.Text.Contains("$90.00")),"Reset did not name the original zero and inherited replacement.");
        CaptureEntry(openEntry,Path.Combine(folder,"90-reset-zero.png"));Click(openEntry,"Cancel");
        Check(digest.SequenceEqual(Digest()),"Cancelled reset wrote a target.");
        Press(annualGrid,Key.Delete,Keyboard.PreviewKeyDownEvent);Click(openEntry,"Reset target");
        AssertCover(9000,9000,108000);Check(!HasOverride(),"Reset did not restore monthly default.");
        SelectMonthCell(AnnualRow(Cover),10);
        digest=Digest();AnnualContext("Move target between months...");
        Field(openEntry,"TargetMoveAmount").Text="91";Click(openEntry,"Preview move");
        Check(openEntry.HasProblem,"Allowed moving too much.");
        Field(openEntry,"TargetMoveAmount").Text="45";Click(openEntry,"Preview move");Click(openEntry,"Cancel");
        Check(digest.SequenceEqual(Digest()),"Preview or cancelled move wrote a target.");
        MoveInsurance();
        CaptureEntry(openEntry,Path.Combine(folder,"91-review-move.png"));
        Click(openEntry,"Move target");AssertCover(4500,13500,108000);
        Check(Core.Num(AnnualRow("Spending").Total.Planned)==3132000,"Move changed the annual household budget.");
        AnnualShot(folder,"92-annual-moved");
        RenderMatrix(folder,"annual",(FrameworkElement)Content,1330,765);
        AnnualShot(folder,"92-annual-narrow",144,900);
        CheckAnnualChart(folder);
        InvokeMenu(this,"Target _history and undo...");
        Check(FocusManager.GetFocusedElement(openEntry) is ListBox,"History did not focus the change list.");
        var content=(FrameworkElement)openEntry.Content;content.Measure(new Size(635,Double.PositiveInfinity));
        RenderElement(content,Path.Combine(folder,"93-target-history.png"),635,(int)Math.Ceiling(content.DesiredSize.Height),120);
        digest=Digest();Click(openEntry,"Review undo...");CheckReviewFocus();Click(openEntry,"Cancel");
        Check(digest.SequenceEqual(Digest()),"Review of undo wrote data.");
        AnnualContext("Target history and undo...");Click(openEntry,"Review undo...");Click(openEntry,"Undo edit");
        AssertCover(9000,9000,108000);
        Check(AnnualRow(Cover).Cells.All(c=>c.Source=="monthly_default"),"Undo should restore inheritance.");
        MoveInsurance(true);Click(openEntry,"Move target");AssertCover(4500,13500,108000);AssertBillUntouched();
        SelectMonthCell(AnnualRow(BooksLine),11);Activate(toMonthly);
        Check(MonthlyRow(Cover).Planned==135&&MonthlyRow(Cover).Projected==90,"Budget target changed the December bill.");
        EnterPlanName("Fictional school break");categoriesGrid.SelectedItem=MonthlyRow(BooksLine);
        InvokeMenu(this,"Edit _target...");Field(openEntry,"TargetAmount").Text="67.89";Click(openEntry,"Save target");
        long plan=PlanId();
        Activate(annualButton);SelectMonthCell(AnnualRow(BooksLine),11);
        Check(SelectedMonth.Plan.Id==plan&&annualMonths[10].Plan==null&&Core.Num(AnnualRow(BooksLine).Cells[11].Planned)==6789,"Dated scenario lost.");
        Check(!moveBudgetTarget.CanExecute(null,this),"Scenario enabled the baseline move command.");
        InvokeMenu(this,"Edit _target...");Field(openEntry,"TargetAmount").Text="72.01";Click(openEntry,"Save target");
        AnnualShot(folder,"94-annual-scenario",120);
        Activate(toMonthly);Check(PlanId()==plan&&MonthlyRow(BooksLine).Planned==72.01m,"Annual scenario did not reach Monthly.");
        PickContext(planButton,"Baseline");Check(MonthlyRow(BooksLine).Planned==25,"Annual changed baseline via scenario.");
        Activate(annualButton);SelectMonthCell(AnnualRow(Tuition),10);
        long id=AnnualRow(Tuition).Cells[10].PostingIds.Single();
        digest=Digest();AnnualContext("View postings");
        var grid=Controls<DataGrid>(inspectorHost).Single(d=>d.Name=="BudgetPostingRows");
        var actual=grid.Items.Cast<BudgetPosting>().Single();
        Check(budgetMonth.Text=="2027-11"&&actual.Id==id&&actual.Amount==-12.34m&&MonthlyRow(Cover).Planned==45&&MonthlyRow(Cover).Projected==90,"November posting or bill wrong.");
        AnnualShot(folder,"95-monthly-postings",96);
        grid.SelectedItem=actual;Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(tabs.SelectedIndex==1&&((Row)register.SelectedItem).Id==id&&((Row)register.SelectedItem).Payment==22.34m&&digest.SequenceEqual(Digest()),"Wrong split posting or drill changed file.");
        tabs.SelectedIndex=0;InvokeMenu(this,"Save view");
    }
    void MoveInsurance(bool shortcut=false){
        if(shortcut)AnnualShortcut(Key.M,ModifierKeys.Control);
        else InvokeMenu(this,"Mo_ve target between months...");
        Check(Combo(openEntry,"MoveToMonth").Text.Contains("December"),"Destination must be December.");
        Field(openEntry,"TargetMoveAmount").Text="45";Click(openEntry,"Preview move");
        Check(openEntry.Title=="Review target move","Missing review.");CheckReviewFocus();
    }
    static void ExerciseMixedResult(string folder){
        string previous=Core.Db,path=Path.Combine(Path.GetTempPath(),"Moneywork-Result-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(path,true);w.MakeCashAccount("2027-01-01","700");
            foreach(var e in new[]{new[]{"2027-01-15","Home / Power","-50"},new[]{"2027-02-16","Income / Salary","150"},new[]{"2027-02-17","Home / Power","-150"}})
                Core.Call(Core.Req("add_entry","id",w.Selected.Id,"date",e[0],"payee","Sample "+e[1],"category",e[1],"amount",e[2]));
            w.LoadAccounts();w.PaydayPeriod("2027-03-31","0");
            w.FixtureDefault("Income","Income / Salary","200");w.FixtureDefault("Expense","Home / Power","100");
            InvokeMenu(w,"_Annual budget");
            for(int i=1;i<=2;i++){
                w.SelectMonthCell(w.AnnualRow("Home / Power"),i);Press(w.annualGrid,Key.F2,Keyboard.PreviewKeyDownEvent);
                Field(w.openEntry,"TargetAmount").Text=i==1?"250":"200";Click(w.openEntry,"Save target");
                Check(w.openEntry==null,"Result fixture could not edit month.");
            }
            var before=Digest();var result=w.AnnualRow("Surplus");w.SelectMonthCell(result,0);
            w.AnnualShortcut(Key.G,ModifierKeys.Control);
            Check(w.postedResult.Text=="-$50.00"&&w.fullResult.Text=="+$950.00"&&w.Selected.Balance==65000,
                "Budget shortfall confused with posted cash.");
            var cells=result.Cells;
            Check(cells[0].Top=="+100.00"&&cells[0].Bottom=="-50.00"&&cells[1].Top=="-50.00"&&cells[1].Bottom=="0.00"&&
                cells[2].Top=="0.00"&&cells[2].Bottom=="—"&&cells[3].Bottom=="—","Signed, zero or missing results wrong.");
            w.AnnualShot(folder,"113-annual-mixed",96);
            w.RenderMatrix(folder,"annual-result",(FrameworkElement)w.Content,1330,700);
            Check(before.SequenceEqual(Digest()),"Mixed chart changed ledger.");
            File.Copy(path,Path.Combine(folder,"walkthrough","Fictional-result.sqlite"),true);
        }finally{if(w!=null)w.Close();Core.Db=previous;File.Delete(path);}
    }
    void CheckResultInk(string file){
        CheckContrast("ResultGain","Stripe");CheckContrast("Danger","Stripe");
        CheckContrast("ResultGain","Paper");CheckContrast("Danger","Paper");
        string[] tones={"ResultGain","Danger","Danger","Ink","Ink","Ink"};
        for(int i=0;i<3;i++){
            var cell=annualGrid.Columns[2+i].GetCellContent(AnnualRow("Surplus"));
            var texts=VisualControls<TextBlock>(cell).OrderBy(t=>t.TranslatePoint(new Point(),cell).Y).ToArray();
            Check(texts.Length==2,"Missing result line in "+file);
            for(int j=0;j<2;j++){
                var t=texts[j];var pt=t.TranslatePoint(new Point(),cell);
                var ink=(System.Windows.Media.SolidColorBrush)t.Foreground;
                Check(ink.Color==Appearance.Get(tones[2*i+j]).Color&&pt.Y>=-.5&&pt.Y+t.ActualHeight<=cell.ActualHeight+.5&&
                    t.ActualWidth>=48&&t.ActualHeight>=14,"Wrong or clipped result "+t.Text+" in "+file);
            }
        }
    }
    public static void ExerciseAnnualBudget(string folder){
        var old=Core.Db;
        string file=Path.Combine(Path.GetTempPath(),"Moneywork-Annual-"+Guid.NewGuid().ToString("N")+".sqlite");
        var copy=Directory.CreateDirectory(Path.Combine(folder,"walkthrough")).FullName;
        MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(file,true);w.PrepareAnnual();w.AnnualRoundTrip(folder);w.Close();
            var digest=Digest();
            w=App.OpenFixtureThroughWelcome(file,false);
            Check(digest.SequenceEqual(Digest()),"Reopening wrote to the budget file.");
            File.Copy(file,Path.Combine(copy,"Fictional-december.sqlite"),true);
            w.AnnualMoveJourney(folder);w.Close();
            digest=Digest();w=App.OpenFixtureThroughWelcome(file,false);
            Check(w.budgetMonth.Text=="2027-11"&&w.MonthlyRow(Cover).Planned==45,"Moved target lost on reopen.");
            Activate(w.annualButton);w.AssertCover(4500,13500,108000);w.AssertBillUntouched();
            w.AnnualShot(folder,"96-reopened-annual",96);
            Press(w.annualGrid,Key.Escape,Keyboard.PreviewKeyDownEvent);
            Check(!w.inAnnual&&w.budgetMonth.Text=="2027-11"&&digest.SequenceEqual(Digest()),"Closing Annual advanced the month or wrote data.");
            File.Copy(file,Path.Combine(copy,"Fictional-annual.sqlite"),true);
        }finally{if(w!=null)w.Close();Core.Db=old;File.Delete(file);}
        ExerciseMixedResult(folder);
    }
 }
}
