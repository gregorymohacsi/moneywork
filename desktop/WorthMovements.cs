using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace Moneywork {
 partial class MainWindow {
    class WorthMove {
        public long Id;
        public string Name{get;set;} public string Reason{get;set;}
        public decimal? Start{get;set;} public decimal? Close{get;set;}
        public decimal? Delta{get{return Close-Start;}}
        public decimal? Revalued{get;set;} public decimal? Posted{get;set;}
    }
    static List<WorthMove> ExplainWorth(Map before,Map now){
        var previous=Core.Arr(before["balances"]).Select(Core.Dict).ToDictionary(r=>Core.Num(r["id"]));
        var result=new List<WorthMove>();
        foreach(var r in Core.Arr(now["balances"]).Select(Core.Dict)){
            long id=Core.Num(r["id"]);Map old;
            bool added=!previous.TryGetValue(id,out old);
            var row=new WorthMove{Id=id,Name=(string)r["name"],Start=added?0m:ReportMoney(old["worth_cents"]),Close=ReportMoney(r["worth_cents"])};
            string kind=(string)r["kind"];bool debt=kind=="Loan"||kind=="Mortgage"||kind=="Credit card"||kind=="Revolving credit";
            if(added)row.Reason="New account incl. opening";
            else if(!row.Close.HasValue)row.Reason="Missing closing valuation";
            else if(!row.Start.HasValue)row.Reason="No earlier valuation";
            else{
                row.Posted=ReportMoney(r["balance"])-ReportMoney(old["balance"]);
                row.Revalued=row.Delta-row.Posted;
                row.Reason=row.Revalued!=0?"Valuation adjustment":row.Delta==0?"Unchanged":debt?
                    (row.Delta>0?"Debt reduced":"Debt increased"):kind=="Investment"?"Investment balance":row.Delta>0?"Cash increased":"Cash decreased";
            }
            result.Add(row);
        }
        if(Core.Num(now["transit"])!=0||Core.Num(before["transit"])!=0)result.Add(new WorthMove{Name="Transfers in transit",Reason="Timing adjustment",
            Start=ReportMoney(before["transit"]),Close=ReportMoney(now["transit"])});
        var change=ReportMoney(now["worth"])-ReportMoney(before["worth"]);
        if(change.HasValue&&result.Sum(r=>r.Delta)!=change)throw new Exception("Balances do not explain the total change. Check account opening dates.");
        return result.OrderByDescending(r=>!r.Delta.HasValue).ThenByDescending(r=>Math.Abs(r.Delta??0m)).ToList();
    }
    void OpenMovements(DateTime? first=null,DateTime? last=null){
        var cut=last??BudgetDate(asOf.Text);var start=first??new DateTime(cut.Year,cut.Month,1);
        ShowAnalysis("What changed?",()=>MovementScreen(start,cut));
    }
    UIElement MovementScreen(DateTime from,DateTime end){
        var prior=from.AddDays(-1);
        Func<DateTime,Map> position=d=>Core.Dict(AccountAction(0,"accounts","through",Iso(d))["position"]);
        var a=position(prior);var b=position(end);var rows=ExplainWorth(a,b);
        var root=new DockPanel{Margin=new Thickness(12,6,12,12)};var bar=Toolbar(root);
        var first=new DateInput{Text=Iso(from),Width=123,Margin=new Thickness(4)};var last=new DateInput{Text=Iso(end),Width=123,Margin=new Thickness(4)};
        bar.Children.Add(CaptionText("  From"));bar.Children.Add(first);bar.Children.Add(CaptionText("Through"));bar.Children.Add(last);
        bar.Children.Add(Btn("Show changes",()=>{var begin=BudgetDate(InputDate(first));var finish=BudgetDate(InputDate(last));if(begin>finish)throw new Exception("Check date order.");OpenMovements(begin,finish);}));
        bar.Children.Add(Btn("Previous month",()=>{var m=new DateTime(from.Year,from.Month,1);OpenMovements(m.AddMonths(-1),m.AddDays(-1));}));
        bar.Children.Add(Btn("This month",()=>OpenMovements()));
        bar.Children.Add(Btn("Year to date",()=>OpenMovements(new DateTime(BudgetDate(asOf.Text).Year,1,1))));
        var cards=new UniformGrid{Columns=4};
        Action<string,decimal?> add=(title,n)=>{var panel=new StackPanel();panel.Children.Add(CaptionText(title));panel.Children.Add(CaptionText(WorthMoney(n),"Ink",19,true));cards.Children.Add(Surface(panel));};
        decimal? start=ReportMoney(a["worth"]),close=ReportMoney(b["worth"]);
        add("Opening  ·  "+prior.ToString("d MMM yyyy"),start);add("Closing  ·  "+end.ToString("d MMM yyyy"),close);add("Net worth change",close-start);
        add("Like-for-like balances",rows.Where(r=>r.Posted.HasValue).Sum(r=>r.Delta));DockAt(root,cards,Dock.Top);
        if(!start.HasValue||!close.HasValue)DockAt(root,CaptionText("The full change is unavailable. A first valuation establishes a balance and cannot be counted as a gain.","Warning",14,true),Dock.Top);
        DockAt(root,CaptionText("Like-for-like excludes openings, missing comparisons and transfers in transit. Posted amounts include transfers. Select an account and press Enter to inspect it."),Dock.Top);
        var grid=WorthGrid("MovementRows");grid.RowHeight=31;grid.Margin=new Thickness(1,10,1,0);
        AddColumn(grid,"Account","Name",210,false);AddColumn(grid,"Explanation","Reason",202,false);
        foreach(var key in new[]{"Start","Posted","Revalued","Close","Delta"})AddColumn(grid,key=="Delta"?"Change":key=="Revalued"?"Revaluation":key,key,126,true);
        FillLedgerColumn(grid,0,168);grid.ItemsSource=rows;
        OpenRowOnActivate(grid,()=>{var row=grid.SelectedItem as WorthMove;if(row==null||row.Id==0)return;
            if(accounts.Any(x=>x.Id==row.Id&&x.Type=="Property")){assetDay=Iso(end);assetFile=Core.Db;tabs.SelectedIndex=6;return;}
            OpenAccount(accounts.Single(x=>x.Id==row.Id));SetRegisterScope(new RegisterScope{From=Iso(from),Through=Iso(end)},"");});
        root.Children.Add(grid);return root;
    }
 }
}
