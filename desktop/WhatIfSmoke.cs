using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    public static void ExerciseWhatIf(string folder){
        if(!App.Smoke)throw new InvalidOperationException();
        var old=Core.Db;string file=Path.Combine(Path.GetTempPath(),"Moneywork-Timing-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(file,true);
            w.MakeCashAccount("2027-04-14","700");
            w.PaydayPeriod("2027-04-14","0");
            w.CalendarBill("2027-04-18","Fictional salary","2000","Income / Salary",true);
            var bill=w.BillEditor(w,null);
            ((TextBox)bill.FieldControl("Description")).Text="Fictional vehicle service";
            ((TextBox)bill.FieldControl("First date")).Text="2027-04-19";
            ((TextBox)bill.FieldControl("Amount (negative for bill)")).Text="-900";
            ((ComboBox)bill.FieldControl("Budget category")).Text="Transport / Repairs";
            ((ComboBox)bill.FieldControl("Frequency")).SelectedItem="monthly";
            Click(bill,"_Save");
            Core.Call(Core.Req("new_account","name","Fictional reserve","kind","Savings","date","2027-04-14","amount","500"));
            w.LoadAccounts();w.ChooseFixtureAccount("Fictional everyday");
            w.PaydayPeriod("2027-04-14","0");w.RememberBudget();
            InvokeMenu(w,"_What-if workbench...");
            w.workbench.ExerciseMove(folder);w.workbench.Close();w.Close();
            w=App.OpenFixtureThroughWelcome(file,false);w.ChooseFixtureAccount("Fictional everyday");
            w.PaydayPeriod("2027-04-14","0");
            var digest=Digest();
            InvokeMenu(w,"_What-if workbench...");w.workbench.CheckReopened(folder);
            w.workbench.Close();
            w.LoadVariants(2);w.BudgetCalendarOpen();
            Check(DailyClose(w.baseDays,"2027-04-15")==70000&&DailyClose(w.scenarioDays,"2027-04-15")==-20000&&
                DailyClose(w.scenarioDays,"2027-04-19")==180000&&DailyClose(w.baseDays,"2027-04-19")==180000,
                "Budget calendar and saved timing scenario disagree.");
            Check(digest.SequenceEqual(Digest()),"Reopened comparison or calendar wrote to the ledger.");
            File.Copy(file,Path.Combine(folder,"walkthrough","Fictional-what-if.sqlite"),true);
        }finally{if(w!=null)w.Close();Core.Db=old;File.Delete(file);}
    }
    sealed partial class Workbench {
        void SetEnd(string value){
            through.Text=value;Press(through,Key.Enter,Keyboard.PreviewKeyDownEvent);
        }
        void Shot(string folder,string name,int w,int h,int dpi){
            RenderElement((FrameworkElement)Content,Path.Combine(folder,name+".png"),w,h,dpi);
            Check(events.Columns[0].ActualWidth>=154&&days.Columns[3].ActualWidth>=90&&
                events.Columns.Sum(x=>x.ActualWidth)<=events.ActualWidth&&days.Columns.Sum(x=>x.ActualWidth)<=days.ActualWidth,
                "Evidence name or variance column is clipped.");
            Check(plot.ActualHeight>=140&&summaryB.ActualWidth>=summaryB.DesiredSize.Width-1,"Clipped chart or figures.");
        }
        public void ExerciseMove(string folder){
            Check(data==null,"Expected empty selector.");
            foreach(var name in new[]{"Usual dates","Early service"}){
                Click(this,"_New scenario...");Field(Editor,"VariantName").Text=name;Click(Editor,"_Create");
            }
            SetEnd("2027-04-21");
            Check(data!=null&&Id(left)==1&&Id(right)==2&&series.Count==7&&series.All(d=>d.GapCents==0),"Missing comparison. "+empty.Text);
            var path=Directory.CreateDirectory(Path.Combine(folder,"walkthrough"));
            File.Copy(Core.Db,Path.Combine(path.FullName,"Fictional-before-move.sqlite"),true);
            var digest=Digest();
            Shot(folder,"106-what-if-before",1030,655,96);
            plot.ChooseAt(plot.Center(4));
            Check(days.SelectedIndex==4&&((TimingRow)events.SelectedItem).Original=="2027-04-19","Pointer lost service date.");
            Press(plot,Key.Enter,Keyboard.KeyDownEvent);Check(FocusManager.GetFocusedElement(this)==events,"Enter lost evidence.");
            Press(events,Key.Enter,Keyboard.PreviewKeyDownEvent);
            var field=Field(Editor,"MoveDate");
            var save=Controls<Button>(Editor).Single(x=>x.Name=="SaveMove");
            Check(field.Text=="2027-04-19"&&!save.IsEnabled,"Wrong occurrence or premature approval.");
            field.Text="2027-04-14";Click(Editor,"_Preview");Check(!save.IsEnabled,"Allowed a move across cutoff.");
            field.Text="2027-04-15";Click(Editor,"_Preview");
            Check(save.IsEnabled&&Controls<TextBlock>(Editor).Any(t=>t.Text.Contains("Shortfall $200.00")),"Missing reviewed shortfall.");
            RenderElement((FrameworkElement)Editor.Content,Path.Combine(folder,"107-what-if-preview.png"),523,315,120);
            field.Text="2027-04-17";Check(!save.IsEnabled,"Edited proposal retained approval.");
            Click(Editor,"Cancel");Check(digest.SequenceEqual(Digest()),"Cancel wrote to ledger.");
            Click(this,"_Inspect / move...");Field(Editor,"MoveDate").Text="2027-04-15";
            Click(Editor,"_Preview");Click(Editor,"_Save move");AssertNumbers();
        }
        void AssertNumbers(){
            Check(data!=null&&Id(left)==1&&Id(right)==2,"Named scenarios missing. "+empty.Text);
            Check(series.Select(d=>d.SavedCents).SequenceEqual(new long[]{70000,270000,270000,270000,180000,180000,180000})&&
                series.Select(d=>d.PostedCents.Value).SequenceEqual(new long[]{-20000,180000,180000,180000,180000,180000,180000}),
                "Projected balances changed.");
            Check(summaryB.Text.Contains("Shortfall $200.00")&&summaryB.Text.Contains("15 Apr 2027")&&
                rows.Count==2&&rows.Single(x=>x.Amount==-900).A=="2027-04-19"&&rows.Single(x=>x.Amount==-900).B=="2027-04-15",
                "Low, shortfall or date replacement missing.");
        }
        public void CheckReopened(string folder){
            SetEnd("2027-04-21");AssertNumbers();
            Shot(folder,"108-what-if-low",1030,655,96);
            Press(plot,Key.End,Keyboard.KeyDownEvent);
            Check(days.SelectedIndex==6&&events.Items.Count==2,"End did not show both movements.");
            Press(plot,Key.Right,Keyboard.KeyDownEvent);Check(plot.SelectedIndex==6,"Past end.");
            Press(plot,Key.Home,Keyboard.KeyDownEvent);Press(plot,Key.Left,Keyboard.KeyDownEvent);
            Check(plot.SelectedIndex==0&&events.Items.Count==1,"Wrong low sources.");
            days.SelectedIndex=4;Check(plot.SelectedIndex==4,"Table and plot selection disagree.");
            Shot(folder,"109-what-if-recovery",930,605,120);
            Click(this,"Go to B _low");Check(days.SelectedIndex==0,"Low jump failed.");
            Shot(folder,"110-what-if-low",904,550,144);
            SetEnd("2027-04-14");Check(data==null&&body.Visibility==Visibility.Collapsed,"Stale curves after invalid range.");
            SetEnd("2027-04-15");Check(series.Count==1&&series[0].PostedCents==-20000,"Moved-in occurrence lost.");
            SetEnd("2027-04-21");AssertNumbers();
            right.SelectedIndex=1;Check(data==null,"Identical scenario allowed.");
            right.SelectedIndex=2;AssertNumbers();
        }
    }
 }
}
