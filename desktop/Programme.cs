using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    Programme programme;
    void OpenProgramme(Window owner,Map scope){
        RequireAccount();
        programme=new Programme(this,owner,scope);
        if(!App.Smoke)programme.ShowDialog();
    }

    // The draft contains only Rust inputs. All balances, amounts, resolved dates,
    // occurrence identities and comparisons come from the cash forecast commands.
    sealed partial class Programme:Window {
        readonly MainWindow host;
        readonly long account;
        readonly List<Account> cash;
        readonly int[] periods={30,60,90,180,1,2,3,4,5,92};
        readonly ComboBox period=Box(93),reference=Box(181),source=Box(154),zoom=Box(92);
        readonly DateInput opening=new DateInput{Width=112},through=new DateInput{Width=112};
        readonly TextBox reserve=new TextBox{Width=84};
        readonly TextBlock title=DesktopType.Text("MWPaneTitle"),coverage=DesktopType.Text("MWHelper"),
            status=DesktopType.Text("MWHelper"),detail=DesktopType.Text("MWHelper");
        readonly TextBlock[] figures=new TextBlock[5],notes=new TextBlock[5];
        readonly Stack<Map> undo=new Stack<Map>(),redo=new Stack<Map>();
        readonly Button undoButton,redoButton,edit,remove,schedule,job,reset;
        readonly TabControl tabs=new TabControl();
        readonly ScrollBar across=new ScrollBar{Orientation=Orientation.Horizontal,Height=15,SmallChange=1};
        readonly ScrollBar down=new ScrollBar{Orientation=Orientation.Vertical,Width=15,SmallChange=1};
        readonly ProgrammePlot plot=new ProgrammePlot();
        readonly DataGrid days,entries;
        readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=10000000};
        List<Pick> options,saved,pins,salaries,pay;
        EntryForm editor;
        Map draft,data;
        string name="New programme",savedText,opened;
        long key,revision;
        bool busy,pending;
        class Pick{
            public string Kind,Name;
            public long Id;
            public Map Row;
            public override string ToString(){return Name;}
        }
        static ComboBox Box(int width){return new ComboBox{MinHeight=25,Width=width,VerticalAlignment=VerticalAlignment.Center};}
        static List<Map> Maps(object rows){return Core.Arr(rows).Select(Core.Dict).ToList();}
        static Map Scope(Map plan){return Core.Dict(plan["scope"]);}
        static List<Pick> Choices(object rows,string kind="",string prefix=""){
            return Maps(rows).Select(r=>new Pick{Id=Core.Num(r["id"]),Name=prefix+r["name"],Kind=kind,Row=r}).ToList();
        }
        static void Select(ComboBox box,List<Pick> choices,long id,string kind=""){
            box.ItemsSource=choices;
            box.SelectedItem=choices.FirstOrDefault(c=>c.Id==id&&c.Kind==kind)??choices.FirstOrDefault();
        }
        static Pick Selected(ComboBox box){return (Pick)box.SelectedItem;}
        static string Iso(DateTime date){return date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}
        static DateTime Day(object date){return DateTime.ParseExact((string)date,"yyyy-MM-dd",CultureInfo.InvariantCulture);}
        Map Copy(Map value){return Core.Dict(json.DeserializeObject(json.Serialize(value)));}
        Map Call(string command,params object[] pairs){
            var request=Core.Req("programme_"+command,pairs);request["id"]=account;
            return Core.Dict(Core.Call(request));
        }
        Button Tool(Panel panel,string text,string icon,Action action,string hint){
            var b=DesktopChrome.Tool(host.Btn(text,()=>Attempt(action)),icon,hint);panel.Children.Add(b);return b;
        }
        void Attempt(Action action){
            try{action();}catch(Exception ex){if(App.Smoke)throw;Message(ex.Message,true);}
        }
        static WrapPanel Bar(DockPanel root){
            var bar=new WrapPanel{Background=Appearance.Get("Header"),Margin=new Thickness(0,0,0,2)};
            DockAt(root,bar,Dock.Top);return bar;
        }
        static void Field(Panel bar,string label,Control box){
            var pair=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(6,3,2,3)};
            pair.Children.Add(ForSelector(label,box));pair.Children.Add(box);
            AutomationProperties.SetName(box,label.Replace("_",""));bar.Children.Add(pair);
        }
        public Programme(MainWindow main,Window owner,Map incoming){
            host=main;cash=main.accounts.Where(a=>new[]{"Everyday","Cash","Savings"}.Contains(a.Type)).ToList();
            if(cash.Count==0)throw new Exception("Create a cash account first.");
            account=incoming==null?(cash.Contains(main.Selected)?main.Selected:cash.First()).Id:Core.Num(((long[])incoming["accounts"])[0]);
            Title="Cash Flow Programme — Moneywork";DesktopType.WindowText(this);
            Width=1340;Height=880;MinWidth=740;MinHeight=420;
            if(!App.Smoke){Width=Math.Min(Width,SystemParameters.WorkArea.Width);Height=Math.Min(Height,SystemParameters.WorkArea.Height);}
            if(owner.IsLoaded)Owner=owner;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Background=Appearance.Get("Chrome");Foreground=Appearance.Get("Ink");
            var root=new DockPanel{Margin=new Thickness(8)};
            // Keep the task list, bars and balance graph on the same coordinates even
            // when a high-DPI laptop cannot contain the minimum working surface.
            var surface=new Border{Background=Background,Child=root};
            var viewport=new ScrollViewer{Content=surface,Focusable=false,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            Content=viewport;
            viewport.SizeChanged+=(s,e)=>{
                double w=e.NewSize.Width,h=e.NewSize.Height;
                bool narrow=w<970,shortView=h<650;
                if(narrow&&h-SystemParameters.HorizontalScrollBarHeight<650)shortView=true;
                if(shortView&&w-SystemParameters.VerticalScrollBarWidth<970)narrow=true;
                surface.Width=Math.Max(970,w-(shortView?SystemParameters.VerticalScrollBarWidth:0));
                surface.Height=Math.Max(650,h-(narrow?SystemParameters.HorizontalScrollBarHeight:0));
            };
            var heading=new DockPanel{Height=35,Background=Appearance.Get("LedgerBand")};
            title.Margin=new Thickness(10,0,4,0);coverage.Margin=new Thickness(8,0,12,0);
            coverage.VerticalAlignment=title.VerticalAlignment=VerticalAlignment.Center;
            title.TextTrimming=TextTrimming.CharacterEllipsis;
            coverage.Foreground=title.Foreground=Appearance.Get("LedgerBandInk");
            DockAt(heading,coverage,Dock.Right);heading.Children.Add(title);DockAt(root,heading,Dock.Top);
            var file=Bar(root);
            Tool(file,"_Open…",DesktopChrome.Open,Open,"Open an account programme or start a blank one");
            Tool(file,"_Save","\uE74E",()=>Save(false,false),"Save programme only (Ctrl+S)");
            Tool(file,"Save as…","\uE792",()=>Save(true,false),"Save a separate alternative");
            Tool(file,"_Pin baseline","\uE718",()=>Save(true,true),"Freeze daily closes and activity bars for comparison");
            file.Children.Add(DesktopChrome.Divider());
            Field(file,"A   _Reference",reference);Field(file,"B   _Cash source",source);
            var help=new Menu{Background=Brushes.Transparent,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,0,0)};
            file.Children.Add(help);main.InstallProgrammeHelp(help,this,CurrentTopic);
            reference.ToolTip="A is the comparison. Choose a live forecast, a saved plan or a frozen pin for the same dates and accounts.";
            source.ToolTip="B starts with this cash forecast, then applies your programme activities, bill moves and employment changes.";
            period.ToolTip="Changes the forecast end. Use Zoom to change only the visible dates.";
            var settings=Bar(root);
            Tool(settings,"Accounts…",DesktopChrome.Filter,Accounts,"Choose cash accounts and working-day convention");
            Field(settings,"_Opening at",opening);Field(settings,"_Period",period);
            Field(settings,"_Actuals to",through);Field(settings,"_Reserve",reserve);
            var refresh=Tool(settings,"Refresh",DesktopChrome.Refresh,ApplySettings,"Apply dates and reserve, then refresh from the ledger (F5)");
            AutomationProperties.SetName(refresh,"Refresh forecast");
            settings.SizeChanged+=(s,e)=>{
                bool compact=e.NewSize.Width<1010;
                refresh.Content=compact?"":"Refresh";
                refresh.MinWidth=compact?29:0;
            };
            job=Tool(settings,"Employment…","\uE821",Employment,"Try an existing salary version or change its start and uplift");
            if(!Core.IsNZ)job.Visibility=Visibility.Collapsed;
            reset=Tool(settings,"Clear moves",DesktopChrome.Reset,ClearMoves,"Undo every draft bill timing override");
            period.ItemsSource=periods.Select(x=>x>5?x+" days":x==1?"1 year":x+" years").ToList();
            reserve.ToolTip="Minimum combined closing cash for every forecast day, in "+Core.Unit+".";
            through.ToolTip="Use posted cash through this day. Later dates include the remaining forecast.";
            opening.ToolTip="Closing balance on this day. The first displayed day is the next day.";
            var metrics=new Grid{Margin=new Thickness(0,1,0,4),Background=Appearance.Get("Paper")};
            int n=0;
            foreach(var text in new[]{"Opening balance","Lowest forecast close","Below reserve","Closing balance","Change from A"}){
                metrics.ColumnDefinitions.Add(new ColumnDefinition());
                var col=new StackPanel{Margin=new Thickness(11,5,5,6)};
                col.Children.Add(DesktopType.Text("MWHelper",text));
                col.Children.Add(figures[n]=DesktopType.Text("MWFigure"));
                col.Children.Add(notes[n]=DesktopType.Text("MWHelper"));
                notes[n].TextTrimming=TextTrimming.CharacterEllipsis;
                var frame=new Border{BorderBrush=Appearance.Get("Line"),BorderThickness=new Thickness(0,0,1,0),Child=col};
                Grid.SetColumn(frame,n++);metrics.Children.Add(frame);
            }
            DockAt(root,metrics,Dock.Top);
            var footer=new DockPanel();DockAt(footer,host.Btn("Close",Close),Dock.Right);
            status.VerticalAlignment=VerticalAlignment.Center;status.Margin=new Thickness(5,0,4,0);
            status.TextTrimming=TextTrimming.CharacterEllipsis;footer.Children.Add(status);DockAt(root,footer,Dock.Bottom);
            root.Children.Add(tabs);
            var sheet=new DockPanel();
            var tools=Bar(sheet);
            Tool(tools,"Project _wizard…",DesktopChrome.Calendar,()=>Activity(null,true),"Check the cost, payments and earliest affordable start before adding a project");
            Tool(tools,"_Add activity…",DesktopChrome.Add,()=>Activity(null),"New project, milestone, income or expense (Insert)");
            edit=Tool(tools,"_Edit…",DesktopChrome.Edit,Edit,"Edit selected item (Enter)");
            remove=Tool(tools,"Remove","\uE74D",Remove,"Remove selected draft activity (Delete)");
            tools.Children.Add(DesktopChrome.Divider());
            undoButton=Tool(tools,"Undo","\uE7A7",()=>History(false),"Undo last draft edit (Ctrl+Z)");
            redoButton=Tool(tools,"Redo","\uE7A6",()=>History(true),"Redo (Ctrl+Y)");
            tools.Children.Add(DesktopChrome.Divider());
            schedule=Tool(tools,"Find earliest start…",DesktopChrome.Calendar,Solve,"Test every start and check the entire forecast");
            tools.Children.Add(DesktopChrome.Divider());
            zoom.ItemsSource=new[]{"Fit period","90 days","30 days","14 days"};zoom.SelectedIndex=0;
            Field(tools,"_Zoom",zoom);
            Tool(tools,"First breach",DesktopChrome.Forward,()=>Jump("first"),"Go to first close below the reserve");
            var lowButton=Tool(tools,"Low",DesktopChrome.Chart,()=>Jump("when"),"Go to the lowest future close");
            tools.SizeChanged+=(s,e)=>{
                bool compact=e.NewSize.Width<1050;
                undoButton.Content=compact?"":"Undo";redoButton.Content=compact?"":"Redo";
                lowButton.Content=compact?"":"Low";
            };
            AutomationProperties.SetName(undoButton,"Undo");AutomationProperties.SetName(redoButton,"Redo");
            AutomationProperties.SetName(lowButton,"Lowest forecast close");
            var foot=new DockPanel{Height=25,Background=Appearance.Get("Header")};
            detail.Margin=new Thickness(7,0,7,0);detail.TextTrimming=TextTrimming.CharacterEllipsis;detail.VerticalAlignment=VerticalAlignment.Center;
            foot.Children.Add(detail);DockAt(sheet,foot,Dock.Bottom);
            DockAt(sheet,across,Dock.Bottom);DockAt(sheet,down,Dock.Right);sheet.Children.Add(plot);
            days=main.ComparisonGrid("ProgrammeDays","Daily closes, actuals and reserve variance");
            entries=main.ComparisonGrid("ProgrammeEntries","Forecast cash movements and posted transactions");
            Columns(days,"Date","Date",126,"A   Reference","Reference",-151,"Actual","Actual",-143,
                "B   Programme","Close",-157,"B less A","Delta",-128,"Above reserve","Margin",-143,"Status","Status",0);
            Columns(entries,"Date","Date",118,"Account","Account",125,"Source","Kind",116,"Description","Name",0,
                "Category","Category",174,"Amount","Amount",-118,"Balance","Balance",-122,"Total","Total",-130);
            tabs.Items.Add(new TabItem{Header="_Programme",Content=sheet});
            tabs.Items.Add(new TabItem{Header="Cash _movements",Content=entries});
            tabs.Items.Add(new TabItem{Header="_Daily balances",Content=days});
            tabs.SelectionChanged+=(s,e)=>{if(!busy&&e.OriginalSource==tabs)SelectDay();};
            main.OpenRowOnActivate(entries,BackToChart);main.OpenRowOnActivate(days,BackToChart);
            InstallDayMenu(days);InstallDayMenu(entries);
            across.ValueChanged+=(s,e)=>{if(!busy)plot.Pan((int)Math.Round(across.Value));};
            down.ValueChanged+=(s,e)=>{if(!busy)plot.Scroll((int)Math.Round(down.Value));};
            zoom.SelectionChanged+=(s,e)=>plot.Zoom(new[]{0,90,30,14}[zoom.SelectedIndex]);
            plot.RangeChanged=SyncScroll;plot.Changed=Selection;plot.Edit=()=>Attempt(Edit);
            plot.ChangeZoom=step=>zoom.SelectedIndex=Math.Max(0,Math.Min(3,zoom.SelectedIndex+step));
            plot.Drag=OnDrag;plot.Inspect=()=>{tabs.SelectedIndex=1;SelectDay();};
            plot.ContextMenu=new ContextMenu();
            plot.ContextMenuOpening+=(s,e)=>PopulateMenu();
            foreach(var t in new TextBox[]{opening,through,reserve}){
                t.TextChanged+=(s,e)=>{if(!busy){pending=true;Message("Press Enter or F5 to apply, or Esc to revert. The chart shows the last calculation.",true);}};
                t.PreviewKeyDown+=(s,e)=>{
                    if(e.Key==Key.Enter){e.Handled=true;Attempt(ApplySettings);}
                    else if(e.Key==Key.Escape&&pending){e.Handled=true;History(false);}
                };
            }
            foreach(var b in new[]{period,source,reference})
                b.SelectionChanged+=(s,e)=>{if(!busy)Attempt(ApplySettings);};
            PreviewKeyDown+=Shortcut;
            Closing+=(s,e)=>{if(!ConfirmDiscard())e.Cancel=true;};
            Options();
            var scope=incoming==null?new Map{{"cut",String.CompareOrdinal(main.asOf.Text,opened)<0?opened:main.asOf.Text},{"period",90},{"work",0},{"pay",0},{"left",0},
                {"right",main.Selected!=null&&main.Selected.Id==account&&main.CurrentVariant!=null?main.CurrentVariant.Id:0},
                {"buffer",main.cashBuffer.Text},{"accounts",new[]{account}}}:Copy(incoming);
            Begin(Blank(scope),0,0,"New programme");
            FocusManager.SetFocusedElement(this,plot);
        }
        GuideTopic CurrentTopic(){
            if(tabs.SelectedIndex!=0)return GuideTopic.Daily;
            if(reference.IsKeyboardFocusWithin||source.IsKeyboardFocusWithin)return GuideTopic.Compare;
            if(through.IsKeyboardFocusWithin)return GuideTopic.Actuals;
            if(opening.IsKeyboardFocusWithin||period.IsKeyboardFocusWithin||reserve.IsKeyboardFocusWithin)return GuideTopic.Scope;
            if(job.IsKeyboardFocusWithin)return GuideTopic.Pay;
            if(schedule.IsKeyboardFocusWithin)return GuideTopic.Solve;
            return Core.Arr(draft["items"]).Length==0?GuideTopic.Start:GuideTopic.Chart;
        }
        void Columns(DataGrid grid,params object[] list){
            for(int i=0;i<list.Length;i+=3){
                int width=(int)list[i+2];
                host.AddColumn(grid,(string)list[i],(string)list[i+1],width==0?new DataGridLength(1,DataGridLengthUnitType.Star):new DataGridLength(Math.Abs(width)),width<0);
                grid.Columns.Last().MinWidth=width==0?140:Math.Abs(width);
            }
        }
        Map Blank(Map scope){
            return Copy(new Map{{"scope",scope},{"through",scope["cut"]},{"items",new object[0]},{"shifts",new object[0]},
                {"pin",0},{"compare",0},{"employment",null}});
        }
        void Options(){
            var cashInfo=Core.Dict(Core.Call(Core.Req("cash_options","id",account)));
            options=Choices(cashInfo["options"]);pay=Choices(cashInfo["pay"]).Where(p=>p.Row["frequency"].ToString().StartsWith("monthly")).ToList();
            var info=Call("options");
            opened=(string)info["opened"];
            saved=Choices(info["saved"],"compare","Plan · ");pins=Choices(info["pins"],"pin","Pinned · ");salaries=Choices(info["salaries"]);
        }
        bool Dirty{get{return pending||json.Serialize(draft)!=savedText;}}
        bool ConfirmDiscard(){
            return App.Smoke||!Dirty||MessageBox.Show(this,"Discard unsaved programme edits?","Cash Flow Programme",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        void Begin(Map plan,long id,long version,string text){
            var result=Call("preview","plan",plan);
            key=id;revision=version;name=text;savedText=json.Serialize(plan);undo.Clear();redo.Clear();
            plot.Reset();Bind(plan,result);tabs.SelectedIndex=0;
        }
        void ReadSettings(bool keepEdits=false){
            busy=true;
            try{
                var scope=Scope(draft);
                if(!keepEdits){
                    opening.Text=(string)scope["cut"];through.Text=(string)draft["through"];reserve.Text=(string)scope["buffer"];
                    pending=false;
                }
                period.SelectedIndex=Array.IndexOf(periods,(int)Core.Num(scope["period"]));
                Select(source,options,Core.Num(scope["right"]));
                string which=Core.Num(draft["pin"])!=0?"pin":Core.Num(draft["compare"])!=0?"compare":"";
                Select(reference,options.Concat(pins).Concat(saved).ToList(),Core.Num(which==""?scope["left"]:draft[which]),which);
            }finally{busy=false;}
        }
        void ApplySettings(){
            var next=Copy(draft);var scope=Scope(next);
            var a=Selected(reference);
            scope["left"]=a.Kind==""?a.Id:0;scope["right"]=Selected(source).Id;
            next["pin"]=a.Kind=="pin"?a.Id:0;next["compare"]=a.Kind=="compare"?a.Id:0;
            scope["period"]=periods[period.SelectedIndex];scope["buffer"]=reserve.Text.Trim();
            try{
                string start=InputDate(opening),actual=InputDate(through);
                InputAmount(reserve,true);
                next["through"]=actual==(string)scope["cut"]?start:actual;scope["cut"]=start;
                Change(next);
            }catch{ReadSettings(pending);throw;}
        }
        void EnsureApplied(){if(pending)ApplySettings();}
        void Change(Map next){
            var result=Call("preview","plan",next);
            if(json.Serialize(next)!=json.Serialize(draft)){undo.Push(draft);redo.Clear();}
            Bind(next,result);
        }
        void History(bool forward){
            if(pending){ReadSettings();Message("Pending inputs reverted.");return;}
            var from=forward?redo:undo;
            if(from.Count==0)return;
            var result=Call("preview","plan",from.Peek());
            (forward?undo:redo).Push(draft);Bind(from.Pop(),result);
        }
        void Message(string text,bool warning=false,bool forGrid=false){
            if(!forGrid)chartStatus=null;
            status.Text=text;status.ToolTip=text;status.Foreground=Appearance.Get(warning?"Danger":"Muted");
        }
        void Metric(int i,string amount,string note,string colour="Ink"){
            figures[i].Text=amount;figures[i].Foreground=Appearance.Get(colour);
            notes[i].Text=note;notes[i].ToolTip=note;
        }
        void Bind(Map plan,Map result){
            draft=plan;data=result;ReadSettings();busy=true;
            try{
                var rows=Core.Arr(result["days"]).Select(Core.Arr).ToArray();
                var list=Maps(result["coverage"]);var low=Core.Arr(result["future_low"]);
                var names=list.ToDictionary(r=>Core.Num(r["account"]),r=>(string)r["name"]);
                var last=list.Select(r=>r["through"] as string??"").OrderBy(s=>s).First();
                title.Text="Cash Flow Programme     /     "+name+(Dirty?"  *":"")+"      ·      "+ComparisonDay.Full(rows[0][0])+"  –  "+ComparisonDay.Full(rows.Last()[0]);
                coverage.Text=(last==""?"No closed statement":"Reconciled to "+ComparisonDay.Full(last))+
                    (String.CompareOrdinal(last,(string)plan["through"])<0?"    ·    Partial coverage":"")+"      ·      "+Core.Unit;
                coverage.ToolTip=String.Join("\n",list.Select(r=>r["name"]+"    "+(r["through"]??"Unreconciled")));
                var summary=Core.Dict(result["summary"]);
                Metric(0,Core.Money(summary["opening"]),names[account]+(list.Count>1?" + "+(list.Count-1):""));
                Metric(1,Core.Money(low[0]),ComparisonDay.Full(low[1]),Core.Num(low[0])<Core.Num(result["reserve"])?"Danger":"Ink");
                Metric(2,summary["below"]+(Core.Num(summary["below"])==1?" day":" days"),summary["first"]==null?"":"First on "+ComparisonDay.Full(summary["first"]),summary["first"]==null?"ResultGain":"Danger");
                Metric(3,Core.Money(summary["close"]),"A   "+Core.Money(rows.Last()[1]));
                Metric(4,Core.SignedMoney(rows.Last()[4]),"At "+ComparisonDay.Full(rows.Last()[0]),Appearance.ResultTone(rows.Last()[4]));
                days.ItemsSource=rows.Select(r=>new {Date=ComparisonDay.Full(r[0]),Reference=MoneyCell(r[1]),Actual=MoneyCell(r[3]),
                    Close=MoneyCell(r[2]),Delta=MoneyCell(r[4]),Margin=MoneyCell(r[5]),
                    Status=Core.Num(r[2])<0?"Shortfall":Core.Num(r[5])<0?"Below reserve":r[3]!=null?"Posted":"Forecast"}).ToList();
                entries.ItemsSource=Core.Arr(result["rows"]).Select(Core.Arr).Select(r=>new {Date=ComparisonDay.Full(r[0]),Account=names[Core.Num(r[1])],
                    Kind=r[2],Name=r[3],Category=r[4],Amount=MoneyCell(r[5]),Balance=MoneyCell(r[6]),Total=MoneyCell(r[7])}).ToList();
                reset.Visibility=Core.Arr(plan["shifts"]).Length>0?Visibility.Visible:Visibility.Collapsed;
                DesktopChrome.Active(job,plan["employment"]!=null);
                undoButton.IsEnabled=undo.Count>0;redoButton.IsEnabled=redo.Count>0;
                plot.Bind(plan,result,rows);
                var stale=Core.Num(result["stale"]);
                if(stale>0)Message(stale+" bill move(s) no longer apply. Review the posted payments and clear moves.",true);
                else if(summary["account_low"]!=null&&list.Count>1){
                    var negative=Core.Arr(summary["account_low"]);
                    Message(names[Core.Num(negative[0])]+" reaches "+Core.Money(negative[1])+" on "+ComparisonDay.Full(negative[2])+". Reserve uses combined cash.",true);
                }else if(summary.ContainsKey("income")&&IncomeNote(Core.Dict(summary["income"]))!="")
                    Message(IncomeNote(Core.Dict(summary["income"]))+"  ·  "+names[account]+"  ·  Bills and allowances included");
                else if(Core.Arr(plan["items"]).Length==0)Message("Open a plan or use Project wizard. Bills and allowances included.");
                else{
                    Message("F1  ·  Programme help");
                    status.ToolTip="Drag to move or resize. Double-click to edit. Right-click for more actions. Ctrl+wheel to zoom.";
                }
            }finally{busy=false;}
            Selection();SyncScroll();SelectDay();
        }
        static decimal? MoneyCell(object cents){return cents==null?(decimal?)null:Core.Num(cents)/100m;}
        void SyncScroll(){
            bool previous=busy;busy=true;
            try{
                down.Maximum=plot.MaxRow;down.Value=plot.TopRow;down.ViewportSize=plot.Capacity;
                down.IsEnabled=down.Maximum>0;
                across.Maximum=plot.MaxDay;across.Value=plot.Offset;across.ViewportSize=plot.VisibleDays;
                across.Visibility=plot.MaxDay>0?Visibility.Visible:Visibility.Collapsed;
            }finally{busy=previous;}
        }
        void Selection(){
            if(data==null)return;
            detail.Text=plot.Description;detail.ToolTip=detail.Text;
            edit.IsEnabled=plot.Activity!=null||plot.Occurrence!=null;
            remove.IsEnabled=plot.Activity!=null;
            string reason=plot.Activity==null||(string)plot.Activity["kind"]!="Project"?"Select a project or use Project wizard.":
                (bool)plot.Activity["excluded"]?"Right-click the project and choose Include in programme.":
                (bool)plot.Activity["fixed"]?"Right-click the project and choose Unlock start.":
                String.CompareOrdinal((string)plot.Current.Span["start"],(string)draft["through"])<=0?"Choose a project starting after Actuals to.":
                Core.Num(data["stale"])>0?"Review inactive payments and use Clear moves first.":null;
            if(schedule.IsEnabled!=(reason==null)||!Equals(schedule.Tag,reason)){
                schedule.Tag=reason;schedule.IsEnabled=reason==null;
                schedule.ToolTip=reason??"Check every future close and suggest the earliest affordable date.";
                AutomationProperties.SetHelpText(schedule,(string)schedule.ToolTip);
            }
        }
        string chartStatus;
        bool chartWarning;
        void SelectDay(){
            if(data==null)return;
            if(tabs.SelectedIndex==0){
                if(chartStatus!=null){Message(chartStatus,chartWarning);chartStatus=null;}
                return;
            }
            if(chartStatus==null){chartStatus=status.Text;chartWarning=status.Foreground==Appearance.Get("Danger");}
            if(tabs.SelectedIndex==2){days.SelectedIndex=plot.Index;host.RevealItem(days,days.SelectedIndex);}
            else{
                var list=Core.Arr(data["rows"]).Select(Core.Arr).ToList();
                if(list.Count==0){Message("No cash movements in this period. See Daily balances for closing cash.",false,true);return;}
                int pos=list.FindIndex(r=>String.CompareOrdinal((string)r[0],plot.Date)>=0);
                entries.SelectedIndex=pos<0?list.Count-1:pos;host.RevealItem(entries,entries.SelectedIndex);
                var selected=list[entries.SelectedIndex][0];
                if(!Equals(selected,plot.Date)){
                    Message("No movements on "+ComparisonDay.Full(plot.Date)+". Showing the "+(pos<0?"last":"next")+" movement on "+ComparisonDay.Full(selected)+".",false,true);
                    return;
                }
            }
            Message("Double-click or press Enter to return to this date. Right-click a row to switch views.",false,true);
        }
        void SelectGridDate(){
            if(tabs.SelectedIndex==2&&days.SelectedIndex>=0)plot.Choose(days.SelectedIndex);
            if(tabs.SelectedIndex==1&&entries.SelectedIndex>=0)plot.Go(Core.Arr(Core.Arr(data["rows"])[entries.SelectedIndex])[0]);
        }
        void BackToChart(){
            SelectGridDate();
            tabs.SelectedIndex=0;plot.Focus();
        }
        void Jump(string what){
            object day=what=="first"?Core.Dict(data["summary"])["first"]:Core.Arr(data["future_low"])[1];
            if(day==null){Message("No daily close falls below the reserve.");return;}
            plot.Go(day);plot.Focus();
        }
        void Shortcut(object sender,KeyEventArgs e){
            bool ctrl=Keyboard.Modifiers==ModifierKeys.Control;
            if(e.Key==Key.F5)Attempt(ApplySettings);
            else if(ctrl&&e.Key==Key.S)Attempt(()=>Save(false,false));
            else if(e.OriginalSource is TextBox||tabs.SelectedIndex!=0)return;
            else if(ctrl&&(e.Key==Key.Z||e.Key==Key.Y))Attempt(()=>History(e.Key==Key.Y));
            else if(e.Key==Key.Insert)Attempt(()=>Activity(null));
            else if(e.Key==Key.Delete&&remove.IsEnabled)Attempt(Remove);
            else return;
            e.Handled=true;
        }
    }
 }
}
