using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    const string BookCategory="Leisure / Books";
    static void ExerciseBudgetAllocation(string folder){
        string old=Core.Db,path=Path.Combine(Path.GetTempPath(),"Moneywork-Caps-"+Guid.NewGuid().ToString("N")+".sqlite");MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(path,true);w.MakeCashAccount("2026-12-01","1000");
            var wallet=Core.Num(Core.Dict(Core.Call(Core.Req("new_account","name","Fictional wallet","kind","Cash","date","2026-12-01","amount","100")))["id"]);
            foreach(var date in new[]{"2026-12-31","2027-01-31","2027-02-01"})
                Core.Call(Core.Req("add_entry","id",wallet,"date",date,"payee",date=="2027-01-31"?"Fictional bookshop":"Fictional other month","amount",date=="2027-01-31"?"-22.34":"-7","category",BookCategory));
            var id=Core.Num(Core.Arr(Core.Dict(Core.Call(Core.Req("register","id",wallet)))["rows"]).Select(Core.Dict).Single(r=>Equals(r["Payee"],"Fictional bookshop"))["Id"]);
            Core.Call(Core.Req("save_split","id",wallet,"entry_id",id,"revision",0,"parts",new[]{new{category=BookCategory,amount="12.34"},new{category="Household / Supplies",amount="10"}}));
            Core.Call(Core.Req("transfer","from",w.Selected.Id,"to",wallet,"date","2027-01-31","amount","15"));
            w.LoadAccounts();w.ChooseFixtureAccount("Fictional everyday");w.AllocationJourney(folder,wallet,id);
            w.Close();w=App.OpenFixtureThroughWelcome(path,false);w.CalendarPeriod("2027-01","2027-01-31");w.tabs.SelectedIndex=0;
            Check(w.Books().Planned==40m&&w.Books().Remaining==27.66m&&w.unallocated==20*100,"Reopened budget differs.");
            var copy=Directory.CreateDirectory(Path.Combine(folder,"walkthrough"));File.Copy(path,Path.Combine(copy.FullName,"Fictional-budget-caps.sqlite"),true);
        }finally{if(w!=null)w.Close();Core.Db=old;File.Delete(path);}
    }
    BudgetCategory Books(){return categoryRows.Single(x=>x.Name==BookCategory&&x.Flow=="Expense");}
    void SelectSpendingGroup(string name){
        var node=TreeItems(categoryTree).Single(n=>Equals(n.Tag,name));node.IsSelected=true;node.IsExpanded=true;
    }
    void AllocationJourney(string folder,long wallet,long id){
        CalendarPeriod("2027-01","2027-01-31");tabs.SelectedIndex=0;
        Check(Books().Source=="unset"&&Books().DisplayTarget==null&&Books().Actual==12.34m,"Unset target or month boundary failed.");
        categoriesGrid.SelectedItem=Books();InvokeMenu(this,"Edit _target...");
        Combo(openEntry,"TargetPeriod").SelectedIndex=1;Field(openEntry,"TargetAmount").Text="40";Click(openEntry,"Save target");
        Check(Books().Source=="monthly_default"&&Books().Remaining==27.66m,"Monthly default minus actual differs from 27.66.");
        SelectSpendingGroup("Leisure");Press(categoryTree,Key.F2,Keyboard.PreviewKeyDownEvent);
        Combo(openEntry,"TargetPeriod").SelectedIndex=1;Field(openEntry,"TargetAmount").Text="60";Click(openEntry,"Save cap");
        Check(unallocated==2000&&groupSummary.Text.Contains("$20.00"),"Unallocated group amount differs.");
        SetTargetThroughMenu("Expense","Household / Supplies","10");
        SelectSpendingGroup("Leisure");categoriesGrid.SelectedItem=Books();
        var digest=Digest();InvokeMenu(this,"Edit _target...");Field(openEntry,"TargetAmount").Text="23";Click(openEntry,"Cancel");
        Check(digest.SequenceEqual(Digest()),"Cancelled budget target wrote a change.");
        InvokeMenu(this,"Edit _target...");Field(openEntry,"TargetAmount").Text="0";Click(openEntry,"Save target");
        Check(Books().Source=="this_month"&&Books().Planned==0&&Books().Remaining==-12.34m,"Month-specific zero was lost.");
        InvokeMenu(this,"Edit _target...");Controls<CheckBox>(openEntry).Single(b=>b.Name=="InheritTarget").IsChecked=true;Click(openEntry,"Save target");
        Check(Books().Source=="monthly_default"&&Books().Planned==40,"Clearing month did not restore default.");
        EnterPlanName("Fictional reading month");categoriesGrid.SelectedItem=Books();InvokeMenu(this,"Edit _target...");Field(openEntry,"TargetAmount").Text="48";Click(openEntry,"Save target");
        SelectSpendingGroup("Leisure");InvokeMenu(this,"Edit spending group _cap...");Field(openEntry,"TargetAmount").Text="80";Click(openEntry,"Save cap");
        Check(Books().Remaining==35.66m&&unallocated==3200,"Scenario changes did not apply.");
        categoriesGrid.SelectedItem=Books();categoriesGrid.CurrentCell=new DataGridCellInfo(Books(),categoriesGrid.Columns[3]);Press(categoriesGrid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(inspectorMode=="Postings"&&Controls<TextBlock>(inspectorHost).Any(t=>t.Text.Contains("Fictional reading month")&&t.Text.Contains("$12.34"))&&Controls<DataGrid>(inspectorHost).Single().Items.Cast<BudgetPosting>().Single().Id==id,"Scenario actual did not drill into the same posted share.");
        Click(this,"Close pane");
        Activate(nextMonth);Check(activePlan==null&&Books().Planned==40,"Following month did not inherit default.");
        Activate(previousMonth);Check(activePlan!=null&&Books().Planned==48,"Returning lost saved scenario.");
        PickContext(planButton,"Baseline");Check(Books().Remaining==27.66m&&unallocated==2000,"Scenario changed baseline.");
        SelectSpendingGroup("Leisure");var node=(TreeViewItem)categoryTree.SelectedItem;node.IsExpanded=false;node.IsExpanded=true;
        categoriesGrid.SelectedItem=Books();var before=Digest();
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"64-budget-group-cap.png"),1290,710,96);
        var item=categoriesGrid.ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"Show recorded postings"));item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var grid=Controls<DataGrid>(inspectorHost).Single(d=>d.Name=="BudgetPostingRows");var row=grid.Items.Cast<BudgetPosting>().Single();
        Check(row.Amount==-12.34m&&row.Id==id&&row.AccountId==wallet&&row.Date=="2027-01-31"&&Selected.Id!=wallet,"Posting detail lost its account, split share or month.");
        grid.SelectedItem=row;
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"65-budget-posting-evidence.png"),1290,710,120);
        RenderMatrix(folder,"budget-postings",(FrameworkElement)Content,1290,710);
        Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(tabs.SelectedIndex==1&&Selected.Id==wallet&&((Row)register.SelectedItem).Id==id&&((Row)register.SelectedItem).Payment==22.34m&&before.SequenceEqual(Digest()),"Drill-down failed to select exact split transaction without writing.");
    }
 }
}
