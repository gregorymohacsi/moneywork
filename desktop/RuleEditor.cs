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
    sealed class RuleCondition {
        public int group{get;set;} public string field{get;set;} public string op{get;set;}
        public string value{get;set;} public string upper{get;set;}
    }
    sealed class RuleAllocation {public string category{get;set;} public string value{get;set;}}
    sealed class ProposedEdit{
        public Map Data;
        public string Date{get{return (string)Data["date"];}}
        public string Payee{get{return (string)Data["payee"];}}
        public string Category{get{return (string)Data["category"];}}
        public decimal Amount{get{return Core.Num(Data["cents"])/100m;}}
        public string Change{get{return ProposedChange(Core.Dict(Data["change"]));}}
        public string State{get{return Equals(Data["protected"],"")?"Available":(string)Data["protected"];}}
    }
    static TextBox RuleInput(string label,string value,double width){
        var input=new TextBox{Text=value,Width=width,Margin=new Thickness(2),Padding=new Thickness(4,2,4,2),MinHeight=25,VerticalContentAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(input,label);return input;
    }
    static void ChoiceColumn(DataGrid grid,string header,string field,int width,params string[] choices){
        grid.Columns.Add(new DataGridComboBoxColumn{Header=header,ItemsSource=choices,Width=width,SelectedItemBinding=new Binding(field){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged}});
    }
    Window RuleEditor(Window owner,long account,Map state,Map prior,bool copy,Row source,string pickedCategory){
        var serializer=new JavaScriptSerializer();
        DockPanel root;var w=ReviewDialog(owner,"Transaction rule",1110,750,out root);w.MinWidth=Math.Min(965,SystemParameters.WorkArea.Width);
        bool fresh=prior==null;
        var accountName=accounts.Single(x=>x.Id==account).Name;
        var actions=fresh?null:Core.Dict(prior["actions"]);
        var suggested=source==null?"":source.BankPayee??source.Payee;
        var name=RuleInput("Rule name",fresh?suggested:(copy?"Copy of ":"")+prior["name"],295);
        var order=RuleInput("Priority",fresh?"100":prior["priority"].ToString(),55);
        var enabled=new CheckBox{Content="_Enabled",Margin=new Thickness(9,4,8,4),IsChecked=fresh||(!copy&&(bool)prior["enabled"]),VerticalAlignment=VerticalAlignment.Center};
        var fields=new WrapPanel();ReviewDock(root,fields);
        foreach(var elem in new FrameworkElement[]{DesktopChrome.Section("Rule"),name,Label("Priority"),order,enabled,Label("Preview in "+accountName)})fields.Children.Add(elem);
        var conditions=ReviewGrid("Rule conditions","Group","group","62");
        conditions.IsReadOnly=false;conditions.Height=134;conditions.RowHeight=27;
        ChoiceColumn(conditions,"Field","field",133,"Payee","Description","Account","Type","Amount","Frequency","Date","Day","Weekday");
        ChoiceColumn(conditions,"Operator","op",118,"Contains","Starts with","Exact","Regex","Between");
        AddColumn(conditions,"Value or minimum","value",new DataGridLength(1,DataGridLengthUnitType.Star),false);
        AddColumn(conditions,"Maximum","upper",130,false);
        conditions.SizeChanged+=(s,e)=>conditions.Columns[3].Width=new DataGridLength(Math.Max(166,conditions.ActualWidth-465));
        var terms=fresh?new List<RuleCondition>{new RuleCondition{group=1,field="Payee",op=source==null?"Contains":"Exact",value=suggested,upper=""}}:
            serializer.Deserialize<List<RuleCondition>>(serializer.Serialize(prior["conditions"]));
        if(source!=null){
            terms.Add(new RuleCondition{group=1,field="Account",op="Exact",value="#"+account,upper=""});
            terms.Add(new RuleCondition{group=1,field="Type",op="Exact",value=source.Payment.GetValueOrDefault()>0?"Payment":"Deposit",upper=""});
        }
        conditions.ItemsSource=terms;
        Action<bool> add=or=>{
            conditions.CommitEdit();conditions.CommitEdit(DataGridEditingUnit.Row,true);
            var current=conditions.SelectedItem as RuleCondition;
            var n=terms.Count==0?1:or?terms.Max(t=>t.group)+1:current==null?terms.Last().group:current.group;
            var line=new RuleCondition{group=n,field="Payee",op="Contains",value="",upper=""};terms.Add(line);
            conditions.Items.Refresh();conditions.SelectedItem=line;conditions.ScrollIntoView(line);
        };
        var bar=DesktopChrome.Bar();ReviewDock(root,bar);
        foreach(var b in new[]{Btn("Remove condition",()=>{conditions.CancelEdit();terms.Remove(conditions.SelectedItem as RuleCondition);conditions.Items.Refresh();}),Btn("+ OR group",()=>add(true)),Btn("+ AND",()=>add(false))})ReviewDock(bar,b,Dock.Right);
        bar.Children.Add(DesktopChrome.Section("Conditions     ·     Match all in any one group"));
        ReviewDock(root,conditions);
        var help=Label("Text ignores case. Use Between for positive "+Core.Unit+" amounts or ISO dates. Use Exact for Mon–Sun, day 1–31 or weekly, fortnightly, monthly, annual.");
        help.TextWrapping=TextWrapping.Wrap;ReviewDock(root,help);
        var split=ReviewGrid("Fixed and percentage allocations","Category","category","*",Core.Unit+", % or *","value","100");
        split.IsReadOnly=false;split.Height=112;split.RowHeight=27;split.MinWidth=240;
        var allocations=fresh?new List<RuleAllocation>():serializer.Deserialize<List<RuleAllocation>>(serializer.Serialize(actions["split"]));
        split.ItemsSource=allocations;
        var splitPane=new DockPanel{Margin=new Thickness(7,0,0,0)};
        var splitBar=DesktopChrome.Bar();ReviewDock(splitPane,splitBar);
        ReviewDock(splitBar,Btn("Remove",()=>{split.CancelEdit();allocations.Remove(split.SelectedItem as RuleAllocation);split.Items.Refresh();}),Dock.Right);
        ReviewDock(splitBar,Btn("+ Line",()=>{
            split.CommitEdit();split.CommitEdit(DataGridEditingUnit.Row,true);
            var a=new RuleAllocation{category="",value=""};allocations.Add(a);split.Items.Refresh();split.SelectedItem=a;split.ScrollIntoView(a);
        }),Dock.Right);
        splitBar.Children.Add(DesktopChrome.Section("Split instead"));
        var splitHelp=Label("Fixed first, then %. Use * for the balance.");splitHelp.TextWrapping=TextWrapping.Wrap;
        ReviewDock(splitPane,splitHelp,Dock.Bottom);splitPane.Children.Add(split);
        var rename=RuleInput("Set payee",fresh?"":(string)actions["payee"],196);
        string fallback=String.IsNullOrEmpty(pickedCategory)||pickedCategory=="Uncategorised"||pickedCategory.StartsWith("Split:")?"":pickedCategory;
        var category=new ComboBox{IsEditable=true,ItemsSource=Categories,Text=fresh?fallback:(string)actions["category"],Width=196,Margin=new Thickness(2),MinHeight=25};
        AutomationProperties.SetName(category,"Assign category");
        var sub=RuleInput("Subcategory",fresh?"":(string)actions["subcategory"],173);
        var tags=RuleInput("Tags",fresh?"":String.Join(", ",Core.Arr(actions["tags"])),173);
        var recurring=RuleInput("Match recurring name",fresh?"":(string)actions["recurring"],196);
        var flag=new CheckBox{Content="Flag for review",IsChecked=!fresh&&(bool)actions["flag"],Margin=new Thickness(5),VerticalAlignment=VerticalAlignment.Center};
        var transfer=new CheckBox{Content="Suggest transfer",IsChecked=!fresh&&(bool)actions["transfer"],Margin=new Thickness(5),VerticalAlignment=VerticalAlignment.Center};
        var actGrid=new Grid();actGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(104)});
        actGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(202)});
        actGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(110)});
        actGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(180)});
        Action<int,UIElement[]> lineAt=(n,items)=>{
            actGrid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            for(int i=0;i<items.Length;i++){Grid.SetRow(items[i],n);Grid.SetColumn(items[i],i);actGrid.Children.Add(items[i]);}
        };
        lineAt(0,new UIElement[]{Label("Set payee"),rename,Label("Tags (comma)"),tags});
        lineAt(1,new UIElement[]{Label("Category"),category,Label("Subcategory"),sub});
        lineAt(2,new UIElement[]{Label("Match bill/pay"),recurring,Label("On import"),transfer});
        lineAt(3,new UIElement[]{Label("Review"),flag});
        var left=new DockPanel();ReviewDock(left,DesktopChrome.Section("Actions     ·     Leave unused fields blank"));left.Children.Add(actGrid);
        var both=new DockPanel();ReviewDock(both,left,Dock.Left);both.Children.Add(splitPane);
        ReviewDock(root,new ScrollViewer{Content=both,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
        var command=new DockPanel{Margin=new Thickness(0,5,0,3)};ReviewDock(root,command);
        var outcome=Label("Preview checks this account. Saving a rule leaves past postings unchanged.");outcome.TextWrapping=TextWrapping.Wrap;
        var results=ReviewGrid("Historical preview","Date","Date","92","Payee","Payee","163","Amount","Amount","-94","Current","Category","153","Proposal","Change","*","Status","State","160");
        results.SelectionMode=DataGridSelectionMode.Extended;
        var footer=new DockPanel();ReviewDock(root,footer,Dock.Bottom);
        var full=Label("");full.TextWrapping=TextWrapping.Wrap;full.MaxHeight=60;
        var cancel=Btn("Cancel",w.Close);cancel.IsCancel=true;ReviewDock(footer,cancel,Dock.Right);
        var save=Btn("Save rule",delegate{});ReviewDock(footer,save,Dock.Right);
        var apply=Btn("Apply to selected…",delegate{});ReviewDock(footer,apply,Dock.Right);footer.Children.Add(full);
        root.Children.Add(results);
        Func<object> draft=()=>{
            conditions.CommitEdit();conditions.CommitEdit(DataGridEditingUnit.Row,true);
            split.CommitEdit();split.CommitEdit(DataGridEditingUnit.Row,true);
            return new{id=fresh||copy?0L:Core.Num(prior["id"]),name=name.Text.Trim(),priority=Int32.Parse(order.Text),enabled=enabled.IsChecked==true,
                conditions=terms,actions=new{payee=rename.Text.Trim(),category=category.Text.Trim(),subcategory=sub.Text.Trim(),recurring=recurring.Text.Trim(),
                    flag=flag.IsChecked==true,transfer=transfer.IsChecked==true,split=allocations,
                    tags=tags.Text.Split(',').Select(t=>t.Trim()).Where(t=>t!="").Distinct().ToArray()}};
        };
        string previewed=null,stamp=null;string initial=serializer.Serialize(draft());
        Action preview=()=>{
            var rule=draft();var data=RuleRequest(account,"preview_rule","rule",rule);
            var proposals=Core.Arr(data["rows"]).Select(Core.Dict).Select(d=>new ProposedEdit{Data=d}).ToList();
            var collisions=Core.Arr(data["conflicts"]);
            results.ItemsSource=proposals;previewed=serializer.Serialize(rule);stamp=(string)data["stamp"];
            outcome.Text=proposals.Count+(proposals.Count==1?" match":" matches")+"   ·   "+proposals.Count(v=>v.State=="Available")+" editable"+
                (collisions.Length>0?"   ·   Conflicts with "+String.Join(", ",collisions):"   ·   Protected postings stay unchanged");
            outcome.Foreground=Appearance.Get(collisions.Length>0?"Warning":"Ink");
            save.IsEnabled=true;apply.IsEnabled=!fresh&&!copy&&previewed==initial&&enabled.IsChecked==true;
            if(results.Items.Count>0)results.SelectedIndex=0;
        };
        results.SelectionChanged+=(s,e)=>{var row=results.SelectedItem as ProposedEdit;full.Text=row==null?"":row.State+"   ·   "+row.Change;full.ToolTip=full.Text;};
        var run=Btn("_Preview history",preview);
        ReviewDock(command,run,Dock.Left);command.Children.Add(outcome);save.IsEnabled=false;apply.IsEnabled=false;
        Action stale=()=>{
            if(previewed==null)return;previewed=null;save.IsEnabled=false;apply.IsEnabled=false;
            results.ItemsSource=null;outcome.Text="Rule changed. Preview again to check affected postings.";
        };
        foreach(var box in new[]{name,order,sub,rename,tags,recurring})box.TextChanged+=(s,e)=>stale();
        category.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((s,e)=>stale()));
        foreach(var box in new[]{flag,enabled,transfer})box.Click+=(s,e)=>stale();
        foreach(var g in new[]{split,conditions})g.CellEditEnding+=(s,e)=>stale();
        foreach(var b in Controls<Button>(bar).Concat(Controls<Button>(splitBar)))b.Click+=(s,e)=>stale();
        save.Click+=(s,e)=>Safe(()=>{
            var rule=draft();if(previewed!=serializer.Serialize(rule))throw new Exception("Preview the revised rule first.");
            RuleRequest(account,"save_rule","rule",rule,"revision",state["revision"],"approve",true);w.Close();
        });
        apply.Click+=(s,e)=>Safe(()=>{
            if(previewed!=serializer.Serialize(draft())||previewed!=initial)throw new Exception("Preview the saved rule first.");
            var selected=results.SelectedItems.Cast<ProposedEdit>().ToArray();
            if(selected.Length==0||selected.Any(v=>v.State!="Available"))throw new Exception("Select only available rows.");
            if(MessageBox.Show(w,"Apply this rule to "+selected.Length+" selected postings? Check or reverse the changes in Audit trail.","Apply rule",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            RuleRequest(account,"apply_rule","rule_id",prior["id"],"entry_ids",selected.Select(r=>r.Data["id"]).ToArray(),"stamp",stamp,"approve",true);w.Close();
        });
        w.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F5){e.Handled=true;Safe(preview);}};
        return w;
    }
 }
}
