using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Globalization;
using System.Text;
using System.IO;
using Microsoft.Win32;
namespace Moneywork {
 partial class MainWindow {
    class WorkingLine {
        public string Path,Flow;
        public bool Group{get;set;}
        public string Name{get;set;}
        public string Basis{get;set;}
        public decimal? Plan{get;set;}
        public decimal? Actual{get;set;}
        public string Share{get;set;}
        public decimal? Difference{get{return Flow=="Income"?Actual-Plan:Plan-Actual;}}
    }
    // A group cap already covers the targets underneath it. Use the same
    // allocation from the engine for the working budget and the grid.
    static decimal? GroupPlan(IEnumerable<BudgetCategory> rows,Dictionary<string,object> allocation){
        bool targeted=rows.Any(x=>x.DisplayTarget.HasValue);
        if(allocation!=null){
            if(allocation["cap"]!=null)return Core.Num(allocation["cap"])/100m;
            if(targeted||Core.Num(allocation["allocated"])!=0)return Core.Num(allocation["allocated"])/100m;
        }
        return targeted?(decimal?)rows.Sum(x=>x.Planned):null;
    }
    List<WorkingLine> WorkingLines(decimal income,HashSet<string> folded){
        var rows=new List<WorkingLine>();
        foreach(var flow in new[]{"Income","Expense"}){
            var items=categoryRows.Where(x=>x.Flow==flow).ToList();
            var paths=new HashSet<string>(items.Select(x=>x.Name),StringComparer.OrdinalIgnoreCase);
            if(flow=="Expense")paths.UnionWith(groups.Keys);
            foreach(var path in paths.ToList())for(string p=ParentPath(path);p!="";p=ParentPath(p))paths.Add(p);
            Action<string,int> visit=null;
            visit=(path,level)=>{
                var indent=new string(' ',level*5);
                var children=paths.Where(x=>SamePath(ParentPath(x),path)).OrderBy(p=>p).ToList();
                var direct=items.FirstOrDefault(x=>SamePath(x.Name,path));
                Dictionary<string,object> g=null;
                if(flow=="Expense")groups.TryGetValue(path,out g);
                bool cap=g!=null&&g["cap"]!=null;
                bool group=children.Count>0||cap;
                if(group){
                    var branchRows=items.Where(x=>InBranch(x.Name,path));
                    decimal? plan=GroupPlan(branchRows,g);

                    bool closed=folded.Contains(flow+path);
                    rows.Add(new WorkingLine{Path=path,Flow=flow,Group=true,Name=indent+(closed?"▸  ":"▾  ")+Leaf(path),
                        Basis=cap?"Group cap":flow+" group",Plan=plan,Actual=ObservedMonth?(decimal?)branchRows.Sum(x=>x.Actual):null});
                    if(closed)return;
                    indent+="     ";
                }
                if(direct!=null)rows.Add(new WorkingLine{Path=path,Flow=flow,Name=indent+Leaf(path)+(group?" (direct)":""),Basis=flow,
                    Plan=direct.DisplayTarget,Actual=direct.DisplayActual});
                foreach(var child in children)visit(child,level+1);
                if(cap)rows.Add(new WorkingLine{Path=path,Flow=flow,Name=indent+"Unallocated",Basis="Within cap",Plan=Core.Num(g["unallocated"])/100m});
            };
            foreach(var path in paths.Where(p=>ParentPath(p)=="").OrderBy(p=>p))visit(path,0);
        }
        foreach(var row in rows)row.Share=income==0||row.Plan==null?"":(row.Plan.Value/income).ToString("0.00%");
        return rows;
    }
    static string WorkingCsv(IEnumerable<WorkingLine> rows,string period,string plan){
        var csv=new StringBuilder("Period,Plan,Flow,Path,Type,Share of income,Planned "+Core.Unit+",Actual "+Core.Unit+",Difference "+Core.Unit+"\r\n");
        Func<decimal?,string> amount=v=>v.HasValue?v.Value.ToString("0.00",CultureInfo.InvariantCulture):"";
        foreach(var row in rows)csv.AppendLine(String.Join(",",CsvLabel(period),CsvLabel(plan),row.Flow,CsvLabel(row.Path),
            row.Basis,CsvLabel(row.Share),amount(row.Plan),amount(row.Actual),amount(row.Difference)));
        return csv.ToString();
    }
    void WorkingBudget(){
        RequireAccount();OpenMonthly(false);tabs.SelectedIndex=0;RefreshBudget();
        var f=new EntryForm("Working budget","Household targets and recorded amounts in "+Core.Unit){Width=862};
        var navigation=new DockPanel();f.Detail(navigation);
        var period=DesktopType.Text("MWPaneTitle","");period.VerticalAlignment=VerticalAlignment.Center;
        period.TextWrapping=TextWrapping.Wrap;
        var grid=GridBase();grid.Name="WorkingLines";grid.HeadersVisibility=DataGridHeadersVisibility.Column;
        grid.Height=Math.Max(164,Math.Min(392,SystemParameters.WorkArea.Height-360));grid.AutoGenerateColumns=false;ApplyLedgerSurface(grid);
        AddColumn(grid,"Groups and categories","Name",new DataGridLength(1,DataGridLengthUnitType.Star),false);
        AddColumn(grid,"Type","Basis",108,false);AddColumn(grid,"% of income","Share",84,false);
        AddColumn(grid,"Planned","Plan",108,true);AddColumn(grid,"Actual","Actual",108,true);AddColumn(grid,"Difference","Difference",108,true);
        foreach(var col in grid.Columns)col.CanUserSort=false;
        FillLedgerColumn(grid,0,242);
        var style=new Style(typeof(DataGridRow),grid.RowStyle);
        var trigger=new DataTrigger{Binding=new System.Windows.Data.Binding("Group"),Value=true};
        trigger.Setters.Add(new Setter(FontWeightProperty,FontWeights.SemiBold));
        trigger.Setters.Add(new Setter(BackgroundProperty,Appearance.Get("Header")));style.Triggers.Add(trigger);grid.RowStyle=style;
        var totals=workingTotals;
        var income=Core.Num(Core.Dict(totals["income"])["planned"])/100m;
        var folded=new HashSet<string>();
        Func<WorkingLine> selected=()=>grid.SelectedItem as WorkingLine;
        Action<WorkingLine> show=keep=>{
            var lines=WorkingLines(income,folded);grid.ItemsSource=lines;
            grid.SelectedItem=lines.FirstOrDefault(l=>keep!=null&&l.Path==keep.Path&&l.Flow==keep.Flow&&l.Group==keep.Group)??lines.FirstOrDefault();
            if(grid.SelectedItem!=null)grid.ScrollIntoView(grid.SelectedItem);
        };
        var bar=new WrapPanel();f.Detail(bar);
        var view=Btn("_View transactions",()=>{var r=selected();f.Close();ShowBudgetPostings(r.Path,r.Flow,r.Group);});
        Action edit=()=>{
            var r=selected();if(r==null)return;
            if(r.Group||r.Basis=="Within cap"){
                if(r.Flow=="Income")return;f.Close();branch=r.Path;RefreshBudget();EditGroupCap();
            }else{
                f.Close();branch="";FilterBudget();categoriesGrid.SelectedItem=categoryRows.Single(x=>SamePath(x.Name,r.Path)&&x.Flow==r.Flow);
                EditTarget(false);
            }
        };
        var change=Btn("_Change planned amount...",edit);
        Action toggle=()=>{
            var r=selected();if(r==null||!r.Group)return;
            string k=r.Flow+r.Path;if(!folded.Add(k))folded.Remove(k);show(r);
        };
        var fold=Btn("Collapse group",toggle);
        bar.Children.Add(DesktopChrome.Tool(view,DesktopChrome.Open));
        bar.Children.Add(DesktopChrome.Tool(change,DesktopChrome.Edit));
        bar.Children.Add(DesktopChrome.Tool(Btn("_Add...",()=>{f.Close();EditTarget(true);}),DesktopChrome.Add));
        bar.Children.Add(DesktopChrome.Tool(fold,"\uE8FD"));
        bar.Children.Add(DesktopChrome.Tool(Btn("Manage categories...",()=>{f.Close();ManageCategories();}),DesktopChrome.Settings));
        Action update=()=>{
            var r=selected();view.IsEnabled=r!=null&&r.Actual.HasValue;
            change.IsEnabled=r!=null&&(!r.Group||r.Flow=="Expense");
            change.Content=r!=null&&(r.Group||r.Basis=="Within cap")?"Change group _cap...":"_Change planned amount...";
            fold.IsEnabled=r!=null&&r.Group;fold.Content=fold.IsEnabled&&folded.Contains(r.Flow+r.Path)?"Expand group":"Collapse group";
        };
        grid.SelectionChanged+=(s,e)=>update();OpenRowOnActivate(grid,()=>{if(selected().Group)toggle();else edit();});
        show(null);update();f.Detail(grid);
        Func<string,string> pair=k=>{var t=Core.Dict(totals[k]);return (t["planned"]==null?"—":Core.Money(t["planned"]))+" / "+(ObservedMonth?Core.Money(t["actual"]):"—");};
        var summary=DesktopType.Text("MWPaneTitle","");
        Action captions=()=>{
            period.Text=periodLabel+(WorkingPlan==null?"":"  ·  "+WorkingPlan.Name)+"  ·  "+(ObservedMonth?"Through "+OverviewDate(asOf.Text,"d MMM yyyy")+" ("+monthlyCoverage+")":UnobservedReason);
            summary.Text="Plan / actual      Income  "+pair("income")+"      Expenses  "+pair("expenses")+"      Remainder  "+pair("surplus");
        };
        captions();
        foreach(int step in new[]{-1,1}){
            var shift=Btn(step<0?"‹ Previous":"Next ›",()=>{
                var keep=selected();BudgetShift(step);
                totals=workingTotals;income=Core.Num(Core.Dict(totals["income"])["planned"])/100m;
                captions();show(keep);update();
            });
            DesktopChrome.Tool(shift,"");navigation.Children.Add(shift);
        }
        var export=Btn("Export CSV...",()=>{
            var d=new SaveFileDialog{Title="Export budget and group totals",Filter="CSV files|*.csv",FileName="Budget-"+budgetMonth.Text+".csv"};
            if(d.ShowDialog(f)==true)File.WriteAllText(d.FileName,WorkingCsv(WorkingLines(income,new HashSet<string>()),periodLabel,
                WorkingPlan==null?"Baseline":WorkingPlan.Name),new UTF8Encoding(true));
        });
        DockAt(navigation,DesktopChrome.Tool(export,"\uE896"),Dock.Right);navigation.Children.Add(period);
        summary.TextWrapping=TextWrapping.Wrap;f.Detail(summary);
        DesktopChrome.Help(grid,"Positive differences mean more income or less spending than planned. Group totals include their children. Double-click a group to expand or collapse it.");
        f.CloseOnly();f.StartWith(grid);Present(f);
    }
 }
}
