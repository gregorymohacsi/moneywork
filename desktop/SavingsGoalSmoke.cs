using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    internal static void ExerciseSavingsGoal(string folder){
        string old=Core.Db,path=Path.Combine(Path.GetTempPath(),"Moneywork-Goal-"+Guid.NewGuid().ToString("N")+".sqlite");
        string theme=Appearance.Mode;bool teal=Appearance.Teal;MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(path,true);
            w.MakeCashAccount("2027-01-01","800");
            Core.Call(Core.Req("new_account","name","Fictional savings","kind","Savings","date","2027-01-01","amount","50"));
            w.LoadAccounts();w.ChooseFixtureAccount("Fictional everyday");
            w.CalendarBill("2027-01-18","Salary","2000","Salary",true);
            w.CalendarBill("2027-04-18","WOF and service","-300","Transport");
            w.PaydayPeriod("2027-01-17","100");
            w.RememberBudget();
            var before=Digest();
            w.GoalJourney(folder);w.Close();w=App.OpenFixtureThroughWelcome(path,false);
            InvokeMenu(w,"Savings _goal...");
            Check(Field(w.goalWindow,"GoalName").Text==""&&Field(w.goalWindow,"GoalEarmark").Text=="0.00","Planner stored a contribution.");
            Click(w.goalWindow,"_Close");
            Check(before.SequenceEqual(Digest()),"Goal preview, cancellation or reopen changed the ledger.");
            File.Copy(path,Path.Combine(Directory.CreateDirectory(Path.Combine(folder,"walkthrough")).FullName,"Fictional-goal.sqlite"),true);
        }finally{
            Appearance.Apply(theme,teal);
            if(w!=null)w.Close();
            Core.Db=old;File.Delete(path);
        }
    }
    void GoalJourney(string folder){
        var before=Digest();var json=new JavaScriptSerializer();
        var proof=new Dictionary<string,object>();
        InvokeMenu(this,"Savings _goal...");
        var w=goalWindow;var root=(FrameworkElement)w.Content;
        var title=Field(w,"GoalName");var target=Field(w,"GoalTarget");var due=Field(w,"GoalDue");var saved=Field(w,"GoalEarmark");
        var account=Combo(w,"GoalAccount");var source=Combo(w,"GoalSchedule");
        var grid=Controls<DataGrid>(w).Single();
        var status=Controls<TextBlock>(w).Single(t=>t.Name=="GoalStatus");
        var needed=Controls<TextBlock>(w).Single(t=>t.Name=="GoalNeeded");
        var preview=Controls<Button>(w).Single(b=>b.IsDefault);
        Check(FocusManager.GetFocusedElement(w)==title&&Equals(preview.Content,"_Preview")&&
            Controls<Button>(w).Single(b=>b.IsCancel).Content.Equals("_Close"),"Goal focus or keyboard path.");
        Check(Field(w,"GoalAsOf").Text=="2027-01-17"&&source.Items.Count==2&&source.SelectedIndex==0,"Wrong account, schedule or default.");
        title.Text="WOF and service";target.Text="300.001";due.Text="2027-04-18";Click(w,"_Preview");
        Check(grid.Tag==null&&Controls<TextBlock>(w).Any(t=>t.Text.Contains("target in dollars")),"Invalid target accepted.");
        target.Text="300.00";
        Action<string> capture=key=>{Click(w,"_Preview");Check(grid.Tag!=null,"No goal result for "+key);proof[key]=grid.Tag;};
        capture("optional");Check(grid.Items.Count==0&&status.Text.Contains("income"),"An income schedule was inferred.");
        source.SelectedIndex=1;
        Check(grid.Tag==null&&needed.Text=="","A previous result survived a scope change.");
        Press(preview,Key.Enter,Keyboard.KeyDownEvent);
        Check(grid.Tag!=null&&grid.Items.Count==4&&status.Text=="4 paydays"&&needed.Text=="$300.00 still needed","Enter did not show four paydays.");
        string initial=json.Serialize(grid.Tag);capture("four");
        Check(initial==json.Serialize(grid.Tag),"Rereading a goal moved money.");
        var dates=new[]{"Mon 18 Jan 2027","Thu 18 Feb 2027","Thu 18 Mar 2027","Fri 16 Apr 2027"};
        var rows=grid.Items.Cast<GoalDay>().ToList();
        Check(rows.Select(r=>r.Payday).SequenceEqual(dates)&&rows.All(r=>r.Proposed==75m)&&
            rows.Select(r=>r.Left).SequenceEqual(new[]{225m,150m,75m,0m}),"Goal dates or cumulative amount changed.");
        foreach(var theme in new[]{"Classic","Dark","Light"}){
            Appearance.Apply(theme,false);
            foreach(int dpi in new[]{96,120,144}){
                int width=dpi==144?534:626,height=dpi==144?432:484;
                RenderElement(root,Path.Combine(folder,"goal-"+theme+"-"+dpi+".png"),width,height,dpi);
                Check(grid.ActualHeight>=4*DesktopType.Row+24&&grid.ActualWidth>490,"Payday grid clipped.");
                Check(grid.Columns.All(c=>c.ActualWidth>=150)&&grid.Columns.Sum(c=>c.ActualWidth)<=grid.ActualWidth,"Clipped payday column.");
                var amounts=VisualControls<TextBlock>(root).Where(t=>t.Text.Contains("$")).ToList();
                Check(amounts.Count>=9,"Goal amount cells not rendered.");
                foreach(var label in amounts){
                    var text=new FormattedText(label.Text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                        new Typeface(label.FontFamily,label.FontStyle,label.FontWeight,label.FontStretch),label.FontSize,label.Foreground,1);
                    Check(label.ActualWidth+3>=text.Width&&label.ActualHeight+2>=text.Height,"Clipped savings figure "+label.Text);
                }
            }
        }
        saved.Text="61.01";
        Check(grid.Tag==null&&grid.Items.Count==0,"Stale plan after editing earmark.");
        capture("partial");
        Check(needed.Text=="$238.99 still needed"&&grid.Items.Cast<GoalDay>().Select(r=>r.Proposed)
            .SequenceEqual(new[]{59.75m,59.75m,59.75m,59.74m}),"Earmark counted twice or lost a cent.");
        RenderElement(root,Path.Combine(folder,"goal-earmarked.png"),626,470,120);
        due.Text="2027-01-16";capture("overdue");
        Check(grid.Items.Count==0&&status.Text=="Overdue"&&needed.Text=="$238.99 still needed","Overdue amount hidden.");
        RenderElement(root,Path.Combine(folder,"goal-overdue.png"),626,450,120);
        due.Text="2027-01-20";Field(w,"GoalAsOf").Text="2027-01-18";capture("none");
        Check(grid.Items.Count==0&&status.Text.Contains("No available payday"),"Cutoff reused as a contribution date.");
        saved.Text="300.00";capture("met");
        Check(status.Text.Contains("reported earmark")&&needed.Text=="$0.00 still needed","Reported amount treated as a payment.");
        account.SelectedIndex=1;
        Check(source.Items.Count==1&&source.SelectedIndex==0&&grid.Tag==null&&saved.Text=="0.00","Schedule or earmark escaped account scope.");
        Click(w,"_Close");
        Check(goalWindow==null&&Selected.Id==1&&asOf.Text=="2027-01-17"&&before.SequenceEqual(Digest()),"Planner mutated selection, cutoff or ledger.");
        File.WriteAllText(Path.Combine(folder,"goal-native.json"),json.Serialize(proof));
    }
 }
}
