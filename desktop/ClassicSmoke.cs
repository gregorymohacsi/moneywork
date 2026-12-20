using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace Moneywork {
 partial class MainWindow {
    internal static void ExerciseClassic(string folder){
        var w=new MainWindow(true);
        try{w.ForecastCorrection(folder);}
        finally{w.Close();}
        w=new MainWindow(true);
        try{
            w.tabs.SelectedIndex=4;
            Check(w.overviewValues["payday"].Contains("$2,685.98")&&w.overviewValues["low"].Contains("$2,685.98"),"Edited daily low lost on restart.");
        }finally{w.Close();}
    }
    void ForecastCorrection(string folder){
        Action<string> shot=name=>RenderElement((FrameworkElement)Content,Path.Combine(folder,name+".png"),1366,768,96);
        tabs.SelectedIndex=4;
        var id=Selected.Id;var date=asOf.Text;var period=budgetMonth.Text;var variant=CurrentVariant.Id;
        Check(overviewValues["payday"].Contains("$2,697.48 on 2027-02-17"),"Initial low differs.");
        shot("Home");
        Check(overviewValues["payday"].Contains("Review transactions (1)"),"Legacy posting pointed to the statement inbox.");
        Activate(Controls<Button>(home).Single(b=>b.Name=="HomeReviewRegister"));
        Check(tabs.SelectedIndex==1&&register.Items.Count==1&&register.Items.Cast<Row>().Single().NeedsReview,"Review link did not select outstanding work.");
        ResetRegisterFilters();BackPage();Check(tabs.SelectedIndex==4,"Review link lost Home.");
        var button=Controls<Button>(home).Single(b=>Controls<TextBlock>(b).Any(t=>t.Text=="Electricity"));
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            var f=Application.Current.Windows.OfType<Form>().Single(x=>x.Title=="Edit bill or deposit");
            try{
                var amount=(TextBox)f.FieldControl("Amount (negative for bill)");
                Check(amount.Text=="-105.00","Wrong commitment.");
                amount.Text="-116.50";
                RenderElement((FrameworkElement)f.Content,Path.Combine(folder,"Payment.png"),466,403,96);
                Click(f,"_Save");
            }finally{if(f.IsVisible)f.Close();}
        }));
        Activate(button);
        Check(tabs.SelectedIndex==4&&Selected.Id==id&&date==asOf.Text&&period==budgetMonth.Text&&variant==CurrentVariant.Id,"Correction changed context.");
        Check(overviewValues["payday"].Contains("$2,685.98 on 2027-02-17")&&overviewValues["low"].Contains("$2,685.98"),"Home low did not refresh.");
        Check(Controls<TextBlock>(home).Any(t=>t.Text.Contains("116.50")),"Corrected payment missing.");
        shot("Updated");
        OpenOverviewCard("low");
        Check(selectedDate=="2027-02-17"&&DailyClose(scenarioDays,selectedDate)==268598,"Calendar low differs.");
        BackPage();Check(tabs.SelectedIndex==4,"Lost Home on Back.");
        OpenAccount(Selected);shot("Register");
        var shown=VisualControls<DataGridRow>(register).Count(r=>{
            double y=r.TranslatePoint(new Point(),register).Y;
            return y>=0&&y+r.ActualHeight<=register.ActualHeight;
        });
        Check(shown>=18,"Visible rows "+shown);
        File.WriteAllText(Path.Combine(folder,"rows.txt"),shown.ToString());
        tabs.SelectedIndex=7;shot("All");
        BackPage();Check(tabs.SelectedIndex==1,"Register position lost.");
        tabs.SelectedIndex=0;OpenAnnual();
        foreach(int mode in new[]{1,2,3,4}){
            annualMode.SelectedIndex=mode;shot("Year-"+mode);
            Check(annualIndex==1&&AnnualRow("Spending").Cells[1].Bottom==null,"Annual measure lost the month.");
            var amount=AnnualRow("Spending").Cells[1];
            if(mode==3)Check(Core.Num(amount.Difference)==80256-179500,"Wrong variance.");
            if(mode==4){
                var outlook=Core.Dict(BudgetData(null,true));
                var estimated=Core.Arr(outlook["rows"]).Select(Core.Dict).Where(x=>Equals(x["flow"],"Expense")).Sum(x=>Core.Num(x["projected"]));
                Check(Core.Num(amount.Forecast)==estimated,"Monthly and annual dated forecast differ.");
                Check(annualTree[1].Cells[2].Actual==null,"Invented future actual.");
                Check(AnnualRow("Spending").Cells[2].Planned==null,"Unset future targets turned into a zero budget.");
            }
        }
    }
 }
}
