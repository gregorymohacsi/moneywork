using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    // The same typed local interface supplies the previews, writes and history.
    static Map RuleRequest(long account,string verb,params object[] args){
        return Core.Dict(AccountAction(account,verb,args)["result"]);
    }
    Window ReviewDialog(Window owner,string title,int width,int height,out DockPanel panel){
        var w=new Window{Title=title,Width=width,Height=height,MinWidth=790,MinHeight=490,
            MaxHeight=SystemParameters.WorkArea.Height,MaxWidth=SystemParameters.WorkArea.Width,
            Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink"),
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        if(owner!=null&&owner.IsLoaded)w.Owner=owner;
        DesktopType.WindowText(w);
        panel=new DockPanel();w.Content=new Border{Background=Appearance.Get("Chrome"),Padding=new Thickness(10),Child=panel};
        return w;
    }
    DataGrid ReviewGrid(string title,params string[] columns){
        var grid=GridBase();grid.AutoGenerateColumns=false;ApplyLedgerSurface(grid);
        grid.HeadersVisibility=DataGridHeadersVisibility.Column;grid.CanUserReorderColumns=true;
        AutomationProperties.SetName(grid,title);
        for(int i=0;i<columns.Length;i+=3){
            var width=columns[i+2];
            AddColumn(grid,columns[i],columns[i+1],width=="*"?new DataGridLength(1,DataGridLengthUnitType.Star):new DataGridLength(Math.Abs(Int32.Parse(width))),width.StartsWith("-"));
        }
        grid.SizeChanged+=(s,e)=>{
            for(int i=0;i<columns.Length;i+=3)if(columns[i+2]=="*"){
                var col=grid.Columns[i/3];
                col.Width=new DataGridLength(Math.Max(145,grid.ActualWidth-22-grid.Columns.Where(c=>c!=col).Sum(c=>c.Width.Value)));
            }
        };
        foreach(var col in grid.Columns.OfType<DataGridTextColumn>().Where(c=>c.HeaderStyle==null)){
            var style=new Style(typeof(TextBlock),DesktopType.Role("MWCellText"));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(ToolTipProperty,new Binding(col.SortMemberPath)));
            col.ElementStyle=style;
        }
        return grid;
    }
    static void ReviewDock(DockPanel p,UIElement item,Dock side=Dock.Top){
        DockPanel.SetDock(item,side);p.Children.Add(item);
    }
    sealed class RuleLine{
        public Map Data;
        public string Name{get{return (string)Data["name"];}}
        public long Priority{get{return Core.Num(Data["priority"]);}}
        public string Status{get{return (bool)Data["enabled"]?"On":"Off";}}
        public string Conditions{get{
            return String.Join(" OR ",Core.Arr(Data["conditions"]).Select(Core.Dict).GroupBy(c=>c["group"])
                .Select(g=>String.Join(" AND ",g.Select(c=>c["field"]+" "+c["op"]+" "+c["value"]+(Equals(c["upper"],"")?"":" – "+c["upper"])))));
        }}
        public string Actions{get{
            var a=Core.Dict(Data["actions"]);var list=new List<string>();
            foreach(var key in new[]{"payee","category","subcategory","recurring"})if(!Equals(a[key],""))list.Add((string)a[key]);
            if(Core.Arr(a["split"]).Length!=0)list.Add("Split ×"+Core.Arr(a["split"]).Length);
            if((bool)a["flag"])list.Add("Review");
            if((bool)a["transfer"])list.Add("Transfer");
            foreach(var t in Core.Arr(a["tags"]))list.Add("#"+t);
            return String.Join("   ·   ",list);
        }}
    }
    sealed class ReviewLog{
        public Map Data;
        public string Time{get{return (string)Data["time"];}}
        public string Entry{get{return Data["entry"]==null?"":("#"+Data["entry"]);}}
        public string Reason{get{return (string)Data["reason"];}}
        public string Status{get{return (bool)Data["reversed"]?"Reversed":(bool)Data["can_undo"]?"Reversible":"";}}
        public string Summary(string key){
            if(Data[key]==null)return "";
            var a=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>((string)Data[key]);
            return a["payee"]+"  ·  "+a["category"]+String.Concat(Core.Arr(a["parts"]).Select(Core.Dict).Select(p=>"  ·  "+p["category"]+" "+Core.Money(p["cents"])))+
                (a["mark"]==null?"":"  ·  "+Core.Dict(a["mark"])["tags"]+((bool)Core.Dict(a["mark"])["flag"]?"  ·  Flagged":""));
        }
    }
    void ResolveRuleFlags(){
        var items=register.SelectedItems.Cast<Row>().ToArray();
        if(items.Length==0||items.Any(r=>!r.Flagged))throw new Exception("Select only flagged postings. Pending statement rows still require inbox review.");
        RuleRequest(Selected.Id,"resolve_flags","entry_ids",items.Select(x=>x.Id).ToArray(),"revision",registerRevision,"approve",true);
        LoadAccounts();
    }
    void CreateTransactionRule(){
        var row=register.SelectedItem as Row;
        if(row==null||row.Id==0||row.Kind=="transfer")throw new Exception("Select a payment or deposit.");
        EditFromRow(row,row.Category);
    }
    void EditFromRow(Row row,string category){
        var state=RuleRequest(Selected.Id,"transaction_rules");
        RuleEditor(this,Selected.Id,state,null,false,row,category).ShowDialog();
        LoadAccounts();
    }
    void OpenTransactionRules(){RequireAccount();RulesWindow(Selected.Id,0).ShowDialog();LoadAccounts();}
    Window RulesWindow(long account,int tab){
        var name=accounts.Single(x=>x.Id==account).Name;
        DockPanel root;var w=ReviewDialog(this,"Transaction rules and review history",1050,625,out root);
        var band=DesktopChrome.Bar();ReviewDock(root,band);
        var pref=Btn("Matching tolerances…",delegate{});ReviewDock(band,pref,Dock.Right);
        band.Children.Add(DesktopChrome.Section("Transaction rules     ·     "+name));
        var close=Btn("Close",w.Close);close.IsCancel=true;close.HorizontalAlignment=HorizontalAlignment.Right;
        ReviewDock(root,close,Dock.Bottom);
        var pages=new TabControl{Margin=new Thickness(0,6,0,0)};root.Children.Add(pages);
        Func<string,DockPanel> page=title=>{var p=new DockPanel{Margin=new Thickness(6)};pages.Items.Add(new TabItem{Header=title,Content=p});return p;};
        var rules=page("_Rules");var log=page("_Audit trail");var bills=page("Planned _vs actual");
        var commands=new WrapPanel();ReviewDock(rules,commands);
        var hint=Label("Lowest number runs first. Rules are shared in this money file. Add an account condition to limit a rule.");
        hint.TextWrapping=TextWrapping.Wrap;ReviewDock(rules,hint);
        var grid=ReviewGrid("Transaction rules","Order","Priority","62","State","Status","64","Rule","Name","205","Conditions","Conditions","*","Actions","Actions","272");
        var ruleInfo=Label("");ruleInfo.TextWrapping=TextWrapping.Wrap;ReviewDock(rules,ruleInfo,Dock.Bottom);rules.Children.Add(grid);
        grid.SelectionChanged+=(s,e)=>{var r=grid.SelectedItem as RuleLine;ruleInfo.Text=r==null?"Choose New rule to start.":r.Conditions+"\n"+r.Actions;};
        var history=ReviewGrid("Decision history","When (UTC)","Time","170","Posting","Entry","83","Decision","Reason","*","Status","Status","106");
        history.SelectionMode=DataGridSelectionMode.Extended;
        var detail=Label("");detail.TextWrapping=TextWrapping.Wrap;ReviewDock(log,detail,Dock.Bottom);
        var undo=Btn("Reverse selected changes…",delegate{});undo.HorizontalAlignment=HorizontalAlignment.Left;ReviewDock(log,undo);
        log.Children.Add(history);
        history.SelectionChanged+=(s,e)=>{
            var item=history.SelectedItem as ReviewLog;
            undo.IsEnabled=item!=null&&history.SelectedItems.Cast<ReviewLog>().All(r=>(bool)r.Data["can_undo"]);
            detail.Text=item==null?"":item.Data["before"]==null?item.Reason:"Before    "+item.Summary("before")+"\nAfter       "+item.Summary("after");
        };
        var diff=ReviewGrid("Matched bills and income","Bill or income","Name","*","Due","Due","95","Planned","Plan","-104","Posted","Posted","95","Actual","Actual","-104","Variance","Delta","-98","Days","Days","58","Suggested","Suggestion","-112");
        var expl=Label("Variance is actual less planned. A suggestion uses the last two or three consistent differences. Edit future estimates separately in Bills.");
        expl.TextWrapping=TextWrapping.Wrap;ReviewDock(bills,expl);bills.Children.Add(diff);
        Map state=null;
        Action refresh=()=>{
            state=RuleRequest(account,"transaction_rules");
            var setting=Core.Dict(state["settings"]);
            pref.Content="Match within "+setting["days"]+" days   ·   "+Core.Symbol+setting["amount"]+"…";
            grid.ItemsSource=Core.Arr(state["rules"]).Select(Core.Dict).Select(d=>new RuleLine{Data=d}).ToList();
            history.ItemsSource=Core.Arr(state["history"]).Select(Core.Dict).Select(d=>new ReviewLog{Data=d}).ToList();
            diff.ItemsSource=Core.Arr(state["variances"]).Select(Core.Dict).Select(d=>new{
                Name=d["name"],Due=d["due"],Plan=Core.Num(d["planned"])/100m,Posted=d["posted"],Actual=Core.Num(d["actual"])/100m,
                Delta=Core.Num(d["variance"])/100m,Days=d["days"],Suggestion=d["estimate"]==null?(decimal?)null:Core.Num(d["estimate"])/100m}).ToList();
            grid.SelectedIndex=0;history.SelectedIndex=0;
            if(grid.Items.Count==0)ruleInfo.Text="Choose New rule or create a rule from a posting in Banking.";
        };
        pref.Click+=(s,e)=>Safe(()=>{
            var setting=Core.Dict(state["settings"]);var f=new Form("Matching tolerances — "+name){Owner=w};
            f.Add("Days either side (0–31)",setting["days"].ToString());f.Add("Amount either side ("+Core.Unit+") for bills and manual entries",(string)setting["amount"]);
            f.Finish("Save tolerances",()=>{RuleRequest(account,"save_rule","settings",new{days=Int32.Parse(f.Val("Days either side (0–31)")),amount=f.Val("Amount either side ("+Core.Unit+") for bills and manual entries")},"revision",state["revision"],"approve",true);refresh();});
            f.ShowDialog();
        });
        Func<RuleLine> selected=()=>{var r=grid.SelectedItem as RuleLine;if(r==null)throw new Exception("Select a rule.");return r;};
        Action<bool,bool> edit=(fresh,duplicate)=>{RuleEditor(w,account,state,fresh?null:selected().Data,duplicate,null,null).ShowDialog();refresh();};
        commands.Children.Add(Btn("_New rule…",()=>edit(true,false)));
        commands.Children.Add(Btn("_Edit and preview…",()=>edit(false,false)));
        commands.Children.Add(Btn("_Duplicate…",()=>edit(false,true)));
        commands.Children.Add(Btn("Enable / disable",()=>{
            var r=new Map(selected().Data);r["enabled"]=!(bool)r["enabled"];
            RuleRequest(account,"save_rule","rule",r,"revision",state["revision"],"approve",true);refresh();
        }));
        commands.Children.Add(Btn("Exact payee suggestions…",()=>{w.Close();list.SelectedItem=accounts.Single(a=>a.Id==account);PayeeWindow().ShowDialog();}));
        OpenRowOnActivate(grid,()=>edit(false,false));
        undo.Click+=(s,e)=>Safe(()=>{
            var keys=history.SelectedItems.Cast<ReviewLog>().Select(x=>x.Data["id"]).ToArray();
            if(MessageBox.Show(w,"Restore the previous classifications, tags and payees for "+keys.Length+" changes? Later edits and reconciliations are protected.","Reverse rule changes",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            RuleRequest(account,"undo_rule","history_ids",keys,"approve",true);refresh();
        });
        refresh();pages.SelectedIndex=tab;return w;
    }
 }
}
