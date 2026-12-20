using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    public static void ExerciseOverview(string folder){
        ExerciseMix(folder);
        ExerciseAccountDates(folder);
    }
    void CheckBalanceCards(string folder,string name,string day=null,long amount=0){
        var plot=Controls<OverviewTrend>(overviewLinks["low"]).SingleOrDefault();
        Check(day==null?plot==null:plot!=null&&plot.AxesDrawn&&plot.LowDate==day&&plot.LowCents==amount,
            "Projection, marker date or rendered axes differ for "+name);
        var result=new {account=Selected.Id,cutoff=asOf.Text,month=BudgetFirst(),buffer=cashBuffer.Text,
            scenario=CurrentVariant.Id,summary=overviewLinks["low"].Tag,position=overviewLinks["accounts"].Tag,
            label=overviewValues["low"],balances=overviewValues["accounts"],marker=day};
        File.WriteAllText(Path.Combine(folder,"overview-"+name+".json"),
            new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(result));
    }
    void OpenOverviewCard(string id){overviewLinks[id].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    void ExerciseOverviewHousehold(string folder){
        detailedHome=true;
        string preference=PreferenceFile("overview-v1");
        try{
            ChooseFixtureAccount("Everyday"); FixtureBudget(IsoDay(18));
            SetTargetThroughMenu("Expense","Household / Groceries","400.00");
            var bill=BillEditor(this,null);((TextBox)bill.FieldControl("Description")).Text="Upcoming sample insurance";
            ((TextBox)bill.FieldControl("First date")).Text=IsoDay(23);((TextBox)bill.FieldControl("Amount (negative for bill)")).Text="-400.00";
            ((ComboBox)bill.FieldControl("Budget category")).Text="Housing / Insurance";Click(bill,"_Save");
            InvokeMenu(this,"_Overview");
            Check(paydays[Selected.Id]=="2027-02-18"&&overviewValues["payday"].Contains("Scheduled margin $1,650.00"),"Automatic payday or coverage gate missing. "+paydays[Selected.Id]+" / "+asOf.Text+" / "+overviewValues["payday"]);
            OpenOverviewCard("payday");Field(this,"NextPayday").Text=IsoDay(25);Click(this,"_Calculate");
            var before=Digest();InvokeMenu(this,"_Overview");
            Check(overviewValues["payday"].Contains("Before 2027-01-25")&&overviewValues["payday"].Contains("Scheduled margin $1,650.00")&&
                overviewValues["payday"].Contains("Projected low $1,950.00 on 2027-01-23")&&overviewValues["low"].Contains("$1,950.00 on 2027-01-23")&&
                overviewValues["budget"].Contains("$320.00 of $400.00")&&overviewValues["accounts"].Contains("$3,030.00 posted cash")&&
                overviewValues["accounts"].Contains("$9,450.00")&&overviewValues["accounts"].Contains("$750.00"),"Overview differs from expected dated household amounts.");
            Check(mixCards.Count==1&&mixCards["mix"].Plot.Net=="+$1,680.00"&&Core.Num(mixCards["mix"].Data["spent"])==32000,
                "Overview counted credit payments, loan principal or internal transfers as spending.");
            RenderElement((FrameworkElement)Content,Path.Combine(folder,"44-overview.png"),1040,660,120);

            CheckBalanceCards(folder,"january","2027-01-23",195000);
            var viewport=(ScrollViewer)((TabItem)tabs.Items[4]).Content;
            Check(overviewLinks["budget"].TranslatePoint(new Point(0,overviewLinks["budget"].ActualHeight),viewport).Y<viewport.ActualHeight,"Budget summary outside the first screen.");
            RenderElement((FrameworkElement)Content,Path.Combine(folder,"mix-household-full.png"),1040,850,120);
            var widget=mixCards["mix"];
            var inbox=Controls<Button>(home).Single(b=>b.Name=="OverviewInbox");
            Check(inbox.IsTabStop&&System.Windows.Automation.AutomationProperties.GetName(inbox).Contains("0 to review")&&
                !Controls<TextBlock>(inbox).Any(t=>t.Text=="0"||t.Text=="10"),"Inbox count or accessible name missing. "+System.Windows.Automation.AutomationProperties.GetName(inbox));
            Check(Controls<Button>(widget.Frame).Count()==1&&widget.Frame.ActualHeight<255,"Widget action or height regression.");
            Press(widget.Plot,Key.Enter,Keyboard.KeyDownEvent);
            var proof=Controls<DataGrid>(mixEvidence).Single().Items.Cast<BudgetPosting>().ToList();
            Check(proof.Sum(p=>p.Amount)==-200m,"Wrong mortgage interest evidence.");
            MixSnapshot((FrameworkElement)mixEvidence.Content,folder,"household-postings",786,343,120);
            Click(mixEvidence,"Close");
            RenderMatrix(folder,"overview",(FrameworkElement)Content,1040,660);
            OpenOverviewCard("low");Check(selectedDate==IsoDay(23)&&tabs.SelectedIndex==2&&budgetCalendar.IsChecked==true&&scenarioDays.Select(Core.Dict).Any(d=>Equals(d["date"],IsoDay(23))&&Core.Num(d["balance"])==195000),"Low drill-down lost forecast context.");
            InvokeMenu(this,"_Overview");OpenOverviewCard("budget");Check(tabs.SelectedIndex==0&&ActualExpenses()==32000,"Monthly drill-down differs.");
            InvokeMenu(this,"_Overview");OpenOverviewCard("accounts");Check(tabs.SelectedIndex==1&&Selected.Balance==235000,"Account drill-down differs.");
            InvokeMenu(this,"_Overview");InvokeMenu(this,"Customize Overview...");
            var order=Controls<ListBox>(layoutWindow).Single();order.SelectedIndex=4;Click(layoutWindow,"Move _up");((CheckBox)order.Items[0]).IsChecked=false;
            RenderElement((FrameworkElement)layoutWindow.Content,Path.Combine(folder,"45-customize-overview.png"),415,335,120);
            Click(layoutWindow,"Cancel");Check(overviewLinks.Count==4&&!File.Exists(preference),"Cancel persisted a preference.");
            InvokeMenu(this,"Customize Overview...");order=Controls<ListBox>(layoutWindow).Single();order.SelectedIndex=4;Click(layoutWindow,"Move _up");
            ((CheckBox)order.Items[0]).IsChecked=false;Click(layoutWindow,"_Save");
            Check(!overviewLinks.ContainsKey("payday")&&overviewLayout[3].Id=="mix","Save lost visibility or order.");
            var reopened=new MainWindow(true);try{InvokeMenu(reopened,"_Overview");Check(!reopened.overviewLinks.ContainsKey("payday")&&reopened.overviewLayout[3].Id=="mix","Reopened workspace lost card order.");
                InvokeMenu(reopened,"Customize Overview...");Click(reopened.layoutWindow,"_Reset defaults");Click(reopened.layoutWindow,"_Save");
                Check(reopened.overviewLayout.Select(x=>x.Id).SequenceEqual(DefaultLayout().Select(c=>c.Id))&&reopened.overviewLinks.Count==4,"Reset failed.");
            }finally{reopened.Close();}
            Check(before.SequenceEqual(Digest()),"Overview browsing or preferences changed the money file.");
            RememberBudget();
            var handoff=Directory.CreateDirectory(Path.Combine(folder,"walkthrough")).FullName;
            File.Copy(Core.Db,Path.Combine(handoff,"Fictional-January.sqlite"),true);
            File.WriteAllText(Path.Combine(handoff,"Fictional-example.csv"),StatementHeader+"2027-01-19,walkthrough-only,Sample stationery,-6.40\n");
        }finally{File.Delete(preference);}
    }
 }
}
