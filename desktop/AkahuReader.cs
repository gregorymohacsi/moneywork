using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Moneywork {
 // Offline parser for synthetic regression fixtures. No network transport.
 sealed class AkahuReader {
    internal const string Root="https://bank.invalid/v1/accounts/";
    internal static readonly TimeZoneInfo NZ=TimeZoneInfo.FindSystemTimeZoneById("New Zealand Standard Time");
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    internal static DateTime Today{get{return Core.IsNZ?TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,NZ).Date:DateTime.Today;}}
    internal static string Iso(DateTime utc){return utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",Inv);}
    internal static string Bound(DateTime day){
        return Iso(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(day.Date,DateTimeKind.Unspecified),NZ).AddMilliseconds(-1));
    }
    static DateTime Utc(string text){
        DateTimeOffset value;
        if(!text.EndsWith("Z",StringComparison.Ordinal)||!DateTimeOffset.TryParse(text,Inv,DateTimeStyles.None,out value))
            throw new InvalidDataException();
        return value.UtcDateTime;
    }
    internal static DateTime LocalTime(string utc){return TimeZoneInfo.ConvertTimeFromUtc(Utc(utc),NZ);}
    internal static string Local(string utc){return LocalTime(utc).ToString("dd MMM yyyy HH:mm",Inv)+" NZ";}
    internal static bool ValidAccount(string id){return id!=null&&Regex.IsMatch(id,@"\Aacc_[a-zA-Z0-9_-]{1,96}\z");}
    readonly Func<string,string> read;
    public AkahuReader(Func<string,string> get){read=get;}

    internal sealed class RemoteFailure:Exception{
        internal readonly int Status;
        internal RemoteFailure(int code){Status=code;}
    }
    internal sealed class AccountUnavailable:Exception{}
    static string Amount(object n){
        if(!(n is decimal||n is int||n is long))throw new InvalidDataException();
        decimal value=Convert.ToDecimal(n,Inv);
        if(decimal.Round(value,2)!=value)throw new InvalidDataException();
        return value.ToString("0.00",Inv);
    }
    static string Required(Dictionary<string,object> d,string key){
        object o;if(!d.TryGetValue(key,out o)||String.IsNullOrWhiteSpace(o as string))throw new InvalidDataException();
        return (string)o;
    }
    Dictionary<string,object> Get(string path){
        var d=Core.Dict(new JavaScriptSerializer{MaxJsonLength=2097152}.DeserializeObject(read(Root+path)));
        if(!Equals(d["success"],true))throw new InvalidDataException();
        return d;
    }
    Dictionary<string,object> Snapshot(string remote){
        var account=Core.Dict(Get(remote)["item"]);var provider=Core.Dict(account["connection"]);
        var balance=Core.Dict(account["balance"]);var stamp=Core.Dict(account["refreshed"]);
        string name=Required(provider,"name"),connection=Required(provider,"_id");
        if(!Equals(account["_id"],remote)||!Equals(account["status"],"ACTIVE")||
            (name!="ASB"&&name!="ASB Bank"&&name!="ASB (Official)")||!Equals(balance["currency"],"NZD")||!connection.StartsWith("conn_",StringComparison.Ordinal))
            throw new AccountUnavailable();
        string b=Required(stamp,"balance"),t=Required(stamp,"transactions");Utc(b);Utc(t);
        return new Dictionary<string,object>{{"source","akahu"},{"account",remote},{"connection",connection},
            {"provider",name},{"currency","NZD"},{"balance",Amount(balance["current"])},{"balance_at",b},{"transactions_at",t}};
    }
    internal Dictionary<string,object> Fetch(string remote,DateTime start,DateTime end){
        if(!ValidAccount(remote)||end<start||(end-start).Days>=31)throw new InvalidDataException();
        var snapshot=Snapshot(remote);
        // Akahu start is exclusive and end inclusive. Convert each local
        // midnight separately so a daylight-saving day can be 23 or 25 hours.
        string route=remote+"/transactions?start="+Uri.EscapeDataString(Bound(start))+"&end="+Uri.EscapeDataString(Bound(end.AddDays(1)));
        var items=new List<object>();var cursors=new HashSet<string>();string cursor=null;
        do{
            if(cursors.Count>=24)throw new InvalidDataException();
            var page=Get(route+(cursor==null?"":"&cursor="+Uri.EscapeDataString(cursor)));
            foreach(var raw in Core.Arr(page["items"])){
                var t=Core.Dict(raw);
                if(!Equals(t["_account"],remote)||!Equals(t["_connection"],snapshot["connection"]))throw new AccountUnavailable();
                DateTime day=LocalTime(Required(t,"date")).Date;
                if(day<start.Date||day>end.Date||items.Count>=1000)throw new InvalidDataException();
                items.Add(new{transaction_id=Required(t,"_id"),date=day.ToString("yyyy-MM-dd",Inv),amount=Amount(t["amount"]),description=Required(t,"description")});
            }
            var next=Core.Dict(page["cursor"])["next"];
            cursor=next==null?null:(string)next;
            if(cursor!=null&&(String.IsNullOrWhiteSpace(cursor)||cursor.Length>4096||!cursors.Add(cursor)))throw new InvalidDataException();
        }while(cursor!=null);
        var verify=Snapshot(remote);
        if(snapshot.Any(p=>!Equals(p.Value,verify[p.Key])))throw new InvalidDataException();
        snapshot["from"]=start.ToString("yyyy-MM-dd",Inv);snapshot["through"]=end.ToString("yyyy-MM-dd",Inv);
        snapshot["checked_at"]=App.Smoke?"2026-02-01T00:00:00.000Z":Iso(DateTime.UtcNow);snapshot["items"]=items.ToArray();
        return snapshot;
    }
 }
}
