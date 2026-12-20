using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    CashPlanner cashPlanner;
    void OpenCashPlanner(){
        RequireAccount();
        cashPlanner=new CashPlanner(this);
        if(!App.Smoke){
            cashPlanner.ShowDialog();
            if(cashPlanner.Changed)LoadVariants(CurrentVariant==null?0:CurrentVariant.Id);
        }
    }
    sealed partial class CashPlanner:Window {
        readonly MainWindow host;
        readonly List<Account> cash;
        readonly ComboBox funding=Pick(164),period=Pick(98),policy=Pick(148),pay=Pick(154),
            left=Pick(162),right=Pick(162),history=Pick(348);
        readonly DateInput cut=new DateInput{Width=112}; readonly TextBox buffer=new TextBox{Width=77};
        readonly int[] periods={30,60,90,180,1,2,3,4,5};
        readonly List<long> extras=new List<long>();
        readonly ComparisonPlot plot=new ComparisonPlot(true);
        readonly DataGrid register,daily,variance;
        readonly TabControl tabs=new TabControl();
        readonly TextBlock status=DesktopType.Text("MWHelper"),details=DesktopType.Text("MWHelper"),
            heading=DesktopType.Text("MWPaneTitle"),comparison=DesktopType.Text("MWHelper");
        readonly TextBlock[] figures=new TextBlock[5],notes=new TextBlock[5];
        readonly Button save,edit,include;
        readonly Action fitRegister;
        Action fitDaily;
        readonly Grid content=new Grid();
        readonly DockPanel report=new DockPanel();
        List<ComparisonDay> series;
        List<Movement> movements;
        List<Option> salaries,plans;
        bool syncing;
        Map data,scope;
        internal bool Changed;
        internal Window Editor;
        class Option {
            public long Id;
            public string Name{get;set;}
            public Map Row;
            public override string ToString(){return Name;}
        }
        class Movement{
            public int Index;
            public string Date{get;set;} public string Account{get;set;} public string Kind{get;set;}
            public string Item{get;set;} public string Category{get;set;} public string Due{get;set;}
            public decimal? Debit{get;set;} public decimal? Credit{get;set;}
            public decimal Balance{get;set;} public decimal Total{get;set;}
        }
        static ComboBox Pick(int width){return new ComboBox{Width=width,MinHeight=25,VerticalAlignment=VerticalAlignment.Center};}
        static List<Option> Options(object values){
            return Core.Arr(values).Select(Core.Dict).Select(r=>new Option{Row=r,Id=Core.Num(r["id"]),Name=(string)r["name"]}).ToList();
        }
        static long Id(ComboBox b){return b.SelectedItem==null?0:((Option)b.SelectedItem).Id;}
        long AccountId{get{return ((Account)funding.SelectedItem).Id;}}
        static void Select(ComboBox b,List<Option> choices,long id){
            b.ItemsSource=choices;b.SelectedItem=choices.FirstOrDefault(x=>x.Id==id)??choices.FirstOrDefault();
        }
        Button Tool(string text,string icon,Action action,string tip=null){
            return DesktopChrome.Tool(host.Btn(text,action),icon,tip);
        }
        static WrapPanel Strip(Panel panel){
            var strip=new WrapPanel{Background=Appearance.Get("Header"),Margin=new Thickness(0,0,0,2)};
            DockAt((DockPanel)panel,strip,Dock.Top);return strip;
        }
        static void FieldPair(Panel bar,string label,Control input){
            var box=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(7,3,2,3)};
            box.Children.Add(ForSelector(label,input));box.Children.Add(input);
            input.VerticalAlignment=VerticalAlignment.Center;
            AutomationProperties.SetName(input,label.Replace("_",""));
            bar.Children.Add(box);
        }
        public CashPlanner(MainWindow main){
            host=main;DesktopType.WindowText(this);
            cash=main.accounts.Where(a=>new[]{"Cash","Everyday","Savings"}.Contains(a.Type)).ToList();
            if(cash.Count==0)throw new Exception("Add an Everyday, Cash or Savings account first.");
            Title="Cash flow forecast — Moneywork";Width=1190;Height=790;MinWidth=960;MinHeight=640;
            Background=Appearance.Get("Chrome");Foreground=Appearance.Get("Ink");
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            if(main.IsLoaded)Owner=main;
            var root=new DockPanel{Margin=new Thickness(8)};Content=new Border{Background=Background,Child=root};
            var title=new DockPanel{Background=Appearance.Get("LedgerBand"),Height=35,LastChildFill=true};
            heading.Margin=new Thickness(10,0,10,0);heading.Foreground=Appearance.Get("LedgerBandInk");
            var currency=DesktopType.Text("MWPaneTitle",Core.Unit);currency.Margin=new Thickness(8,0,12,0);
            currency.Foreground=heading.Foreground;DockAt(title,currency,Dock.Right);title.Children.Add(heading);
            DockAt(root,title,Dock.Top);
            funding.DisplayMemberPath="Name";funding.ItemsSource=cash;
            funding.SelectedItem=cash.Contains(main.Selected)?main.Selected:cash.First();
            period.ItemsSource=periods.Select(p=>p>5?p+" days":p==1?"1 year":p+" years").ToList();period.SelectedIndex=2;
            policy.ItemsSource=Core.WorkdayOptions;policy.SelectedIndex=0;
            cut.Text=main.asOf.Text;buffer.Text=Core.LocalAmount(main.cashBuffer.Text);
            var bar=Strip(root);
            FieldPair(bar,"_Funding",funding);
            include=Tool("_Accounts…",DesktopChrome.Filter,Include,"Include other cash balances. Household allowances come from Funding once.");
            bar.Children.Add(include);
            FieldPair(bar,"As _of",cut);FieldPair(bar,"_Period",period);FieldPair(bar,"_Buffer",buffer);
            FieldPair(bar,"_Dates",policy);policy.ToolTip=!Core.IsNZ?"Dates follow the saved schedule.":"National NZ working days only. Existing weekday rules run first. Posted transactions and manually moved dates stay fixed.";
            bar.Children.Add(Tool("_Calculate",DesktopChrome.Refresh,Reload,"Refresh forecast (F5)"));
            var scenarios=Strip(root);
            FieldPair(scenarios,"A   _Reference",left);FieldPair(scenarios,"B   _Forecast",right);
            scenarios.Children.Add(Tool("_New…",DesktopChrome.Add,()=>Assumptions(true)));
            edit=Tool("_Edit B…",DesktopChrome.Edit,()=>Assumptions(false));scenarios.Children.Add(edit);
            scenarios.Children.Add(DesktopChrome.Divider());FieldPair(scenarios,"Pa_yday",pay);
            save=Tool("_Save forecast",DesktopChrome.History,Capture,"Freeze B expenditure for a later comparison");
            scenarios.Children.Add(save);
            var footer=new DockPanel();
            DockAt(footer,Tool("_Programme…",DesktopChrome.Calendar,()=>{
                if(data==null)throw new Exception("Calculate the forecast first.");
                host.OpenProgramme(this,scope);
            },"Plan activities on this forecast"),Dock.Right);
            var close=host.Btn("Close",Close);close.IsCancel=true;DockAt(footer,close,Dock.Right);
            status.TextWrapping=TextWrapping.Wrap;status.VerticalAlignment=VerticalAlignment.Center;status.Margin=new Thickness(5);
            footer.Children.Add(status);DockAt(root,footer,Dock.Bottom);
            root.Children.Add(report);
            var metrics=new Grid{Background=Appearance.Get("Paper"),Margin=new Thickness(0,2,0,3)};
            int col=0;
            foreach(var caption in new[]{"Opening balance","B   Lowest close","B   Below buffer","B   Closing balance","Plan margin"}){
                metrics.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(col==4?1.22:1,GridUnitType.Star)});
                var stack=new StackPanel{Margin=new Thickness(11,6,4,7)};
                stack.Children.Add(DesktopType.Text("MWHelper",caption));
                figures[col]=DesktopType.Text("MWFigure");notes[col]=DesktopType.Text("MWHelper");
                notes[col].TextWrapping=TextWrapping.Wrap;
                stack.Children.Add(figures[col]);stack.Children.Add(notes[col]);
                var border=new Border{BorderBrush=Appearance.Get("Line"),BorderThickness=new Thickness(0,0,1,0),Child=stack};
                Grid.SetColumn(border,col++);metrics.Children.Add(border);
            }
            DockAt(report,metrics,Dock.Top);
            report.Children.Add(content);
            content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(48,GridUnitType.Star),MinHeight=144});
            content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(5)});
            content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(52,GridUnitType.Star),MinHeight=125});
            content.Children.Add(new Border{Child=plot,BorderBrush=Appearance.Get("Line"),BorderThickness=new Thickness(1)});
            var split=new GridSplitter{Height=4,HorizontalAlignment=HorizontalAlignment.Stretch,ResizeDirection=GridResizeDirection.Rows,ResizeBehavior=GridResizeBehavior.PreviousAndNext};
            Grid.SetRow(split,1);content.Children.Add(split);
            var bottom=new DockPanel();Grid.SetRow(bottom,2);content.Children.Add(bottom);
            var strip=DesktopChrome.Bar();
            DockAt(strip,Tool("B _low",DesktopChrome.Chart,()=>Jump("when")),Dock.Right);
            DockAt(strip,Tool("First _breach",DesktopChrome.Calendar,()=>Jump("first")),Dock.Right);
            details.VerticalAlignment=VerticalAlignment.Center;details.Margin=new Thickness(6,0,0,0);
            details.TextTrimming=TextTrimming.CharacterEllipsis;strip.Children.Add(details);DockAt(bottom,strip,Dock.Top);
            register=main.ComparisonGrid("CashRegister","B forecast transactions. Enter to return to the chart.");
            daily=main.ComparisonGrid("CashDays","Daily balances. Enter for the register.");
            variance=main.ComparisonGrid("CashVariance","Saved spending compared with posted expenses.");
            Columns(register,"Date","Date",104,"Account","Account",129,"Source","Kind",104,"Description","Item",0,"Category","Category",214,
                "Payment","Debit",-95,"Deposit","Credit",-95,"Balance","Balance",-112,"Total","Total",-112);
            fitRegister=FillLedgerColumn(register,3,164);
            daily.SizeChanged+=(s,e)=>{if(fitDaily!=null)fitDaily();};
            Columns(variance,"Category","Category",0,"Forecast","Planned",-155,"Posted","Actual",-155,"Actual less forecast","Delta",-165);
            FillLedgerColumn(variance,0,230);
            var check=new DockPanel();var compareBar=DesktopChrome.Bar();
            DockAt(compareBar,ForSelector("  Saved _forecast",history),Dock.Left);DockAt(compareBar,history,Dock.Left);
            DockAt(compareBar,Tool("Co_mpare",DesktopChrome.Refresh,Compare),Dock.Left);
            comparison.Margin=new Thickness(8,3,3,3);comparison.TextWrapping=TextWrapping.Wrap;compareBar.Children.Add(comparison);
            DockAt(check,compareBar,Dock.Top);check.Children.Add(variance);
            tabs.Items.Add(new TabItem{Header="Transaction re_gister",Content=register});
            tabs.Items.Add(new TabItem{Header="Da_ily balances",Content=daily});
            tabs.Items.Add(new TabItem{Header="Forecast _vs actual",Content=check});
            bottom.Children.Add(tabs);
            tabs.SelectionChanged+=(s,e)=>{
                if(e.OriginalSource!=tabs)return;
                var grid=tabs.SelectedIndex==0?register:daily;
                if(tabs.SelectedIndex!=2&&grid.SelectedIndex>=0)Dispatcher.BeginInvoke(new Action(()=>host.RevealItem(grid,grid.SelectedIndex)));
            };
            plot.DayChosen+=i=>{tabs.SelectedIndex=0;Choose(i,true);};
            plot.Inspect+=FocusRegister;
            main.OpenRowOnActivate(register,()=>plot.Focus());
            main.OpenRowOnActivate(daily,FocusRegister);
            register.SelectionChanged+=(s,e)=>{if(!syncing&&register.SelectedItem!=null)Choose(((Movement)register.SelectedItem).Index,false);};
            daily.SelectionChanged+=(s,e)=>{if(!syncing&&daily.SelectedIndex>=0)Choose(daily.SelectedIndex,true);};
            funding.SelectionChanged+=(s,e)=>{extras.Clear();syncing=true;pay.ItemsSource=null;syncing=false;LoadOptions(0,0,0);};
            foreach(var box in new[]{period,policy,left,right,pay})box.SelectionChanged+=(s,e)=>{if(!syncing)Reload();};
            history.SelectionChanged+=(s,e)=>{if(!syncing)Compare();};
            foreach(var box in new[]{cut,buffer}){
                box.TextChanged+=(s,e)=>Clear("Press Enter to apply the new inputs.");
                box.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Reload();}};
            }
            PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F5){e.Handled=true;Reload();}};
            LoadOptions(0,main.CurrentVariant==null?0:main.CurrentVariant.Id,0);
            FocusManager.SetFocusedElement(this,plot);
        }
        void Columns(DataGrid grid,params object[] cols){
            for(int i=0;i<cols.Length;i+=3){
                int w=(int)cols[i+2];
                host.AddColumn(grid,(string)cols[i],(string)cols[i+1],w==0?new DataGridLength(1,DataGridLengthUnitType.Star):new DataGridLength(Math.Abs(w)),w<0);
                grid.Columns.Last().MinWidth=w==0?110:Math.Abs(w);
            }
        }
        void LoadOptions(long a,long b,long snapshot){
            syncing=true;
            try{
                var result=Core.Dict(Core.Call(Core.Req("cash_options","id",AccountId)));
                var choices=Options(result["options"]);salaries=Options(result["salaries"]);plans=Options(result["plans"]);
                Select(left,choices,a);Select(right,choices.ToList(),b);
                var rules=Options(result["pay"]);var selected=pay.Items.Count>0&&pay.SelectedIndex==0?-1:Id(pay);
                if(selected==0)selected=Core.Num(result["default_pay"]);
                rules.Insert(0,new Option{Name="Automatic"});Select(pay,rules,selected);
                Select(history,Options(result["history"]),snapshot);
            }finally{syncing=false;}
            Reload();
        }
        void Clear(string message){
            heading.Text="Cash flow forecast";report.Visibility=Visibility.Collapsed;save.IsEnabled=false;
            status.Foreground=Appearance.Get("Ink");status.Text=message;DesktopChrome.Help(status,message);data=null;
        }
        void Reload(){
            Clear("Calculating…");edit.IsEnabled=Id(right)>0;
            include.Content=extras.Count==0?"_Accounts…":"_Accounts +"+extras.Count+"…";
            var ids=new[]{AccountId}.Concat(extras).ToArray();
            scope=new Map{{"cut",cut.Text},{"period",periods[period.SelectedIndex]},{"work",new[]{0,-1,1}[policy.SelectedIndex]},
                {"left",Id(left)},{"right",Id(right)},{"pay",Id(pay)},{"buffer",Core.WireNumber(buffer.Text)},{"accounts",ids}};
            try{
                data=Core.Dict(Core.Call(Core.Req("cash_project","id",AccountId,"scope",scope)));
                Bind(ids);save.IsEnabled=true;report.Visibility=Visibility.Visible;
            }catch(Exception ex){Clear(ex.Message);status.Foreground=Appearance.Get("Danger");}
        }


        void Metric(int i,string value,string note,bool danger=false){
            figures[i].Text=value;figures[i].Foreground=Appearance.Get(danger?"Danger":i==4?"Accent":"Ink");notes[i].Text=note;
        }
        void Bind(long[] ids){
            var a=Core.Dict(data["reference"]);var b=Core.Dict(data["active"]);var room=Core.Dict(b["room"]);
            var names=cash.ToDictionary(x=>x.Id,x=>x.Name);
            series=Core.Arr(data["days"]).Select(Core.Arr).Select(d=>new ComparisonDay((string)d[0],Core.Num(d[1]),Core.Num(d[2]),Core.Num(d[3]))).ToList();
            heading.Text="Cash flow forecast     /     "+ComparisonDay.Full(series.First().Date)+"  –  "+ComparisonDay.Full(series.Last().Date);
            Metric(0,Core.Money(b["opening"]),ids.Length==1?names[AccountId]:ids.Length+" cash accounts");
            Metric(1,Core.Money(b["low"]),ComparisonDay.Full(b["when"]),Core.Num(b["low"])<Core.Num(data["buffer"]));
            Metric(2,b["below"]+(Core.Num(b["below"])==1?" day":" days"),Core.Num(b["negative"])>0?b["negative"]+" in shortfall":b["first"]==null?"":"First on "+ComparisonDay.Short(b["first"]),Core.Num(b["below"])>0);
            if(ids.Length>1&&b["account_low"]!=null){
                var low=Core.Arr(b["account_low"]);
                notes[2].Text=names[Core.Num(low[0])]+"  "+Core.Money(low[1])+" on "+ComparisonDay.Short(low[2]);
                notes[2].Foreground=Appearance.Get("Danger");
            }else notes[2].Foreground=Appearance.Get("Muted");
            Metric(3,Core.Money(b["close"]),"A   "+Core.Money(a["close"]),Core.Num(b["close"])<0);
            bool safe=room.ContainsKey("safe")&&room["safe"]!=null;
            string reason=(string)room["reason"];
            if(reason=="review due")reason="Review overdue bills";
            else if(reason=="partial coverage")reason="Reconcile to cutoff";
            else if(reason=="no dated activity")reason="Opening only";
            bool deficit=safe&&Core.Num(room["margin"])<0;
            Metric(4,safe?Core.Money(deficit?room["margin"]:room["safe"]):"—",
                safe?(deficit?"Shortfall · ":"Limit · ")+ComparisonDay.Full(room["limit_day"]):reason,deficit);
            string help=room.ContainsKey("margin")?names[AccountId]+"    ·    Before "+ComparisonDay.Short(room["date"])+"    ·    Outflows "+Core.Money(room["reserved"])+
                " (incl. budget allowances "+Core.Money(room["allowances"])+")    ·    Other holds "+Core.Money(room["holds"])+(safe?"    ·    Margin "+Core.Money(room["margin"])+"    ·    Estimate only":"    ·    Check Bills and statement coverage"):"Choose recurring income to calculate spending room.";
            var income=Core.Dict(b["income"]);
            string note=IncomeNote(income);
            string shortRoom=room.ContainsKey("margin")?names[AccountId]+"  ·  Before "+ComparisonDay.Short(room["date"])+
                "  ·  Outflows "+Core.Money(room["reserved"])+(Core.Num(room["holds"])!=0?"  ·  Holds "+Core.Money(room["holds"]):"")+
                (safe?"  ·  Estimate":"  ·  Check bills and coverage"):"Choose recurring income for spending room";
            status.Text=(note!=""?note+"  ·  ":host.MissingIncome(income)?"Pay excluded · unknown amount  ·  ":"")+shortRoom+(Core.Num(b["matches"])>0?"  ·  Review "+b["matches"]+" inferred bill matches":"");
            DesktopChrome.Help(status,help);DesktopChrome.Help(figures[4],help);DesktopChrome.Help(notes[4],help);
            status.Foreground=Appearance.Get(!safe&&room.ContainsKey("margin")?"Warning":"Muted");
            var indices=series.Select((d,i)=>new{d.Date,Index=i}).ToDictionary(x=>x.Date,x=>x.Index);
            movements=Core.Arr(data["rows"]).Select(Core.Arr).Select(r=>{
                var n=Core.Num(r[5])/100m;
                return new Movement{Index=indices[(string)r[0]],Date=ComparisonDay.Full(r[0]),Account=names[Core.Num(r[1])],
                    Kind=(string)r[2],Item=(string)r[3],Category=(string)r[4],Debit=n<0?-n:(decimal?)null,Credit=n>0?n:(decimal?)null,
                    Balance=Core.Num(r[6])/100m,Total=Core.Num(r[7])/100m,Due=(string)r[8]};
            }).ToList();
            syncing=true;
            try{
                register.Columns.Last().Visibility=ids.Length==1?Visibility.Collapsed:Visibility.Visible;
                register.ItemsSource=movements;fitRegister();daily.Columns.Clear();
                Columns(daily,"Date","Date",114,"A   Total","A",-132,"B   Total","B",-132,"B less A","Gap",-119,"Status","Status",0);
                for(int i=0;i<ids.Length;i++)Columns(daily,names[ids[i]],"Closes["+i+"]",-155);
                fitDaily=()=>{
                    var free=daily.ActualWidth-daily.Columns.Where(x=>x!=daily.Columns[4]).Sum(x=>x.Width.Value)-SystemParameters.VerticalScrollBarWidth-8;
                    daily.Columns[4].Width=Math.Max(146,Math.Floor(free));
                };
                fitDaily();
                var balances=Core.Arr(data["accounts"]);
                daily.ItemsSource=series.Select((d,i)=>new{Date=ComparisonDay.Full(d.Date),A=d.Saved,B=d.Posted,Gap=d.Gap,
                    Status=d.PostedCents<0?"Shortfall":Core.Arr(balances[i]).Any(n=>Core.Num(n)<0)?"Account in shortfall":d.PostedCents<Core.Num(data["buffer"])?"Below buffer":"",
                    Closes=Core.Arr(balances[i]).Select(x=>Core.Num(x)/100m).ToArray()}).ToList();
                plot.Threshold=Core.Num(data["buffer"]);plot.SetDays(series);
            }finally{syncing=false;}
            Choose(0,true);Compare();
        }
        void Jump(string key){
            var date=Core.Dict(data["active"])[key];if(date==null){details.Text="B stays above or at the buffer throughout.";return;}
            tabs.SelectedIndex=0;Choose(series.FindIndex(x=>x.Date==(string)date),true);
        }
        void Choose(int i,bool syncRegister){
            if(data==null||i<0||i>=series.Count)return;
            syncing=true;
            try{
                plot.Select(i);daily.SelectedIndex=i;daily.ScrollIntoView(daily.SelectedItem);
                host.RevealItem(daily,i);
                var d=series[i];
                if(syncRegister){
                    var movement=movements.FirstOrDefault(m=>m.Index>=i);
                    register.SelectedItem=movement!=null&&movement.Index==i?movement:null;
                    if(movement!=null)register.ScrollIntoView(movement);
                    else if(movements.Any())register.ScrollIntoView(movements.Last());
                    if(movements.Any())host.RevealItem(register,movement==null?movements.Count-1:movements.IndexOf(movement));
                }
                var selected=register.SelectedItem as Movement;
                var due=selected!=null&&selected.Due!=d.Date?"    ·    Due "+ComparisonDay.Short(selected.Due):"";
                details.Text=ComparisonDay.Full(d.Date)+"     A   "+Core.Money(d.SavedCents)+"     B   "+Core.Money(d.PostedCents)+
                    (d.PostedCents<0?"    ·    Shortfall":d.PostedCents<plot.Threshold?"    ·    Below buffer":"")+due+
                    (selected==null?"    ·    No movements":"");
                details.Foreground=Appearance.Get(d.PostedCents<plot.Threshold?"Danger":"Ink");
            }finally{syncing=false;}
        }
        void FocusRegister(){
            tabs.SelectedIndex=0;FocusManager.SetFocusedElement(this,register);if(IsVisible)register.Focus();
        }
        void Capture(){
            if(data==null)return;
            var result=Core.Dict(Core.Call(Core.Req("cash_capture","id",AccountId,"scope",scope,"reviewed",data["rows"],"active",data["active"])));
            LoadOptions(Id(left),Id(right),Core.Num(result["id"]));tabs.SelectedIndex=2;
            status.Text="Forecast B expenditure saved.";
            DesktopChrome.Help(status,"Advance As of after entering actual transactions to review the difference.");
        }
        void Compare(){
            variance.ItemsSource=null;
            if(history.SelectedItem==null){comparison.Text="Use Save forecast to freeze B expenditure.";return;}
            try{
                var r=Core.Dict(Core.Call(Core.Req("cash_variance","id",AccountId,"snapshot",Id(history),"through",cut.Text)));
                comparison.Text="To "+ComparisonDay.Full(r["end"])+"   ·   Forecast "+Core.Money(r["planned"])+"   ·   Posted "+Core.Money(r["actual"])+"   ·   "+Core.SignedMoney(r["delta"])+
                    ((bool)r["complete"]?"   ·   Covered":"   ·   Partial");
                comparison.ToolTip=String.Join(", ",Core.Arr(r["accounts"]).Select(Convert.ToString));
                variance.ItemsSource=Core.Arr(r["rows"]).Select(Core.Arr).Select(x=>new{Category=(string)x[0],Planned=Core.Num(x[1])/100m,Actual=Core.Num(x[2])/100m,Delta=Core.Num(x[3])/100m}).ToList();
            }catch(Exception ex){comparison.Text=ex.Message;}
        }
        void ShowEditor(EntryForm form){
            Editor=form;if(IsLoaded)form.Owner=this;
            if(!App.Smoke)form.ShowDialog();
        }
        void Include(){
            var form=new EntryForm("Forecast accounts","The funding account pays the remaining household budget. Add balances to both curves. Plan margin uses the funding account and the selected budget allowances.");
            var panel=new StackPanel();var boxes=new List<CheckBox>();
            foreach(var a in cash){
                var b=new CheckBox{Tag=a.Id,Content=a.Name+(a.Id==AccountId?"   (funding)":""),IsChecked=a.Id==AccountId||extras.Contains(a.Id),IsEnabled=a.Id!=AccountId,Margin=new Thickness(6)};
                boxes.Add(b);panel.Children.Add(b);
            }
            form.Detail(new ScrollViewer{Content=panel,MaxHeight=300,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            form.Finish("_Apply",()=>()=>{extras.Clear();extras.AddRange(boxes.Where(x=>x.IsEnabled&&x.IsChecked==true).Select(x=>(long)x.Tag));Reload();});
            ShowEditor(form);
        }
        void Assumptions(bool create){
            var choice=(Option)(create?left.Items[0]:right.SelectedItem);
            var settings=Core.Dict(choice.Row["settings"]);
            var form=new EntryForm(create?"New cash scenario":"Edit cash scenario",
                "Inherits calendar budget targets, scheduled repayments and deposits for "+((Account)funding.SelectedItem).Name+". Changes apply only to this forecast scenario.");
            var name=new TextBox{Name="CashName",Text=create?"":choice.Name};
            var percent=new TextBox{Name="CashPercent",Text=settings["percent"].ToString()};
            var budget=new ComboBox{Name="AnnualBudget"};var budgets=plans.ToList();budgets.Insert(0,new Option{Name="Calendar targets"});
            Select(budget,budgets,Core.Num(settings["annual"]));
            var rule=new ComboBox{Name="SalaryRule"};
            var rules=pay.Items.Cast<Option>().Where(x=>x.Id!=0&&((string)x.Row["frequency"]).StartsWith("monthly")).ToList();
            rules.Insert(0,new Option{Name="Add on day of month"});
            Select(rule,rules,settings["replace"]!=null?Core.Num(Core.Dict(settings["replace"])["id"]):create?Id(pay):0);
            var salary=new ComboBox{Name="CashSalary"};var list=salaries.ToList();list.Insert(0,new Option{Name="Use scheduled income"});
            Select(salary,list,Core.Num(settings["salary"]));
            var payDay=new TextBox{Name="CashPayDay",Text=settings["pay_day"].ToString()};
            var peer=new ComboBox{Name="CashPeer"};
            var peers=cash.Where(x=>x.Id!=AccountId).Select(x=>new Option{Id=x.Id,Name=x.Name}).ToList();
            peers.Insert(0,new Option{Name="None"});Select(peer,peers,Core.Num(settings["peer"]));
            var transfer=new TextBox{Name="CashTransfer",Text=(string)settings["transfer"]};
            var day=new TextBox{Name="CashDay",Text=settings["transfer_day"].ToString()};
            form.Field("Scenario _name",name);form.Field("_Expense budget",budget);form.Field("_Remaining budget %",percent);
            form.Detail(new TextBlock{TextWrapping=TextWrapping.Wrap,Text="100% spreads each category’s unused amount over the rest of the month in weekly portions. Posted and scheduled amounts stay fixed."});
            if(Core.IsNZ){
                form.Detail(DesktopChrome.Section("NZ salary   ·   2027"));
                form.Field("_Pay version",salary);form.Field("Replace _income",rule);form.Field("Pay _day of month",payDay);
                Action enable=()=>{rule.IsEnabled=Id(salary)!=0;form.ShowField(payDay,rule.IsEnabled&&Id(rule)==0);};
                rule.SelectionChanged+=(s,e)=>enable();
                salary.SelectionChanged+=(s,e)=>enable();enable();
                form.Detail(new TextBlock{TextWrapping=TextWrapping.Wrap,Text=salaries.Count==0?"No saved 2027 salary versions in this file.":"Select the monthly payment to replace in 2027. Edit the net pay estimate in Year review."});
            }
            form.Detail(DesktopChrome.Section("Additional monthly transfer"));
            form.Field("Transfer _to",peer);form.Field("_Amount ("+Core.Unit+")",transfer);form.Field("Day of _month",day);
            form.Finish("_Save scenario",()=>{
                var values=new Map{{"annual",Id(budget)},{"replace",Id(salary)==0?null:((Option)rule.SelectedItem).Row},{"percent",Int32.Parse(percent.Text)},{"salary",Id(salary)},{"pay_day",Int32.Parse(payDay.Text)},{"peer",Id(peer)},{"transfer",Core.WireNumber(transfer.Text)},{"transfer_day",Int32.Parse(day.Text)}};
                var result=Core.Dict(Core.Call(Core.Req("cash_assumptions","id",AccountId,"name",name.Text,"variant",choice.Id,"revision",choice.Row["revision"],"settings",values)));
                Changed=true;
                return ()=>LoadOptions(Id(left),Core.Num(result["id"]),Id(history));
            });
            ShowEditor(form);
        }
    }
 }
}
