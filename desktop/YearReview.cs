using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Moneywork {
partial class MainWindow {
    EntryForm smokeVersion;
    sealed class YearChoice {
        public Dictionary<string,object> Plan;
        public long Id{get{return Plan==null?0:Core.Num(Plan["id"]);}}
        public bool Archived{get{return Plan!=null&&(bool)Plan["archived"];}}
        public string Caption{get{return Plan==null?"Baseline":(string)Plan["name"]+(Archived?"  (archived)":"");}}
    }
    void YearCommand(Window owner,Dictionary<string,object> data,YearChoice choice,string verb,Action<long> reopen){
        bool archive=verb=="Archive",rename=verb=="Rename";
        var form=new EntryForm(verb+" budget",archive?choice.Caption+" will be read-only. Posted actuals will continue to update.":
            (rename?"All twelve months of "+choice.Caption:"Independent calendar targets for "+data["year"]+" from "+choice.Caption+". The household basis stays unchanged."));
        if(owner.IsLoaded)form.Owner=owner;
        var name=new TextBox{Name="YearName",Text=rename?choice.Caption:"",MaxLength=80};
        if(!archive)form.Field("_Name",name);
        form.Finish(archive?"Archive":rename?"Rename":"Save budget",()=>{
            var result=Core.Dict(AccountAction(0,"change_year_plan","year",data["year"],"plan",choice.Id,
                "revisions",choice.Plan==null?new object[0]:Core.Arr(choice.Plan["revisions"]),"history_revision",data["history_revision"],
                "approve",true,"archive",archive,"rename",rename,"name",archive?null:name.Text)["result"]);
            return ()=>reopen(Core.Num(result["id"]));
        });
        if(App.Smoke)smokeVersion=form;else form.ShowDialog();
    }
    void YearTarget(Window owner,YearChoice plan,YearExpense row,int index,Dictionary<string,object> data,Action done){
        if(plan==null||plan.Id==0||plan.Archived||index<0||index>=12)return;
        string month=data["year"]+"-"+(index+1).ToString("00")+"-01";
        var form=new EntryForm("Monthly target",plan.Caption+"  /  "+BudgetDate(month).ToString("MMMM yyyy"));
        if(owner.IsLoaded)form.Owner=owner;
        var category=new ComboBox{Name="YearCategory",IsEditable=true,ItemsSource=Categories};
        var flow=new ComboBox{Name="YearFlow",ItemsSource=new[]{"Expense","Income"},SelectedIndex=0};
        var target=new TextBox{Name="YearAmount"};
        if(row!=null&&(bool)row.Data["classified"]){
            category.Text=row.Category;flow.SelectedItem=row.Flow;
            if(row.Plan.HasValue)target.Text=row.Plan.Value.ToString("0.00",Core.MoneyCulture);
        }
        form.Field("_Category",category);form.Field("_Flow",flow);form.Field("_Target ("+Core.Unit+")",target);
        var year=Btn("Plan by _month...",()=>PlanAmounts(form,month,1,Core.Num(Core.Arr(plan.Plan["ids"])[index]),
            category.Text.Trim(),(string)flow.SelectedItem,target.Text,Core.Num(data["history_revision"]),done));
        year.HorizontalAlignment=HorizontalAlignment.Left;form.Detail(year);
        form.Finish("Save target",()=>{
            if(String.IsNullOrWhiteSpace(target.Text))throw new Exception("Enter a target or an explicit zero.");
            var edit=new Dictionary<string,object>{{"operation","target"},{"id",Core.Arr(plan.Plan["ids"])[index]},
                {"revision",Core.Arr(plan.Plan["revisions"])[index]},{"category",category.Text.Trim()},{"flow",flow.SelectedItem},{"amount",Core.ExactAmount(target.Text)}};
            AccountAction(0,"edit_budget_plan","month",month,"anchor_day",1,"edit",edit,"expected_history",data["history_revision"],"approve",true);
            return done;
        });
        if(App.Smoke)smokeVersion=form;else form.ShowDialog();
    }
    Window smokeYear;
    Form smokeCorrection;
    string[] smokeProof;
    sealed class YearExpense {
        public Dictionary<string,object> Data;
        public List<BudgetPosting> Evidence;
        public string Category{get{return (string)Data["category"];}}
        public string Flow{get{return (string)Data["flow"];}}
        public decimal? Posted{get;set;}
        public decimal? Plan{get;set;}
        public decimal? Typical{get;set;}
        public string History{get;set;}
        public string Source{get;set;}
        public string State{get{
            switch((string)Data["state"]){
                case "unresolved":return "Unresolved";
                case "finance":return "Finance";
                case "note":return Flow=="Review"?"Check link":"Provision";
                case "regular":return "Regular";
                case "single_period":return "One period";
                case "irregular":return "Occasional";
                case "limited":return "Limited history";
                default:return "Inflow";
            }
        }}
    }
    sealed class ReviewPayee {
        public string Label{get;set;}
        public List<BudgetPosting> Rows;
    }
    static decimal? ReviewDollars(object n){return n==null?(decimal?)null:Core.Num(n)/100m;}
    static string ReviewProof(Dictionary<string,object> p){
        string text;
        switch((string)p["source"]){
            case "export":text="OFX";break;
            case "future":text="Future";break;
            case "reconciled":text="Reconciled";break;
            case "mismatch":text="Balance mismatch";break;
            case "missing":text="No evidence";break;
            default:text="Incomplete";break;
        }
        return ((bool)p["whole"]?"":"Partial dates · ")+text;
    }
    YearExpense YearLine(Dictionary<string,object> row,int period,long count,Dictionary<string,object>[] spans){
        var cells=Core.Arr(row["cells"]).Select(Core.Dict).ToList();
        var cell=period<0?null:cells[period];
        bool complete=period==-2;
        var evidence=cells.Where((c,i)=>period==-1||period==i||(complete&&(bool)spans[i]["comparable"]))
            .SelectMany(c=>BudgetPosting.Read(c["postings"])).OrderBy(r=>r.Date).ThenBy(r=>r.Id).ToList();
        var planCount=Core.Num(row[complete?"comparison_plan_periods":"plan_periods"]);
        var plan=ReviewDollars(complete?row["comparison_plan"]:period<0?row["planned"]:cell["target"]);
        string source=plan==null?"—":period<0?planCount+(planCount==1?" period":" periods"):((string)cell["target_source"]).Replace('_',' ');
        return new YearExpense{Data=row,Plan=plan,Source=source,
            Posted=ReviewDollars(complete?row["comparison_total"]:period<0?row["actual"]:cell["actual"]),
            Typical=ReviewDollars(row["typical"]),Evidence=evidence,
            History=count==0||Equals(row["state"],"note")?"—":row["active"]+" / "+count};
    }
    sealed class ReviewLocation {
        public string Year,Cut,Category,Flow,Payee; public string[] Exports;
        public int Period,Basis;public long Plan,Posting;
    }
    void OpenYearReview(){OpenYearReview(null);}
    void OpenYearReview(ReviewLocation prior){
        RequireAccount();
        var w=new Window{Title="Year review",Width=1010,Height=652,MinWidth=804,MinHeight=510,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink")};
        DesktopType.WindowText(w);if(IsLoaded)w.Owner=this;
        var body=new DockPanel();w.Content=new Border{Child=body,Padding=new Thickness(10),Background=Appearance.Get("Chrome")};
        var top=new StackPanel();DockAt(body,top,Dock.Top);
        var tools=new WrapPanel();top.Children.Add(tools);
        var year=new ComboBox{Name="ReviewYear",Width=76,IsEditable=true,ItemsSource=Enumerable.Range(-3,24).Select(i=>(AkahuReader.Today.Year-i).ToString()).ToList(),Text=AkahuReader.Today.Year.ToString()};
        var basis=new ComboBox{Name="ReviewBasis",Width=129,ItemsSource=Enumerable.Range(1,28).Select(i=>i==1?"Calendar months":"Start on day "+i).ToList(),SelectedIndex=budgetDay-1};
        var cutoff=new DateInput("Through"){Name="ReviewCut",Width=125,Text=AkahuReader.Today.ToString("yyyy-MM-dd")};
        Action<Panel,string,Control> prompt=(bar,text,control)=>{bar.Children.Add(new Label{Content=text,Target=control});bar.Children.Add(control);};
        prompt(tools,"_Year",year);prompt(tools,"_Basis",basis);prompt(tools,"_Through",cutoff);
        var status=Label("");status.Name="YearStatus";status.TextWrapping=TextWrapping.Wrap;
        var periods=new ComboBox{Name="ReviewPeriods",Width=291,Margin=new Thickness(0,2,6,2)};
        var context=new DockPanel();context.Children.Add(periods);context.Children.Add(status);top.Children.Add(context);
        AutomationProperties.SetName(periods,"All dates or one period, with coverage");
        var totals=DesktopChrome.Section("");totals.Name="YearFigures";totals.TextWrapping=TextWrapping.Wrap;
        var heading=DesktopChrome.Bar();heading.Children.Add(totals);top.Children.Add(heading);
        var bridgeLine=Label("");bridgeLine.TextWrapping=TextWrapping.Wrap;top.Children.Add(bridgeLine);
        DesktopChrome.Help(bridgeLine,"Savings rate = (income − spending) ÷ income. See Coverage & cash bridge for the calculation.");
        var typical=Label("");typical.Name="YearTypical";typical.TextWrapping=TextWrapping.Wrap;top.Children.Add(typical);
        typical.ToolTip="Typical spending is the median of regular category totals across complete periods. A category needs spending in at least two thirds of them and at least three comparable periods. Transfers, finance and unresolved rows are excluded.";
        AutomationProperties.SetHelpText(typical,(string)typical.ToolTip);
        var footer=new DockPanel{Margin=new Thickness(0,6,0,0)};DockAt(body,footer,Dock.Bottom);
        var close=Btn("Close",w.Close);close.IsCancel=true;DockAt(footer,close,Dock.Right);
        var centre=new Grid();body.Children.Add(centre);
        centre.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1.25,GridUnitType.Star)});
        centre.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        centre.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        var lines=GridBase();lines.Name="YearCategories";lines.AutoGenerateColumns=false;lines.HeadersVisibility=DataGridHeadersVisibility.Column;
        ApplyLedgerSurface(lines);centre.Children.Add(lines);
        lines.SizeChanged+=(s,e)=>lines.Columns[0].Width=Math.Max(173,e.NewSize.Width-72-101-67-109-22-lines.Columns.Skip(2).Take(3).Sum(c=>Math.Max(92,c.ActualWidth)));
        AutomationProperties.SetName(lines,"Year review. Enter for contributing postings.");
        AddColumn(lines,"Category","Category",new DataGridLength(1,DataGridLengthUnitType.Star),false);
        lines.Columns[0].MinWidth=173;
        AddColumn(lines,"Flow","Flow",72,false);
        foreach(var pair in new[]{new[]{"Actual","Posted"},new[]{"Saved plan","Plan"},new[]{"Typical","Typical"}}){
            AddColumn(lines,pair[0],pair[1],DataGridLength.Auto,true);
            lines.Columns.Last().MinWidth=92;
            ((System.Windows.Data.Binding)((DataGridTextColumn)lines.Columns.Last()).Binding).TargetNullValue="—";
        }
        AddColumn(lines,"Plan basis","Source",101,false);AddColumn(lines,"Periods","History",67,false);AddColumn(lines,"Pattern","State",109,false);
        var options=new DockPanel{Margin=new Thickness(0,6,0,6)};Grid.SetRow(options,1);centre.Children.Add(options);
        var groups=new ComboBox{Name="ReviewPayees",Width=359,DisplayMemberPath="Label"};
        AutomationProperties.SetName(groups,"Filter postings by account and payee");
        var openLabel=Label("");openLabel.TextWrapping=TextWrapping.Wrap;
        options.Children.Add(groups);options.Children.Add(openLabel);
        DataGrid postings=null;
        Action visit=null;
        Action open=()=>{if(visit!=null)visit();};
        postings=PostingGrid("YearEvidence",false,open);ApplyLedgerSurface(postings);Grid.SetRow(postings,2);centre.Children.Add(postings);
        var detail=DesktopChrome.Tool(Btn("Open in _register",open),DesktopChrome.Open);DockAt(footer,detail,Dock.Right);
        postings.SelectionChanged+=(s,e)=>detail.IsEnabled=postings.SelectedItem!=null;
        Dictionary<string,object> data=null;Dictionary<string,object>[] spans=null;
        string[] verified=new string[0];bool loading=false;string requestedCut=null;
        Action<string[]> reload=null;
        var versions=new WrapPanel();top.Children.Insert(1,versions);
        long selectedPlan=0;int selectedYear=0,previousBasis=basis.SelectedIndex;
        var selector=new ComboBox{Name="SavedYears",Width=260,DisplayMemberPath="Caption",Margin=new Thickness(1,2,6,2)};
        prompt(versions,"B_udget",selector);
        Func<YearChoice> choice=()=>selector.SelectedItem as YearChoice;
        Action<long> openPlan=id=>{
            // A fixed-cycle slice can share a month label with a calendar month.
            // Carry selection across versions only for the same inclusive dates.
            int before=periods.SelectedIndex-1;
            var range=before>=0&&spans!=null&&before<spans.Length?spans[before]:null;
            loading=true;
            if(selectedPlan==0)previousBasis=basis.SelectedIndex;
            selectedPlan=id;basis.SelectedIndex=id==0?previousBasis:0;
            loading=false;reload(verified);
            if(data!=null&&range!=null){
                int same=Array.FindIndex(spans,x=>Equals(x["start"],range["start"])&&Equals(x["end"],range["end"]));
                if(same>=0)periods.SelectedIndex=same+1;
            }
        };
        selector.SelectionChanged+=(s,e)=>{
            if(!loading&&choice()!=null&&choice().Id!=selectedPlan)openPlan(choice().Id);
        };
        visit=()=>{
            var r=postings.SelectedItem as BudgetPosting;var category=lines.SelectedItem as YearExpense;
            if(r==null||category==null)return;
            var bookmark=new ReviewLocation{Year=year.Text,Cut=cutoff.Text,Category=category.Category,Flow=category.Flow,
                Period=periods.SelectedIndex,Plan=selectedPlan,Basis=basis.SelectedIndex,Posting=r.Id,Exports=verified,
                Payee=groups.SelectedIndex>0?((ReviewPayee)groups.SelectedItem).Label:null};
            w.Close();
            RememberPage();
            var back=previousPages.Pop();
            previousPages.Push(()=>{back();navigating=false;OpenYearReview(bookmark);});
            navigating=true;
            try{RevealPosting(r.AccountId,r.Id);}finally{navigating=false;}
        };
        var copy=Btn("Save _as...",()=>YearCommand(w,data,choice(),"Save as",openPlan));
        var rename=Btn("Re_name...",()=>YearCommand(w,data,choice(),"Rename",openPlan));
        var archive=Btn("Arc_hive...",()=>YearCommand(w,data,choice(),"Archive",openPlan));
        var edit=Btn("_Monthly target...",()=>{
            int which=periods.SelectedIndex;
            YearTarget(w,choice(),lines.SelectedItem as YearExpense,which-1,data,()=>{
                reload(verified);periods.SelectedIndex=which;
            });
        });
        var pay=Btn("_Pay assumptions...",()=>PayDialog(w,choice(),()=>reload(verified)));
        var paySummary=Label("");paySummary.Name="YearPaySummary";paySummary.TextWrapping=TextWrapping.Wrap;
        top.Children.Insert(2,paySummary);
        versions.Children.Add(DesktopChrome.Tool(copy,"\uE792"));
        versions.Children.Add(DesktopChrome.Tool(rename,DesktopChrome.Edit));
        versions.Children.Add(DesktopChrome.Tool(archive,"\uE7B8"));
        versions.Children.Add(DesktopChrome.Tool(edit,DesktopChrome.Calendar));
        versions.Children.Add(DesktopChrome.Tool(pay,DesktopChrome.Settings));
        copy.ToolTip="Create an independent year from calendar targets.";
        edit.ToolTip="Select a month, then add or change one target.";
        Action enable=()=>{
            bool ready=data!=null&&choice()!=null;
            bool named=ready&&selectedPlan!=0;
            selector.IsEnabled=ready;basis.IsEnabled=selectedPlan==0;
            copy.IsEnabled=ready&&basis.SelectedIndex==0;
            rename.IsEnabled=archive.IsEnabled=named&&!choice().Archived;
            rename.Visibility=archive.Visibility=edit.Visibility=named?Visibility.Visible:Visibility.Collapsed;
            edit.IsEnabled=rename.IsEnabled&&periods.SelectedIndex>=1&&periods.SelectedIndex<=12;
            bool hasPay=named&&choice().Plan["salary"]!=null;
            paySummary.Visibility=hasPay?Visibility.Visible:Visibility.Collapsed;
            pay.Visibility=Core.IsNZ&&hasPay&&!choice().Archived?Visibility.Visible:Visibility.Collapsed;
            if(hasPay)paySummary.Text=PayCaption(Core.Dict(choice().Plan["salary"]));
        };
        var fix=Btn("_Categorise group...",()=>{
            var group=groups.SelectedItem as ReviewPayee;var row=lines.SelectedItem as YearExpense;
            if(group==null||groups.SelectedIndex<=0||row==null)return;
            var first=group.Rows.First();
            var revision=Core.Dict(Core.Arr(data["accounts"]).Single(a=>Core.Num(Core.Dict(a)["account_id"])==first.AccountId))["revision"];
            var form=new Form("Categorise "+group.Rows.Count+" · "+first.Account+" · "+first.Payee);
            if(w.IsLoaded)form.Owner=w;
            form.Add("Category",row.Category,Categories);
            form.Finish("_Apply",()=>{
                AccountAction(first.AccountId,"correct_review_group","expected_revision",revision,"entry_ids",group.Rows.Select(v=>v.Id).ToArray(),
                    "category",form.Val("Category"),"payee",first.Payee,"previous",row.Category,"income",row.Flow=="Income","approve",true);
                LoadAccounts();RefreshBudget();reload(verified);
            });
            if(App.Smoke)smokeCorrection=form;else form.ShowDialog();
        });
        fix.ToolTip="Select a payee above to change only the listed postings. No rule is saved.";
        DockAt(footer,DesktopChrome.Tool(fix,DesktopChrome.Edit),Dock.Right);
        var suggest=Btn("Review _target...",()=>{
            var row=lines.SelectedItem as YearExpense;if(row==null||row.Data["suggestion"]==null)return;
            var day=(int)Core.Num(data["anchor_day"]);
            var next=BudgetDate(data["through"]);next=new DateTime(next.Year,next.Month,1).AddMonths(next.Day>=day?1:0);
            w.Close();
            BudgetSetupForm("Expense\t"+row.Category+"\t"+row.Typical.Value.ToString("0.00",CultureInfo.InvariantCulture),day,next);
        });
        suggest.ToolTip="Review this estimate for the next period. Existing targets are protected.";
        DockAt(footer,DesktopChrome.Tool(suggest,DesktopChrome.Chart),Dock.Right);
        var foot=Label("");foot.TextWrapping=TextWrapping.Wrap;footer.Children.Add(foot);
        groups.SelectionChanged+=(s,e)=>{
            foot.Visibility=groups.SelectedIndex>0?Visibility.Collapsed:Visibility.Visible;
            var g=groups.SelectedItem as ReviewPayee;
            postings.ItemsSource=g==null?null:g.Rows;
            if(postings.Items.Count>0)postings.SelectedIndex=0;
            detail.IsEnabled=postings.SelectedItem!=null;
            fix.IsEnabled=groups.SelectedIndex>0&&g!=null&&!(choice()!=null&&choice().Archived);
            openLabel.Text=g==null?"":g.Rows.Count+(g.Rows.Count==1?" posting":" postings")+"     ·     "+Core.SignedMoney((long)(g.Rows.Sum(v=>v.Amount)*100m));
        };
        lines.SelectionChanged+=(s,e)=>{
            var row=lines.SelectedItem as YearExpense;
            suggest.IsEnabled=row!=null&&row.Data["suggestion"]!=null;
            if(row==null){groups.ItemsSource=null;return;}
            var list=new List<ReviewPayee>{new ReviewPayee{Label="All payees · "+row.Category,Rows=row.Evidence}};
            foreach(var g in row.Evidence.GroupBy(x=>new{x.AccountId,Key=x.Payee.Trim().ToLowerInvariant()}).OrderByDescending(g=>Math.Abs(g.Sum(r=>r.Amount)))){
                list.Add(new ReviewPayee{Label=g.Count()+" × "+g.First().Payee+" · "+g.First().Account,Rows=g.ToList()});
            }
            groups.ItemsSource=list;groups.SelectedIndex=0;
            if(Equals(row.Data["state"],"note")){
                openLabel.Text=row.Flow=="Review"?"Unlinked plan note · "+row.Data["candidate_debits"]+" equal cash debit(s) in year to cutoff. Verify the posting before allocating.":"Provision only · no dated payment or actual assumed.";
            }
        };
        OpenRowOnActivate(lines,()=>{if(postings.Items.Count>0){postings.SelectedIndex=0;postings.Focus();}});
        Action show=()=>{
            if(loading||data==null||periods.SelectedIndex<0)return;
            enable();
            suggest.Visibility=selectedPlan==0?Visibility.Visible:Visibility.Collapsed;
            fix.Visibility=choice().Archived?Visibility.Collapsed:Visibility.Visible;
            int i=periods.SelectedIndex-1;
            if(i==spans.Length)i=-2;
            long n=Core.Num(data["comparable"]);
            var f=Core.Dict(i==-2?data["comparable_totals"]:i<0?data["observed"]:spans[i]["figures"]);
            var findings=Core.Arr(data["rows"]).Select(Core.Dict).Select(x=>YearLine(x,i,n,spans)).ToList();
            bool empty=f==null;
            totals.Text=empty?((bool)data["future"]?"Future budget · No actuals yet":"No verified activity for these dates."):("Classified in   "+Core.Money(f["classified_in"])+"      Out   "+Core.Money(f["classified_out"])+
                (Core.Num(f["unresolved"])==0?"":"       ·       Unresolved ("+f["unresolved"]+")    In   "+Core.Money(f["unknown_in"])+"     Out   "+Core.Money(f["unknown_out"])));
            var bridge=Core.Dict(data["bridge"]);
            bridgeLine.Text=empty?"":YearMetrics(f,bridge,i==-1,(bool)data["incomplete"],false);
            bridgeLine.Visibility=bridgeLine.Text==""?Visibility.Collapsed:Visibility.Visible;
            status.Text="Household · "+Core.Unit+"    "+n+" complete    ·    "+(selectedPlan!=0?(choice().Archived?"Archived targets / live actuals":
                choice().Plan["salary"]!=null?"2027 plan / illustrative pay":choice().Plan["source_year"]!=null?"From "+choice().Plan["source_year"]+" sheet / full months":"Saved calendar targets"):Equals(data["plan_source"],"none")?"No saved targets":"Saved baseline · whole periods only")+
                (verified.Length==0?"":"    ·    "+verified.Length+" OFX checked");
            string warning=spans.Any(x=>Equals(x["source"],"mismatch"))?"Balance mismatch":(bool)data["incomplete"]?"Incomplete statement coverage":(i>=0&&!(bool)spans[i]["whole"])?"Partial dates":"";
            typical.Text="Typical spend per period   "+(data["typical"]==null?"Unavailable":Core.Money(data["typical"])+"   ·   "+data["regular_categories"]+(Core.Num(data["regular_categories"])==1?" regular category":" regular categories"))+
                (warning.Length==0?"":"     ·     "+warning);
            typical.Foreground=Appearance.Get(warning.Length==0?"Muted":"Warning");
            foot.Text=selectedPlan!=0?(choice().Archived?"Read-only budget · Live actuals":(i<0?"Choose a month to edit.":"This budget only")):warning.Length!=0?"Check dates or verify exports.":"";
            DesktopChrome.Help(groups,"Choose a payee to correct the listed postings together.");
            lines.ItemsSource=findings;
            if(findings.Count>0)lines.SelectedIndex=0;
            else{fix.IsEnabled=suggest.IsEnabled=detail.IsEnabled=false;groups.ItemsSource=null;}
        };
        periods.SelectionChanged+=(s,e)=>show();
        Action dirty=()=>{
            if(loading)return;
            data=null;enable();lines.ItemsSource=null;periods.ItemsSource=null;groups.ItemsSource=null;postings.ItemsSource=null;
            fix.IsEnabled=suggest.IsEnabled=detail.IsEnabled=false;
            totals.Text=bridgeLine.Text="";typical.Text="";status.Text="Choose Show to refresh.";foot.Text="";
        };
        reload=files=>{
            dirty();
            try{
                int y;if(!Int32.TryParse(year.Text,out y)||y<2||y>9998)throw new Exception("Enter a valid year.");
                if(y!=selectedYear){
                    if(selectedPlan!=0){loading=true;basis.SelectedIndex=previousBasis;loading=false;}
                    selectedPlan=0;selectedYear=y;
                }
                var result=Core.Dict(AccountAction(0,"year_review","year",y,"anchor_day",basis.SelectedIndex+1,
                    "year_plan",selectedPlan,"as_of",cutoff.Text,"exports",files)["review"]);
                data=result;verified=files;requestedCut=cutoff.Text;
                spans=Core.Arr(data["periods"]).Select(Core.Dict).ToArray();
                loading=true;
                var choices=new List<YearChoice>{new YearChoice()};
                choices.AddRange(Core.Arr(data["plans"]).Select(x=>new YearChoice{Plan=Core.Dict(x)}));
                selector.ItemsSource=choices;selector.SelectedItem=choices.Single(x=>x.Id==selectedPlan);
                var names=new List<string>{selectedPlan!=0?"Full-year plan / actuals to cutoff":
                    (bool)data["future"]?"Future year":"All dates   /   "+BudgetSpan(BudgetDate(data["start"]),BudgetDate(data["through"]))};
                names.AddRange(spans.Select(x=>BudgetSpan(x)+"   ·   "+ReviewProof(x)));
                if(Core.Num(data["comparable"])>0)names.Add("Complete periods only");
                periods.ItemsSource=names;periods.SelectedIndex=0;
                loading=false;show();
            }catch(Exception ex){
                selectedPlan=0;loading=false;dirty();verified=new string[0];
                status.Text=ex.Message;
                foot.Text="Check dates or choose the matching original files.";
                if(App.Smoke)throw;
            }
        };
        var update=DesktopChrome.Tool(Btn("_Show",()=>reload(verified)),DesktopChrome.Refresh);tools.Children.Add(update);
        var verify=Btn("_Verify exports...",()=>{
            string[] files=smokeProof;
            if(!App.Smoke){
                var picker=new OpenFileDialog{Title="Verify original statements without importing",Filter="Original statements (*.ofx;*.qfx)|*.ofx;*.qfx",Multiselect=true};
                if(picker.ShowDialog(w)!=true)return;files=picker.FileNames;
            }
            if(files==null||files.Length==0)return;
            if(files.Length>40||files.Sum(x=>new FileInfo(x).Length)>3*1024*1024)throw new Exception("Select up to 40 original statements totalling at most 3 MiB.");
            reload(files.Select(ReadStatement).ToArray());
        });
        verify.ToolTip="Check previous imports against the exported dates for this view only. No files are saved or imported.";
        tools.Children.Add(DesktopChrome.Tool(verify,"\uE73E"));
        tools.Children.Add(DesktopChrome.Tool(Btn("Coverage & cash bridge",()=>{if(data!=null)CoverageSheet(w,data);}),DesktopChrome.Info));

        // WPF can raise TextChanged while applying a template on first render.
        // Only invalidate when the requested dates actually changed.
        Action changed=()=>{
            if(data!=null&&year.Text==data["year"].ToString()&&basis.SelectedIndex+1==Core.Num(data["anchor_day"])&&cutoff.Text==requestedCut)return;
            dirty();
        };
        year.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,new TextChangedEventHandler((s,e)=>changed()),true);
        basis.SelectionChanged+=(s,e)=>changed();cutoff.TextChanged+=(s,e)=>changed();
        w.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter&&(cutoff.IsKeyboardFocusWithin||year.IsKeyboardFocusWithin||basis.IsKeyboardFocusWithin)){e.Handled=true;reload(verified);}};
        if(prior!=null){
            year.Text=prior.Year;cutoff.Text=prior.Cut;basis.SelectedIndex=prior.Basis;
            selectedYear=Int32.Parse(prior.Year);selectedPlan=prior.Plan;verified=prior.Exports;
        }
        reload(verified);
        if(prior!=null&&data!=null){
            periods.SelectedIndex=Math.Min(periods.Items.Count-1,prior.Period);
            var selected=lines.Items.Cast<YearExpense>().FirstOrDefault(x=>x.Category==prior.Category&&x.Flow==prior.Flow);
            if(selected!=null){
                lines.SelectedItem=selected;lines.ScrollIntoView(selected);
                var group=groups.Items.Cast<ReviewPayee>().FirstOrDefault(x=>x.Label==prior.Payee);
                if(group!=null)groups.SelectedItem=group;
                var row=postings.Items.Cast<BudgetPosting>().FirstOrDefault(x=>x.Id==prior.Posting);
                if(row!=null){postings.SelectedItem=row;postings.ScrollIntoView(row);}
            }
        }
        FocusManager.SetFocusedElement(w,prior==null?(IInputElement)year:postings);
        if(App.Smoke)smokeYear=w;else w.ShowDialog();
    }
}
}
