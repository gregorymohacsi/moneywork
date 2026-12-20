using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Microsoft.Win32;

namespace Moneywork {
 partial class MainWindow {
    public class ActivityFilter {
        public string From,Through,Path="",Search="",Rows="Category",Flow="All",Compare="None";
        public bool Children=true;
        public long Account;
        public int Moves;
        public decimal Minimum;
        public ActivityFilter Copy(){return (ActivityFilter)MemberwiseClone();}
    }
    class ActivityLine : CategoryGridRow {
        public string Name{get;set;}
        public List<BudgetPosting> Now=new List<BudgetPosting>(),Prior=new List<BudgetPosting>();
        public decimal Income{get{return Now.Where(p=>p.Amount>0).Sum(p=>p.Amount);}}
        public decimal Spent{get{return -Now.Where(p=>p.Amount<0).Sum(p=>p.Amount);}}
        public decimal Net{get{return Income-Spent;}}
        public decimal Previous{get{return Prior.Sum(p=>p.Amount);}}
        public decimal Change{get{return Net-Previous;}}
        public int Shares{get{return Now.Count;}}
    }
    ActivityFilter activity;
    string activityPath{get{return activity==null?"":activity.Path;}set{if(activity!=null)activity.Path=value;}}
    static readonly string[] ActivityKeys={"Category","Parent category","Report group","Payee","Account","Month"};
    static readonly string[] ActivityFlows={"All","Income","Expenses"};
    static readonly string[] ComparisonKeys={"None","Previous period","Previous year"};
    DataGrid activityGrid,activityDetail;
    ComboBox activityRows,activitySide;
    TextBlock activityTotals,activityScope,activityFoot;
    Button activityOpen,activityMissing;
    bool drawingActivity;
    Action fitActivity;
    ActivityFilter BudgetFilter(){
        var range=ForStartMonth(BudgetFirst(),budgetDay);
        return new ActivityFilter{From=(string)range["start"],Through=(string)range["end"]};
    }
    static string Iso(DateTime d){return d.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}
    void OpenActivity(string rows,string flow,bool compare=false,string path=null,bool spending=false){
        RequireAccount();
        var a=BudgetFilter();a.Rows=rows;a.Flow=flow;a.Path=path??"";
        if(rows=="Month"){a.From=budgetMonth.Text.Substring(0,4)+"-01-01";a.Through=a.From.Substring(0,4)+"-12-31";}
        if(spending){a.From=spendFrom;a.Through=spendThrough;a.Account=spendAccount;a.Children=false;}
        if(compare)a.Compare="Previous period";
        if(tabs.SelectedIndex!=3){reportSections.SelectedIndex=3;tabs.SelectedIndex=3;}
        else if(reportSections.SelectedIndex!=3)reportSections.SelectedIndex=3;
        ApplyActivity(a);
    }
    UIElement ActivitySection(){
        var panel=new DockPanel{Margin=new Thickness(8)};
        Action<UIElement> top=el=>{DockPanel.SetDock(el,Dock.Top);panel.Children.Add(el);};
        var tools=new WrapPanel();DesktopChrome.Band(tools);top(tools);
        tools.Children.Add(Label("Group by"));
        activityRows=Choice("ActivityRows",ActivityKeys,"Category");activityRows.Width=142;activityRows.Margin=new Thickness(3);
        AutomationProperties.SetName(activityRows,"Group report by");tools.Children.Add(activityRows);
        activityRows.SelectionChanged+=(s,e)=>{if(!drawingActivity&&activity!=null)Safe(()=>{var a=activity.Copy();a.Rows=(string)activityRows.SelectedItem;ApplyActivity(a);});};
        tools.Children.Add(DesktopChrome.Tool(Btn("_Customise...",ActivityOptions),DesktopChrome.Filter));
        tools.Children.Add(DesktopChrome.Tool(Btn("Budget period",()=>ApplyActivity(BudgetFilter())),DesktopChrome.Calendar,"Reset filters to the full selected budget period"));
        activityActions.Children.Add(DesktopChrome.Tool(Btn("Favourites",ActivityFavourites),"\uE734"));
        activityActions.Children.Add(DesktopChrome.Tool(Btn("Export CSV",ExportActivity),"\uE896"));
        activityActions.Children.Add(DesktopChrome.Divider());
        tools.Children.Add(DesktopChrome.Tool(Btn("Categories...",ManageCategories),DesktopChrome.Settings));
        activityTotals=DesktopType.Text("MWTitle","");activityTotals.TextWrapping=TextWrapping.Wrap;top(activityTotals);
        var scope=new DockPanel();top(scope);
        activityMissing=DesktopChrome.Tool(Btn("",()=>{var a=activity.Copy();a.Path="Uncategorised";a.Children=false;ApplyActivity(a);}),DesktopChrome.Filter,"Show uncategorised items");
        activityMissing.Foreground=Appearance.Get("Warning");DockAt(scope,activityMissing,Dock.Right);
        activityScope=CaptionText("");scope.Children.Add(activityScope);
        var layout=new Grid();panel.Children.Add(layout);
        layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(3,GridUnitType.Star),MinHeight=92});
        layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(5)});
        layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(2,GridUnitType.Star),MinHeight=92});
        activityGrid=GridBase();activityGrid.Name="ActivityTotals";activityGrid.HeadersVisibility=DataGridHeadersVisibility.Column;
        activityGrid.AutoGenerateColumns=false;ApplyLedgerSurface(activityGrid);layout.Children.Add(activityGrid);
        AddColumn(activityGrid,"Category","Name",new DataGridLength(1,DataGridLengthUnitType.Star),false);
        activityGrid.Columns[0].MinWidth=185;InstallCategoryLayout(activityGrid);CategoryText(activityGrid,"Name");
        AddColumn(activityGrid,"Shares","Shares",65,false);
        foreach(string col in new[]{"Income","Spent","Net","Previous","Change"})AddColumn(activityGrid,col=="Previous"?"Prior net":col=="Change"?"Net change":col,col,111,true);
        fitActivity=FillLedgerColumn(activityGrid,0,185);
        var divider=new GridSplitter{Height=5,HorizontalAlignment=HorizontalAlignment.Stretch,ResizeDirection=GridResizeDirection.Rows};
        Grid.SetRow(divider,1);layout.Children.Add(divider);
        var lower=new DockPanel();Grid.SetRow(lower,2);layout.Children.Add(lower);
        var bar=DesktopChrome.Bar();DockPanel.SetDock(bar,Dock.Top);lower.Children.Add(bar);
        activitySide=Choice("ActivityPeriod",new[]{"Current","Prior"},"Current");activitySide.Width=95;
        AutomationProperties.SetName(activitySide,"Transactions from period");bar.Children.Add(activitySide);
        activityOpen=DesktopChrome.Tool(Btn("Open in register",OpenActivityPosting),DesktopChrome.Open);
        DockPanel.SetDock(activityOpen,Dock.Right);bar.Children.Add(activityOpen);
        activityFoot=Label("");activityFoot.TextTrimming=TextTrimming.CharacterEllipsis;bar.Children.Add(activityFoot);
        activityDetail=PostingGrid("ActivityPostings",true,OpenActivityPosting);ApplyLedgerSurface(activityDetail);
        FillLedgerColumn(activityDetail,2,165);lower.Children.Add(activityDetail);
        activityGrid.SelectionChanged+=(s,e)=>{if(!drawingActivity)ActivityDetail();};
        activitySide.SelectionChanged+=(s,e)=>{if(!drawingActivity)ActivityDetail();};
        activityDetail.SelectionChanged+=(s,e)=>activityOpen.IsEnabled=activityDetail.SelectedItem!=null;
        OpenRowOnActivate(activityGrid,()=>{if(activityDetail.Items.Count>0)activityDetail.Focus();});
        return panel;
    }
    void OpenActivityPosting(){
        var p=activityDetail.SelectedItem as BudgetPosting;if(p!=null)RevealPosting(p.AccountId,p.Id);
    }
    void ActivityDetail(){
        var row=activityGrid.SelectedItem as ActivityLine;
        var items=row==null?new List<BudgetPosting>():activitySide.SelectedIndex==1?row.Prior:row.Now;
        activityDetail.ItemsSource=items;if(items.Count>0)activityDetail.SelectedIndex=0;
        activityOpen.IsEnabled=items.Count>0;
        activityFoot.Text=row==null?"No matching transactions":row.Name+"    ·    "+items.Count+(items.Count==1?" item":" items")+"    ·    Net "+ReportDollars(items.Sum(p=>p.Amount));
        DesktopChrome.Help(activityFoot,"Amounts reflect the posted share of each transaction in the selected group.");
    }
    static DateTime PriorDate(DateTime d,ActivityFilter a){
        if(a.Compare=="Previous year")return d.AddYears(-1);
        var first=BudgetDate(a.From);var last=BudgetDate(a.Through);
        if(last==first.AddMonths(1).AddDays(-1))return d==first?first.AddMonths(-1):first.AddDays(-1);
        return d.AddDays(-(last-first).Days-1);
    }
    void RefreshActivity(){ApplyActivity(activity??BudgetFilter());}
    void ApplyActivity(ActivityFilter a){
        var first=BudgetDate(a.From);var last=BudgetDate(a.Through);
        if(first>last)throw new Exception("Check the date order.");
        bool compare=a.Compare!="None";
        DateTime start=compare?PriorDate(first,a):first,end=compare?PriorDate(last,a):last;
        var account=accounts.FirstOrDefault(x=>x.Id==a.Account);
        if(a.Account!=0&&account==null)throw new Exception("Choose a current account.");
        var records=BudgetPosting.Read(Core.Call(Core.Req("activity_report","from",Iso(start),"through",a.Through,"id",a.Account)));
        var map=new Dictionary<string,ActivityLine>(StringComparer.OrdinalIgnoreCase);
        Func<BudgetPosting,bool,string> key=(p,prior)=>{
            switch(a.Rows){
            case "Report group":return ReportGroup(p.Category);
            case "Parent category":return p.Category.Split(new[]{PathSep},StringSplitOptions.None)[0];
            case "Account":return p.Account;
            case "Payee":return String.IsNullOrWhiteSpace(p.Payee)?"(No payee)":p.Payee;
            case "Month":
                var d=BudgetDate(p.Date);
                if(prior)d=a.Compare=="Previous year"?d.AddYears(1):last==first.AddMonths(1).AddDays(-1)?d.AddMonths(1):d.AddDays((last-first).Days+1);
                return Iso(d).Substring(0,7);
            default:return p.Category;
            }
        };
        foreach(var p in records){
            if(a.Path!=""&&!(a.Children?InBranch(p.Category,a.Path):SamePath(a.Path,p.Category)))continue;
            if(a.Flow=="Expenses"&&p.Amount>=0||a.Flow=="Income"&&p.Amount<=0||Math.Abs(p.Amount)<a.Minimum)continue;
            if(a.Search!=""&&(p.Payee+" "+p.Category).IndexOf(a.Search,StringComparison.OrdinalIgnoreCase)<0)continue;
            var date=BudgetDate(p.Date);
            for(int i=0;i<(compare?2:1);i++){
                bool prior=i==1;if(prior?(date<start||date>end):date<first)continue;
                string label=key(p,prior);ActivityLine row;
                if(!map.TryGetValue(label,out row))map[label]=row=new ActivityLine{Name=label};
                (prior?row.Prior:row.Now).Add(p);
            }
        }
        var lines=(a.Rows=="Month"?map.Values.OrderBy(l=>l.Name):map.Values.OrderByDescending(l=>l.Spent+l.Income).ThenBy(l=>l.Name)).ToList();
        decimal income=lines.Sum(l=>l.Income),spent=lines.Sum(l=>l.Spent),change=lines.Sum(l=>l.Change);
        var missing=lines.SelectMany(l=>l.Now).Where(p=>SamePath(p.Category,"Uncategorised")).ToList();
        var previous=activityGrid.SelectedItem as ActivityLine;
        drawingActivity=true;
        try{
            activity=a;activityRows.SelectedItem=a.Rows;activityGrid.Columns[0].Header=a.Rows;
            UpdateReportTitle();
            activityTotals.Text="Income  "+ReportDollars(income)+"      Spent  "+ReportDollars(spent)+"      Net  "+ReportDollars(income-spent)+(compare?"      Net change  "+ReportDollars(change):"");
            activityScope.Text=ReportSpan(first,last)+(compare?"  vs  "+ReportSpan(start,end):"")+"  ·  "+(a.Account==0?"All accounts":account.Name)+
                (a.Flow=="All"?"":"  ·  "+a.Flow)+(a.Path==""?"":"  ·  "+a.Path+(a.Children?" and children":" only"))+
                (a.Search==""?"":"  ·  “"+a.Search+"”")+(a.Minimum>0?"  ·  From "+ReportDollars(a.Minimum):"")+"  ·  Transfers excluded";
            DesktopChrome.Help(activityScope,"Posted "+Core.Unit+" amounts. "+(a.Path==""?"All categories. ":"")+"Linked transfers excluded.");
            activityMissing.Visibility=missing.Count==0||a.Path!=""?Visibility.Collapsed:Visibility.Visible;
            activityMissing.Content=missing.Count+" uncategorised  ·  "+ReportDollars(missing.Sum(p=>p.Amount));
            activityGrid.Columns[5].Visibility=activityGrid.Columns[6].Visibility=activitySide.Visibility=compare?Visibility.Visible:Visibility.Collapsed;
            fitActivity();
            activitySide.SelectedIndex=0;
            LayoutActivity(lines);activityGrid.SelectedItem=lines.FirstOrDefault(l=>previous!=null&&l.Name==previous.Name)??lines.FirstOrDefault();
        }finally{drawingActivity=false;}
        ActivityDetail();
    }
    void ActivityOptions(){
        var a=activity.Copy();var f=new EntryForm("Customise report","Select posted activity. A split contributes only its matching shares."){Width=555};
        var from=new DateInput{Name="ActivityFrom",Text=a.From};var end=new DateInput{Name="ActivityThrough",Text=a.Through};
        f.Field("_From",from);f.Field("_Through",end);
        var compare=Choice("CompareWith",ComparisonKeys,a.Compare);f.Field("Compare with",compare);
        var account=new ComboBox{Name="ActivityAccount",ItemsSource=new[]{"All accounts"}.Concat(accounts.Select(x=>x.Name)).ToArray(),SelectedIndex=accounts.ToList().FindIndex(x=>x.Id==a.Account)+1};
        f.Field("_Account",account);
        var flow=Choice("ActivityFlow",ActivityFlows,a.Flow);f.Field("_Flow",flow);
        var category=new ComboBox{Name="ActivityCategory",ItemsSource=Categories,IsEditable=true,Text=a.Path};
        f.Field("_Category",category);
        var children=new CheckBox{Content="Include subcategories",IsChecked=a.Children};f.Field("",children);
        var search=new TextBox{Text=a.Search,Name="ActivitySearch"};f.Field("Payee or category contains",search);
        var min=new TextBox{Name="MinimumShare",Text=a.Minimum==0?"":a.Minimum.ToString("0.00",CultureInfo.InvariantCulture)};
        f.Field("Minimum share ("+Core.Unit+")",min);
        f.Detail(DesktopType.Text("MWHelper","Leave category blank for all. Amounts use the absolute posted share."));
        f.Finish("Apply filters",()=>{
            a.From=InputDate(from);a.Through=InputDate(end);
            a.Account=account.SelectedIndex==0?0:accounts[account.SelectedIndex-1].Id;
            a.Flow=(string)flow.SelectedItem;a.Compare=(string)compare.SelectedItem;a.Children=children.IsChecked==true;
            a.Path=category.Text.Trim();a.Search=search.Text.Trim();a.Minimum=min.Text.Trim()==""?0:InputAmount(min,true);
            ApplyActivity(a);return null;
        });Present(f);
    }
    void ApplySavedActivity(ActivityFilter saved){
        var a=saved.Copy();
        foreach(var move in Core.Arr(catalog["moves"]).Skip(a.Moves).Select(Core.Arr))
            a.Path=Moved(a.Path,(string)move[1],(string)move[2]);
        ApplyActivity(a);
    }
    void ActivityFavourites(){
        var path=FavouritePath("reports");
        var saved=ReadFavourites<ActivityFilter>(path);
        var f=new EntryForm("Favourite reports","Save filters and exact dates on this computer. Opening a favourite recalculates its totals.");
        var list=new ListBox{Name="Favourites",Height=132,ItemsSource=saved.Keys.OrderBy(k=>k).ToList()};
        var name=new TextBox{Name="FavouriteName",MaxLength=80};f.Detail(list);f.Field("New _name",name);
        Action persist=()=>{WritePreference(path,saved);if(App.Smoke)testSelections.Add(path);};
        var bar=new WrapPanel();f.Detail(bar);
        var open=Btn("Open selected",()=>{
            if(list.SelectedItem==null)return;
            ApplySavedActivity(saved[(string)list.SelectedItem]);f.Close();
        });
        var remove=Btn("Remove favourite",()=>{if(list.SelectedItem!=null){saved.Remove((string)list.SelectedItem);persist();list.ItemsSource=saved.Keys.OrderBy(k=>k).ToList();}});
        bar.Children.Add(open);bar.Children.Add(remove);open.IsEnabled=remove.IsEnabled=false;
        list.SelectionChanged+=(s,e)=>open.IsEnabled=remove.IsEnabled=list.SelectedItem!=null;
        f.Finish("Save current",()=>{
            var key=name.Text.Trim();if(key==""||saved.ContainsKey(key))throw new Exception("Enter a new report name.");
            var a=activity.Copy();a.Moves=Core.Arr(catalog["moves"]).Length;saved.Add(key,a);persist();return null;
        });
        Present(f);
    }
    static string CsvLabel(string value){
        var s=value??"";if(s.TrimStart().Length>0&&"=+-@".IndexOf(s.TrimStart()[0])>=0)s="'"+s;
        return "\""+s.Replace("\"","\"\"")+"\"";
    }
    string ActivityCsv(){
        var output=new StringBuilder();
        output.AppendLine("Period,From,Through,"+activity.Rows+",Date,Account,Payee,Category,Share "+Core.Unit+",Entry ID");
        foreach(var line in activityGrid.Items.Cast<ActivityLine>()){
            foreach(bool prior in new[]{false,true}){
                foreach(var p in prior?line.Prior:line.Now){
                    var from=BudgetDate(activity.From);var through=BudgetDate(activity.Through);
                    output.AppendLine(String.Join(",",prior?"Prior":"Current",prior?Iso(PriorDate(from,activity)):activity.From,
                        prior?Iso(PriorDate(through,activity)):activity.Through,CsvLabel(line.Name),p.Date,CsvLabel(p.Account),CsvLabel(p.Payee),
                        CsvLabel(p.Category),p.Amount.ToString("0.00",CultureInfo.InvariantCulture),p.Id.ToString()));
                }
            }
        }
        return output.ToString();
    }
    void ExportActivity(){
        var d=new SaveFileDialog{Title="Export displayed shares",Filter="CSV files|*.csv",FileName="Activity-"+activity.From+"-"+activity.Through+".csv"};
        if(d.ShowDialog(this)==true)File.WriteAllText(d.FileName,ActivityCsv(),new UTF8Encoding(true));
    }
 }
}
