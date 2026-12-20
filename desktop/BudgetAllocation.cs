using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    readonly TextBlock groupSummary=new TextBlock();
    Dictionary<string,Dictionary<string,object>> groups=new Dictionary<string,Dictionary<string,object>>(StringComparer.OrdinalIgnoreCase);
    long capCount,unallocated;
    string monthlyCoverage;
    bool ObservedMonth{get{return monthlyCoverage!="missing"&&monthlyCoverage!="future";}}
    string UnobservedReason{get{return monthlyCoverage=="future"?"After cutoff":"No coverage";}}
    static string Basis(string source){
        switch(source){case "recurring":return "Recurring";case "monthly_default":return "Monthly default";case "this_month":return "This month";case "scenario":return "Scenario";default:return "Unset";}
    }
    static Dictionary<string,object> EmptyLayers(){return new Dictionary<string,object>{{"monthly_default",null},{"this_month",null},{"scenario",null}};}
    void ReadAllocation(Dictionary<string,object> a){
        groups=Core.Arr(a["groups"]).Select(Core.Dict).ToDictionary(g=>(string)g["category"],StringComparer.OrdinalIgnoreCase);
        capCount=Core.Num(a["cap_count"]);unallocated=Core.Num(a["unallocated"]);
    }
    string GroupHeader(string path,string part){
        Dictionary<string,object> g;
        return groups.TryGetValue(path,out g)&&g["cap"]!=null?part+"   "+Core.Money(g["cap"]):part;
    }
    void UpdateGroupSummary(){
        Dictionary<string,object> g;
        if(groups.TryGetValue(branch,out g)){
            groupSummary.Text=branch+"    "+(g["cap"]==null?"No spending cap":"Cap "+Core.Money(g["cap"])+" ("+AnnualBasis((string)g["target_source"],FixedBudget)+")")+
                "    Allocated "+Core.Money(g["allocated"])+(g["unallocated"]==null?"":"    Unallocated "+Core.Money(g["unallocated"]))+
                (ObservedMonth?"    Spent "+Core.Money(g["actual"]):"    Actuals unavailable · "+UnobservedReason);
        }else groupSummary.Text=branch.Length>0?(categoriesGrid.Items.Count<=1?"":branch):(capCount==0?"":"All categories    |    Unallocated across spending groups "+Core.Money(unallocated));
        groupSummary.Visibility=groupSummary.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
    }
    void InstallGroupCommands(){
        var menu=new ContextMenu();categoryTree.ContextMenu=menu;
        ContextItem(menu,"New subcategory...",()=>{
            ReadCategories();
            CategoryForm(this,"new","",branch,CategoryFlow(branch),p=>{branch=p;RefreshBudget();});
        });
        menu.Opened+=(s,e)=>{
            var first=(MenuItem)menu.Items[0];first.Header=branch==""?"New category...":"New subcategory...";
            first.IsEnabled=!SamePath(branch,"Uncategorised");
        };
        ContextItem(menu,"Manage categories...",ManageCategories);
        ContextItem(menu,"Edit spending group cap...",EditGroupCap);
        ContextItem(menu,"Show group spending",()=>{if(branch.Length==0)throw new Exception("Choose a spending group.");ShowBudgetPostings(branch,"Expense",true);});
        categoryTree.PreviewMouseRightButtonDown+=(s,e)=>{var source=e.OriginalSource as DependencyObject;while(source!=null&&!(source is TreeViewItem))source=System.Windows.Media.VisualTreeHelper.GetParent(source);
            var item=source as TreeViewItem;if(item!=null)item.IsSelected=true;};
        categoryTree.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F2){e.Handled=true;Safe(EditGroupCap);}};
    }
    // All monetary fields in Layers are nullable cents. An explicit zero is editable.
    class LimitFields{
        readonly ComboBox period;
        readonly CheckBox clear;
        readonly TextBox amount;
        readonly Func<Dictionary<string,object>> layers;
        readonly bool scenario,cycle;
        public readonly Action Refresh;
        const string SharedScope="Shared default (all periods)",DefaultScope="Monthly default (all years)",FromHere="From this month onward";
        public TextBox Amount{get{return amount;}}
        public string Seed{get{return clear.IsChecked==true?"":amount.Text;}}
        bool independent;
        public void IndependentYear(){independent=true;Refresh();}
        public bool Recurring{get{return !scenario&&Equals(period.SelectedItem,FromHere);}}
        public string RateAmount{get{return BudgetInput(amount);}}
        public bool SinglePeriod{get{return !Recurring&&Layer!="monthly_default"&&clear.IsChecked!=true;}}
        public event Action ScopeChanged;
        string Layer{get{return scenario?"scenario":(Equals(period.SelectedItem,DefaultScope)||Equals(period.SelectedItem,SharedScope))?"monthly_default":"this_month";}}
        readonly TextBlock hint=new TextBlock{TextWrapping=TextWrapping.Wrap};
        static Dictionary<string,object> Rate(Dictionary<string,object> l){
            return l.ContainsKey("recurring")?Core.Dict(l["recurring"]):null;
        }
        static object Inherited(Dictionary<string,object> l){
            var rate=Rate(l);return rate==null?l["monthly_default"]:rate["cents"];
        }
        public void ReviewReset(EntryForm form){
            var l=layers();
            object next=scenario?(l["this_month"]??Inherited(l)):Inherited(l);
            clear.IsChecked=true;
            form.ShowField(amount,false);form.ShowField(clear,false);if(!scenario)form.ShowField(period,false);
            hint.Visibility=Visibility.Visible;
            hint.Text="Remove this "+(scenario?"scenario":cycle?"cycle":"month")+" override.\n"+
                Format(l[Layer])+"    →    "+(next==null?"No target set":Format(next)+(scenario?" from baseline":Rate(l)!=null?" from the recurring target":" from the monthly default"));
            hint.FontSize=DesktopType.Pane;hint.FontWeight=FontWeights.SemiBold;
        }
        public LimitFields(EntryForm f,bool scenario,Func<Dictionary<string,object>> layers,bool cap,bool annual=false,bool cycle=false,Func<decimal?> recorded=null){
            this.cycle=cycle;this.scenario=scenario;this.layers=layers;
            var scopes=cycle?(annual?new[]{"This cycle"}:new[]{"This cycle",SharedScope}):cap?new[]{"This month",DefaultScope}:annual?new[]{"This month",FromHere}:new[]{"This month",DefaultScope,FromHere};
            period=Choice("TargetPeriod",scopes,scopes[0]);
            amount=new TextBox{Name="TargetAmount",FontSize=DesktopType.Pane,FontWeight=FontWeights.SemiBold,
                Padding=new Thickness(5,3,5,3),VerticalContentAlignment=VerticalAlignment.Center};
            f.Field(cap?"_Spending cap ("+Core.Unit+")":"_Amount ("+Core.Unit+")",amount);
            if(!scenario)f.Field("_Applies to",period);
            clear=new CheckBox{Name="InheritTarget",VerticalContentAlignment=VerticalAlignment.Center};f.Field("_Reset",clear);
            var context=new TextBlock{Name="TargetContext",FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
            if(!cap)f.Detail(context);
            hint.Foreground=Appearance.Get("Muted");
            f.Detail(hint);
            string shown="";
            Action load=()=>{
                var l=layers();var raw=l[Layer];var rate=Rate(l);
                var effective=Recurring?Inherited(l):scenario?(raw??l["this_month"]??Inherited(l)):Layer=="this_month"?(raw??Inherited(l)):raw;
                shown=effective==null?"":(Core.Num(effective)/100m).ToString("0.00",CultureInfo.InvariantCulture);
                amount.Text=shown;clear.IsChecked=false;amount.IsEnabled=true;amount.SelectAll();
                f.ShowField(clear,!Recurring&&raw!=null);
                clear.Content=independent?"Remove target from this plan":scenario?"Use baseline target":Layer=="this_month"?(cycle?"Remove this cycle’s amount":"Remove this month’s amount"):(cycle?"Remove shared default":"Remove monthly default");
                var actual=recorded==null?null:recorded();
                string unit=cycle?"cycle":"month";
                context.Text=(Recurring?"Recurring amount":Layer=="monthly_default"?"Current default":"Current plan")+
                    "  "+(effective==null?"None":Format(effective))+(actual.HasValue?"     ·     Recorded  "+Core.Money(actual.Value*100m):"");
                object fallback=independent?null:scenario?(l["this_month"]??Inherited(l)):Layer=="this_month"?Inherited(l):null;
                if(fallback!=null&&!Recurring)clear.Content="Use "+Format(fallback)+(scenario?" from baseline":rate!=null?" from the recurring plan":" from the default");
                if(Recurring)hint.Text="Preview changes before saving. Monthly overrides and later rates stay in place.";
                else if(Layer=="monthly_default"){
                    hint.Text="All years, except months and cycles with their own amounts.";
                    var other=l["this_month"]??(rate==null?null:rate["cents"]);
                    if(other!=null)hint.Text+=" This "+unit+" keeps its own "+Format(other)+".";
                }else if(scenario)hint.Text="This plan and month only. Baseline unchanged.";
                else hint.Text=raw==null&&effective!=null?(rate!=null?"Recurring amount":"Default")+" stays at "+Format(effective)+".":"";
                if(cap)hint.Text=(hint.Text+" Includes subcategories.").Trim();
                hint.Visibility=hint.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
            };
            Refresh=load;load();period.SelectionChanged+=(s,e)=>{
                string typed=amount.Text!=shown&&clear.IsChecked!=true?amount.Text:null;
                load();if(typed!=null){amount.Text=typed;amount.CaretIndex=typed.Length;}
                f.ClearProblem();if(ScopeChanged!=null)ScopeChanged();
                if(!cap)f.PrimaryText(Recurring?"Preview change...":"Save target");
            };
            RoutedEventHandler reset=(s,e)=>{
                amount.IsEnabled=clear.IsChecked!=true;f.ClearProblem();
                if(ScopeChanged!=null)ScopeChanged();
            };
            clear.Checked+=reset;clear.Unchecked+=reset;
            amount.TextChanged+=(s,e)=>f.ClearProblem();
        }
        static string Format(object raw){return raw==null?"unset":Core.Money(raw);}
        public Dictionary<string,object> Change(string category,string flow,string kind,BudgetPlan plan){
            if(Recurring)throw new Exception("Preview this recurring target first.");
            string value=clear.IsChecked==true?null:RateAmount;
            var change=new Dictionary<string,object>{{"category",category},{"amount",value}};
            if(plan!=null){change["id"]=plan.Id;change["revision"]=plan.Revision;change["operation"]=kind=="category"?"target":"group_cap";
                if(kind=="category")change["flow"]=flow;else change["expected_cents"]=layers()[Layer];
            }else{change["operation"]="baseline";change["flow"]=flow;change["kind"]=kind;change["period"]=Layer;change["expected_cents"]=layers()[Layer];}
            return change;
        }
    }
    void EditGroupCap(){
        RequireAccount();ReadMonthPlans(true);var plan=WorkingPlan;string month=BudgetFirst();
        var options=groups.Keys.Concat(Categories.Where(x=>x.Contains(" / ")).Select(x=>x.Substring(0,x.LastIndexOf(" / ",StringComparison.Ordinal)))).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x).ToList();
        var f=new EntryForm("Spending group cap",periodLabel+"   |   "+(plan==null?"Baseline":plan.Name));
        var pick=new ComboBox{Name="CapGroup",IsEditable=true,ItemsSource=options,Text=branch};f.Field("_Group",pick);
        var snapshot=groups;
        Func<Dictionary<string,object>> layers=()=>{Dictionary<string,object> g;return snapshot.TryGetValue(pick.Text.Trim(),out g)?Core.Dict(g["target_layers"]):EmptyLayers();};
        var editor=new LimitFields(f,plan!=null,layers,true,false,FixedBudget);
        pick.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,new TextChangedEventHandler((s,e)=>editor.Refresh()),true);
        f.Finish("Save cap",()=>{string group=pick.Text.Trim();if(group.Length==0)throw new Exception("Choose or enter a spending group.");
            EditPlan(month,editor.Change(group,"Expense","group_cap",plan),targetRevision);
            return ()=>{branch=group;ReadMonthPlans(true);RefreshBudget();categoryTree.Focus();};});Present(f);
    }
    string detailCategory,detailFlow;bool detailDescendants;
    void ShowBudgetPostings(string category,string flow,bool descendants){
        detailCategory=category;detailFlow=flow;detailDescendants=descendants;ShowInspector("Postings");
    }
    UIElement BudgetPostingContent(){
        var data=BudgetData(new Dictionary<string,object>{{"category",detailCategory},{"flow",detailFlow},{"descendants",detailDescendants}});
        var detail=Core.Dict(data["detail"]);var scope=Core.Dict(data["provenance"]);
        var root=new DockPanel();var bar=new DockPanel();
        DataGrid grid=null;
        Action open=()=>{var row=grid.SelectedItem as BudgetPosting;if(row!=null){HideInspector();RevealPosting(row.AccountId,row.Id);}};
        grid=PostingGrid("BudgetPostingRows",true,open);
        grid.ItemsSource=BudgetPosting.Read(detail["postings"]);
        var button=Btn("Open in register",open);button.IsEnabled=false;grid.SelectionChanged+=(s,e)=>button.IsEnabled=grid.SelectedItem!=null;
        DockPanel.SetDock(button,Dock.Right);bar.Children.Add(button);
        var title=Label(detailCategory+"   |   "+(WorkingPlan==null?"Baseline":WorkingPlan.Name)+"   |   Household "+detailFlow.ToLowerInvariant()+" "+Core.Money(detail["actual"])+"   |   "+scope["from"]+" through "+scope["through"]);
        if(Equals(data["actual_status"],"future"))title.Text=detailCategory+"    |    After the actuals cutoff of "+asOf.Text+".";
        else if(Equals(data["actual_status"],"missing"))title.Text=detailCategory+"    |    No actuals coverage for this period.";
        title.TextWrapping=TextWrapping.Wrap;bar.Children.Add(title);DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);root.Children.Add(grid);
        if(grid.Items.Count>0)grid.SelectedIndex=0;
        else if(!Equals(data["actual_status"],"future")&&!Equals(data["actual_status"],"missing"))title.Text+="    ·    No postings in this period.";
        return root;
    }
 }
}
