using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    internal static void ExerciseHolds(string folder){
        string old=Core.Db;string theme=Appearance.Mode;bool teal=Appearance.Teal;
        var proof=new Dictionary<string,object>();
        try{
            foreach(bool january in new[]{true,false}){
                string path=Path.Combine(Path.GetTempPath(),"Moneywork-Hold-"+Guid.NewGuid().ToString("N")+".sqlite");
                MainWindow w=null;
                try{
                    w=App.OpenFixtureThroughWelcome(path,true);
                    if(january){w.JanuaryHoldCheck(folder,proof);continue;}
                    w.HoldJourney(folder,proof);w.Close();
                    w=App.OpenFixtureThroughWelcome(path,false);
                    w.HoldReload(folder,proof);
                }finally{if(w!=null)w.Close();Core.Db=old;File.Delete(path);}
            }
            File.WriteAllText(Path.Combine(folder,"hold-native.json"),new JavaScriptSerializer().Serialize(proof));
        }finally{Appearance.Apply(theme,teal);}
    }
    void JanuaryHoldCheck(string folder,Dictionary<string,object> proof){
        MakeCashAccount("2027-01-01","300");
        PaydayPeriod("2027-01-01","0");CloseFictionStatement("2027-01-01","300","300");
        CalendarBill("2027-01-02","Service","-380","Transport");
        CalendarBill("2027-01-18","Fictional pay","1000","Salary",true);
        EnterPayday("2027-01-18");
        Check(overviewValues["payday"].Contains("-$80.00 on 2027-01-02"),"January margin "+overviewValues["payday"]);
        proof["january"]=overviewValues["payday"];
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"hold-january.png"),1040,680,120);
        OpenOverviewCard("low");
        Check(selectedDate=="2027-01-02"&&DailyClose(baseDays,"2027-01-02")==-8000&&DailyClose(baseDays,"2027-01-17")==-8000&&
            DailyClose(baseDays,"2027-01-18")==92000&&DailyClose(baseDays,"2027-01-31")==92000,"Saturday bill or Monday payroll moved.");
        SaveCalendarFixture(folder,"Fictional-hold-january.sqlite");
    }
    void NewGoalHold(string name,string due,string target,string amount){
        InvokeMenu(this,"Savings _goal...");
        Field(goalWindow,"GoalName").Text=name;Field(goalWindow,"GoalDue").Text=due;
        Field(goalWindow,"GoalTarget").Text=target;Field(goalWindow,"GoalEarmark").Text=amount;
        Combo(goalWindow,"GoalSchedule").SelectedIndex=1;
        Click(goalWindow,"_Preview");Click(goalWindow,"_Review hold...");
        Check(holdWindow!=null,"Missing review.");
    }
    void HoldJourney(string folder,Dictionary<string,object> proof){
        MakeCashAccount("2027-04-01","700");
        PaydayPeriod("2027-04-13","100");CloseFictionStatement("2027-04-13","700","700");
        CalendarBill("2027-04-15","School bus","-80","Transport");
        CalendarBill("2027-04-18","Salary","2000","Salary",true);
        EnterPayday("2027-04-16");
        Check(overviewValues["payday"].Contains("$520.00"),"Initial payday margin.");
        var before=Digest();
        NewGoalHold("WOF and service","2027-07-31","300","125.01");
        var save=Controls<Button>(holdWindow).Single(x=>Equals(x.Content,"_Save hold"));
        Check(save.IsEnabled&&save.Tag!=null&&!save.IsDefault&&FocusManager.GetFocusedElement(holdWindow)==Combo(holdWindow,"HoldLink"),"Review keyboard or save.");
        var text=Controls<TextBlock>(holdWindow).Single(x=>x.Name=="HoldMargin");
        Check(text.Text.Contains("$520.00")&&text.Text.Contains("$394.99"),"Margin preview: "+text.Text);
        var root=(FrameworkElement)holdWindow.Content;
        foreach(var theme in new[]{"Classic","Dark","Light"}){
            Appearance.Apply(theme,false);
            foreach(int dpi in new[]{96,120,144}){
                RenderElement(root,Path.Combine(folder,"hold-"+theme+"-"+dpi+".png"),dpi==144?498:580,460,dpi);
                Check(text.ActualHeight>=15&&text.ActualWidth>390&&save.ActualHeight>18,"Hold figures hidden.");
            }
        }
        Field(holdWindow,"HoldBuffer").Text="90";
        Check(!save.IsEnabled&&save.Tag==null,"Stale preview remained enabled.");
        Click(holdWindow,"_Cancel");Click(goalWindow,"_Close");
        Check(Digest().SequenceEqual(before),"Cancel wrote to file.");
        NewGoalHold("WOF and service","2027-07-31","300","125.01");
        Press(Controls<Button>(holdWindow).Single(b=>Equals(b.Content,"_Save hold")),Key.Enter,Keyboard.KeyDownEvent);
        Check(goalWindow==null&&holdWindow==null&&overviewValues["payday"].Contains("$394.99"),"Saving goal with Enter failed.");
        NewGoalHold("Bus pass","2027-04-15","80","45");
        var link=Combo(holdWindow,"HoldLink");
        Check(link.Items.Count==2&&link.SelectedIndex==-1&&!Controls<Button>(holdWindow).Single(b=>Equals(b.Content,"_Save hold")).IsEnabled,"Bill was inferred.");
        link.SelectedIndex=1;
        var evidence=Controls<TextBlock>(holdWindow).Single(x=>x.Name=="HoldEvidence").Text;
        Check(evidence.Contains("Already in bills $45.00")&&evidence.Contains("Additional hold $125.01"),"Overlapping hold counted twice. "+evidence);
        RenderElement((FrameworkElement)holdWindow.Content,Path.Combine(folder,"hold-linked.png"),580,462,120);
        Click(holdWindow,"_Save hold");
        Check(holdWindow==null&&overviewValues["payday"].Contains("$394.99")&&overviewValues["payday"].Contains("Goals held $170.01"),"Bill double counted.");
        proof["before_restart"]=overviewValues["payday"];
        RememberBudget();
    }
    void HoldReload(string folder,Dictionary<string,object> proof){
        var before=Digest();EnterPayday("2027-04-16");
        Check(Equals(proof["before_restart"],overviewValues["payday"]),"Changed on restart.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"hold-overview.png"),1050,684,120);
        OpenOverviewCard("low");
        Check(DailyClose(baseDays,"2027-04-15")==62000&&DailyClose(baseDays,"2027-04-16")==262000,"Hold altered calendar or Friday pay.");
        InvokeMenu(this,"_Overview");OpenOverviewCard("payday");
        var details=Controls<TextBlock>(this).Single(t=>t.Name=="PaydayDetails").Text;
        Check(details.Contains("WOF and service $125.01")&&details.Contains("Bus pass $45.00 (in bills)")&&details.Contains("Buffer $100.00"),"Missing breakdown.");
        proof["breakdown"]=details;
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"hold-breakdown.png"),1130,765,120);
        InvokeMenu(this,"Savings _goal...");
        var stored=Combo(goalWindow,"SavedGoals");
        Check(stored.Items.Count==3,"Saved goal count.");
        stored.SelectedIndex=2;
        Check(Field(goalWindow,"GoalEarmark").Text=="125.01"&&Combo(goalWindow,"GoalSchedule").SelectedIndex==1,"Lost saved amount or schedule.");
        Click(goalWindow,"_Preview");
        RenderElement((FrameworkElement)goalWindow.Content,Path.Combine(folder,"hold-loaded.png"),638,510,120);
        Field(goalWindow,"GoalEarmark").Text="0";
        Field(goalWindow,"GoalAsOf").Text="2027-06-01";
        Click(goalWindow,"_Preview");Click(goalWindow,"_Review hold...");
        Check(!Controls<Button>(holdWindow).Single(b=>Equals(b.Content,"_Release hold")).IsEnabled&&
            Controls<TextBlock>(holdWindow).Single(t=>t.Name=="HoldMargin").Text.Contains("Reconcile"),"Stale cash released funds.");
        RenderElement((FrameworkElement)holdWindow.Content,Path.Combine(folder,"hold-stale.png"),580,460,120);
        Click(holdWindow,"_Cancel");
        Field(goalWindow,"GoalAsOf").Text="2027-04-13";
        Click(goalWindow,"_Preview");Click(goalWindow,"_Review hold...");
        Check(Controls<TextBlock>(holdWindow).Single(t=>t.Name=="HoldMargin").Text.Contains("$520.00"),"Release preview.");
        Check(Digest().SequenceEqual(before),"Read or preview changed money file.");
        File.Copy(Core.Db,Path.Combine(folder,"walkthrough","Fictional-hold.sqlite"),true);
        Click(holdWindow,"_Release hold");
        InvokeMenu(this,"_Overview");
        Check(overviewValues["payday"].Contains("Scheduled margin $520.00")&&overviewValues["payday"].Contains("Goals held $45.00"),"Wrong release amount.");
        proof["released"]=overviewValues["payday"];
    }
 }
}
