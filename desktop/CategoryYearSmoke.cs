using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    static void RunCategoryYear(string folder){
        var file=Path.Combine(folder,"Fictional-category-year.sqlite");
        var prior=Core.Db;MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(file,true);
            w.MakeCashAccount("2027-01-01","700");
            w.CategoryYearJourney(folder);
            w.Close();var before=Digest();
            w=App.OpenFixtureThroughWelcome(file,false);
            w.tabs.SelectedIndex=0;w.asOf.Text="2027-05-24";w.GoToBudgetMonth(new DateTime(2027,5,1));
            Check(w.categoryRows.Single(r=>r.Name=="Income / Salary").Planned==12600.01m,"May changed on reopen.");
            w.GoToBudgetMonth(new DateTime(2027,6,1));
            Check(w.categoryRows.Single(r=>r.Name=="Income / Salary").Planned==12500m&&w.Selected.Balance==70000,"June changed or a target posted cash.");
            Check(before.SequenceEqual(Digest()),"Budget browsing changed the ledger.");
        }finally{if(w!=null)w.Close();Core.Db=prior;}
    }
    static void CaptureAmounts(EntryForm f,string path,int dpi){
        var root=(FrameworkElement)f.Content;
        root.Measure(new Size(f.Width,Double.PositiveInfinity));
        Check(root.DesiredSize.Height<486,"Planning dialog too tall for a short desktop.");
        RenderElement(root,path,(int)f.Width,(int)Math.Ceiling(root.DesiredSize.Height),dpi);
        Check(Field(f,"Period12").ActualWidth>=116,"December too narrow.");
    }
    void CategoryYearJourney(string folder){
        tabs.SelectedIndex=0;asOf.Text="2027-05-24";GoToBudgetMonth(new DateTime(2027,5,1));
        var original=Digest();
        TreeItems(categoryTree).Single(n=>Equals(n.Tag,"Income / Salary")).IsSelected=true;
        var commands=emptyBudget.Children.OfType<WrapPanel>().Single();
        StartClick(commands,"Set category _target...");
        Check(Combo(openEntry,"TargetFlow").Text=="Income"&&FocusManager.GetFocusedElement(openEntry)==Field(openEntry,"TargetAmount"),"Salary preset or focus.");
        Field(openEntry,"TargetAmount").Text="12500";
        Click(openEntry,"Plan by _month...");var editor=smokeAmounts;
        Check(Field(editor,"YearFill").Text=="12500"&&FocusManager.GetFocusedElement(editor)==Field(editor,"YearFill"),"Monthly fill initial focus.");
        Press(Field(editor,"YearFill"),Key.Enter,Keyboard.PreviewKeyDownEvent);
        for(int i=1;i<=12;i++)Check(Field(editor,"Period"+i.ToString("00")).Text=="12500.00","Fill missed month "+i);
        Field(editor,"Period05").Text="12600.01";
        CaptureAmounts(editor,Path.Combine(folder,"category-plan.png"),120);
        Click(editor,"Cancel");
        Check(original.SequenceEqual(Digest()),"Cancel saved year amounts.");
        Click(openEntry,"Plan by _month...");editor=smokeAmounts;
        Click(editor,"_Fill all 12");Click(editor,"_Reset draft");
        Check(Field(editor,"Period05").Text=="","Reset did not restore unset.");
        Click(editor,"_Fill all 12");Field(editor,"Period05").Text="123.456";
        Click(editor,"Save targets");Check(editor.HasProblem&&original.SequenceEqual(Digest()),"Invalid year wrote.");
        Field(editor,"Period05").Text="12600.01";
        Click(editor,"Save targets");
        var salary=categoryRows.Single(r=>r.Name=="Income / Salary");
        Check(openEntry==null&&salary.Planned==12600.01m&&categoriesGrid.SelectedItem==salary,"Saved category lost selection.");
        var read=Core.Dict(AccountAction(0,"category_year","plan_id",0,"month",BudgetFirst(),"anchor_day",1,
            "category",salary.Name,"flow",salary.Flow)["review"]);
        var cells=Core.Arr(read["periods"]).Select(Core.Dict).ToArray();
        Check(cells.Sum(x=>Core.Num(x["target"]))==15010001&&Core.Num(cells[4]["target"])==1260001,"Agent amounts disagree with editor.");
        var after=Digest();
        categoriesGrid.CurrentCell=new DataGridCellInfo(salary,categoriesGrid.Columns.Single(c=>Equals(c.Header,"Plan")));
        Press(categoriesGrid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(Field(openEntry,"TargetAmount").Text=="12600.01","Enter did not open planned amount.");
        CaptureEntry(openEntry,Path.Combine(folder,"change-planned.png"));
        Click(openEntry,"Plan by _month...");editor=smokeAmounts;
        Check(Field(editor,"Period05").Text=="12600.01"&&Field(editor,"Period04").Text=="12500.00","Existing values not prefilled.");
        Field(editor,"Period04").Text="0";Click(editor,"Cancel");Click(openEntry,"Cancel");
        Check(after.SequenceEqual(Digest()),"Second cancel changed a saved plan.");
        AnnualShot(folder,"salary-selected",96,1120);
        InvokeMenu(this,"A_nnual budget");
        Check(Core.Num(AnnualRow("Income").Total.Planned)==15010001,"Annual total differs.");
        SelectMonthCell(AnnualRow("Income / Salary"),4);
        AnnualShot(folder,"salary-year",120,1500);
        InvokeMenu(this,"_Monthly budget");
        Check(!inAnnual&&budgetMonth.Text=="2027-05"&&after.SequenceEqual(Digest()),"Report links wrote or lost May.");
        AccountAction(0,"change_year_plan","year",2027,"plan",0,"revisions",new long[0],"history_revision",targetRevision,
            "approve",true,"archive",false,"name","Fictional alternative");
        ReadMonthPlans(true);
        var plan=monthPlans.Single(p=>p.Name=="Fictional alternative");
        Check(plan.YearMember,"The saved budget was not identified as a year.");
        SelectBudgetPlan(plan);
        categoriesGrid.SelectedItem=categoryRows.Single(r=>r.Name==salary.Name);
        Press(categoriesGrid,Key.F2,Keyboard.PreviewKeyDownEvent);
        Click(openEntry,"Plan by _month...");
        editor=smokeAmounts;
        Check(Field(editor,"Period05").Text=="12600.01","Named plan used the wrong row.");
        Field(editor,"Period05").Text="0";Field(editor,"Period06").Text="";
        Click(editor,"Save targets");
        Check(WorkingPlan!=null&&WorkingPlan.Id==plan.Id&&categoryRows.Single(r=>r.Name==salary.Name).DisplayTarget==0,"Named zero was not kept.");
        var named=Core.Dict(AccountAction(0,"category_year","month",BudgetFirst(),"anchor_day",1,"plan_id",plan.Id,"flow","Income","category",salary.Name)["review"]);
        Check(Core.Dict(Core.Arr(named["periods"])[5])["target"]==null,"Blank became zero.");
        SelectBudgetPlan(null);
        Check(categoryRows.Single(r=>r.Name==salary.Name).Planned==12600.01m,"Named plan overwrote Baseline.");
    }
 }
}
