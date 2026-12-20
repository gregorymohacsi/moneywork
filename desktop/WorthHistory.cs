using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    public sealed class WorthSettings {
        public string Title="Net worth over time";
        public string From,Through,Interval="Monthly",View="Line",Series="Net worth",Group="Accounts";
        public bool Grid=true;
        public long[] Accounts;
        public WorthSettings Copy(){return (WorthSettings)MemberwiseClone();}
    }
    sealed class WorthItem {
        public long Id;
        public string Name,Type,Source;
        public decimal? Value;
        public string GroupBy(string group){
            if(group=="Account types")return Type;
            if(group=="Assets and debts")return Value==null?"Missing valuation":Value<0?"Debts":"Assets";
            return Name;
        }
    }
    sealed class WorthPoint {
        public string Date{get;set;}
        public decimal? Net{get;set;}
        public decimal? Assets{get;set;}
        public decimal? Debts{get;set;}
        public decimal? Change{get;set;}
        public string Status{get;set;}
        public List<WorthItem> Items=new List<WorthItem>();
        public WorthPoint Prior;
        public decimal? Measure(string series){return series=="Assets"?Assets:series=="Debts"?Debts:Net;}
        public static WorthPoint Read(object input,WorthPoint prior){
            var raw=Core.Dict(input);
            var p=new WorthPoint{Date=(string)raw["through"],Net=ReportMoney(raw["total"]),Prior=prior};
            var flags=new HashSet<string>();
            foreach(var r in Core.Arr(raw["rows"]).Select(Core.Dict)){
                var source=Core.Dict(r["evidence"]);
                var status=(string)source["status"];
                string label=SourceLabel(source);
                switch(status){
                    case "no_dated_activity":flags.Add("Opening only");break;
                    case "stale":flags.Add("Stale");break;
                    case "carried":flags.Add("Carried");break;
                    case "check":flags.Add("Check value");label+=" (check)";break;
                    case "partial_coverage":flags.Add("Partial coverage");break;
                }
                if(source.ContainsKey("mismatch")&&Equals(source["mismatch"],true)){flags.Add("Bank mismatch");label+=" (bank mismatch)";}
                p.Items.Add(new WorthItem{Id=Core.Num(r["id"]),Name=(string)r["name"],Type=(string)r["kind"],Value=ReportMoney(r["value"]),Source=label});
            }
            if(p.Items.Count==0)p.Status="No accounts open";
            else if(p.Net==null)p.Status="Missing valuation";
            else p.Status=flags.Count==0?"Dated balances":String.Join(" · ",flags);
            if(Core.Num(raw["transit"])!=0)p.Items.Add(new WorthItem{Name="Transfers in transit",Type="In transit",Value=ReportMoney(raw["transit"]),Source="Linked transfer adjustment"});
            if(p.Net.HasValue){
                p.Assets=p.Items.Sum(i=>Math.Max(0m,i.Value.Value));
                p.Debts=p.Items.Sum(i=>Math.Max(0m,-i.Value.Value));
                if(prior!=null)p.Change=p.Net-prior.Net;
            }
            return p;
        }
    }
    sealed class WorthDetail {
        public string Name{get;set;} public string Kind{get;set;} public string Basis{get;set;}
        public decimal? Before{get;set;} public decimal? Close{get;set;}
        public decimal? Change{get{return Close-Before;}}
    }
    static List<WorthDetail> WorthBreakdown(WorthPoint p,string group){
        // Group each side separately so an overdrawn account can cross zero.
        Func<WorthPoint,ILookup<string,WorthItem>> index=point=>point.Items.ToLookup(
            i=>group=="Accounts"?i.Id.ToString():i.GroupBy(group));
        var now=index(p);var prior=index(p.Prior);
        Func<IEnumerable<WorthItem>,decimal?> sum=items=>items.Any(i=>!i.Value.HasValue)?null:items.Sum(i=>i.Value);
        var rows=new List<WorthDetail>();
        foreach(string key in now.Select(g=>g.Key).Union(prior.Select(g=>g.Key))){
            var item=now[key].FirstOrDefault()??prior[key].First();
            bool individual=group=="Accounts";
            rows.Add(new WorthDetail{
                Name=individual?item.Name:key,Kind=individual?item.Type:now[key].Count()+" items",
                Before=p.Prior.Items.Count==0||group=="Assets and debts"&&p.Prior.Net==null?null:sum(prior[key]),
                Close=group=="Assets and debts"&&p.Net==null?null:sum(now[key]),
                Basis=individual?(!now.Contains(key)?"No longer in transit":item.Source):
                   String.Join(" · ",now[key].Where(i=>!i.Value.HasValue).Select(i=>i.Name))
            });
        }
        return rows.OrderByDescending(r=>Math.Abs(r.Change??0m)).ThenBy(r=>r.Name).ToList();
    }

    static readonly string[] WorthIntervals={"Weekly","Monthly","Quarterly","Yearly"};
    static readonly string[] WorthViews={"Line","Bars","Table"};
    static readonly string[] WorthMeasures={"Net worth","Assets","Debts"};
    static readonly string[] WorthGroups={"Accounts","Account types","Assets and debts"};
    WorthSettings worthOptions;
    List<WorthPoint> worthPoints=new List<WorthPoint>();
    WorthPoint worthSelected;
    DataGrid worthTable,worthDetail;
    Canvas worthPlot;
    TextBlock worthScope,worthCaption,worthNotice;
    readonly TextBlock[] worthNumbers=new TextBlock[4],worthLabels=new TextBlock[4];
    ComboBox worthView,worthMeasure,worthInterval,worthGroup,worthRange;
    Button worthAccounts,worthSwitch;
    bool periodDetails;
    Button worthPrevious,worthNext;
    bool bindingWorth;
    WorthSettings DefaultWorth(string through=null){
        var end=through==null?(demo?BudgetDate(asOf.Text):AkahuReader.Today):BudgetDate(through);
        var start=new DateTime(end.Year,end.Month,1).AddMonths(-11);
        if(demo&&through==null&&end.Year==2027&&end.Month<=2)
            return new WorthSettings{From="2027-01-01",Through=Iso(end),Interval="Weekly"};
        return new WorthSettings{From=Iso(start),Through=Iso(end)};
    }
    void ResetWorthHistory(){
        worthOptions=null;worthSelected=null;worthPoints.Clear();
        worthTable.ItemsSource=null;worthDetail.ItemsSource=null;worthPlot.Children.Clear();
        ClearWorthComparison();
        ShowPeriodDetails(false);expandAssets=true;expandDebts=true;
        worthScope.Text=worthCaption.Text=worthNotice.Text="";
        foreach(var t in worthNumbers.Concat(worthLabels))t.Text="";
    }
    void OpenWorthHistory(string through=null){
        RequireAccount();
        InitialiseReportFile();
        if(through!=null){
            if(worthOptions==null)expandAssets=expandDebts=accounts.Count<=12;
            worthOptions=DefaultWorth(through);
        }
        OpenReportSection(4);
    }
    ComboBox WorthChoice(Panel bar,string name,string[] items,int width,Action<string> onChange){
        var box=Choice("Worth"+name.Replace(" ",""),items,items[0]);box.Width=width;box.Margin=new Thickness(3);
        AutomationProperties.SetName(box,name);bar.Children.Add(box);
        box.SelectionChanged+=(s,e)=>{
            if(bindingWorth||worthOptions==null||box.SelectedItem==null)return;
            Safe(()=>{try{onChange((string)box.SelectedItem);}finally{SyncWorthControls();}});
        };
        return box;
    }
    DataGrid WorthGrid(string name){
        var grid=GridBase();grid.Name=name;grid.AutoGenerateColumns=false;
        grid.HeadersVisibility=DataGridHeadersVisibility.Column;ApplyLedgerSurface(grid);return grid;
    }
    UIElement WorthHistorySection(){
        var root=new DockPanel{Margin=new Thickness(16,6,16,6)};
        Action<UIElement> top=el=>{DockPanel.SetDock(el,Dock.Top);root.Children.Add(el);};
        var bar=new WrapPanel();
        top(new Border{Child=bar,Background=Appearance.Get("Stripe"),CornerRadius=new CornerRadius(6),Padding=new Thickness(4,3,4,3)});
        worthRange=WorthChoice(bar,"Date range",WorthRanges,131,SetWorthRange);
        worthAccounts=Btn("All accounts",ChooseWorthAccounts);
        worthAccounts.ToolTip="Choose which accounts to include";bar.Children.Add(worthAccounts);
        bar.Children.Add(DesktopChrome.Divider());
        worthInterval=WorthChoice(bar,"Interval",WorthIntervals,102,x=>{var a=worthOptions.Copy();a.Interval=x;ApplyWorth(a);});
        worthMeasure=WorthChoice(bar,"Measure",WorthMeasures,105,x=>{worthOptions.Series=x;DrawWorth();});
        worthView=WorthChoice(bar,"Chart",WorthViews,77,x=>{worthOptions.View=x;DrawWorth();});
        bar.Children.Add(DesktopChrome.Tool(Btn("_Customise",WorthCustomise),DesktopChrome.Filter));
        bar.Children.Add(DesktopChrome.Tool(Btn("Reset",()=>ApplyWorth(DefaultWorth())),DesktopChrome.Reset));
        worthActions.Children.Add(DesktopChrome.Tool(Btn("Favourites",WorthFavourites),"\uE734"));
        worthActions.Children.Add(DesktopChrome.Tool(Btn("Export CSV",ExportWorth),"\uE896"));
        worthActions.Children.Add(DesktopChrome.Tool(Btn("Print",PrintWorth),"\uE749","Print the period table and selected breakdown"));
        worthActions.Children.Add(DesktopChrome.Divider());
        worthScope=Label("");worthScope.TextWrapping=TextWrapping.Wrap;top(worthScope);
        var numbers=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Margin=new Thickness(0,2,0,6)};top(numbers);
        for(int i=0;i<4;i++){
            var cell=new StackPanel{Margin=new Thickness(8,0,0,0)};
            worthLabels[i]=DesktopType.Text("MWHelper","");cell.Children.Add(worthLabels[i]);
            worthNumbers[i]=DesktopType.Text("MWTitle","");cell.Children.Add(worthNumbers[i]);
            numbers.Children.Add(new Border{Child=cell,BorderThickness=new Thickness(i==0?0:1,0,0,0),BorderBrush=Appearance.Get("Line")});
        }
        var layout=new Grid();root.Children.Add(layout);
        layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(0.70,GridUnitType.Star),MinHeight=108});
        layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(5)});
        layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star),MinHeight=118});
        worthPlot=new Canvas{Background=Appearance.Get("Paper"),Focusable=true,ClipToBounds=true};
        layout.Children.Add(worthPlot);worthPlot.SizeChanged+=(s,e)=>DrawWorth();
        worthPlot.KeyDown+=(s,e)=>{
            int i=worthPoints.IndexOf(worthSelected);
            switch(e.Key){
                case Key.Left:i--;break;case Key.Right:i++;break;
                case Key.Home:i=0;break;case Key.End:i=worthPoints.Count-1;break;
                default:return;
            }
            e.Handled=true;ChooseWorth(i);
        };
        worthTable=WorthGrid("WorthPeriods");layout.Children.Add(worthTable);
        AddColumn(worthTable,"Through","Date",110,false);
        foreach(string field in new[]{"Assets","Debts","Net","Change"})AddColumn(worthTable,field=="Net"?"Net worth":field=="Change"?"Net change":field,field,130,true);
        AddColumn(worthTable,"Evidence","Status",185,false);FillLedgerColumn(worthTable,5,185);
        worthTable.CanUserSortColumns=false;
        worthTable.SelectionChanged+=(s,e)=>{if(!bindingWorth&&worthTable.SelectedIndex>=0)ChooseWorth(worthTable.SelectedIndex);};
        var splitter=new GridSplitter{Height=5,Background=Appearance.Get("Stripe"),HorizontalAlignment=HorizontalAlignment.Stretch,ResizeDirection=GridResizeDirection.Rows};
        Grid.SetRow(splitter,1);layout.Children.Add(splitter);
        var lower=new DockPanel();Grid.SetRow(lower,2);layout.Children.Add(lower);
        var tools=DesktopChrome.Bar();tools.Background=Appearance.Get("Paper");DockPanel.SetDock(tools,Dock.Top);lower.Children.Add(tools);
        worthSwitch=DesktopChrome.Tool(Btn("Period details",()=>ShowPeriodDetails(!periodDetails)),"\uE8FD");
        worthSwitch.Foreground=Appearance.Get("Accent");worthSwitch.FontWeight=FontWeights.SemiBold;
        tools.Children.Add(worthSwitch);
        worthPrevious=DesktopChrome.Tool(Btn("Earlier",()=>ChooseWorth(worthPoints.IndexOf(worthSelected)-1)),DesktopChrome.Back);
        worthNext=DesktopChrome.Tool(Btn("Later",()=>ChooseWorth(worthPoints.IndexOf(worthSelected)+1)),DesktopChrome.Forward);
        tools.Children.Add(worthPrevious);tools.Children.Add(worthNext);
        worthGroup=WorthChoice(tools,"Breakdown",WorthGroups,155,x=>{worthOptions.Group=x;ChooseWorth(worthPoints.IndexOf(worthSelected));});
        var balances=DesktopChrome.Tool(Btn("All balances",()=>{if(worthSelected!=null){reportThrough=worthSelected.Date;OpenBalanceReport();}}),DesktopChrome.Open,"Open all household balances on the selected date");
        DockPanel.SetDock(balances,Dock.Right);tools.Children.Add(balances);
        worthCaption=Label("");worthCaption.TextTrimming=TextTrimming.CharacterEllipsis;tools.Children.Add(worthCaption);
        worthNotice=Label("");worthNotice.TextWrapping=TextWrapping.Wrap;DockPanel.SetDock(worthNotice,Dock.Bottom);lower.Children.Add(worthNotice);
        var tables=new Grid();lower.Children.Add(tables);
        worthDetail=WorthGrid("WorthBreakdown");tables.Children.Add(worthDetail);
        tables.Children.Add(WorthComparisonGrid());
        ShowPeriodDetails(false);
        AddColumn(worthDetail,"Account","Name",172,false);AddColumn(worthDetail,"Type","Kind",111,false);
        foreach(string field in new[]{"Before","Close","Change"})AddColumn(worthDetail,field,field,110,true);
        AddColumn(worthDetail,"Value basis","Basis",220,false);FillLedgerColumn(worthDetail,0,142);
        var scroll=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false};
        scroll.SizeChanged+=(s,e)=>{
            bool shortWindow=e.NewSize.Height<475;
            root.Height=shortWindow?475:Double.NaN;
            scroll.VerticalScrollBarVisibility=shortWindow?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
        };
        return scroll;
    }
    static readonly string[] WorthRanges={"Last 12 months","Year to date","Last 5 years","Custom dates..."};
    string RangeStart(string range,DateTime end){
        var month=new DateTime(end.Year,end.Month,1);
        if(range=="Year to date")return Iso(new DateTime(end.Year,1,1));
        int back=range=="Last 5 years"?59:11;
        return month.Year<6?null:Iso(month.AddMonths(-back));
    }
    void SetWorthRange(string range){
        if(range=="Custom dates..."){WorthCustomise();return;}
        var a=worthOptions.Copy();
        var end=demo?BudgetDate(asOf.Text):AkahuReader.Today;
        a.From=RangeStart(range,end);a.Through=Iso(end);
        a.Interval=range=="Last 5 years"?"Quarterly":"Monthly";
        ApplyWorth(a);
    }
    void ShowPeriodDetails(bool show){
        periodDetails=show;
        worthSwitch.Content=show?"Compare periods":"Period details";
        worthGroup.Visibility=worthDetail.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        worthComparison.Visibility=show?Visibility.Collapsed:Visibility.Visible;
        if(!show&&worthSelected!=null)HighlightWorthPeriod(worthPoints.IndexOf(worthSelected));
    }
    void RefreshWorthHistory(){
        try{ApplyWorth(worthOptions??DefaultWorth(),true);}
        catch{ResetWorthHistory();throw;}
    }
    void SyncWorthControls(){
        bindingWorth=true;
        try{
            worthMeasure.SelectedItem=worthOptions.Series;worthInterval.SelectedItem=worthOptions.Interval;
            worthGroup.SelectedItem=worthOptions.Group;worthView.SelectedItem=worthOptions.View;
            var end=BudgetDate(worthOptions.Through);
            var today=demo?BudgetDate(asOf.Text):AkahuReader.Today;
            worthRange.SelectedItem=end!=today?WorthRanges[3]:WorthRanges.Take(3).FirstOrDefault(x=>RangeStart(x,end)==worthOptions.From)??WorthRanges[3];
            worthAccounts.Content=worthOptions.Accounts==null?"All accounts":worthOptions.Accounts.Length+" selected";
            worthMeasure.IsEnabled=worthOptions.View!="Table";
        }finally{bindingWorth=false;}
    }
    void ApplyWorth(WorthSettings a,bool keep=false){
        var raw=Core.Arr(Core.Call(Core.Req("worth_history","from",a.From,"through",a.Through,"interval",a.Interval,"accounts",a.Accounts)));
        var points=new List<WorthPoint>();var prior=WorthPoint.Read(raw[0],null);
        foreach(var r in raw.Skip(1)){prior=WorthPoint.Read(r,prior);points.Add(prior);}
        int selected=keep&&worthSelected!=null?points.FindIndex(p=>p.Date==worthSelected.Date):-1;
        if(worthOptions==null)expandAssets=expandDebts=accounts.Count<=12;
        worthPoints=points;worthOptions=a;SyncWorthControls();
        worthScope.Text=(a.Title=="Net worth over time"?"":a.Title+"    ·    ")+ReportSpan(BudgetDate(a.From),BudgetDate(a.Through));
        DesktopChrome.Help(worthScope,"Recorded balances in "+Core.Unit+". Change includes opening balances and revaluations.");
        BuildWorthComparison();
        bindingWorth=true;try{worthTable.ItemsSource=points;}finally{bindingWorth=false;}
        ChooseWorth(selected<0?points.Count-1:selected);
    }
    static string WorthMoney(decimal? amount){return amount.HasValue?ReportDollars(amount.Value):"—";}
    void ChooseWorth(int index){
        if(index<0||index>=worthPoints.Count)return;
        var p=worthSelected=worthPoints[index];
        bindingWorth=true;try{worthTable.SelectedItem=p;}finally{bindingWorth=false;}
        worthPrevious.IsEnabled=index>0;worthNext.IsEnabled=index<worthPoints.Count-1;
        var values=new[]{p.Net,p.Change,p.Assets,p.Debts};
        var labels=new[]{(worthOptions.Accounts==null?"Net worth":"Selected net")+" · "+BudgetDate(p.Date).ToString("d MMM yyyy"),"Change since "+BudgetDate(p.Prior.Date).ToString("d MMM yyyy"),"Assets","Debts"};
        for(int i=0;i<4;i++){
            worthLabels[i].Text=labels[i];worthNumbers[i].Text=(i==1&&p.Change>0?"+":"")+WorthMoney(values[i]);
            worthNumbers[i].Foreground=Appearance.Get(i!=1?"Ink":p.Change>0?"ResultGain":p.Change<0?"Danger":"Ink");
        }
        worthCaption.Text=BudgetSpan(BudgetDate(p.Prior.Date),BudgetDate(p.Date));
        HighlightWorthPeriod(index);
        worthDetail.Columns[0].Header=worthOptions.Group=="Accounts"?"Account":"Group";
        worthDetail.Columns[1].Header=worthOptions.Group=="Accounts"?"Type":"Count";
        worthDetail.ItemsSource=WorthBreakdown(p,worthOptions.Group);
        worthNotice.Foreground=Appearance.Get(p.Net==null||p.Status.Contains("Stale")||p.Status.Contains("mismatch")?"Warning":"Muted");
        string warning=p.Items.Count==0?"No open accounts":p.Net==null?"Net worth unavailable · missing valuation":p.Prior.Net==null?"Prior balance incomplete":"";
        worthNotice.Text=String.Join("    ·    ",new[]{p.Status,warning}.Where(v=>!String.IsNullOrEmpty(v)));
        worthNotice.Visibility=worthNotice.Text==""?Visibility.Collapsed:Visibility.Visible;
        DrawWorth();
    }
 }
}
