using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    // Rust returns both category and household totals. A blank target,
    // an unobserved actual and an explicit zero stay distinct on screen.
    sealed class AnnualValue {
        public string Top{get;set;} public string Bottom{get;set;} public string Hint{get;set;}
        public bool Summary{get;set;} public bool Label{get;set;} public bool Total{get;set;}
        public bool Changed{get;set;} public bool Paired{get{return Bottom!=null;}}
        public bool Result{get;set;}
        public string PlanTone{get{return Result?Appearance.ResultTone(Displayed):null;}}
        public string PostedTone{get{return Result?Appearance.ResultTone(Actual):null;}}
        static string Signed(object n){return (n!=null&&Core.Num(n)>0?"+":"")+Digits(n);}
        public bool Group{get;set;} public bool Expandable{get;set;} public bool Expanded{get;set;}
        public Thickness Indent{get;set;}
        public Dictionary<string,object> Layers;
        public object Planned,Actual,Difference,Forecast,Displayed;
        public void Display(int mode){
            if(mode==0)return;
            Displayed=mode==1?Planned:mode==2?Actual:mode==3?Difference:Forecast;
            Top=mode==3||Result?Signed(Displayed):Digits(Displayed);
            Bottom=null;
        }
         public string Source;
        public long[] PostingIds;
        static string Digits(object n){return n==null?"—":(Core.Num(n)/100m).ToString("N2",Core.MoneyCulture);}
        public static AnnualValue Amount(object raw,bool summary,bool total,string scope,bool result=false,bool cycle=false){
            var d=Core.Dict(raw);var plan=d["planned"];var actual=d["actual"];
            string basis=d.ContainsKey("target_source")?(string)d["target_source"]:"";
            return new AnnualValue{
                Result=result,Top=result?Signed(plan):Digits(plan),Bottom=result?Signed(actual):Digits(actual),Planned=plan,Displayed=plan,Actual=actual,Difference=d["difference"],Forecast=d["forecast"],Summary=summary,Total=total,
                Layers=d.ContainsKey("target_layers")?Core.Dict(d["target_layers"]):null,
                PostingIds=d.ContainsKey("posting_ids")?Core.Arr(d["posting_ids"]).Select(Core.Num).ToArray():new long[0],
                Source=basis,Changed=basis=="this_month"||basis=="scenario",
                Hint=scope+"\nPlan  "+(plan==null?"Unset":Core.Money(plan))+(basis==""?"":"   ·   "+AnnualBasis(basis,cycle))+
                    "\nActual  "+(actual==null?"No coverage":Core.Money(actual))+
                    "\nActual less plan  "+Signed(d["difference"])+"    ·    Dated forecast  "+Digits(d["forecast"])
            };
        }
    }
    sealed class AnnualLine {
        public string Category,Flow;
        public bool IsGroup;
        public string Title{get{return IsSummary?Caption.Top:Category;}}
        public AnnualLine Parent;
        public readonly List<AnnualLine> Children=new List<AnnualLine>();
        public string Key{get{return (Flow??"summary")+" / "+Category;}}
        public bool Editable{get{return !IsSummary&&!IsGroup;}}
        public bool IsSummary {get{return Flow==null;}}
        public AnnualValue Caption{get;set;} public AnnualValue Total{get;set;}
        public AnnualValue[] Cells{get;set;}
    }
    sealed class AnnualColumn:DataGridBoundColumn {
        protected override FrameworkElement GenerateElement(DataGridCell cell,object data){
            var view=new ContentPresenter{ContentTemplate=(DataTemplate)cell.FindResource(DisplayIndex==0?"MWAnnualCaption":"MWAnnualCell")};
            BindingOperations.SetBinding(view,ContentPresenter.ContentProperty,Binding);
            return view;
        }
        protected override FrameworkElement GenerateEditingElement(DataGridCell cell,object data){return GenerateElement(cell,data);}
    }
    sealed class AnnualMonth {
        public DateTime Date,Start,End;
        public bool Fixed{get{return Start.Day!=1;}}
        public string Display{get{return Fixed?BudgetSpan(Start,End):Date.ToString("MMMM yyyy");}}
        public string Axis{get{return Fixed?Start.ToString("d MMM"):Date.ToString("MMM");}}
        public string ShortRange{get{return Fixed?Axis+"–"+End.ToString("d MMM"):Date.ToString("MMM yyyy");}}
        public string Code{get{return Date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}}
        public string Status,Through;
        public BudgetPlan Plan;
        public string Name{get{return Plan==null?"Baseline":Plan.Name;}}
        public Dictionary<string,object> Totals;
        public string Coverage{
            get{switch(Status){
                case "covered":return "Covered";
                case "to_date":return "To date";
                case "partial":return "Partial";
                case "future":return "Future";
                default:return "No data";
            }}
        }
        public string Explain{
            get{switch(Status){
                case "covered":return "All open accounts reconciled through period end";
                case "to_date":return "All open accounts reconciled through "+Through;
                case "partial":return "Recorded activity only. Incomplete household coverage through "+Through;
                case "future":return "After the actuals cutoff";
                default:return "No posting or statement evidence for this month";
            }}
        }
        public static AnnualMonth Read(object item){
            var d=Core.Dict(item);long id=Core.Num(d["plan_id"]);
            return new AnnualMonth{Start=BudgetDate(d["start"]),End=BudgetDate(d["end"]),Date=DateTime.ParseExact((string)d["month"],"yyyy-MM-dd",CultureInfo.InvariantCulture),
                Status=(string)d["actual_status"],Through=(string)d["through"],Totals=Core.Dict(d["totals"]),
                Plan=id==0?null:new BudgetPlan{Id=id,Revision=Core.Num(d["plan_revision"]),Name=(string)d["plan_name"]}};
        }
    }

    FrameworkElement monthlySheet,annualSheet;
    bool inAnnual,loadingAnnual;
    long targetRevision;
    DataGrid annualGrid;
    Button annualButton,yearPicker,yearPrevious,yearNext,toMonthly;
    readonly TextBlock annualScope=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(15,0,3,0)};
    readonly TextBlock annualEmpty=new TextBlock{Margin=new Thickness(6,4,6,5),TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed,
        Text="No categories yet. Choose Budget → Set category target to start."};
    AnnualMonth[] annualMonths=new AnnualMonth[0];
    int annualIndex;
    long annualRevision;
    // CurrentCell can be cleared when a realized row loses focus to the
    // chart or a menu. The single selected cell still owns the user's context.
    DataGridCellInfo YearCell{get{
        var current=annualGrid.CurrentCell;
        return !current.IsValid&&annualGrid.SelectedCells.Count==1?annualGrid.SelectedCells[0]:current;
    }}
    AnnualLine SelectedLine{get{return YearCell.Item as AnnualLine;}}
    AnnualMonth SelectedMonth{get{return annualMonths[annualIndex];}}
    bool HasMonthCell{get{return SelectedLine!=null&&YearCell.IsValid&&YearCell.Column.DisplayIndex>=2;}}
    bool CanEditAnnual{get{return HasMonthCell&&SelectedLine.Editable;}}
    bool CanInspectAnnual{get{return HasMonthCell&&!SelectedLine.IsSummary&&SelectedLine.Cells[annualIndex].PostingIds.Length>0;}}

    static FrameworkElement ColumnLabel(string title,string note,string explanation){
        var lines=new StackPanel{ToolTip=explanation,Margin=new Thickness(0,1,0,1)};
        lines.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,TextAlignment=title=="Category"?TextAlignment.Left:TextAlignment.Right});
        lines.Children.Add(new TextBlock{Text=note,Foreground=Appearance.Get("Muted"),FontSize=DesktopType.Helper,TextAlignment=title=="Category"?TextAlignment.Left:TextAlignment.Right});
        AutomationProperties.SetName(lines,title+". "+explanation);
        AutomationProperties.SetHelpText(lines,explanation);
        return lines;
    }
    void AddAnnualColumn(string path,double width,string name){
        var headers=new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader),
            (Style)FindResource(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)));
        headers.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,path=="Caption"?HorizontalAlignment.Left:HorizontalAlignment.Right));
        headers.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(5,3,8,3)));
        var col=new AnnualColumn{Binding=new Binding(path),Header=name,HeaderStyle=headers,Width=width,MinWidth=width,
            CanUserSort=false,CanUserReorder=false};
        annualGrid.Columns.Add(col);
    }
    readonly TextBlock fullResult=new TextBlock(),postedResult=new TextBlock(),postedCutoff=new TextBlock();
    Border AnnualResultStrip(){
        var body=new WrapPanel{Margin=new Thickness(7,3,6,4)};
        body.Children.Add(new TextBlock{Text="Income less spending",FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        foreach(var value in new[]{fullResult,postedResult}){
            var pair=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(26,0,0,0)};
            var caption=value==fullResult?new TextBlock{Text="Full-year plan"}:postedCutoff;
            caption.VerticalAlignment=VerticalAlignment.Center;pair.Children.Add(caption);
            value.Margin=new Thickness(8,0,0,0);value.FontSize=DesktopType.Pane;value.FontWeight=FontWeights.Bold;
            pair.Children.Add(value);body.Children.Add(pair);
        }
        return new Border{Background=Appearance.Get("Stripe"),Child=body,
            ToolTip="Household budget result in "+Core.Unit+". Positive is surplus, negative is shortfall. This is not a bank balance."};
    }
    void SetAnnualResult(AnnualValue total,string through){
        fullResult.Text=Core.SignedMoney(total.Planned);postedResult.Text=Core.SignedMoney(total.Actual);
        fullResult.Foreground=Appearance.Get(total.PlanTone);postedResult.Foreground=Appearance.Get(total.PostedTone);
        postedCutoff.Text="Posted through "+through;
        postedResult.ToolTip=total.Actual==null?"No recorded actuals through this cutoff.":"Only observed activity through the cutoff is included.";
        AutomationProperties.SetName(fullResult,"Full-year budget plan "+fullResult.Text);
        AutomationProperties.SetName(postedResult,postedCutoff.Text+" "+postedResult.Text);
    }
    readonly ComboBox annualMode=new ComboBox{Name="AnnualMeasure",Width=128,Margin=new Thickness(3,1,3,1),
        ItemsSource=new[]{"Plan / Actual","Plan","Actual","Difference","Forecast"},SelectedIndex=0};
    FrameworkElement AnnualSurface(){
        var panel=new DockPanel{Margin=new Thickness(5)};
        var head=DesktopChrome.Bar();
        DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
        yearPrevious=ContextButton("PreviousBudgetYear","Previous budget year (Alt+Left)",()=>ShiftYear(-1));
        yearNext=ContextButton("NextBudgetYear","Next budget year (Alt+Right)",()=>ShiftYear(1));
        DesktopChrome.Icon(yearPrevious,DesktopChrome.Back,(string)yearPrevious.ToolTip);
        DesktopChrome.Icon(yearNext,DesktopChrome.Forward,(string)yearNext.ToolTip);
        yearPicker=ContextButton("BudgetYear","Choose budget year",ChooseYear);
        yearPicker.FontSize=DesktopType.Pane;yearPicker.FontWeight=FontWeights.SemiBold;
        head.Children.Add(yearPrevious);head.Children.Add(yearPicker);head.Children.Add(yearNext);
        toMonthly=ContextButton("OpenMonthlyBudget","Open selected period in Monthly budget",()=>OpenMonthly(false));
        DesktopChrome.Tool(toMonthly,DesktopChrome.Calendar);DockPanel.SetDock(toMonthly,Dock.Right);head.Children.Add(toMonthly);
        var history=ContextButton("BudgetEdits","Review and undo budget target changes",BudgetHistory);
        history.Content="History…";DesktopChrome.Tool(history,DesktopChrome.History);DockPanel.SetDock(history,Dock.Right);head.Children.Add(history);
        DockPanel.SetDock(annualEmpty,Dock.Top);panel.Children.Add(annualEmpty);
        AddAnnualDetailsButton(head);
        AutomationProperties.SetName(annualMode,"Annual budget view");
        annualMode.ToolTip="Difference = recorded actual less plan in comparable periods. Forecast = posted plus dated commitments, with no estimate for missing activity. Baseline schedules only.";
        annualMode.SelectionChanged+=(s,e)=>{if(inAnnual&&!loadingAnnual)Safe(()=>RefreshAnnual(SelectedMonth.Date,SelectedLine));};
        head.Children.Add(annualMode);
        AddAnnualDetailsPane(panel);
        AddAnnualChart(head,panel);head.Children.Add(annualScope);
        var strip=AnnualResultStrip();DockPanel.SetDock(strip,Dock.Bottom);panel.Children.Add(strip);
        annualGrid=GridBase();annualGrid.Name="AnnualBudgetGrid";annualGrid.AutoGenerateColumns=false;
        annualGrid.HeadersVisibility=DataGridHeadersVisibility.Column;annualGrid.SelectionUnit=DataGridSelectionUnit.Cell;
        annualGrid.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>{
            if(inAnnual&&e.ViewportWidthChange!=0)BalanceAnnualWidths();
        }));
        ApplyLedgerSurface(annualGrid);
        VirtualizingPanel.SetScrollUnit(annualGrid,ScrollUnit.Item);
        annualGrid.RowHeight=Math.Ceiling(DesktopType.AnnualLine*2)+1;annualGrid.CanUserReorderColumns=false;annualGrid.EnableColumnVirtualization=false;
        AutomationProperties.SetName(annualGrid,"Calendar year household budget. Plan above recorded actual in "+Core.Unit+".");
        AutomationProperties.SetHelpText(annualGrid,"Arrows select a cell. F4 shows details. Space toggles a group. F2 edits a category. Enter opens Monthly. Shift+Enter inspects postings. Ctrl+G toggles the chart. Marked targets are overrides. A dash means unset or unavailable.");
        panel.Children.Add(annualGrid);
        AddAnnualColumn("Caption",187,"Category");AddAnnualColumn("Total",96,"Year total");
        for(int i=0;i<12;i++)AddAnnualColumn("Cells["+i+"]",73,"Month");
        annualGrid.FrozenColumnCount=2;
        annualGrid.SizeChanged+=(s,e)=>{
            if(!inAnnual)return;
            BalanceAnnualWidths();FitAnnualChart();
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(RevealYearCell));
        };
        annualGrid.CurrentCellChanged+=(s,e)=>{if(!loadingAnnual&&inAnnual)AnnualSelectionChanged();};
        AnnualGridCommands();AnnualTreeCommands();
        return panel;
    }

    void AnnualSelectionChanged(){
        if(annualMonths.Length!=12)return;
        if(HasMonthCell)annualIndex=YearCell.Column.DisplayIndex-2;
        var m=SelectedMonth;var line=SelectedLine;
        if(annualPlot.Visibility==Visibility.Visible&&line!=null)annualPlot.Show(line,annualMonths,annualIndex);
        toMonthly.Content="Monthly · "+m.ShortRange;
        UpdateAnnualDetails();
    }
    FrameworkElement BudgetSurfaces(FrameworkElement monthly){
        var host=new Grid();monthlySheet=monthly;host.Children.Add(monthly);
        annualSheet=AnnualSurface();annualSheet.Visibility=Visibility.Collapsed;host.Children.Add(annualSheet);
        tabs.SelectionChanged+=(s,e)=>{if(e.OriginalSource==tabs && tabs.SelectedIndex!=0 && inAnnual)LeaveAnnual();};
        return host;
    }
    void LeaveAnnual(){
        annualPlot.Visibility=Visibility.Collapsed;DesktopChrome.Active(chartToggle,false);
        SetAnnualDetails(false);inAnnual=false;annualSheet.Visibility=Visibility.Collapsed;monthlySheet.Visibility=Visibility.Visible;
    }
    void OpenAnnual(){
        RequireAccount();tabs.SelectedIndex=0;
        if(inAnnual){RefreshAnnual(SelectedMonth.Date,SelectedLine);return;}
        var selected=categoriesGrid.SelectedItem as BudgetCategory;
        var keep=selected==null?null:new AnnualLine{Category=selected.Name,Flow=selected.Flow};
        RefreshAnnual(MonthDate(budgetMonth.Text),keep);
    }
    void ShiftYear(int delta){
        var current=SelectedMonth.Date;
        if(current.Year+delta>=1&&current.Year+delta<=9998)RefreshAnnual(current.AddYears(delta),SelectedLine);
    }
    void ChooseYear(){
        var f=new EntryForm("Choose budget year",(FixedBudget?"Twelve cycles starting in the chosen year. ":"Calendar months from January to December. ")+"The actuals cutoff stays at "+asOf.Text+".");
        var box=new TextBox{Name="AnnualYear",Text=SelectedMonth.Date.Year.ToString(CultureInfo.InvariantCulture)};
        f.Field("_Year",box);box.SelectAll();
        f.Finish("Go to year",()=>{
            int year;
            if(!Int32.TryParse(box.Text,out year)||year<1||year>9998)throw new Exception("Enter a year from 1 to 9998.");
            return ()=>Safe(()=>RefreshAnnual(new DateTime(year,annualIndex+1,1),SelectedLine));
        });
        Present(f);
    }
    void RefreshAnnual(DateTime date,AnnualLine keep){
        RequireAccount();LoadBudgetSelection();
        string prefix=date.ToString("yyyy-",CultureInfo.InvariantCulture);
        var plans=selection.Plans.Where(p=>!FixedBudget&&p.Key.StartsWith(prefix,StringComparison.Ordinal)).Select(p=>
            new Dictionary<string,object>{{"month",p.Key+"-01"},{"plan_id",p.Value}}).ToArray();
        var sheet=Core.Dict(AccountAction(0,"budget_year","anchor_day",budgetDay,"year",date.Year,"as_of",asOf.Text,"plans",plans)["sheet"]);
        var months=Core.Arr(sheet["months"]).Select(AnnualMonth.Read).ToArray();
        if(months.Length!=12)throw new Exception("This budget year is incomplete. Refresh the sheet.");
        var totals=Core.Dict(sheet["totals"]);
        var rows=new List<AnnualLine>();
        foreach(string key in new[]{"income","expenses","surplus"}){
            string name=key=="income"?"Income":key=="expenses"?"Spending":"Surplus";
            bool result=key=="surplus";
            string label=result?"Surplus / shortfall":name;
            rows.Add(new AnnualLine{Category=name,
                Caption=new AnnualValue{Label=true,Summary=true,Top=label,Result=result,Bottom=key=="expenses"?"Includes group caps":key=="income"?"Household":"Income less spending",
                    Hint=key=="expenses"?"Spending plan includes group caps once. See Monthly for their allocations.":label},
                Total=AnnualValue.Amount(totals[key],true,true,label+"   ·   Year total",result),
                Cells=months.Select(m=>AnnualValue.Amount(m.Totals[key],true,false,label+"   ·   "+m.Display+"   ·   "+m.Name,result)).ToArray()});
        }
        string last=months[11].End.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        SetAnnualResult(rows.Single(r=>r.Total.Result).Total,String.CompareOrdinal(asOf.Text,last)<0?asOf.Text:last);
        ReadAnnualTree(sheet,months,rows);
        foreach(var line in annualTree){
            line.Total.Display(annualMode.SelectedIndex);
            foreach(var value in line.Cells)value.Display(annualMode.SelectedIndex);
        }
        loadingAnnual=true;
        try{
            annualMonths=months;annualIndex=date.Month-1;annualRevision=Core.Num(sheet["history_revision"]);
            inAnnual=true;monthlySheet.Visibility=Visibility.Collapsed;annualSheet.Visibility=Visibility.Visible;
            yearPrevious.IsEnabled=date.Year>1;yearNext.IsEnabled=date.Year<9998;
            yearPicker.Content="Annual   "+date.ToString("yyyy",CultureInfo.InvariantCulture)+"  ▾";
            annualScope.Text=FixedBudget?"Fixed · "+BudgetSpan(months[0].Start,months[11].End)+" · "+Core.Unit:"Household "+Core.Unit;
            string measure=(string)annualMode.SelectedItem;
            if(annualMode.SelectedIndex==4)annualScope.Text="Posted + dated commitments · "+Core.Unit;
            if(annualMode.SelectedIndex==3)annualScope.Text="Actual less plan · "+Core.Unit;
            AutomationProperties.SetName(annualGrid,annualScope.Text+". "+measure);
            annualScope.ToolTip="Posted activity through "+asOf.Text+". Periods follow posting dates regardless of payday timing.";
            annualGrid.Columns[0].Header=ColumnLabel("Category","",(string)annualMode.ToolTip);
            annualGrid.Columns[1].Header=ColumnLabel("Year total","",measure+" · "+postedCutoff.Text);
            string scenarios=String.Join(", ",months.Where(m=>m.Plan!=null).Select(m=>m.Date.ToString("MMM")+" – "+m.Name));
            annualEmpty.Visibility=annualTree.Count==3?Visibility.Visible:Visibility.Collapsed;
            yearPlans=scenarios;yearCapacity=totals["unallocated"];
            annualGrid.ItemsSource=null;
            for(int i=0;i<12;i++){
                var m=months[i];
                // Coverage describes posted activity, not whether the target is set.
                annualGrid.Columns[i+2].Header=ColumnLabel(m.Axis+(m.Plan==null?"":" *"),m.Status=="covered"||annualMode.SelectedIndex==1?"":m.Coverage,
                    m.Display+"   ·   "+(m.Plan==null?"Baseline":"Scenario: "+m.Name)+"\n"+m.Explain);
            }
            FitYearColumns(annualTree);
            var selected=keep==null?null:annualTree.FirstOrDefault(r=>r.Category==keep.Category&&r.Flow==keep.Flow&&r.IsGroup==keep.IsGroup);
            if(selected!=null)for(var p=selected.Parent;p!=null;p=p.Parent)foldedAnnual.Remove(p.Key);
            var visible=VisibleAnnualLines();
            annualGrid.ItemsSource=visible;
            SelectMonthCell(selected??visible.FirstOrDefault(r=>r.Editable)??visible[0],annualIndex);
        }finally{loadingAnnual=false;}
        AnnualSelectionChanged();FocusAnnual();
    }
    void FitYearColumns(List<AnnualLine> rows){
        // Keep cents readable even at the minimum window width. Only months scroll.
        var typeface=new Typeface(FontFamily,FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
        for(int i=1;i<14;i++){
            var values=rows.Select(r=>i==1?r.Total:r.Cells[i-2]);
            string longest=values.SelectMany(x=>new[]{x.Top,x.Bottom??""}).OrderByDescending(t=>t.Length).First();
            double digits=new FormattedText(longest,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,typeface,FontSize,ink,VisualTreeHelper.GetDpi(annualGrid).PixelsPerDip).Width;
            var col=annualGrid.Columns[i];col.MinWidth=Math.Max(i==1?96:73,Math.Ceiling(digits)+18);
            col.Width=new DataGridLength(col.MinWidth);
        }
        BalanceAnnualWidths();
    }
    void BalanceAnnualWidths(){
        if(annualGrid.ActualWidth<=0)return;
        var cols=annualGrid.Columns;
        var scroller=VisualControls<ScrollViewer>(annualGrid).FirstOrDefault();
        double bar=scroller!=null&&scroller.ComputedVerticalScrollBarVisibility==Visibility.Visible?SystemParameters.VerticalScrollBarWidth:0;
        double space=annualGrid.ActualWidth-bar-2-cols[0].Width.Value-cols[1].Width.Value;
        double minimum=cols.Skip(2).Max(c=>c.MinWidth);
        int count=Math.Max(1,Math.Min(12,(int)Math.Floor(space/minimum)));
        double pitch=Math.Max(minimum,space/count);
        for(int i=0;i<12;i++){
            var column=cols[i+2];
            double width=Math.Floor((i+1)*pitch)-Math.Floor(i*pitch);
            if(Math.Abs(column.Width.Value-width)>.01)column.Width=width;
        }
    }
    void RevealYearCell(){
        if(!inAnnual||!YearCell.IsValid)return;
        // A realized row can be outside the new viewport after revealing the
        // chart. WPF's cell overload alone then only scrolls the column.
        var cell=YearCell;var item=cell.Item;
        annualGrid.ScrollIntoView(item);
        annualGrid.ScrollIntoView(item,cell.Column);
        RevealItem(annualGrid,annualGrid.Items.IndexOf(item),true);
    }
    void SelectMonthCell(AnnualLine line,int i){
        var cell=new DataGridCellInfo(line,annualGrid.Columns[i+2]);
        annualGrid.CurrentCell=cell;annualGrid.SelectedCells.Clear();annualGrid.SelectedCells.Add(cell);
        RevealYearCell();
    }
    void FocusAnnual(){
        if(!inAnnual||!YearCell.IsValid)return;
        var cell=YearCell;
        if(!annualGrid.CurrentCell.IsValid)annualGrid.CurrentCell=cell;
        RevealYearCell();
        annualGrid.UpdateLayout();
        var control=AnnualCellAt(cell.Column.GetCellContent(cell.Item));
        if(control!=null)control.Focus();else annualGrid.Focus();
        FocusManager.SetFocusedElement(this,(IInputElement)control??annualGrid);
    }
    void OpenMonthly(bool postings){
        if(!inAnnual){tabs.SelectedIndex=0;return;}
        var m=SelectedMonth;var line=SelectedLine;
        if(postings&&!CanInspectAnnual)
            throw new Exception("Select a month with recorded category postings.");
        if((m.End-DateTime.ParseExact(asOf.Text,"yyyy-MM-dd",CultureInfo.InvariantCulture)).TotalDays>3660)
            throw new Exception("Monthly cash projections extend ten years beyond the cutoff. Choose a closer month.");
        LeaveAnnual();HideInspector();branch="";GoToBudgetMonth(m.Date);
        if(line!=null&&!line.IsSummary){
            var row=categoryRows.FirstOrDefault(r=>String.Equals(r.Name,line.Category,StringComparison.OrdinalIgnoreCase)&&r.Flow==line.Flow);
            if(line.IsGroup){
                var group=TreeItems(categoryTree).FirstOrDefault(t=>Equals(t.Tag,line.Category));
                if(group!=null)group.IsSelected=true;
            }else if(row!=null){categoriesGrid.SelectedItem=row;categoriesGrid.ScrollIntoView(row);}
            if(postings)ShowBudgetPostings(line.Category,line.Flow,line.IsGroup);
        }
        if(!postings)categoriesGrid.Focus();
    }
    void ReturnMonthly(){
        if(!inAnnual)return;LeaveAnnual();ReadMonthPlans(true);RefreshBudget();categoriesGrid.Focus();
    }
    void WithMonthly(Action action){
        if(inAnnual)OpenMonthly(false);
        action();
    }
 }
}
