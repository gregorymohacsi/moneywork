using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    public static void ExerciseCategories(string folder){
        if(!App.Smoke)throw new InvalidOperationException();
        string old=Core.Db,db=Path.Combine(Path.GetTempPath(),"Moneywork-Categories-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;string mode=Appearance.Mode;bool teal=Appearance.Teal;
        try{
            Core.Db=db;Core.Call(Core.Req("sample_household"));Appearance.Apply("Dark",true);
            w=new MainWindow(true);w.CategoryJourney(folder);w.Close();
            var before=Digest();w=new MainWindow(true);
            Check(w.Categories.Contains("Housing / Weekly food")&&!w.Categories.Contains("Household / Groceries")&&w.Categories.Contains("Housing / Windows"),"Category list did not persist.");
            w.OpenActivity("Report group","All",false,"Housing / Weekly food");
            Check(w.activityGrid.Items.Cast<ActivityLine>().Single().Name=="Essentials","Report group did not persist.");
            Check(before.SequenceEqual(Digest()),"Reopening changed the ledger.");
        }finally{if(w!=null)w.Close();Core.Db=old;Appearance.Apply(mode,teal);File.Delete(db);}
    }
    void CategoryJourney(string folder){
        Action<string,EntryForm> capture=(name,f)=>{
            var root=(FrameworkElement)f.Content;root.Measure(new Size(f.Width,Double.PositiveInfinity));
            RenderElement(root,Path.Combine(folder,name+".png"),(int)f.Width,(int)Math.Ceiling(root.DesiredSize.Height),96);
        };
        tabs.SelectedIndex=0;RefreshBudget();var balance=Selected.Balance;
        var before=Digest();
        OpenActivity("Category","Expenses",false,"Household / Groceries");
        ActivityFavourites();Field(openEntry,"FavouriteName").Text="Food";Click(openEntry,"Save current");
        tabs.SelectedIndex=0;ManageCategories();var manager=openEntry;
        var grid=Controls<DataGrid>(manager).Single(g=>g.Name=="CategoryList");
        grid.SelectedItem=grid.Items.Cast<CategoryNode>().Single(n=>n.Path=="Household / Groceries");
        capture("categories",manager);
        Check(grid.Columns[0].ActualWidth>300,"Category list too narrow.");
        Click(manager,"Rename / _move...");
        Combo(categoryEditor,"CategoryParent").SelectedItem="Housing";Field(categoryEditor,"CategoryName").Text="Weekly food";
        Combo(categoryEditor,"ReportGroup").Text="Essentials";capture("move",categoryEditor);
        Click(categoryEditor,"Cancel");Check(before.SequenceEqual(Digest()),"Cancel changed the ledger.");
        Click(manager,"Rename / _move...");Combo(categoryEditor,"CategoryParent").SelectedItem="Housing";
        Field(categoryEditor,"CategoryName").Text="Weekly food";Combo(categoryEditor,"ReportGroup").Text="Essentials";
        Click(categoryEditor,"Save category");
        Check(categoryEditor==null&&Categories.Contains("Housing / Weekly food")&&Selected.Balance==balance,"Move failed.");
        Click(manager,"Close");
        EditTarget(true);var entry=openEntry;Click(entry,"New category or subcategory...");
        Combo(categoryEditor,"CategoryParent").SelectedItem="Housing";Field(categoryEditor,"CategoryName").Text="Windows";
        capture("create",categoryEditor);Click(categoryEditor,"Save category");
        Check(Combo(entry,"TargetCategory").Text=="Housing / Windows"&&categoryRows.All(r=>r.Name!="Housing / Windows"),"Independent new category created a target or lost selection.");
        Field(entry,"TargetAmount").Text="28.46";Click(entry,"Save target");
        Check(categoryRows.Single(r=>r.Name=="Housing / Windows").Planned==28.46m,"Target not saved.");
        var hash=Digest();
        WorkingBudget();capture("working",openEntry);
        Check(Controls<DataGrid>(openEntry).Single().Columns[0].ActualWidth>245,"Grouped labels clipped.");
        var lines=Controls<DataGrid>(openEntry).Single().Items.Cast<WorkingLine>();
        Check(lines.Any(r=>r.Group&&r.Path=="Housing"&&r.Share!="")&&lines.Any(r=>r.Path=="Housing / Windows"&&r.Plan==28.46m),"Grouped budget lost share or plan.");
        Check(WorkingCsv(lines,periodLabel,"Baseline").Split('\n').Any(line=>line.Contains("\"Housing / Windows\",Expense")&&
            line.Contains(",28.46,")),"Budget export lost exact amounts.");
        Click(openEntry,"‹ Previous");Check(budgetMonth.Text=="2027-01","Wrong previous period.");
        Click(openEntry,"Next ›");Check(budgetMonth.Text=="2027-02","Wrong next period.");
        Click(openEntry,"Close");
        OpenActivity("Category","All",true);
        var report=ReadSpending(activity.From,activity.Through,0,null);
        foreach(var key in ActivityKeys){
            activityRows.SelectedItem=key;
            var rows=activityGrid.Items.Cast<ActivityLine>();
            Check(rows.Sum(r=>r.Spent)==Core.Num(report["spent"])/100m&&rows.Sum(r=>r.Income)==Core.Num(report["received"])/100m,"Activity total changed by "+key);
        }
        activityRows.SelectedItem="Category";
        var group=activityGrid.Items.Cast<ActivityLine>().Single(l=>l.Name=="Housing / Weekly food");
        activityGrid.SelectedItem=group;
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"activity.png"),1120,680,96);
        Check(activityDetail.Columns[2].ActualWidth>200&&activityGrid.Columns[0].ActualWidth>200,"Report text columns clipped.");
        Check(group.Now.Count>0&&group.Prior.Count>0&&activityDetail.Items.Count==group.Now.Count,"Missing period contributions.");
        activitySide.SelectedIndex=1;
        Check(activityDetail.Items.Count==group.Prior.Count&&ActivityCsv().Contains("Housing / Weekly food")&&CsvLabel("=1+1").StartsWith("\"'"),"Comparison or export failed.");
        ActivityOptions();Combo(openEntry,"ActivityCategory").Text="Housing";Click(openEntry,"Apply filters");
        Check(activityGrid.Items.Cast<ActivityLine>().All(l=>InBranch(l.Name,"Housing"))&&activityGrid.Items.Count>0,"Parent filter failed.");
        ActivityFavourites();Field(openEntry,"FavouriteName").Text="House";Click(openEntry,"Save current");
        ApplyActivity(BudgetFilter());ActivityFavourites();Controls<ListBox>(openEntry).Single().SelectedItem="House";Click(openEntry,"Open selected");
        Check(activity.Path=="Housing"&&hash.SequenceEqual(Digest()),"Report favourite or read-only check failed.");
        ActivityFavourites();Controls<ListBox>(openEntry).Single().SelectedItem="Food";Click(openEntry,"Open selected");
        Check(activity.Path=="Housing / Weekly food"&&activityGrid.Items.Count==1,"Saved filter lost a moved category.");
        OpenReportCentre();RefreshFavouritesMenu();
        favouritesMenu.Items.OfType<MenuItem>().Single(m=>m.Header.ToString().StartsWith("Food ")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(reportSections.SelectedIndex==3&&activity.Path=="Housing / Weekly food"&&hash.SequenceEqual(Digest()),"Reports menu lost a moved category or changed the ledger");
        budgetDay=18;var cycle=BudgetFilter();
        Check(cycle.From=="2027-02-18"&&cycle.Through=="2027-03-17"&&Iso(PriorDate(BudgetDate(cycle.From),cycle))=="2027-01-18","Cycle report boundaries slipped.");
    }
 }
}
