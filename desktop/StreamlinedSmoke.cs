using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;

namespace Moneywork {
 partial class MainWindow {
    internal void ExerciseStreamlined(string folder){
        if(!App.Smoke)throw new InvalidOperationException();
        var prior=Digest();
        Action<string,int> render=(name,width)=>{
            var root=(FrameworkElement)Content;
            int height=width<1100?690:820;
            root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
            Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            RenderElement(root,Path.Combine(folder,name+".png"),width,height,96);
        };
        tabs.SelectedIndex=0;RefreshBudget();render("budget",1340);
        render("budget-small",1000);
        int rows=categoriesGrid.Items.Count;
        Check(categoriesGrid.Columns[1].Visibility==Visibility.Collapsed&&categoriesGrid.Columns[8].Visibility==Visibility.Collapsed,"Compact columns missing.");
        findBudget.Text="HOUSEHOLD";
        int first=categoriesGrid.SelectedIndex;
        Press(findBudget,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(first>=0&&categoriesGrid.SelectedIndex!=first&&categoriesGrid.Items.Count==rows,"Find hid rows or missed a match.");
        findBudget.Text="no such category";
        Press(findBudget,Key.F2,Keyboard.PreviewKeyDownEvent);
        Check(openEntry==null&&noBudgetMatch.Visibility==Visibility.Visible,"Search miss opened an unrelated budget row.");
        var food=categoriesGrid.Items.Cast<BudgetCategory>().Single(r=>r.Name=="Household / Groceries");
        food.Section.Expanded=false;
        findBudget.Text="Groceries";
        Check(food.Section.Expanded,"Find did not reveal the collapsed group.");
        var chosen=categoriesGrid.SelectedItem as BudgetCategory;
        Check(chosen!=null&&chosen.Name=="Household / Groceries"&&chosen.DisplayTarget==300m&&chosen.DisplayActual==147.99m,"Wrong budget match or amounts.");
        Press(findBudget,Key.F2,Keyboard.PreviewKeyDownEvent);
        Check(Field(openEntry,"TargetAmount").Text=="300.00","Find opened the wrong amount.");Click(openEntry,"Cancel");
        StartClick(categoryCommands,"More columns");render("full",1340);
        Check(categoriesGrid.Columns[1].Visibility==Visibility.Visible&&categoriesGrid.Columns[8].Visibility==Visibility.Visible&&
            categoriesGrid.SelectedItem==chosen,"Details lost selection or columns.");
        StartClick(categoryCommands,"Fewer columns");
        findBudget.Clear();
        WorkingBudget();
        var working=(FrameworkElement)openEntry.Content;
        working.Measure(new Size(openEntry.Width,Double.PositiveInfinity));
        RenderElement(working,Path.Combine(folder,"working.png"),(int)openEntry.Width,(int)Math.Ceiling(working.DesiredSize.Height));
        Click(openEntry,"Close");
        OpenReportCentre();render("reports",1340);
        render("reports-small",1000);
        var search=Controls<TextBox>(reportLibrary).Single(t=>t.Name=="FindReport");
        Check(Controls<Button>(reportLibrary).Count(b=>b.IsEnabled)>=StandardReports().Count(),"Missing report links.");
        search.Text="impossible report phrase";
        Press(search,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(reportSections.SelectedIndex==CentreIndex&&!Controls<Button>(reportLibrary).Any(),"An empty search opened a report.");
        Press(search,Key.Escape,Keyboard.PreviewKeyDownEvent);
        Check(search.Text==""&&Controls<Button>(reportLibrary).Any(),"Escape did not restore reports.");
        search.Text="payoff dates";
        Check(Controls<Button>(reportLibrary).Any(b=>AutomationProperties.GetName(b)=="Mortgage and equity"),"Description search failed.");
        search.Text="INCOME";render("search",1000);
        Press(search,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(reportTitle.Text=="Income and spending"&&activityActions.Visibility==Visibility.Visible,"Wrong report or missing tools.");
        OpenActivity("Category","All");render("activity",1340);
        OpenActivity("Category","All",true);render("compare",1000);
        OpenWorthHistory();render("worth",1340);
        Check(activityActions.Visibility==Visibility.Collapsed&&worthActions.Visibility==Visibility.Visible,"Wrong export scope.");
        OpenBalanceReport();render("balances",1340);
        OpenForecastReport();render("forecast",1340);
        OpenStatement();render("statement",1340);
        OpenSpendingReport();render("spending",1340);
        OpenMonthReview();render("review",1340);
        tabs.SelectedIndex=6;render("assets",1340);
        Appearance.Apply("Dark",true);
        OpenReportCentre();render("reports-dark",1000);
        tabs.SelectedIndex=0;RefreshBudget();render("budget-dark",1000);
        Check(prior.SequenceEqual(Digest()),"Navigation wrote to the ledger.");
    }
 }
}
