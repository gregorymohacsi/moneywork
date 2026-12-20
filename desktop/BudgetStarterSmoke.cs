using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
partial class MainWindow {
    internal static void StarterJourney(string folder){
        string prior=Core.Db,file=Path.Combine(folder,"Fictional-source.sqlite");
        MainWindow w=null;
        try{
            RunCategoryYear(folder);
            w=App.OpenFixtureThroughWelcome(file,true);w.CategorySetup(folder);
            w.StartFromStatement(folder);
            var before=Digest();
            w.Close();w=App.OpenFixtureThroughWelcome(file,false);
            Check(w.budgetMonth.Text=="2026-12","Saved period not reopened.");
            w.tabs.SelectedIndex=0;w.asOf.Text="2027-01-10";w.RefreshBudget();
            Check(w.budgetDay==18&&w.categoryRows.Any(r=>r.Name=="Household / Groceries"&&r.Planned==231.04m&&r.Actual==50.5m)
                &&w.Selected.Balance==159200&&before.SequenceEqual(Digest()),"Saved cycle or register changed after restart.");
        }finally{if(w!=null)w.Close();Core.Db=prior;}
    }
    static void StartClick(Panel p,string title){
        p.Children.OfType<Button>().Single(b=>Equals(b.Content,title)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    void StartFromStatement(string folder){
        Check(setupOffer.Visibility==Visibility.Visible,"Missing import follow-up.");
        budgetMonth.Text="2026-11";asOf.Text="2027-01-10";
        var before=Digest();
        StartClick(setupOffer,"Set up _budget...");
        Check(openEntry!=null&&smokeStarter==null&&tabs.SelectedIndex==0,"Import did not lead with a category.");
        Combo(openEntry,"TargetCategory").SelectedItem="Income / Salary";
        Check(Combo(openEntry,"TargetFlow").Text=="Income","Salary picker did not choose income.");
        Click(openEntry,"Cancel");
        Check(before.SequenceEqual(Digest()),"Cancelled category wrote targets.");
        InvokeMenu(this,"_Import targets...");
        var f=smokeStarter;
        Combo(f,"StartOn").SelectedIndex=17;
        Field(f,"PlanLines").Text="Books=12.777";Click(f,"_Review");
        Check(Controls<TextBlock>(f).Single(t=>t.Name=="SetupBudgetError").Text.Length!=0,"Invalid amount ignored.");
        Field(f,"PlanLines").Text="Household / Groceries\t231.04\nIncome / Salary\t1,234.56\nBooks=0\nOptional=9.00";
        Click(f,"_Review");
        var grid=Controls<DataGrid>(f).Single();
        Check(grid.Items.Count==4&&before.SequenceEqual(Digest()),"Review changed data.");
        Click(f,"_Back");Click(f,"Cancel");
        Check(before.SequenceEqual(Digest()),"Cancel saved setup.");
        tabs.SelectedIndex=0;RefreshBudget();
        TreeItems(categoryTree).Single(t=>Equals(t.Tag,"Income / Salary")).IsSelected=true;
        Check(emptyBudget.Visibility==Visibility.Visible,"Missing empty branch.");
        var actions=emptyBudget.Children.OfType<WrapPanel>().Single();
        StartClick(actions,"Set category _target...");
        Check(Combo(openEntry,"TargetFlow").Text=="Income"&&Combo(openEntry,"TargetCategory").Text=="Income / Salary","Incorrect salary preset.");
        Click(openEntry,"Cancel");
        StartClick(actions,"_Import targets...");
        f=smokeStarter;Combo(f,"StartOn").SelectedIndex=17;Click(f,"›");
        Field(f,"PlanLines").Text="Household / Groceries\t231.04\nIncome / Salary\t1,234.56\nBooks=0\nOptional=9.00";
        Click(f,"_Review");grid=Controls<DataGrid>(f).Single();
        grid.SelectedIndex=3;Press(grid,Key.Space,Keyboard.PreviewKeyDownEvent);
        Check(!((StartTarget)grid.Items[3]).Add&&((StartTarget)grid.Items[3]).Action=="Skip","Space did not skip a row.");
        RenderElement((FrameworkElement)f.Content,Path.Combine(folder,"starter.png"),674,393,120);
        var check=VisualControls<CheckBox>(grid).First(c=>c.DataContext==grid.Items[0]);
        check.IsChecked=false;
        Check(((StartTarget)grid.Items[0]).Action=="Skip","Checkbox did not skip the target.");
        check.IsChecked=true;
        Check(((StartTarget)grid.Items[0]).Action=="Add","Checkbox did not restore the target.");
        Click(f,"_Save targets");
        Check(budgetDay==18&&categoryRows.Any(r=>r.Flow=="Income"&&r.Name=="Income / Salary"&&r.Planned==1234.56m)&&
            categoryRows.Any(r=>r.Name=="Books"&&r.DisplayTarget==0)&&categoryRows.All(r=>r.Name!="Optional")&&Selected.Balance==159200,
            "Reviewed choices did not reach the working budget.");
        before=Digest();
        categoriesGrid.SelectedItem=categoryRows.Single(row=>row.Name=="Income / Salary");
        Press(categoriesGrid,Key.F2,Keyboard.PreviewKeyDownEvent);
        Click(openEntry,"Plan 12 _cycles...");
        var cycles=smokeAmounts;
        Check(Field(cycles,"Period12").Text=="1234.56"&&Field(cycles,"Period01").Text=="","Wrong fixed cycle.");
        string mode=Appearance.Mode;bool teal=Appearance.Teal;
        try{
            Appearance.Apply("Dark",false);
            Click(cycles,"_Fill all 12");Field(cycles,"Period05").Text="1260.00";
            CaptureAmounts(cycles,Path.Combine(folder,"salary-cycles.png"),144);
        }finally{Appearance.Apply(mode,teal);}
        Click(cycles,"Cancel");Click(openEntry,"Cancel");
        Check(before.SequenceEqual(Digest())&&budgetDay==18,"Cancelled cycle changed basis or data.");
        InvokeMenu(this,"_Import targets...");f=smokeStarter;
        Field(f,"PlanLines").Text="Household / Groceries=440\nBooks=22.50\nTransport / Fuel=60.00";Click(f,"_Review");
        grid=Controls<DataGrid>(f).Single();
        Check(((StartTarget)grid.Items[0]).Existing==231.04m&&!((StartTarget)grid.Items[1]).Add,"Overwrite offered.");
        RenderElement((FrameworkElement)f.Content,Path.Combine(folder,"protected.png"),634,358,144);
        Click(f,"Cancel");Check(before.SequenceEqual(Digest()),"Review rewrote a target.");
    }
}
}
