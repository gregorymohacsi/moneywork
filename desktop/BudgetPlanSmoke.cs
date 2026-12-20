using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork{
 partial class MainWindow{
    static void Activate(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static void PickContext(Button owner,string label){Activate(owner);var item=owner.ContextMenu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,label));item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));}
    void PickForecastAccount(string name){PickContext(forecastButton,name);}
    BudgetCategory Groceries(){return categoryRows.Single(r=>r.Name=="Household / Groceries"&&r.Flow=="Expense");}
    void EnterPlanName(string name){PickContext(planButton,"_New budget scenario…");Field(openEntry,"BudgetPlanName").Text=name;Click(openEntry,"Create scenario");}
    void ChangeGroceryTarget(string amount){
        categoriesGrid.SelectedItem=Groceries();InvokeMenu(this,"Edit _target...");Field(openEntry,"TargetAmount").Text=amount;Click(openEntry,"Save target");
    }
    static void ExerciseBudgetPlans(string folder){
        var previous=Core.Db;string path=Path.Combine(Path.GetTempPath(),"Moneywork-BudgetPlan-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;
        try{
            Core.Db=path;Core.Call(Core.Req("sample_household"));w=new MainWindow(true);w.TestBudgetPlans(folder);w.Close();w=new MainWindow(true);
            Check(w.budgetMonth.Text=="2027-02"&&w.activePlan!=null&&w.activePlan.Name=="Winter groceries"&&w.Groceries().Planned==425m,"Reopen lost saved monthly plan.");
            w.categoriesGrid.SelectedItem=w.Groceries();InvokeMenu(w,"Edit _target...");Controls<CheckBox>(w.openEntry).Single(b=>b.Name=="InheritTarget").IsChecked=true;Click(w.openEntry,"Save target");
            Check(w.Groceries().Planned==300m,"Removing override failed to restore baseline.");
        }finally{if(w!=null)w.Close();Core.Db=previous;File.Delete(path);}
    }
    void TestBudgetPlans(string folder){
        Check(tabs.SelectedIndex==0&&budgetMonth.Text=="2027-02","Wrong initial budget.");
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();long cash=Selected.Balance;var postings=json.Serialize(Core.Call(Core.Req("register","id",Selected.Id)));
        var initial=BudgetData();var daily=json.Serialize(initial["baseline"]);
        EnterPlanName("Winter");ChangeGroceryTarget("425.00");
        Check(Groceries().Planned==425m&&Groceries().Actual==147.99m&&Groceries().Remaining==277.01m&&Selected.Balance==cash,"Target override affected actuals or cash.");
        Check(json.Serialize(BudgetData()["baseline"])==daily,"Target changed the cash forecast.");
        PickContext(planButton,"_Manage budget scenarios…");Field(openEntry,"BudgetPlanName").Text="Winter groceries";Click(openEntry,"Open scenario");
        EnterPlanName("Sibling plan");Check(Groceries().Planned==300m,"Second plan inherited sibling targets.");ChangeGroceryTarget("360");
        PickContext(planButton,"Baseline");Check(Groceries().Planned==300m,"Editing a saved plan modified baseline.");
        var unchanged=Digest();PickContext(planButton,"Winter groceries");Check(unchanged.SequenceEqual(Digest()),"Selecting plan wrote to money file.");
        var acct=Selected;string other=accounts.Single(a=>a.Id!=acct.Id).Name;PickForecastAccount(other);
        Check(Groceries().Actual==147.99m&&Groceries().Planned==425m&&cashText.Text.Contains(other),"Forecast selection scoped household targets or actuals.");
        PickForecastAccount(acct.Name);
        var binding=InputBindings.OfType<KeyBinding>().Single(b=>b.Key==Key.Right&&b.Modifiers==ModifierKeys.Alt);
        ((RoutedUICommand)binding.Command).Execute(null,this);
        Check(budgetMonth.Text=="2027-03"&&activePlan==null,"Plan leaked into following month.");
        Activate(previousMonth);Check(activePlan!=null&&activePlan.Name=="Winter groceries","Returning by previous-month control lost scenario.");
        PickContext(monthButton,"_Jump to month…");var months=Combo(openEntry,"JumpMonth");months.SelectedIndex=11;Field(openEntry,"JumpYear").Text="2027";Click(openEntry,"Go to month");
        Activate(nextMonth);Check(budgetMonth.Text=="2028-01","December navigation did not reach January.");
        PickContext(monthButton,"_Today");Check(budgetMonth.Text==AkahuReader.Today.ToString("yyyy-MM"),"Today did not choose the local month.");
        PickContext(monthButton,"_Jump to month…");Combo(openEntry,"JumpMonth").SelectedIndex=1;Field(openEntry,"JumpYear").Text="2027";Click(openEntry,"Go to month");
        Check(AutomationProperties.GetName(monthButton).Contains("month")&&planButton.IsTabStop&&KeyboardNavigation.GetTabIndex(forecastButton)>KeyboardNavigation.GetTabIndex(planButton),"Strip lacks accessible focus order.");
        PickContext(forecastButton,"Open cash-flow _calendar");Check(tabs.SelectedIndex==2&&budgetCalendar.IsChecked==true&&calendarMonth.Content.ToString().Contains("February"),"Calendar lost selected month.");
        tabs.SelectedIndex=0;categoriesGrid.SelectedItem=Groceries();Check(postings==json.Serialize(Core.Call(Core.Req("register","id",Selected.Id))),"Plan operations changed register.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"47-budget-context-100.png"),1100,690,96);
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"48-budget-context-125.png"),1100,690,120);
        RenderMatrix(folder,"budget",(FrameworkElement)Content,1100,690);
        var beforeReview=Digest();
        Activate(Controls<Button>(this).Single(b=>b.Name=="ReviewBudget"));
        Check(inspectorMode=="Review"&&beforeReview.SequenceEqual(Digest()),"Budget review shortcut changed the file or missed the review pane.");
        Click(this,"Close pane");
        PickContext(planButton,"_Manage budget scenarios…");CaptureEntry(openEntry,Path.Combine(folder,"49-manage-budget-plan.png"));Click(openEntry,"Cancel");
    }
 }
}
