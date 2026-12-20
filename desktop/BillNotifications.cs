using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Data=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
    // Rust provides effective calendar dates. Resolve each wall time separately,
    // without subtracting 24-hour durations across DST boundaries.
    static class BillClock {
        internal static readonly CultureInfo Iso=CultureInfo.InvariantCulture;
        internal static DateTimeOffset Resolve(string day,string time,TimeZoneInfo zone){
            var local=DateTime.ParseExact(day+" "+time,"yyyy-MM-dd HH:mm",Iso,DateTimeStyles.None);
            var requested=local.Date;
            while(zone.IsInvalidTime(local)){
                local=local.AddMinutes(1);
                if(local.Date!=requested)throw new InvalidOperationException("This date does not exist in the selected Windows time zone.");
            }
            var offset=zone.IsAmbiguousTime(local)?zone.GetAmbiguousTimeOffsets(local).Max():zone.GetUtcOffset(local);
            return new DateTimeOffset(local,offset);
        }
    }

    sealed class BillAlarm {
        internal string Group,Tag;
        internal DateTimeOffset At;
        internal ScheduledToastNotification Native;
        internal static string Digest(string key){
            using(var h=SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-","");
        }
        internal static string GroupFor(string file,long account){
            // Bind grants to this file location too. Copies never inherit device consent.
            return "MW"+Digest(System.IO.Path.GetFullPath(file).ToUpperInvariant()+"|"+account.ToString(BillClock.Iso)).Substring(0,14);
        }
        internal static string Grant(Data plan,Data rule){
            return Digest(String.Format(BillClock.Iso,"{0}|{1}|{2}|{3}",plan["ledger_id"],plan["account_id"],rule["rule_id"],rule["revision"]));
        }
        internal static BillAlarm For(string group,Data plan,Data rule,Data reminder,TimeZoneInfo zone){
            var key=String.Format(BillClock.Iso,"{0}|{1}|{2}|{3}",plan["ledger_id"],plan["account_id"],rule["rule_id"],reminder["key"]);
            return new BillAlarm{Group=group,Tag=Digest(key).Substring(0,16),
                At=BillClock.Resolve((string)reminder["date"],(string)reminder["local_time"],zone)};
        }
    }

    interface IBillQueue {
        bool CanAdd{get;}
        IEnumerable<BillAlarm> Pending();
        void Remove(BillAlarm alarm);
        void Add(BillAlarm alarm);
    }

    sealed class WindowsBillQueue:IBillQueue {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int GetCurrentApplicationUserModelId(ref uint length,StringBuilder name);
        internal static bool HasIdentity(){
            uint length=256;
            var name=new StringBuilder((int)length);
            try{
                return GetCurrentApplicationUserModelId(ref length,name)==0 &&
                    name.ToString().StartsWith("Moneywork.Household_",StringComparison.Ordinal) &&
                    name.ToString().EndsWith("!Moneywork",StringComparison.Ordinal);
            }catch(EntryPointNotFoundException){return false;}
        }
        // No account, file, ID, payee, date or amount in the notification body or launch URI.
        internal const string Message="Open Moneywork to review an upcoming bill.";
        internal const string Xml="<toast activationType=\"protocol\" launch=\"moneywork-bills:open\"><visual><binding template=\"ToastGeneric\"><text>Moneywork</text><text>"+Message+"</text></binding></visual><audio silent=\"true\"/></toast>";
        readonly ToastNotifier notifier;
        internal WindowsBillQueue(){
            if(App.Smoke||!HasIdentity())throw new InvalidOperationException("Windows scheduling requires the installed Moneywork app identity.");
            notifier=ToastNotificationManager.CreateToastNotifier();
        }
        public bool CanAdd{get{return notifier.Setting==NotificationSetting.Enabled;}}
        public IEnumerable<BillAlarm> Pending(){
            foreach(var item in notifier.GetScheduledToastNotifications())
                yield return new BillAlarm{Group=item.Group,Tag=item.Tag,At=item.DeliveryTime,Native=item};
        }
        public void Remove(BillAlarm alarm){notifier.RemoveFromSchedule(alarm.Native);}
        internal static ScheduledToastNotification Prepare(BillAlarm alarm){
            var doc=new XmlDocument();doc.LoadXml(Xml);
            return new ScheduledToastNotification(doc,alarm.At){Tag=alarm.Tag,Group=alarm.Group};
        }
        public void Add(BillAlarm alarm){
            if(alarm.At>DateTimeOffset.Now)notifier.AddToSchedule(Prepare(alarm));
        }
    }

    sealed class UpcomingBill {
        internal Data Event,Rule;
        internal BillAlarm Alarm;
        public string Name{get{return (string)Event["name"];}}
        public string Due{get{return (string)Event["due"];}}
        public string Source{get{return (string)Event["source"];}}
        public long Id{get{return Core.Num(Event["bill_id"]);}}
        public decimal Cost{get{return -Core.Num(Event["cents"])/100m;}}
        public string Frequency{get{return Source=="once"?"One-time":"Recurring";}}
        public string When{get{return Alarm==null?"Off":Alarm.At.ToString("yyyy-MM-dd  HH:mm",BillClock.Iso);}}
        public string Status{get;set;}
        internal bool Desired;
    }
    sealed class BillPlan {
        internal readonly List<UpcomingBill> Rows=new List<UpcomingBill>();
        internal readonly HashSet<string> Active=new HashSet<string>();
        internal readonly string Group;
        internal BillPlan(string group,Data plan,HashSet<string> grants,TimeZoneInfo zone,DateTimeOffset now){
            Group=group;
            var rules=Core.Arr(plan["settings"]).Select(Core.Dict).Where(r=>r["rule"]!=null)
                .ToDictionary(r=>Tuple.Create((string)Core.Dict(r["bill"])["source"],Core.Num(Core.Dict(r["bill"])["id"])),r=>Core.Dict(r["rule"]));
            foreach(var rule in rules.Values)Active.Add(BillAlarm.Grant(plan,rule));
            foreach(var e in Core.Arr(plan["events"]).Select(Core.Dict)){
                var row=new UpcomingBill{Event=e,Status="Off"};Rows.Add(row);
                if(e["reminder"]==null)continue;
                var reminder=Core.Dict(e["reminder"]);
                row.Rule=rules[Tuple.Create(row.Source,row.Id)];
                row.Alarm=BillAlarm.For(group,plan,row.Rule,reminder,zone);
                if(Equals(reminder["window"],"elapsed")||row.Alarm.At<=now)row.Status="Time passed";
                else if(Equals(reminder["window"],"outside_window"))row.Status="Outside window";
                else if(!Equals(reminder["window"],"upcoming")&&!Equals(reminder["window"],"check_local_time"))row.Status="Unavailable";
                else if(!grants.Contains(BillAlarm.Grant(plan,row.Rule)))row.Status="In app only";
                else {row.Desired=true;row.Status="Check Windows";}
            }
        }

        // Compare actual pending notifications, not a cached claim of delivery.
        // Preserve unrelated groups. Remove stale/duplicate times before filling gaps.
        internal void Sync(IBillQueue queue,bool dry){
            var desired=Rows.Where(r=>r.Desired).ToDictionary(r=>r.Alarm.Tag);
            var kept=new HashSet<string>();
            foreach(var item in queue.Pending().Where(t=>t.Group==Group).ToArray()){
                UpcomingBill row;
                if(!desired.TryGetValue(item.Tag,out row)||row.Alarm.At!=item.At||!kept.Add(item.Tag))queue.Remove(item);
            }
            if(queue.CanAdd){
                foreach(var row in desired.Values.Where(r=>!kept.Contains(r.Alarm.Tag)))queue.Add(row.Alarm);
            }
            var pending=queue.Pending().Where(t=>t.Group==Group).ToList();
            foreach(var row in desired.Values){
                bool found=pending.Any(t=>t.Tag==row.Alarm.Tag&&t.At==row.Alarm.At);
                row.Status=!queue.CanAdd?"Windows disabled":!found?"Not queued":dry?"Dry run":"Queued";
            }
            if(pending.Count!=desired.Count||desired.Values.Any(r=>r.Status=="Not queued"||r.Status=="Windows disabled"))
                throw new InvalidOperationException("Windows did not confirm the requested queue. Check notification settings and refresh.");
        }
    }
}
