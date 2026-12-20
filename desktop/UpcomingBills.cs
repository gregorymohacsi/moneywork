using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Data=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    Window upcomingWindow,reminderWindow;
    IBillQueue testQueue;
    DateTimeOffset? testInstant;
    TimeZoneInfo testZone;
    string reminderIssue="";
    DateTimeOffset ReminderNow{get{return App.Smoke&&testInstant.HasValue?testInstant.Value:DateTimeOffset.Now;}}
    TimeZoneInfo BillZone{get{return App.Smoke&&testZone!=null?testZone:TimeZoneInfo.Local;}}
    string BillToday{get{return TimeZoneInfo.ConvertTime(ReminderNow,BillZone).ToString("yyyy-MM-dd",BillClock.Iso);}}
    bool CanSchedule{get{return App.Smoke?testQueue!=null:!demo&&WindowsBillQueue.HasIdentity();}}
    string ReminderMode{
        get{
            if(App.Smoke&&testQueue!=null)return "Fictional dry run. No Windows notifications will be sent.";
            if(demo)return "Sample file. Reminders are available in the app only.";
            if(!CanSchedule)return "Portable build. Reminders appear here only. Windows scheduling needs the installed app identity.";
            return "Windows may miss alerts while this PC is off. Reopen this file to refresh the next 90 days.";
        }
    }
    static string GrantFile(long account){
        return PreferenceFile("bill-alerts-"+BillAlarm.GroupFor(Core.Db,account));
    }
    static HashSet<string> Grants(long account){
        var path=GrantFile(account);
        return !File.Exists(path)?new HashSet<string>():new HashSet<string>(
            new JavaScriptSerializer().Deserialize<string[]>(File.ReadAllText(path)));
    }
    static Data Setting(Data plan,string source,long bill){
        return Core.Arr(plan["settings"]).Select(Core.Dict).Single(s=>{
            var b=Core.Dict(s["bill"]);return Equals(b["source"],source)&&Core.Num(b["id"])==bill;
        });
    }
    Data ReadUpcoming(long account){
        return Core.Dict(AccountAction(account,"upcoming_bills","today",BillToday)["plan"]);
    }
    BillPlan RefreshQueue(long account,Data plan,HashSet<string> consent=null){
        string group=BillAlarm.GroupFor(Core.Db,account);
        bool active=CanSchedule;
        var grants=active?consent??Grants(account):new HashSet<string>();
        var model=new BillPlan(group,plan,grants,BillZone,ReminderNow);
        reminderIssue="";
        if(!active||consent==null&&!File.Exists(GrantFile(account)))return model;
        try{
            int previousCount=grants.Count;
            grants.IntersectWith(model.Active);
            // Persist a revocation even if Windows is disabled. Retry cleanup
            // on reopening this file, including an empty set of approvals.
            if(consent!=null||grants.Count!=previousCount)WritePreference(GrantFile(account),grants.OrderBy(x=>x).ToArray());
            var queue=App.Smoke?testQueue:new WindowsBillQueue();
            model.Sync(queue,App.Smoke);
            if(grants.Count==0)File.Delete(GrantFile(account));
        }catch(Exception){
            reminderIssue="Windows queue unconfirmed. Check pending alerts and refresh Upcoming bills.";
        }
        return model;
    }
    void RefreshReminderAccount(long account){
        try{
            if(!CanSchedule||!File.Exists(GrantFile(account)))return;
            RefreshQueue(account,ReadUpcoming(account));
        }catch(Exception){reminderIssue="Check Windows reminders in Upcoming bills.";}
        if(reminderIssue!="")fileStatus.Content=reminderIssue;
    }
    void RefreshReminderFiles(){
        if(!CanSchedule)return;
        foreach(var a in accounts)RefreshReminderAccount(a.Id);
    }
    void UpcomingBills(){
        RequireAccount();long account=Selected.Id;
        var w=new Window{Title="Upcoming bills — "+Selected.Name,Width=925,Height=495,MinWidth=730,MinHeight=375,
            Background=Appearance.Get("Chrome"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        if(IsLoaded)w.Owner=this;upcomingWindow=w;
        var root=new DockPanel();w.Content=new Border{Background=w.Background,Padding=new Thickness(10),Child=root};
        var bar=DesktopChrome.Bar();DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);
        var header=DesktopType.Text("MWDialogTitle","Upcoming bills");
        var scope=Label("");scope.Foreground=Appearance.Get("Muted");scope.TextWrapping=TextWrapping.Wrap;
        var note=Label("");note.TextWrapping=TextWrapping.Wrap;note.Name="QueueStatus";
        DockPanel.SetDock(scope,Dock.Top);root.Children.Add(scope);
        var grid=GridBase();ApplyLedgerSurface(grid);grid.HeadersVisibility=DataGridHeadersVisibility.Column;grid.Name="UpcomingList";grid.AutoGenerateColumns=false;grid.IsReadOnly=true;
        AutomationProperties.SetName(grid,"Upcoming bills in "+Selected.Name);AutomationProperties.SetHelpText(grid,"Enter or F2 edits a reminder. A past time does not confirm delivery or payment.");
        AddColumn(grid,"Due date","Due",100,false);AddColumn(grid,"Bill","Name",224,false);
        AddColumn(grid,"Type","Frequency",100,false);AddColumn(grid,"Cost ("+Core.Unit+")","Cost",109,true);
        AddColumn(grid,"Reminder · local","When",155,false);AddColumn(grid,"Notification","Status",140,false);
        Action refresh=()=>{
            var selected=grid.SelectedItem as UpcomingBill;
            var raw=ReadUpcoming(account);var plan=RefreshQueue(account,raw);
            header.Text="Upcoming bills    ·    "+Selected.Name;
            scope.Text=ReportSpan(BudgetDate(raw["from"]),BudgetDate(raw["through"]))+"  ·  Unmatched  ·  "+BillZone.StandardName;
            grid.ItemsSource=plan.Rows;
            grid.SelectedItem=plan.Rows.FirstOrDefault(r=>selected!=null&&r.Source==selected.Source&&r.Id==selected.Id&&r.Due==selected.Due)
                ??plan.Rows.FirstOrDefault(r=>String.CompareOrdinal(r.Due,(string)raw["today"])>=0)??plan.Rows.FirstOrDefault();
            if(grid.SelectedItem!=null)grid.ScrollIntoView(grid.SelectedItem);
            note.Text=(plan.Rows.Count==0?"No open bills in this period. ":"")+(reminderIssue==""?ReminderMode:reminderIssue);
            note.Foreground=Appearance.Get(reminderIssue==""?"Ink":"Danger");
        };
        Action edit=()=>{
            var row=grid.SelectedItem as UpcomingBill;
            if(row==null){note.Text="Choose an unpaid bill. Use Bills and deposits for bills outside this period.";return;}
            ReminderEditor(w,account,row.Source,row.Id,refresh);
        };
        var buttons=new DockPanel{Margin=new Thickness(0,6,0,0),LastChildFill=false};
        var close=Btn("Close",()=>w.Close());close.IsCancel=true;DockPanel.SetDock(close,Dock.Right);buttons.Children.Add(close);
        var reload=DesktopChrome.Tool(Btn("Re_fresh",refresh),DesktopChrome.Refresh,"Refresh the local reminder list");
        var alert=DesktopChrome.Tool(Btn("_Reminder…",edit),DesktopChrome.Bell,"Edit the selected reminder (Enter or F2)");
        DockPanel.SetDock(reload,Dock.Right);bar.Children.Add(reload);
        DockPanel.SetDock(alert,Dock.Right);bar.Children.Add(alert);bar.Children.Add(header);
        grid.SelectionChanged+=(s,e)=>alert.IsEnabled=grid.SelectedItem!=null;
        foreach(var block in new UIElement[]{buttons,note}){DockPanel.SetDock(block,Dock.Bottom);root.Children.Add(block);}
        grid.MouseDoubleClick+=(s,e)=>{if(ItemsControl.ContainerFromElement(grid,e.OriginalSource as DependencyObject) is DataGridRow)Safe(edit);};
        grid.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter||e.Key==Key.F2){e.Handled=true;Safe(edit);}};
        root.Children.Add(grid);refresh();alert.IsEnabled=grid.SelectedItem!=null;FocusManager.SetFocusedElement(w,grid);
        w.Closed+=(s,e)=>upcomingWindow=null;
        if(!App.Smoke)w.ShowDialog();
    }

    void ReminderEditor(Window owner,long account,string source,long id,Action refresh){
        var plan=ReadUpcoming(account);
        var setting=Setting(plan,source,id);
        var bill=Core.Dict(setting["bill"]);var rule=setting["rule"] as Data;
        var w=new Window{Title="Bill reminder",Width=530,SizeToContent=SizeToContent.Height,
            ResizeMode=ResizeMode.NoResize,Background=Appearance.Get("Chrome"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        if(owner.IsLoaded)w.Owner=owner;reminderWindow=w;
        var root=new StackPanel();w.Content=new Border{Background=w.Background,Padding=new Thickness(14),Child=root};
        var heading=Label((string)bill["name"],DesktopType.Figure);heading.TextWrapping=TextWrapping.Wrap;
        heading.FontWeight=FontWeights.SemiBold;root.Children.Add(heading);
        var context=Label(Selected.Name+"    ·    Cost "+Core.Money(-(decimal)Core.Num(bill["cents"]))+"    ·    "+
            (source=="once"?"One-time bill":"Applies to this series"));context.TextWrapping=TextWrapping.Wrap;root.Children.Add(context);
        var enabled=new CheckBox{Name="KeepReminder",Content="_Remind me about this bill",IsChecked=rule!=null,Margin=new Thickness(4,9,4,4)};
        root.Children.Add(enabled);
        var fields=new WrapPanel{Margin=new Thickness(3,0,3,5)};
        var lead=new TextBox{Name="LeadDays",Width=48,Text=rule==null?"2":Core.Num(rule["lead_days"]).ToString(BillClock.Iso)};
        var time=new TextBox{Name="ReminderTime",Width=68,Text=rule==null?"09:00":(string)rule["local_time"]};
        AutomationProperties.SetName(lead,"Calendar days before, 0 to 30");AutomationProperties.SetName(time,"Local time, HH:mm");
        fields.Children.Add(lead);fields.Children.Add(Label("calendar days before, at"));fields.Children.Add(time);fields.Children.Add(Label("local time (24-hour)"));
        root.Children.Add(fields);
        var device=new CheckBox{Content="_Also schedule silent Windows alerts on this PC",Name="UseWindows",Margin=new Thickness(4,6,4,1),
            IsChecked=CanSchedule&&rule!=null&&Grants(account).Contains(BillAlarm.Grant(plan,rule))};
        root.Children.Add(device);
        var mode=Label(ReminderMode);mode.TextWrapping=TextWrapping.Wrap;mode.Foreground=Appearance.Get("Muted");root.Children.Add(mode);
        var preview=Label("");preview.Name="ReminderPreview";preview.TextWrapping=TextWrapping.Wrap;preview.MinHeight=70;
        root.Children.Add(new Border{Background=Appearance.Get("Paper"),BorderBrush=Appearance.Get("Line"),BorderThickness=new Thickness(1),
            Margin=new Thickness(4,7,4,5),Padding=new Thickness(5),Child=preview});
        Data review=null;bool approvedDevice=false;
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        Button save=null;
        save=Btn("_Save reminder",()=>{
            if(review==null)return;
            save.IsEnabled=false;
            if(!Equals(Core.Dict(review["change"])["today"],BillToday)){preview.Text="The date changed. Preview again.";review=null;return;}
            Data response;
            try{response=AccountAction(account,"save_bill_reminder","reviewed",review,"approve",true);}
            catch(Exception ex){preview.Foreground=Appearance.Get("Danger");preview.Text=ex.Message;review=null;return;}
            var current=Core.Dict(response["plan"]);var stored=Setting(current,source,id)["rule"] as Data;
            review=null;
            try{
                if(CanSchedule){
                    var grants=Grants(account);
                    if(rule!=null)grants.Remove(BillAlarm.Grant(plan,rule));
                    if(approvedDevice&&stored!=null)grants.Add(BillAlarm.Grant(current,stored));
                    if(grants.Count>0||File.Exists(GrantFile(account)))RefreshQueue(account,current,grants);
                }
            }catch(Exception){reminderIssue="Reminder saved. Windows scheduling could not be confirmed.";}
            if(reminderIssue!="")fileStatus.Content=reminderIssue;
            w.Close();refresh();
        });
        Action invalidate=()=>{
            save.IsEnabled=false;review=null;
            fields.IsEnabled=enabled.IsChecked==true;
            device.IsEnabled=CanSchedule&&fields.IsEnabled;
            preview.Foreground=Appearance.Get("Muted");
            preview.Text="Preview before saving. No transactions will be posted.";
        };
        Action display=()=>{
            invalidate();
            try{
                int days=0;
                if(enabled.IsChecked==true&&(!Int32.TryParse(lead.Text,NumberStyles.None,BillClock.Iso,out days)||days<0||days>30))
                    throw new Exception("Choose 0 to 30 calendar days.");
                var checkedRule=Core.Dict(AccountAction(account,"preview_bill_reminder","source",source,"bill_id",id,
                    "today",BillToday,"enabled",enabled.IsChecked==true,"lead_days",days,"local_time",enabled.IsChecked==true?time.Text:"09:00")["reviewed"]);
                var json=new JavaScriptSerializer();
                if(json.Serialize(checkedRule["bill"])!=json.Serialize(bill)||json.Serialize(checkedRule["prior"])!=json.Serialize(rule))
                    throw new Exception("Bill changed. Close and reopen the editor.");
                approvedDevice=device.IsChecked==true&&device.IsEnabled;
                var events=Core.Arr(checkedRule["occurrences"]).Select(Core.Dict).ToList();
                string message=CanSchedule?"Turn off this reminder and remove pending Windows alerts here.":"Turn off this reminder. An installed copy must refresh to cancel its Windows alerts.";
                if(enabled.IsChecked==true){
                    message="No future reminder in this window. Past times are never replayed.";
                    foreach(var e in events){
                        var p=Core.Dict(e["reminder"]);
                        var at=BillClock.Resolve((string)p["date"],(string)p["local_time"],BillZone);
                        if(at<=ReminderNow||Equals(p["window"],"outside_window"))continue;
                        message="Due "+e["due"]+"    ·    Remind "+at.ToString("yyyy-MM-dd  HH:mm  zzz",BillClock.Iso);
                        break;
                    }
                    message+="\n"+(approvedDevice?"Windows preview    “"+WindowsBillQueue.Message+"”":"In Upcoming bills only. No Windows alert.");
                }
                preview.Text=message;preview.Foreground=Appearance.Get("Ink");
                review=checkedRule;save.IsEnabled=true;
            }catch(Exception ex){preview.Foreground=Appearance.Get("Danger");preview.Text=ex.Message;}
        };
        foreach(var box in new[]{enabled,device}){box.Checked+=(s,e)=>invalidate();box.Unchecked+=(s,e)=>invalidate();}
        foreach(var box in new[]{lead,time})box.TextChanged+=(s,e)=>invalidate();
        var cancel=Btn("Cancel",()=>w.Close());cancel.IsCancel=true;
        var show=Btn("_Preview",display);show.IsDefault=true;
        actions.Children.Add(show);actions.Children.Add(save);actions.Children.Add(cancel);root.Children.Add(actions);
        invalidate();FocusManager.SetFocusedElement(w,enabled);w.Closed+=(s,e)=>reminderWindow=null;
        if(!App.Smoke)w.ShowDialog();
    }
 }
}
