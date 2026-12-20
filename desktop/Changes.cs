using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    class ChangeLine{
        public string Category{get;set;}public string Flow{get;set;}public decimal Prior{get;set;}public decimal Actual{get;set;}public decimal Change{get;set;}
    }
    void OpenBudgetRegister(string category,bool review){
        RequireAccount();tabs.SelectedIndex=1;
        SetRegisterScope(new RegisterScope{UseBudget=true,Category=category,Status=review?"Review":"All"},"");
    }
    Window ChangesWindow(){
        if(FixedBudget)throw new Exception("Choose calendar months to compare monthly account activity.");
        RequireAccount();
        var outlook=Core.Dict(Assistant("outlook","month",BudgetFirst(),"as_of",asOf.Text,"buffer",cashBuffer.Text,"scenario_id",CurrentVariant==null?0:CurrentVariant.Id)["outlook"]);
        var rows=Core.Arr(outlook["rows"]).Select(Core.Dict).Select(d=>new ChangeLine{Category=(string)d["category"],Flow=(string)d["flow"],Actual=Core.Num(d["actual"])/100m,Change=Core.Num(d["change"])/100m,Prior=(Core.Num(d["actual"])-Core.Num(d["change"]))/100m}).OrderByDescending(x=>Math.Abs(x.Change)).ToList();
        var w=new Window{Title="What changed - "+Selected.Name,Width=770,Height=425,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome")};
        if(IsLoaded)w.Owner=this;var root=new DockPanel{Margin=new Thickness(8)};w.Content=root;
        var text=Label("Recorded activity through "+outlook["as_of"]+" compared with the corresponding part of the previous month. Transfers excluded.");text.TextWrapping=TextWrapping.Wrap;DockPanel.SetDock(text,Dock.Top);root.Children.Add(text);
        var grid=GridBase();grid.AutoGenerateColumns=false;AddColumn(grid,"Category","Category",220,false);AddColumn(grid,"Flow","Flow",75,false);AddColumn(grid,"Prior period","Prior",115,true);AddColumn(grid,"Current period","Actual",115,true);AddColumn(grid,"Change","Change",115,true);grid.ItemsSource=rows;
        var bar=new WrapPanel();bar.Children.Add(Btn("Show current postings",()=>{var r=grid.SelectedItem as ChangeLine;if(r==null)throw new Exception("Select a category.");OpenBudgetRegister(r.Category,false);w.Close();}));bar.Children.Add(Btn("Show items needing review",()=>{OpenBudgetRegister("",true);w.Close();}));bar.Children.Add(Btn("Close",()=>w.Close()));DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);root.Children.Add(grid);return w;
    }
    void ExerciseMonthTools(string folder){
        var changes=ChangesWindow();var grid=Controls<DataGrid>(changes).Single();
        var supplies=grid.Items.Cast<ChangeLine>().Single(x=>x.Category=="Uncategorised");if(supplies.Actual!=18.50m||supplies.Prior!=0m)throw new Exception("Month comparison disagrees with known unreviewed purchase");
        Click(changes,"Show items needing review");
        if(register.Items.Count!=1||((Row)register.Items[0]).Payee!="Harbour Books")throw new Exception("Budget drill-down did not filter by account, month and review status");
        ResetRegisterFilters();tabs.SelectedIndex=0;BudgetShift(1);
        SetTargetThroughMenu("Expense","Household / Groceries","333.00");
        InvokeMenu(this,"Copy missing targets from prior month");InvokeMenu(this,"Copy missing targets from prior month");
        if(categoryRows.Single(x=>x.Name=="Household / Groceries").Planned!=333m||categoryRows.Single(x=>x.Name=="Income / Salary").Planned!=2600m)throw new Exception("Target rollover overwrote an edit or omitted prior income");
        // Raise a WPF key event on a hidden presentation source to exercise actual command routing.
        Core.Call(Core.Req("save_budget","month",BudgetFirst(),"flow","Expense","category","Household / Groceries","amount","350.00"));
        using(var source=new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("Moneywork synthetic key input"){WindowStyle=0,Width=0,Height=0})){
            var key=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,source,0,System.Windows.Input.Key.F5){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent};RaiseEvent(key);
        }
        if(categoryRows.Single(x=>x.Name=="Household / Groceries").Planned!=350m)throw new Exception("F5 did not refresh the budget through the WPF key route");
        RenderTo(System.IO.Path.Combine(folder,"28-rolled-budget.png"));
    }
 }
}
