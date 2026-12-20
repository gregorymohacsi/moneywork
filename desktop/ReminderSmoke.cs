using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    sealed class DryQueue:IBillQueue {
        internal List<BillAlarm> Items=new List<BillAlarm>();
        public bool CanAdd{get;set;}
        internal int Added,Removed;
        public IEnumerable<BillAlarm> Pending(){return Items;}
        public void Add(BillAlarm alarm){Added++;Items.Add(alarm);}
        public void Remove(BillAlarm alarm){Removed++;Items.Remove(alarm);}
    }
    static void CheckBillTime(TimeZoneInfo nz){
        var prior=Thread.CurrentThread.CurrentCulture;
        try{
            Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo("ar-SA");
            var gap=BillClock.Resolve("2027-09-26","02:30",nz);
            var fold=BillClock.Resolve("2027-04-04","02:30",nz);
            Check(gap.Hour==3&&gap.Minute==0&&gap.Offset.TotalHours==13,"DST gap should use the first valid local time.");
            Check(fold.Hour==2&&fold.Minute==30&&fold.Offset.TotalHours==13,"Repeated wall time must use the earlier instant.");
            Check(BillClock.Resolve("2027-04-16","08:30",nz).UtcDateTime==new DateTime(2027,4,15,20,30,0,DateTimeKind.Utc),"NZ local date drifted.");
        }finally{Thread.CurrentThread.CurrentCulture=prior;}
        // Construct a real WinRT payload only. Smoke never creates a notifier.
        var pending=WindowsBillQueue.Prepare(new BillAlarm{At=DateTimeOffset.UtcNow.AddDays(1),Group="MW12345678901234",Tag="1234567890123456"});
        Check(pending.Group=="MW12345678901234"&&pending.Tag=="1234567890123456"&&
            pending.Content.InnerText=="Moneywork"+WindowsBillQueue.Message&&pending.Content.GetXml().Contains("silent=\"true\""),
            "Notification payload contained more than the generic silent prompt.");
    }
    static CheckBox ReminderCheck(Window editor,string name){return Controls<CheckBox>(editor).Single(x=>x.Name==name);}
    DataGrid UpcomingList(){return Controls<DataGrid>(upcomingWindow).Single(g=>g.Name=="UpcomingList");}
    void EditPower(){
        var grid=UpcomingList();
        grid.SelectedItem=grid.Items.Cast<UpcomingBill>().Single(r=>r.Name=="Fictional power");
        Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(reminderWindow!=null&&FocusManager.GetFocusedElement(reminderWindow)==ReminderCheck(reminderWindow,"KeepReminder"),"Reminder editor focus missing.");
    }
    void SetPower(bool enable,bool windows,string time,string lead){
        ReminderCheck(reminderWindow,"KeepReminder").IsChecked=enable;
        Field(reminderWindow,"LeadDays").Text=lead;
        Field(reminderWindow,"ReminderTime").Text=time;
        ReminderCheck(reminderWindow,"UseWindows").IsChecked=windows;
        Click(reminderWindow,"_Preview");
    }
    void SavePower(){
        var button=Controls<Button>(reminderWindow).Single(b=>Equals(b.Content,"_Save reminder"));
        Check(button.IsEnabled,"Expected approved preview before save.");
        Click(reminderWindow,"_Save reminder");
        Check(reminderWindow==null,"Save did not close the editor.");
    }
    void SimulateWindows(TimeZoneInfo zone,DryQueue queue){
        testZone=zone;testInstant=BillClock.Resolve("2027-04-12","08:00",zone);testQueue=queue;
    }
    public static void ExerciseReminders(string folder){
        if(!App.Smoke)throw new InvalidOperationException();
        var zone=TimeZoneInfo.FindSystemTimeZoneById("New Zealand Standard Time");
        CheckBillTime(zone);
        var old=Core.Db;string file=Path.Combine(Path.GetTempPath(),"Moneywork-Reminders-"+Guid.NewGuid().ToString("N")+".sqlite");
        var queue=new DryQueue{CanAdd=true};MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(file,true);
            w.MakeCashAccount("2027-04-01","700");
            w.PaydayPeriod("2027-04-12","100");
            w.CalendarBill("2027-04-18","Fictional power","-125.35","Household / Power");
            w.CalendarBill("2027-04-18","Fictional income","2000","Income / Salary",true);
            w.CalendarBill("2027-04-14","Fictional school bus","-80","Transport");
            var bill=w.BillEditor(w,null);
            ((TextBox)bill.FieldControl("Description")).Text="Fictional internet";
            ((TextBox)bill.FieldControl("First date")).Text="2027-04-20";
            ((ComboBox)bill.FieldControl("Frequency")).SelectedItem="monthly";
            ((TextBox)bill.FieldControl("Amount (negative for bill)")).Text="-49";
            Click(bill,"_Save");
            Core.Call(Core.Req("new_account","name","Fictional savings","kind","Savings","date","2027-04-01","amount","400"));
            w.SimulateWindows(zone,null);
            InvokeMenu(w,"_Upcoming bills…");w.EditPower();
            Check(!ReminderCheck(w.reminderWindow,"UseWindows").IsEnabled,"Smoke exposed a live Windows channel.");
            Click(w.reminderWindow,"Cancel");Click(w.upcomingWindow,"Close");
            w.SimulateWindows(zone,queue);w.ApprovePower(folder,queue);
            w.Close();w=App.OpenFixtureThroughWelcome(file,false);
            w.SimulateWindows(zone,null);InvokeMenu(w,"_Upcoming bills…");
            Check(w.UpcomingList().Items.Cast<UpcomingBill>().Single(b=>b.Name=="Fictional power").Status=="In app only"&&
                Controls<TextBlock>(w.upcomingWindow).Single(t=>t.Name=="QueueStatus").Text.Contains("Portable build"),"Portable build claimed Windows delivery.");
            RenderElement((FrameworkElement)w.upcomingWindow.Content,Path.Combine(folder,"97-portable-upcoming.png"),910,430,144);
            Click(w.upcomingWindow,"Close");
            w.SimulateWindows(zone,queue);w.RefreshReminderFiles();
            Check(queue.Added==1&&queue.Items.Count==1,"Reopening duplicated a notification.");
            w.ReminderChanges(queue);
            Check(queue.Items.Count==0,"Dry queue was not cleared.");
            File.WriteAllText(Path.Combine(folder,"reminder-dry-run.txt"),
                "Fictional dry run. Native payload created without a notifier. No OS schedule or delivery attempted.\r\n"+
                "In-memory additions "+queue.Added+", removals "+queue.Removed+", active "+queue.Items.Count+".\r\n"+
                "NZ daylight gap and fold verified. Identity present: "+WindowsBillQueue.HasIdentity()+".");
        }finally{
            if(w!=null)w.Close();
            if(Core.Db==file)File.Delete(GrantFile(1));
            Core.Db=old;File.Delete(file);
        }
    }

    void ApprovePower(string folder,DryQueue queue){
        var hash=Digest();InvokeMenu(this,"_Upcoming bills…");var list=UpcomingList();
        Check(list.Items.Count==6&&list.Items.Cast<UpcomingBill>().All(x=>x.Cost>0&&x.When=="Off"),"Default reminder or deposit leaked.");
        EditPower();SetPower(true,true,"25:00","2");
        var save=Controls<Button>(reminderWindow).Single(b=>Equals(b.Content,"_Save reminder"));
        Check(!save.IsEnabled,"Invalid time accepted.");
        SetPower(true,true,"08:30","2");
        Check(save.IsEnabled&&Controls<TextBlock>(reminderWindow).Single(t=>t.Name=="ReminderPreview").Text.Contains("2027-04-16  08:30  +12:00"),"Preview date or offset differs.");
        var content=(FrameworkElement)reminderWindow.Content;content.Measure(new Size(515,Double.PositiveInfinity));
        RenderElement(content,Path.Combine(folder,"96-bill-reminder-preview.png"),515,(int)Math.Ceiling(content.DesiredSize.Height)+8,120);
        Field(reminderWindow,"LeadDays").Text="4";Check(!save.IsEnabled,"Changed preview stayed approved.");
        Click(reminderWindow,"Cancel");Check(hash.SequenceEqual(Digest())&&queue.Added==0,"Preview or Cancel wrote a setting.");
        EditPower();SetPower(true,false,"08:30","2");SavePower();
        Check(queue.Added==0&&list.Items.Cast<UpcomingBill>().Single(r=>r.Name=="Fictional power").Status=="In app only","In-app rule requested OS access.");
        EditPower();SetPower(true,true,"08:30","2");SavePower();
        Check(queue.Added==1&&queue.Items.Single().At==BillClock.Resolve("2027-04-16","08:30",testZone),"Dry queue missed the approved date.");
        Click(upcomingWindow,"Re_fresh");Click(upcomingWindow,"Re_fresh");
        Check(queue.Added==1&&queue.Removed==0,"Refresh duplicated the reminder.");
        CheckDialogChrome(folder,"upcoming",upcomingWindow,815,385);
        var schedules=ScheduleWindow();
        try{CheckDialogChrome(folder,"schedules",schedules,810,385);}
        finally{schedules.Close();}
        RenderElement((FrameworkElement)upcomingWindow.Content,Path.Combine(folder,"95-upcoming-bills.png"),910,445,96);
        Click(upcomingWindow,"Close");SaveCalendarFixture(folder,"Fictional-reminders.sqlite");
        var foreign=new BillAlarm{Group="Unrelated",Tag="Different"};
        var blocked=new DryQueue{CanAdd=false};
        blocked.Items.Add(foreign);
        var raw=ReadUpcoming(Selected.Id);
        var isolated=new BillPlan(BillAlarm.GroupFor(Core.Db,Selected.Id),raw,Grants(Selected.Id),testZone,ReminderNow);
        bool failed=false;
        try{isolated.Sync(blocked,true);}catch(InvalidOperationException){failed=true;}
        Check(failed&&blocked.Items.Single()==foreign&&blocked.Added==0&&blocked.Removed==0&&
            isolated.Rows.Single(r=>r.Name=="Fictional power").Status=="Windows disabled","Blocked or unrelated Windows scope mishandled.");
    }
    void ReminderChanges(DryQueue queue){
        string oldKey=queue.Items.Single().Tag;
        InvokeMenu(this,"_Upcoming bills…");EditPower();SetPower(true,true,"11:15","1");SavePower();
        Check(queue.Items.Single().Tag==oldKey&&queue.Items[0].At.Hour==11&&queue.Removed==1,"Time edit did not replace a stable key.");
        EditPower();SetPower(false,false,"11:15","1");SavePower();
        Check(queue.Items.Count==0,"Turning off did not cancel.");
        EditPower();SetPower(true,true,"08:30","2");SavePower();Click(upcomingWindow,"Close");
        oldKey=queue.Items.Single().Tag;
        var row=ReadSchedules().Single(r=>r.Name=="Fictional power");var editor=BillEditor(this,row);
        ((TextBox)editor.FieldControl("First date")).Text="2027-04-19";Click(editor,"_Save");
        Check(queue.Items.Single().Tag!=oldKey&&queue.Items[0].At.Day==17,"Moved bill retained the old alert.");
        var review=OccurrenceWindow();var due=Controls<DataGrid>(review).Single(g=>g.Name=="DueList");
        due.SelectedItem=due.Items.Cast<Occurrence>().Single(o=>o.Name=="Fictional power");Click(review,"_Skip this occurrence");
        Check(queue.Items.Count==0,"Skipped occurrence still pending.");
        due.SelectedItem=due.Items.Cast<Occurrence>().Single(o=>o.Name=="Fictional power");Click(review,"_Undo decision");
        Check(queue.Items.Count==1,"Undo did not restore pending occurrence.");review.Close();
        ImportFiction(StatementHeader+"2027-04-17,power-ref,Fictional utility,-125.35");
        review=OccurrenceWindow();due=Controls<DataGrid>(review).Single(g=>g.Name=="DueList");
        due.SelectedItem=due.Items.Cast<Occurrence>().Single(o=>o.Name=="Fictional power");
        var postings=Controls<DataGrid>(review).Single(g=>g.Name=="PossiblePostings");postings.SelectedIndex=0;
        Click(review,"_Match selected posting");Check(queue.Items.Count==0,"Matched bill remained pending.");
        due.SelectedItem=due.Items.Cast<Occurrence>().Single(o=>o.Name=="Fictional power");Click(review,"_Undo decision");review.Close();
        var added=queue.Added;
        testInstant=BillClock.Resolve("2027-04-17","08:31",testZone);
        InvokeMenu(this,"_Upcoming bills…");
        Check(queue.Items.Count==0&&queue.Added==added&&UpcomingList().Items.Cast<UpcomingBill>().Single(r=>r.Name=="Fictional power").Status=="Time passed","Missed time replayed.");
        EditPower();SetPower(true,true,"10:00","1");SavePower();Click(upcomingWindow,"Close");
        Check(queue.Items.Count==1,"New upcoming time missing.");
        Core.Call(Core.Req("remove_bill","id",Selected.Id,"bill_id",row.Id,"source",row.Source));
        RefreshReminderAccount(Selected.Id);
        Check(queue.Items.Count==0&&queue.Added==queue.Removed,"Deleted bill retained pending alerts.");
    }
 }
}
