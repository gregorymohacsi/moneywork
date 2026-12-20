using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;
using Path=System.IO.Path;

namespace Moneywork {
 partial class MainWindow {
    static double Timed(Action a){
        var watch=Stopwatch.StartNew();a();return watch.Elapsed.TotalMilliseconds;
    }
    internal void MotionJourney(string folder){
        CalendarPeriod("2027-02","2027-02-08");tabs.SelectedIndex=2;
        ApplyDates("","2027-02-01","2027-02-28");
        Action<string> shot=name=>RenderElement((FrameworkElement)Content,Path.Combine(folder,name+".png"),1300,890);
        var before=Digest();
        shot("calendar");
        var cash=scenarioDays.Select(o=>Core.Num(Core.Dict(o)["balance"])).ToArray();
        LiveMove(1,12,0);Check(!graph.MovingPayment,"Posted expense previewed.");
        LiveMove(20,4,0);Check(!graph.MovingPayment,"Expense moved into posted history.");
        LiveMove(26,25,-1);Check(!graph.MovingPayment&&hoverDetail.Text.Contains("Several"),"Ambiguous debit picked.");
        ClearPaymentPreview();
        LiveMove(20,13,0);
        Check(graph.MovingPayment&&hoverDetail.Text.Contains("$2,147.48")&&markedDays[13].Hovering,"Earlier forecast low incorrect: "+hoverDetail.Text);
        shot("preview");
        ClearPaymentPreview();
        Check(!graph.MovingPayment&&!markedDays[13].Hovering&&cash.SequenceEqual(scenarioDays.Select(o=>Core.Num(Core.Dict(o)["balance"]))),"Preview changed a close.");
        var repeated=markedDays[20].Cell;RefreshForecast();
        Check(markedDays[20].Cell==repeated,"Unchanged day rebuilt.");
        graph.WheelZoom(graph.X(17),1);
        Check(graph.Zoomed&&graph.FirstVisible<=17&&graph.LastVisible>=17,"Zoom lost hovered date.");
        graph.ResetZoom();graph.Choose(14,false);graph.Choose(22,true);
        for(int i=0;i<5;i++)graph.WheelZoom(graph.X(20),1);
        Check(graph.FirstVisible<=14&&graph.LastVisible>=22&&graph.Anchor==14,"Zoom split range.");
        graph.ResetZoom();graph.Choose(18,false);
        ZoomCalendar(18,1);
        Check(scenarioDays.Length==14&&selectedDate=="2027-02-19"&&registerScope.From=="2027-02-13","Shared fortnight lost date.");
        ZoomCalendar(6,1);Check(scenarioDays.Length==7&&selectedDate=="2027-02-19","Week lost anchor.");
        shot("week");
        CalendarKey(3,System.Windows.Input.Key.PageDown,System.Windows.Input.ModifierKeys.None);
        Check(registerScope.From=="2027-02-23"&&registerScope.Through=="2027-03-01","Wrong weekly navigation.");
        CalendarKey(3,System.Windows.Input.Key.PageUp,System.Windows.Input.ModifierKeys.None);
        Check(registerScope.From=="2027-02-16","Wrong previous week.");
        ZoomCalendar(3,-2);
        Check(registerScope.From=="2027-02-01"&&registerScope.Through=="2027-02-28","Zoom skipped calendar month.");
        ZoomCalendar(18,-1);
        Check((BudgetDate(registerScope.Through)-BudgetDate(registerScope.From)).Days==89,"Zoom skipped 90 days.");
        ZoomCalendar(graph.SelectedIndex,-1);
        Check((BudgetDate(registerScope.Through)-BudgetDate(registerScope.From)).Days==364,"Zoom skipped year.");
        ZoomCalendar(graph.SelectedIndex,1);
        Check((BudgetDate(registerScope.Through)-BudgetDate(registerScope.From)).Days==89,"Zoom changed with coverage.");
        ApplyDates("","2027-02-18","2027-02-19");ZoomCalendar(0,1);
        Check(scenarioDays.Length==2,"Zoom in widened a short custom span.");
        ApplyDates("","2027-02-01","2027-02-28");
        Check(before.SequenceEqual(Digest()),"Calendar interaction changed the ledger.");
        var retained=markedDays[0].Cell;var changed=markedDays[8].Cell;
        Core.Call(Core.Req("add_entry","id",Selected.Id,"date","2027-02-08","amount","-17.23","payee","Example","category","Other"));
        RefreshWorkspace();
        Check(Selected.Balance==286725&&Selected.DisplayBalance=="$2,867.25"&&postedLabel.Text.Contains("$2,867.25"),
            "Refresh left the sidebar or register on the old balance.");
        Check(markedDays[0].Cell==retained&&markedDays[8].Cell!=changed,"Wrong cells updated.");
        for(int i=0;i<cash.Length;i++)Check(Core.Num(Core.Dict(scenarioDays[i])["balance"])==cash[i]-(i>=7?1723:0),"Stale daily balance at "+i);
        tabs.SelectedIndex=4;
        Check(Core.Num(homeBillCheck["balance"])==Selected.Balance,"Overview and account rail disagree.");
        Check(Controls<TextBlock>(home).Any(t=>t.Text.Contains("Bill cutoff 18 Feb")&&t.Text.Contains("Pay forecast 19 Feb")),
            "A different forecast payday was not flagged.");
        Check(Controls<Button>(home).Single(b=>b.Name=="CyclePaid").Visibility==Visibility.Collapsed,"Empty paid section still visible.");
        shot("overview");
    }
    internal void SpeedJourney(string folder){
        var json=new JavaScriptSerializer{MaxJsonLength=10000000};
        Action<string,object> save=(label,data)=>File.WriteAllText(Path.Combine(folder,label+".json"),json.Serialize(data));
        Action layout=()=>{var panel=(FrameworkElement)Content;panel.Measure(new Size(1260,860));panel.Arrange(new Rect(0,0,1260,860));panel.UpdateLayout();};
        Func<Action,double[]> repeat=action=>Enumerable.Range(0,7).Select(i=>Math.Round(Timed(()=>{action();layout();}),2)).ToArray();
        CalendarPeriod("2027-02","2027-02-08");
        tabs.SelectedIndex=4;BuildHome();layout();
        long id=Selected.Id;
        var homeTimes=repeat(BuildHome);
        tabs.SelectedIndex=2;layout();
        var calendarTimes=repeat(RefreshForecast);
        var stepTimes=repeat(()=>ShiftMonth(1));
        ApplyDates("","2027-02-01","2027-02-28");layout();
        var check=Core.Dict(AccountAction(id,"spending_outlook","as_of",asOf.Text,"buffer",cashBuffer.Text)["outlook"]);
        long prior=Core.Num(Core.Dict(check["check"])["balance"]);
        save("before",new {check=check["margin"],budget=check["budget"],baseline=baseDays,scenario=scenarioDays});
        var post=Timed(()=>{Core.Call(Core.Req("add_entry","id",id,"date","2027-02-08","amount","-17.23","payee","Sample shop","category","Household / Groceries"));LoadAccounts();RefreshForecast();layout();});
        var change=Core.Dict(AccountAction(id,"spending_outlook","as_of",asOf.Text,"buffer",cashBuffer.Text)["outlook"]);
        Check(Core.Num(Core.Dict(change["check"])["balance"])==prior-1723,"Wrong balance after posting.");
        save("after",new {check=change["margin"],budget=change["budget"],baseline=baseDays,scenario=scenarioDays});
        save("timings",new {home=homeTimes,calendar=calendarTimes,step=stepTimes,post=post});
        File.WriteAllLines(Path.Combine(folder,"chart.txt"),new[]{BenchmarkPlot(31),BenchmarkPlot(3653)});
    }
 }
}
