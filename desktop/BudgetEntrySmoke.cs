using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    internal static void ExerciseBudgetEntry(string folder){
        var prior=Core.Db;
        MainWindow w=null;
        try{
            var file=Path.Combine(folder,"Fictional-budget-entry.sqlite");
            w=App.OpenFixtureThroughWelcome(file,true);
            w.BudgetEntryJourney(folder);
            w.Close();
            var before=Digest();
            w=App.OpenFixtureThroughWelcome(file,false);
            w.tabs.SelectedIndex=0;w.asOf.Text="2027-02-12";w.GoToBudgetMonth(new DateTime(2027,1,1));
            Check(w.FixedBudget&&w.MonthlyRow(CycleFood).Planned==495.75m&&before.SequenceEqual(Digest()),"Budget changed on reopen.");
        }finally{if(w!=null)w.Close();Core.Db=prior;}
    }
    static void TypeBudgetDigit(DataGrid grid,string text){
        var input=new TextComposition(InputManager.Current,grid,text);
        var args=new TextCompositionEventArgs(Keyboard.PrimaryDevice,input){RoutedEvent=TextCompositionManager.PreviewTextInputEvent};
        grid.RaiseEvent(args);
    }
    void BudgetEntryJourney(string folder){
        MakeCashAccount("2027-01-01","1000");
        Action<string,string> post=(name,total)=>Core.Call(Core.Req("add_entry","id",Selected.Id,"date","2027-01-21","payee","Example","category",name,"amount",total));
        post(CycleFood,"-114.58");post("Home / Power","-83.25");post("Home / Rent","-1200");post("Income / Salary","3500");post(Cover,"-90");
        LoadAccounts();CalendarPeriod("2027-01","2027-02-12");tabs.SelectedIndex=0;
        FixtureDefault("Expense",CycleFood,"420");
        FixtureDefault("Expense","Home / Rent","1200");
        FixtureDefault("Income","Income / Salary","3500");
        var ledger=Core.Call(Core.Req("register","id",Selected.Id));
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        SwitchBasis(true);GoToBudgetMonth(new DateTime(2027,1,1));
        Check(MonthlyRow(CycleFood).Actual==114.58m&&MonthlyRow("Home / Power").PlanLabel=="Set amount","Missing posted or unset amount.");
        categoriesGrid.SelectedItem=null;
        AnnualShot(folder,"planning",96,1220);
        Func<string,TextBlock> usage=name=>VisualControls<TextBlock>(categoriesGrid.Columns[9].GetCellContent(MonthlyRow(name))).Single(t=>t.Name=="UsageText");
        Check(usage(CycleFood).Text=="27% spent"&&usage("Home / Rent").Text=="100% spent"&&usage("Income / Salary").Text=="100% received"&&
            usage("Home / Power").Text=="No plan","Expense, income or unset labels incorrect.");
        Check(Math.Abs(MonthlyRow(CycleFood).Usage-27.28095)<0.001,"Meter differs from the actual expense.");
        var excess=new BudgetCategory{Flow="Income",Source="this_month",Observed=true,Planned=100m,Actual=110m};
        Check(!excess.OverBudget&&excess.UsageLabel=="Above plan","Above-plan income treated as overspending.");
        excess.Flow="Expense";Check(excess.OverBudget&&excess.UsageLabel=="Over budget","Missing overspending warning.");
        excess.Actual=99.99m;Check(excess.UsageLabel==">99% spent","Rounded up to a full budget.");
        excess.Actual=-2m;Check(!excess.ShowUsage&&excess.UsageLabel=="Net credit","Refund shown as spending.");
        excess.Observed=false;Check(!excess.ShowUsage&&excess.UsageLabel=="—","Unknown actuals shown as zero.");
        Func<string,Button> cell=name=>VisualControls<Button>(categoriesGrid.Columns[2].GetCellContent(MonthlyRow(name))).Single(b=>b.Name=="EditPlanAmount");
        var original=Digest();
        Activate(cell(CycleFood));
        var amount=Field(openEntry,"TargetAmount");
        Check(amount.SelectedText=="420.00"&&FocusManager.GetFocusedElement(openEntry)==amount,"Cannot type over inherited amount.");
        Check(Controls<TextBlock>(openEntry).Any(b=>b.Text.Contains(periodLabel))&&Controls<TextBlock>(openEntry).Any(b=>b.Text.Contains("$114.58")),"Missing cycle or recorded amount.");
        foreach(string input in new[]{"","-5","12,50","$1,00.00","2.345","1e6"}){
            amount.Text=input;Click(openEntry,"Save & next");
            Check(openEntry.HasProblem&&original.SequenceEqual(Digest()),"Invalid target was saved or advanced.");
        }
        amount.Text="$1,250.50";
        var scope=Combo(openEntry,"TargetPeriod");scope.SelectedIndex=1;
        Check(amount.Text=="$1,250.50"&&Controls<Button>(openEntry).Single(b=>Equals(b.Content,"Save & next")).Visibility==Visibility.Collapsed,"Scope change lost draft or offered batch defaults.");
        Click(openEntry,"Cancel");
        Check(original.SequenceEqual(Digest()),"Cancel modified file.");
        categoriesGrid.CurrentCell=new DataGridCellInfo(MonthlyRow(CycleFood),categoriesGrid.Columns[2]);
        TypeBudgetDigit(categoriesGrid,"4");amount=Field(openEntry,"TargetAmount");
        Check(amount.Text=="4"&&amount.CaretIndex==1,"Typing lost the first digit.");
        amount.Text="495.75";
        CaptureEntry(openEntry,Path.Combine(folder,"amount.png"));
        Click(openEntry,"Save & next");
        Check(MonthlyRow(CycleFood).Planned==495.75m&&MonthlyRow(CycleFood).Remaining==381.17m&&openEntry.Title=="Home / Power","Save and next missed cycle amount or category.");
        Check(Field(openEntry,"TargetAmount").Text=="","Unset amount was carried across categories.");
        Field(openEntry,"TargetAmount").Text="0";Click(openEntry,"Save target");
        Check(MonthlyRow("Home / Power").DisplayTarget==0m,"Explicit zero lost.");
        AnnualShot(folder,"saved",96,1220);
        Check(usage("Home / Power").Text=="Over budget"&&!MonthlyRow("Home / Power").ShowUsage,"Zero budget shown as a fraction.");
        Activate(cell("Home / Power"));
        Controls<CheckBox>(openEntry).Single(c=>c.Name=="InheritTarget").IsChecked=true;
        Click(openEntry,"Save target");Check(MonthlyRow("Home / Power").DisplayTarget==null,"Reset did not restore unset.");
        StartClick(categoryCommands,"Add to budget...");
        Combo(openEntry,"TargetCategory").Text="Transport / Fuel";
        Field(openEntry,"TargetAmount").Text="$1,250.50";
        CaptureEntry(openEntry,Path.Combine(folder,"add.png"));
        Check(Field(openEntry,"TargetAmount").Text=="$1,250.50","Rendering a new category discarded the draft.");
        Click(openEntry,"Save target");Check(openEntry==null,"Adding the new category failed.");
        Check(MonthlyRow("Transport / Fuel").Planned==1250.50m,"Pasted money changed.");
        GoToBudgetMonth(new DateTime(2027,2,1));Check(MonthlyRow(CycleFood).Planned==420,"Cycle leaked into next period.");
        GoToBudgetMonth(new DateTime(2027,1,1));SwitchBasis(false);
        Check(MonthlyRow(CycleFood).Planned==420,"Cycle changed the calendar budget.");
        EnterPlanName("Sample plan");
        categoriesGrid.SelectedItem=MonthlyRow(CycleFood);Press(categoriesGrid,Key.F2,Keyboard.PreviewKeyDownEvent);
        Field(openEntry,"TargetAmount").Text="510";Click(openEntry,"Save target");
        Check(MonthlyRow(CycleFood).Planned==510,"Scenario target not saved.");
        SelectBudgetPlan(null);
        Check(MonthlyRow(CycleFood).Planned==420,"Scenario changed the baseline.");
        InvokeMenu(this,"_Annual budget");SelectMonthCell(AnnualRow(CycleFood),0);
        TypeBudgetDigit(annualGrid,"8");Check(Field(openEntry,"TargetAmount").Text=="8","Annual typing failed.");
        Click(openEntry,"Cancel");annualMode.SelectedIndex=2;
        TypeBudgetDigit(annualGrid,"5");Check(openEntry==null,"Typing in actuals opened a target edit.");
        ReturnMonthly();SwitchBasis(true);
        Check(json.Serialize(ledger)==json.Serialize(Core.Call(Core.Req("register","id",Selected.Id))),"Budget entry changed the register.");
    }
 }
}
