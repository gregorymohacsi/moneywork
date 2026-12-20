using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Moneywork {
 partial class MainWindow {
    class StatementItem {
        public long Id;
        public bool Clear {get;set;}
        public bool Pending;
        public string Date {get;set;}
        public string Payee {get;set;}
        public string Period {get;set;}
        public decimal Amount {get;set;}
    }
    class PastStatement {
        public long Id;
        public string Start {get;set;}
        public string End {get;set;}
        public decimal Opening {get;set;}
        public decimal Closing {get;set;}
        public long Cleared {get;set;}
    }
    Window StatementWindow(string bankDate=null,long? reported=null) {
        RequireAccount();long account=Selected.Id;
        var period=Core.Dict(AccountAction(account,"reconciliation_period")["period"]);
        string from=(string)period["start"];
        var beginning=DateTime.ParseExact(from,"yyyy-MM-dd",CultureInfo.InvariantCulture);
        var end=new DateInput("Statement through"){Name="StatementEnd",Text=new DateTime(beginning.Year,beginning.Month,DateTime.DaysInMonth(beginning.Year,beginning.Month)).ToString("yyyy-MM-dd"),Width=120};
        var openingBox=new TextBox{Name="StatementOpening",Text=Core.LocalAmount(AmountText(Core.Num(period["opening"]))),Width=95};
        var closingBox=new TextBox{Name="StatementClosing",Width=95};
        if(bankDate!=null){end.Text=bankDate;openingBox.Text=Core.LocalAmount(AmountText(Core.Num(period["opening"])));if(reported.HasValue)closingBox.Text=Core.LocalAmount(AmountText(reported.Value));}
        var w=new Window{Title="Reconcile statement - "+Selected.Name,Width=910,Height=540,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome")};
        if(IsLoaded)w.Owner=this;
        var panel=new DockPanel();w.Content=new Border{Padding=new Thickness(8),Background=w.Background,Child=panel};
        var inputs=new WrapPanel();DockPanel.SetDock(inputs,Dock.Top);panel.Children.Add(inputs);
        inputs.Children.Add(Label("From "+from+"   Through"));inputs.Children.Add(end);
        inputs.Children.Add(Label("Statement opening"));inputs.Children.Add(openingBox);inputs.Children.Add(Label("Statement closing"));inputs.Children.Add(closingBox);
        var grid=GridBase();grid.AutoGenerateColumns=false;grid.IsReadOnly=false;
        grid.Columns.Add(new DataGridCheckBoxColumn{Header="Cleared",Width=65,Binding=new Binding("Clear"){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged}});
        AddColumn(grid,"Date","Date",100,false);AddColumn(grid,"Payee","Payee",new DataGridLength(1,DataGridLengthUnitType.Star),false);
        grid.Columns[2].MinWidth=225;
        AddColumn(grid,"Status","Period",145,false);AddColumn(grid,"Amount","Amount",120,true);
        foreach(var col in grid.Columns.Skip(1))col.IsReadOnly=true;
        var totals=Label("");DockPanel.SetDock(totals,Dock.Bottom);panel.Children.Add(totals);
        string stamp=null;
        ApplyLedgerSurface(grid);grid.HeadersVisibility=DataGridHeadersVisibility.Column;
        var rows=new List<StatementItem>();string loadedEnd=null;
        Action update=()=>{
            if(loadedEnd==null||loadedEnd!=end.Text){totals.Text="Load the changed period to check the difference.";return;}
            try{
                var t=RuleRequest(account,"clearance","end",loadedEnd,"entry_ids",rows.Where(x=>x.Clear).Select(x=>x.Id).ToArray(),"closing",Core.WireNumber(closingBox.Text));
                totals.Text="Opening   "+Core.Money(period["opening"])+"      Cleared   "+Core.Money(t["balance"])+"      Difference   "+(t["difference"]==null?"—    Enter a valid closing balance.":Core.Money(t["difference"]))+
                    (Core.Num(t["pending"])>0?"     ·     Review selected imports in the inbox first.":"");
                totals.Foreground=Appearance.Get(t["difference"]==null||Core.Num(t["pending"])>0||Core.Num(t["difference"])!=0?"Warning":"Ink");
            }catch(Exception ex){totals.Text=ex.Message;}
        };
        Action load=()=>{
            var periodRows=Core.Dict(AccountAction(account,"reconciliation_period","end",end.Text)["period"]);
            if((string)periodRows["start"]!=from)throw new Exception("Statement history changed. Reopen reconciliation.");var data=Core.Arr(periodRows["rows"]);
            stamp=(string)periodRows["stamp"];
            rows=data.Select(Core.Dict).Select(d=>new StatementItem{Id=Core.Num(d["id"]),Pending=(bool)d["pending"],Clear=(bool)d["marked"],Date=(string)d["date"],Payee=(string)d["payee"],Amount=Core.Num(d["cents"])/100m,Period=(bool)d["pending"]?"!  Review in inbox":(bool)d["marked"]?"Cleared · open":(bool)d["outstanding"]?"Prior outstanding":"In period"}).ToList();
            loadedEnd=end.Text;grid.ItemsSource=rows;update();
        };
        // Virtualised checkboxes also fire during scrolling and bulk selection.
        var refresh=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(140)};
        refresh.Tick+=(s,e)=>{refresh.Stop();if(w.IsLoaded)update();};
        RoutedEventHandler queue=(s,e)=>{refresh.Stop();refresh.Start();};
        grid.AddHandler(CheckBox.CheckedEvent,queue);
        grid.AddHandler(CheckBox.UncheckedEvent,queue);
        closingBox.TextChanged+=(s,e)=>{totals.Text="Checking closing balance…";queue(s,e);};
        end.TextChanged+=(s,e)=>{if(loadedEnd!=end.Text)totals.Text="Load the changed period to check the difference.";};
        w.Closed+=(s,e)=>refresh.Stop();
        var bar=new WrapPanel{Margin=new Thickness(0,3,0,3)};bar.Children.Add(Btn("_Load period",load));
        bar.Children.Add(Btn("Mark all shown",()=>{foreach(var row in rows)row.Clear=!row.Pending;grid.Items.Refresh();update();}));bar.Children.Add(Btn("Clear marks",()=>{foreach(var row in rows)row.Clear=false;grid.Items.Refresh();update();}));
        bar.Children.Add(Btn("_Save clearance",()=>{
            if(loadedEnd!=end.Text)throw new Exception("Load the new statement period first.");
            grid.CommitEdit();grid.CommitEdit(DataGridEditingUnit.Row,true);
            RuleRequest(account,"save_clearance","end",loadedEnd,"entry_ids",rows.Where(x=>x.Clear).Select(x=>x.Id).ToArray(),"stamp",stamp,"approve",true);
            load();LoadAccounts();totals.Text+="     ·     Saved. Statement still open.";
        }));
        string savedToken=null,reviewKey=null;
        bar.Children.Add(Btn("_Finish statement",()=>{
            if(loadedEnd!=end.Text)throw new Exception("Load the new statement period first.");
            grid.CommitEdit();grid.CommitEdit(DataGridEditingUnit.Row,true);
            var ids=rows.Where(x=>x.Clear).Select(x=>x.Id).OrderBy(x=>x).ToArray();
            string key=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new object[]{from,end.Text,openingBox.Text,closingBox.Text,ids});
            try{
                if(savedToken==null||reviewKey!=key){
                    var draft=AccountAction(account,"draft_reconciliation","start",from,"end",end.Text,"opening",Core.ExactAmount(openingBox.Text),"closing",Core.ExactAmount(closingBox.Text),"cleared",ids);
                    savedToken=(string)draft["token"];reviewKey=key;
                }
                AccountAction(account,"commit","token",savedToken,"rows",new[]{0},"approve",true);
            }catch(Exception ex){if(PostingReview.Stale(ex))savedToken=null;totals.Text=ex.Message;return;}
            w.Close();LoadAccounts();
        }));
        bar.Children.Add(Btn("Cancel",()=>w.Close()));DockPanel.SetDock(bar,Dock.Top);panel.Children.Add(bar);panel.Children.Add(grid);load();return w;
    }
    Window HistoryWindow(){
        RequireAccount();long account=Selected.Id;
        var w=new Window{Title="Reconciliation history - "+Selected.Name,Width=690,Height=350,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome")};
        if(IsLoaded)w.Owner=this;
        var root=new DockPanel{Margin=new Thickness(8)};w.Content=root;var grid=GridBase();
        Action load=()=>{grid.ItemsSource=Core.Arr(Core.Call(Core.Req("statement_history","id",account))).Select(Core.Dict).Select(d=>new PastStatement{Id=Core.Num(d["id"]),Start=(string)d["start"],End=(string)d["end"],Opening=Core.Num(d["opening"])/100m,Closing=Core.Num(d["closing"])/100m,Cleared=Core.Num(d["count"])}).ToList();};
        grid.AutoGenerateColumns=false;AddColumn(grid,"From","Start",100,false);AddColumn(grid,"Through","End",100,false);AddColumn(grid,"Opening","Opening",135,true);AddColumn(grid,"Closing","Closing",135,true);AddColumn(grid,"Entries","Cleared",75,false);
        var bar=new ToolBar();bar.Items.Add(Btn("Undo latest...",()=>{
            var row=grid.SelectedItem as PastStatement;if(row==null)throw new Exception("Select the latest statement.");
            if(MessageBox.Show(w,"Reopen the statement ending "+row.End+" and release its cleared entries?","Undo reconciliation",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            Core.Call(Core.Req("undo_statement","id",account,"statement_id",row.Id));load();
        }));bar.Items.Add(Btn("Close",()=>w.Close()));DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);root.Children.Add(grid);load();return w;
    }
    void ExerciseStatement(string folder){
        var w=StatementWindow();Field(w,"StatementEnd").Text="2027-01-02";Click(w,"_Load period");
        var grid=Controls<DataGrid>(w).Single();if(grid.Items.Count!=1)throw new Exception("Statement end did not filter transactions");
        Field(w,"StatementOpening").Text="2000.00";Field(w,"StatementClosing").Text="1975.00";
        ((StatementItem)grid.Items[0]).Clear=true;grid.Items.Refresh();
        RenderElement((FrameworkElement)w.Content,System.IO.Path.Combine(folder,"08-statement.png"),835,440);
        Click(w,"_Finish statement");var history=HistoryWindow();var row=(PastStatement)Controls<DataGrid>(history).Single().Items[0];
        if(row.End!="2027-01-02"||row.Cleared!=1||row.Closing!=1975m)throw new Exception("Reopened history disagrees with fictional statement");
        history.Close();
    }
 }
}
