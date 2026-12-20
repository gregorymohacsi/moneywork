using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Moneywork {
partial class MainWindow {
    sealed class StartTarget : System.ComponentModel.INotifyPropertyChanged {
        public int Index;
        bool add;
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        public bool Add {
            get{return add;}
            set{
                if(add==value)return;
                add=value;
                if(PropertyChanged!=null){
                    PropertyChanged(this,new System.ComponentModel.PropertyChangedEventArgs("Add"));
                    PropertyChanged(this,new System.ComponentModel.PropertyChangedEventArgs("Action"));
                }
            }
        }
        public bool Missing {get;set;}
        public string Category {get;set;}
        public string Flow {get;set;}
        public decimal Proposed {get;set;}
        public decimal? Existing {get;set;}
        public string Action {get{return Missing?(Add?"Add":"Skip"):"Keep current";}}
    }
    Window smokeStarter;
    readonly StackPanel setupOffer=new StackPanel{Orientation=Orientation.Horizontal,Visibility=Visibility.Collapsed};
    void BuildSetupOffer(DockPanel parent){
        var text=Label("Account ready");text.VerticalAlignment=VerticalAlignment.Center;
        setupOffer.Children.Add(text);
        setupOffer.Children.Add(Btn("Income and bills...",()=>{ManageSchedules();RefreshBudget();}));
        setupOffer.Children.Add(Btn("Set up _budget...",OpenBudgetSetup));
        setupOffer.Children.Add(Btn("Skip",()=>{setupOffer.Visibility=Visibility.Collapsed;register.Focus();}));
        DockAt(parent,setupOffer,Dock.Top);
    }
    void OfferBudgetSetup(){setupOffer.Visibility=Visibility.Visible;}
    void SetSelectedTarget(){
        var preset=emptyBudget.Visibility==Visibility.Visible&&!String.IsNullOrEmpty(branch)&&branch!="Uncategorised"?branch:null;
        EditTarget(true,preset);
    }
    void BuildEmptyBudget(){
        emptyBudget.Children.Add(emptyMessage);
        var commands=new WrapPanel();
        commands.Children.Add(DesktopChrome.Tool(Btn("Set category _target...",SetSelectedTarget),DesktopChrome.Add));
        commands.Children.Add(DesktopChrome.Tool(Btn("Manage categories...",ManageCategories),DesktopChrome.Settings));
        commands.Children.Add(DesktopChrome.Tool(Btn("_Import targets...",ImportTargets),DesktopChrome.Open,"Paste baseline targets for one period"));
        emptyBudget.Children.Add(commands);
    }
    void OpenBudgetSetup(){
        RequireAccount();tabs.SelectedIndex=0;
        if(inAnnual)ReturnMonthly();
        RefreshBudget();SetSelectedTarget();
    }
    void ImportTargets(){BudgetSetupForm(null,budgetDay,MonthDate(budgetMonth.Text));}
    void BudgetSetupForm(string suggestion,int anchor,DateTime targetPeriod){
        RequireAccount();
        var window=new Window{Title="Import targets",Width=700,Height=448,MinWidth=590,MinHeight=390,
            Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        DesktopType.WindowText(window);if(IsLoaded)window.Owner=this;
        var body=new DockPanel();
        window.Content=new Border{Child=body,Padding=new Thickness(14,12,14,10),Background=Appearance.Get("Chrome")};
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,6,0,0)};
        DockAt(body,footer,Dock.Bottom);
        var error=Label("");error.Name="SetupBudgetError";error.TextWrapping=TextWrapping.Wrap;
        error.Foreground=Appearance.Get("Danger");DockAt(body,error,Dock.Bottom);
        var title=DesktopType.Text("MWPaneTitle","Import targets   ·   Baseline   ·   "+Core.Unit);DockAt(body,title,Dock.Top);
        var options=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,6,0,4)};
        DockAt(body,options,Dock.Top);
        var day=new ComboBox{Name="StartOn",MinWidth=135,ItemsSource=Enumerable.Range(1,28)
            .Select(n=>n==1?"Calendar month":"Start on day "+n).ToList(),SelectedIndex=anchor-1};
        options.Children.Add(new Label{Content="_Period",Target=day});
        options.Children.Add(day);
        DateTime chosen=targetPeriod;
        var span=Label("");span.MinWidth=186;span.VerticalAlignment=VerticalAlignment.Center;span.TextAlignment=TextAlignment.Center;
        Func<string> month=()=>chosen.ToString("yyyy-MM-01",CultureInfo.InvariantCulture);
        Action dates=()=>{span.Text=BudgetSpan(ForStartMonth(month(),day.SelectedIndex+1));};
        var prev=Btn("‹",()=>{chosen=chosen.AddMonths(-1);dates();});
        var next=Btn("›",()=>{chosen=chosen.AddMonths(1);dates();});
        foreach(var button in new[]{prev,next}){
            button.MinWidth=27;button.ToolTip=button==prev?"Previous period":"Next period";
            System.Windows.Automation.AutomationProperties.SetName(button,(string)button.ToolTip);
        }
        options.Children.Add(prev);options.Children.Add(span);options.Children.Add(next);
        day.SelectionChanged+=(s,e)=>Safe(dates);dates();
        var hint=Label("");hint.TextWrapping=TextWrapping.Wrap;hint.Margin=new Thickness(2,2,2,9);DockAt(body,hint,Dock.Top);
        var input=new TextBox{Name="PlanLines",AcceptsReturn=true,AcceptsTab=false,Padding=new Thickness(7),MaxLength=16384,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        System.Windows.Automation.AutomationProperties.SetName(input,"Category and period target, one per line");
        var grid=GridBase();
        grid.SizeChanged+=(s,e)=>grid.Columns[1].Width=Math.Max(145,e.NewSize.Width-48-80-108-104-105-22);
        grid.AutoGenerateColumns=false;grid.IsReadOnly=true;grid.CanUserAddRows=false;
        grid.HeadersVisibility=DataGridHeadersVisibility.Column;
        grid.SelectionMode=DataGridSelectionMode.Single;grid.Name="BudgetSetupTargets";
        var box=new FrameworkElementFactory(typeof(CheckBox));
        box.SetValue(CheckBox.HorizontalAlignmentProperty,HorizontalAlignment.Center);
        box.SetValue(CheckBox.VerticalAlignmentProperty,VerticalAlignment.Center);
        box.SetBinding(CheckBox.IsEnabledProperty,new Binding("Missing"));
        box.SetBinding(CheckBox.IsCheckedProperty,new Binding("Add"){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged});
        box.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty,new Binding("Category"));
        grid.Columns.Add(new DataGridTemplateColumn{Header="Add",Width=48,CellTemplate=new DataTemplate{VisualTree=box}});
        AddColumn(grid,"Category","Category",new DataGridLength(1,DataGridLengthUnitType.Star),false);
        grid.Columns[1].MinWidth=145;
        AddColumn(grid,"Flow","Flow",80,false);AddColumn(grid,"Target","Proposed",108,true);
        AddColumn(grid,"Current","Existing",104,true);AddColumn(grid,"Review","Action",105,false);
        var centre=new Grid();centre.Children.Add(input);centre.Children.Add(grid);body.Children.Add(centre);
        var edit=Btn("_Back",()=>{});var review=Btn("_Review",()=>{});var save=Btn("_Save targets",()=>{});
        var cancel=Btn("Cancel",()=>window.Close());cancel.IsCancel=true;
        foreach(var b in new[]{edit,review,save,cancel})footer.Children.Add(b);
        List<StartTarget> rows=null;Dictionary<string,object> approved=null;
        Action<bool> step=second=>{
            error.Text="";options.IsEnabled=!second;review.IsDefault=!second;
            input.Visibility=review.Visibility=second?Visibility.Collapsed:Visibility.Visible;
            grid.Visibility=edit.Visibility=save.Visibility=second?Visibility.Visible:Visibility.Collapsed;
            hint.Text=second?"This baseline period only. Existing targets stay. Untick to skip."+
                (day.SelectedIndex+1==Core.Num(approved["saved_day"])?"":" Saving changes the household cycle."):
                "Paste category and amount columns, or type one line per target. Example: Income / Salary = 1000.";
            var focus=second?(Control)grid:input;FocusManager.SetFocusedElement(window,focus);focus.Focus();
        };
        edit.Click+=(s,e)=>step(false);
        grid.PreviewKeyDown+=(s,e)=>{
            if(e.Key!=Key.Space||e.OriginalSource is CheckBox)return;
            var row=grid.SelectedItem as StartTarget;
            if(row!=null&&row.Missing)row.Add=!row.Add;e.Handled=true;
        };
        review.Click+=(s,e)=>{
            try{
                approved=Core.Dict(AccountAction(0,"preview_budget_setup","month",month(),"anchor_day",day.SelectedIndex+1,"text",input.Text)["review"]);
                rows=Core.Arr(approved["targets"]).Select(Core.Dict).Select((r,i)=>new StartTarget{
                    Index=i,Add=r["current"]==null,Missing=r["current"]==null,Flow=(string)r["flow"],Category=(string)r["category"],
                    Proposed=Core.Num(r["proposed"])/100m,Existing=r["current"]==null?(decimal?)null:Core.Num(r["current"])/100m}).ToList();
                span.Text=BudgetSpan(approved);
                grid.ItemsSource=rows;grid.SelectedIndex=0;save.IsEnabled=rows.Any(r=>r.Missing);step(true);
            }catch(Exception ex){error.Text=ex.Message;}
        };
        save.Click+=(s,e)=>{
            var selected=rows.Where(r=>r.Add&&r.Missing).Select(r=>r.Index).ToArray();
            if(selected.Length==0){error.Text="Choose a missing target to add.";return;}
            try{AccountAction(0,"save_budget_setup","review",approved,"rows",selected,"approve",true);}
            catch(Exception ex){error.Text=ex.Message;return;}
            save.IsEnabled=false;window.Close();
            Safe(()=>{
                setupOffer.Visibility=Visibility.Collapsed;
                budgetDay=day.SelectedIndex+1;HideInspector();branch="";tabs.SelectedIndex=0;
                if(inAnnual)ReturnMonthly();
                budgetMonth.Text=month().Substring(0,7);ReadMonthPlans(true);
                if(!FixedBudget)activePlan=null;
                SaveBudgetSelection();
                RefreshBudget();
                var target=categoryRows.FirstOrDefault(x=>x.Name==rows[selected[0]].Category&&x.Flow==rows[selected[0]].Flow);
                if(target!=null){categoriesGrid.SelectedItem=target;categoriesGrid.ScrollIntoView(target);}
                categoriesGrid.Focus();
            });
        };
        step(false);
        if(suggestion!=null){
            window.Title="Review suggested target";
            input.Text=suggestion;
            review.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        if(App.Smoke)smokeStarter=window;else window.ShowDialog();
    }
}
}
