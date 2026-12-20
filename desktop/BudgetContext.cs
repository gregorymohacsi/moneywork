using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    class BudgetPlan {public bool YearMember;public long Id,Revision; public string Name{get;set;}}
    public class BudgetSelection {public string Month{get;set;} public Dictionary<string,long> Plans{get;set;}}
    string selectionFile,planMonth; BudgetSelection selection;BudgetPlan activePlan;
    readonly List<BudgetPlan> monthPlans=new List<BudgetPlan>();
    static readonly HashSet<string> testSelections=new HashSet<string>();
    public static void CleanTestBudgetSelections(){foreach(var path in testSelections)File.Delete(path);testSelections.Clear();}
    Button monthButton,planButton,forecastButton,previousMonth,nextMonth;
    static DateTime MonthDate(string month){return DateTime.ParseExact(month,"yyyy-MM",CultureInfo.InvariantCulture);}
    void LoadBudgetSelection(){
        if(selectionFile==Core.Db&&selection!=null)return;
        selectionFile=Core.Db;planMonth=null;activePlan=null;monthPlans.Clear();
        selection=new BudgetSelection{Plans=new Dictionary<string,long>()};
        budgetDay=1;
        if(String.IsNullOrEmpty(Core.Db))return;
        budgetDay=(int)Core.Num(BasisAt(BudgetFirst(),null)["saved_day"]);
        string path=SelectionPath();if(!File.Exists(path))return;
        try{var s=new JavaScriptSerializer().Deserialize<BudgetSelection>(File.ReadAllText(path));
            DateTime date;if(s!=null&&s.Plans!=null&&DateTime.TryParseExact(s.Month,"yyyy-MM",CultureInfo.InvariantCulture,DateTimeStyles.None,out date))selection=s;
        }catch(IOException){}catch(ArgumentException){}catch(InvalidOperationException){}
    }
    string SelectionPath(){
        using(var sha=SHA256.Create()){var id=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(Core.Db).ToUpperInvariant()))).Replace("-","");
            return PreferenceFile("budget-context-"+id);}
    }
    void SaveBudgetSelection(){
        string path=SelectionPath();selection.Month=budgetMonth.Text;
        if(activePlan==null)selection.Plans.Remove(budgetMonth.Text);else selection.Plans[budgetMonth.Text]=activePlan.Id;
        WritePreference(path,selection);if(App.Smoke)testSelections.Add(path);
    }
    void RestoreBudgetMonth(){LoadBudgetSelection();if(selection.Month!=null)budgetMonth.Text=selection.Month;}
    void ReadMonthPlans(bool force=false){
        LoadBudgetSelection();if(!force&&planMonth==budgetMonth.Text)return;
        var rows=Core.Arr(Assistant("budget_plans","month",BudgetFirst())["plans"]).Select(Core.Dict);
        monthPlans.Clear();foreach(var r in rows)monthPlans.Add(new BudgetPlan{YearMember=r.ContainsKey("year_member")&&(bool)r["year_member"],Id=Core.Num(r["id"]),Revision=Core.Num(r["revision"]),Name=(string)r["name"]});
        planMonth=budgetMonth.Text;long id;activePlan=selection.Plans.TryGetValue(planMonth,out id)?monthPlans.FirstOrDefault(p=>p.Id==id):null;
    }
    long PlanId(){ReadMonthPlans();return activePlan==null?0:activePlan.Id;}
    void SelectBudgetPlan(BudgetPlan plan){activePlan=plan;SaveBudgetSelection();RefreshBudget();planButton.Focus();}
    void GoToBudgetMonth(DateTime date){
        budgetMonth.Text=date.ToString("yyyy-MM",CultureInfo.InvariantCulture);planMonth=null;
        if(Selected!=null){ReadMonthPlans();SaveBudgetSelection();}RefreshBudget();monthButton.Focus();
    }
    Button ContextButton(string name,string hint,Action action){
        var b=Btn("",action);b.Name=name;b.ToolTip=hint;b.Padding=new Thickness(7,2,7,2);b.Margin=new Thickness(1);b.Background=Brushes.Transparent;b.BorderThickness=new Thickness(0);b.Foreground=Appearance.Get("Ink");
        AutomationProperties.SetName(b,hint);return b;
    }
    Button calendarMonth;
    Button MonthNavigation(Panel panel,bool calendarView){
        string which=calendarView?"Calendar":"Budget";
        Action<int> move=step=>{if(calendarView){ShiftMonth(step);calendarMonth.Focus();}else BudgetShift(step);};
        var prev=ContextButton("Previous"+which+"Month","Previous "+which.ToLowerInvariant()+" month (Alt+Left)",()=>move(-1));
        var next=ContextButton("Next"+which+"Month","Next "+which.ToLowerInvariant()+" month (Alt+Right)",()=>move(1));
        DesktopChrome.Icon(prev,DesktopChrome.Back,(string)prev.ToolTip);
        DesktopChrome.Icon(next,DesktopChrome.Forward,(string)next.ToolTip);
        var period=ContextButton(which+"Period","Choose "+which.ToLowerInvariant()+" month and year",()=>OpenMonthMenu(calendarView));
        period.FontSize=DesktopType.Pane;period.FontWeight=FontWeights.SemiBold;
        panel.Children.Add(prev);panel.Children.Add(period);panel.Children.Add(next);
        if(!calendarView){previousMonth=prev;nextMonth=next;}
        return period;
    }
    UIElement BudgetStrip(){
        var bar=DesktopChrome.Bar(false);
        forecastButton=ContextButton("BudgetForecast","Choose forecast account or cash assumptions",OpenCashMenu);
        DockPanel.SetDock(forecastButton,Dock.Right);bar.Children.Add(forecastButton);
        monthButton=MonthNavigation(bar,false);
        annualButton=ContextButton("OpenAnnualBudget","Annual household budget (Ctrl+Shift+B)",OpenAnnual);
        annualButton.Content="Annual";bar.Children.Add(DesktopChrome.Divider());bar.Children.Add(DesktopChrome.Tool(annualButton,DesktopChrome.Calendar));
        bar.Children.Add(DesktopChrome.Divider());basisCaption=Label("Plan");basisCaption.Foreground=Appearance.Get("Muted");bar.Children.Add(basisCaption);
        planButton=ContextButton("BudgetPlans","Select or manage household budget scenarios",OpenPlanMenu);bar.Children.Add(planButton);
        KeyboardNavigation.SetTabNavigation(bar,KeyboardNavigationMode.Local);
        int order=0;foreach(var control in new[]{previousMonth,monthButton,nextMonth,annualButton,planButton,forecastButton})KeyboardNavigation.SetTabIndex(control,order++);
        foreach(var key in new[]{Key.Left,Key.Right}){int delta=key==Key.Left?-1:1;
            var command=new RoutedUICommand("Move budget month","BudgetMonth"+key,typeof(MainWindow));
            CommandBindings.Add(new CommandBinding(command,(s,e)=>Safe(()=>{if(tabs.SelectedIndex==2){ShiftMonth(delta);calendarMonth.Focus();}else if(inAnnual)ShiftYear(delta);else BudgetShift(delta);}), (s,e)=>e.CanExecute=(tabs.SelectedIndex==0||tabs.SelectedIndex==2)&&Selected!=null));
            InputBindings.Add(new KeyBinding(command,key,ModifierKeys.Alt));}

        return bar;
    }
    void UpdateStrip(){
        monthButton.Content=MonthDate(budgetMonth.Text).ToString("MMMM yyyy")+"  ▾";
        basisCaption.Text=FixedBudget?"Basis":"Plan";
        planButton.Content=(FixedBudget?"Day "+budgetDay:activePlan==null?"Baseline":activePlan.Name)+"  ▾";
        planButton.ToolTip=FixedBudget?"Change the fixed period or return to calendar months":"Select or manage household budget scenarios";
        AutomationProperties.SetName(planButton,(string)planButton.ToolTip);
        string model=CurrentVariant==null||CurrentVariant.Id==0?"":"    ·    "+CurrentVariant.Name;
        forecastButton.Content="Forecast: "+(Selected==null?"Choose account":Selected.Name+model)+"  ▾";
        annualButton.IsEnabled=planButton.IsEnabled=forecastButton.IsEnabled=Selected!=null;
    }
    ContextMenu DropDown(Button owner){var menu=new ContextMenu{Placement=PlacementMode.Bottom,PlacementTarget=owner};owner.ContextMenu=menu;return menu;}
    void Offer(ContextMenu menu,string title,Action action,bool check=false){var item=new MenuItem{Header=title,IsChecked=check};
        item.Click+=(s,e)=>Safe(action);menu.Items.Add(item);}
    void ShowDrop(ContextMenu menu){if(!App.Smoke)menu.IsOpen=true;}
    void OpenMonthMenu(bool calendarView){
        bool manual=calendarView&&budgetCalendar.IsChecked!=true;
        var anchor=manual?DateTime.ParseExact(start.Text,"yyyy-MM-dd",CultureInfo.InvariantCulture):MonthDate(budgetMonth.Text);
        var period=calendarView?calendarMonth:monthButton;
        Func<DateTime,bool> valid=d=>!manual||(d>=anchor&&(d.Year-anchor.Year)*12+d.Month-anchor.Month<120);
        Action<DateTime> choose=d=>{
            if(manual){viewMonth=d;forecastAnchor=start.Text;RefreshForecast();}
            else if(calendarView){ApplyDates("",Iso(d),Iso(d.AddMonths(1).AddDays(-1)));}
            else{GoToBudgetMonth(d);if(calendarView)RefreshForecast();}
            period.Focus();
        };
        var menu=DropDown(period);Offer(menu,"_Jump to month…",()=>JumpMonth(manual?(viewMonth??anchor):anchor,valid,choose));
        var today=new DateTime(AkahuReader.Today.Year,AkahuReader.Today.Month,1);
        if(!calendarView&&FixedBudget)today=BudgetDate(BasisAt(AkahuReader.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),budgetDay)["month"]);
        Offer(menu,"_Today",()=>{if(calendarView&&!manual)ChooseDates("Today");else choose(today);});((MenuItem)menu.Items[1]).IsEnabled=valid(today);
        if(calendarView&&!manual)DateMenu(menu);
        if(!calendarView)Offer(menu,"Budget _basis…",BudgetBasisForm);
        ShowDrop(menu);
    }
    void JumpMonth(DateTime chosen,Func<DateTime,bool> valid,Action<DateTime> choose){
        var f=new EntryForm("Jump to month","Choose the month to review. The actuals cutoff stays at the date you set.");
        var month=Choice("JumpMonth",CultureInfo.CurrentCulture.DateTimeFormat.MonthNames.Take(12).ToArray(),chosen.ToString("MMMM"));
        var year=new TextBox{Name="JumpYear",Text=chosen.Year.ToString(CultureInfo.InvariantCulture)};f.Field("_Month",month);f.Field("_Year",year);
        f.Finish("Go to month",()=>{int y;if(!Int32.TryParse(year.Text,out y)||y<1||y>9998)throw new Exception("Enter a year from 1 to 9998.");
            var d=new DateTime(y,month.SelectedIndex+1,1);if(!valid(d))throw new Exception("Choose a month within ten years of the manual forecast opening.");return ()=>choose(d);});Present(f);
    }
    void OpenCashMenu(){
        var menu=DropDown(forecastButton);foreach(var a in accounts.Where(a=>CashKind(a.Type))){var acct=a;Offer(menu,acct.Name,()=>{list.SelectedItem=acct;RefreshBudget();forecastButton.Focus();},Selected.Id==acct.Id);}
        menu.Items.Add(new Separator());Offer(menu,"Period and cash _buffer…",()=>ViewOptions(false));
        Offer(menu,"Cash-flow _scenarios…",()=>ShowInspector("Scenario"));Offer(menu,"Open cash-flow _calendar",BudgetCalendarOpen);ShowDrop(menu);
    }
    void OpenBudgetPlansFromMenu(){RequireAccount();tabs.SelectedIndex=0;planButton.Focus();OpenPlanMenu();}
    void OpenPlanMenu(){
        if(FixedBudget){BudgetBasisForm();return;}
        ReadMonthPlans(true);UpdateStrip();var menu=DropDown(planButton);Offer(menu,"Baseline",()=>SelectBudgetPlan(null),activePlan==null);
        foreach(var p in monthPlans){var plan=p;Offer(menu,plan.Name,()=>SelectBudgetPlan(plan),activePlan==p);}
        menu.Items.Add(new Separator());Offer(menu,"_New budget scenario…",()=>PlanForm(true));
        Offer(menu,"_Manage budget scenarios…",()=>PlanForm(false));ShowDrop(menu);
    }
    Dictionary<string,object> EditPlan(string month,Dictionary<string,object> edit,long? expectedHistory=null){
        return Core.Dict(AccountAction(0,"edit_budget_plan","anchor_day",budgetDay,"month",month,"approve",true,"edit",edit,"expected_history",expectedHistory)["plan"]);
    }
    void PlanForm(bool create){
        if(FixedBudget)throw new Exception("Choose calendar months for budget scenarios.");
        RequireAccount();ReadMonthPlans(true);if(!create&&monthPlans.Count==0){create=true;}
        string month=BudgetFirst();var f=new EntryForm(create?"New budget scenario":"Manage budget scenarios",MonthDate(budgetMonth.Text).ToString("MMMM yyyy")+" household category targets. Unchanged categories inherit their baseline targets.");
        var plans=new ComboBox{Name="SavedBudgetPlans",ItemsSource=monthPlans.ToList(),DisplayMemberPath="Name",SelectedItem=activePlan??monthPlans.FirstOrDefault()};
        var name=new TextBox{Name="BudgetPlanName",Text=create?"":((BudgetPlan)plans.SelectedItem).Name};
        if(!create){f.Field("_Scenario",plans);plans.SelectionChanged+=(s,e)=>name.Text=((BudgetPlan)plans.SelectedItem).Name;}
        f.Field("_Name",name);f.Detail(new TextBlock{Text="After opening the scenario, select a category and press F2 to change its target.",TextWrapping=TextWrapping.Wrap});
        f.Finish(create?"Create scenario":"Open scenario",()=>{
            string label=name.Text.Trim();if(label.Length==0)throw new Exception("Enter a name.");
            var p=plans.SelectedItem as BudgetPlan;long id;
            if(create)id=Core.Num(EditPlan(month,new Dictionary<string,object>{{"operation","create"},{"name",label}})["id"]);
            else{if(label!=p.Name)EditPlan(month,new Dictionary<string,object>{{"operation","rename"},{"name",label},{"id",p.Id},{"revision",p.Revision}});id=p.Id;}
            return ()=>{ReadMonthPlans(true);SelectBudgetPlan(monthPlans.Single(x=>x.Id==id));};
        });Present(f);
    }
 }
}
