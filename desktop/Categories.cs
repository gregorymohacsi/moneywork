using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;

namespace Moneywork {
 partial class MainWindow {
    const string PathSep=" / ";
    class CategoryNode {
        public string Path{get;set;} public string Flow{get;set;} public string Group{get;set;}
        public long Uses{get;set;} public long Targets{get;set;}
        public string Label{get{return new string(' ',4*(Path.Split(new[]{PathSep},StringSplitOptions.None).Length-1))+Leaf(Path);}}
        public bool Locked{get{return SamePath(Path,"Uncategorised");}}
    }
    static string ParentPath(string path){int i=path.LastIndexOf(PathSep,StringComparison.Ordinal);return i<0?"":path.Substring(0,i);}
    static string Leaf(string path){int i=path.LastIndexOf(PathSep,StringComparison.Ordinal);return i<0?path:path.Substring(i+3);}
    static bool SamePath(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static bool InBranch(string path,string root){return String.IsNullOrEmpty(root)||SamePath(path,root)||path.StartsWith(root+PathSep,StringComparison.OrdinalIgnoreCase);}
    static string Moved(string value,string source,string dest){return !String.IsNullOrEmpty(value)&&InBranch(value,source)?dest+value.Substring(source.Length):value;}
    string[] Categories=new[]{"Uncategorised"};
    Dictionary<string,object> catalog;
    List<CategoryNode> nodes=new List<CategoryNode>();
    EntryForm categoryEditor;
    // The ledger scrollbar template can leave star columns at their minimum width.
    static Action FillLedgerColumn(DataGrid grid,int index,double minimum){
        grid.EnableColumnVirtualization=false;
        var column=grid.Columns[index];
        column.MinWidth=minimum;
        Action fit=()=>{
            if(grid.ActualWidth<1)return;
            var other=grid.Columns.Where(c=>c!=column&&c.Visibility==Visibility.Visible).Sum(c=>c.Width.Value);
            double width=Math.Max(minimum,Math.Floor(grid.ActualWidth-other-SystemParameters.VerticalScrollBarWidth-4));
            if(!column.Width.IsAbsolute||Math.Abs(column.Width.Value-width)>.5)column.Width=width;
        };
        grid.SizeChanged+=(s,e)=>fit();
        return fit;
    }
    void ReadCategories(){
        catalog=Core.Dict(Core.Call(Core.Req("categories")));
        nodes=Core.Arr(catalog["rows"]).Select(Core.Dict).Select(r=>new CategoryNode{
            Path=(string)r["path"],Flow=(string)r["flow"],Group=(string)r["group"],
            Uses=Core.Num(r["uses"]),Targets=Core.Num(r["targets"])}).ToList();
        Categories=nodes.OrderBy(n=>!n.Locked).Select(n=>n.Path).ToArray();
    }
    string CategoryFlow(string path){
        var n=nodes.FirstOrDefault(x=>SamePath(x.Path,path));
        return n!=null?n.Flow:InBranch(path??"","Income")?"Income":"Expense";
    }
    string ReportGroup(string path){
        for(string p=path;p!="";p=ParentPath(p)){
            var item=nodes.FirstOrDefault(n=>SamePath(n.Path,p));
            if(item!=null&&item.Group!="")return item.Group;
        }
        return path.Split(new[]{PathSep},StringSplitOptions.None)[0];
    }
    void NewCategoryLink(EntryForm owner,ComboBox category,Func<string> flow,ComboBox targetFlow){
        var add=Btn("New category or subcategory...",()=>{
            var parent=nodes.FirstOrDefault(n=>!n.Locked&&SamePath(n.Path,category.Text)&&n.Flow==flow());
            CategoryForm(owner,"new","",parent==null?"":parent.Path,flow(),path=>{
                category.ItemsSource=Categories;category.SelectedItem=path;category.Text=path;
                if(targetFlow!=null)targetFlow.SelectedItem=CategoryFlow(path);
                category.Focus();
            });
        });
        add.HorizontalAlignment=HorizontalAlignment.Left;add.Name="NewCategory";
        add.ToolTip="Save a category independently, then continue this form.";
        if(targetFlow!=null)DesktopChrome.Tool(add,DesktopChrome.Add);
        owner.Detail(add);
    }
    void CategoryForm(Window owner,string op,string source,string parent,string flow,Action<string> done){
        bool create=op=="new",remove=op=="delete",merge=op=="merge";
        var current=nodes.FirstOrDefault(n=>SamePath(source,n.Path));
        var expected=catalog;
        string title=create?"New category or subcategory":remove?"Delete unused category":merge?"Merge categories":"Rename or move category";
        var f=categoryEditor=new EntryForm(title,create?"Save a category for this money file. No budget amount is required.":source){Width=548};
        if(owner.IsLoaded)f.Owner=owner;
        var name=new TextBox{Name="CategoryName",Text=create?"":Leaf(source),MaxLength=100};
        var type=Choice("CategoryFlow",new[]{"Income","Expense"},flow);
        var pick=new ComboBox{Name="CategoryParent",MaxDropDownHeight=300,IsTextSearchEnabled=true};
        var group=new ComboBox{Name="ReportGroup",IsEditable=true,ItemsSource=nodes.Select(n=>n.Group).Where(g=>g!="").Distinct().OrderBy(g=>g).ToList(),Text=create?"":current.Group};
        var note=DesktopType.Text("MWHelper","");note.TextWrapping=TextWrapping.Wrap;
        string top="(Top level)";
        var choices=nodes.Where(n=>!n.Locked&&(create||(!InBranch(n.Path,source)&&(n.Flow==flow||SamePath(n.Path,parent))))).ToList();
        if(!create)type.IsEnabled=false;
        if(merge){
            pick.ItemsSource=choices.Where(n=>n.Flow==flow).Select(n=>n.Path).ToList();
            f.Field("_Move into",pick);
        }else if(!remove){
            f.Field("_Name",name);f.Field("_Parent category",pick);f.Field("_Type",type);f.Field("_Report group",group);
            pick.ItemsSource=new[]{top}.Concat(choices.Select(n=>n.Path)).ToList();
            pick.SelectedItem=parent;if(pick.SelectedIndex<0)pick.SelectedIndex=0;
            Action preview=()=>{
                string selected=(string)pick.SelectedItem;
                if(pick.SelectedIndex>0)type.SelectedItem=CategoryFlow(selected);
                else if(!create)type.SelectedItem=flow;
                type.IsEnabled=create&&pick.SelectedIndex==0;
                note.Text="Path    "+(pick.SelectedIndex>0?selected+PathSep:"")+name.Text.Trim()+
                    "\nLeave Report group blank to inherit the parent’s group or use the top category.";
            };
            pick.SelectionChanged+=(s,e)=>preview();name.TextChanged+=(s,e)=>preview();preview();f.Detail(note);
        }
        if(!create){
            var impact=Label(remove?"Delete this unused category from this file?":merge?
              "The original category will disappear. Its transactions, split shares, bills and rules will use the destination.":
              "Changing the path also moves all subcategories, transactions, split shares, bills, rules and targets. Amounts stay the same.");
            impact.Text+="\n"+current.Uses+" references in this branch, including "+current.Targets+" budget references.";
            impact.TextWrapping=TextWrapping.Wrap;f.Detail(impact);
        }
        f.Finish(remove?"Delete category":merge?"Merge categories":"Save category",()=>{
            if(merge&&pick.SelectedItem==null)throw new Exception("Choose the destination.");
            string dest=merge?(string)pick.SelectedItem:remove?ParentPath(source):(pick.SelectedIndex>0?pick.SelectedItem+PathSep:"")+name.Text.Trim();
            if(!merge&&!remove&&(name.Text.Trim()==""||name.Text.Trim().Contains("/")))throw new Exception("Select a parent above and enter just the new name.");
            Core.Call(Core.Req("change_category","expected",expected,"operation",op,"source",source,
                "parent",remove?"":ParentPath(dest),"name",remove?"":Leaf(dest),"flow",(string)type.SelectedItem,"group",group.Text.Trim()));
            return ()=>Safe(()=>{
                if(!create){
                    branch=Moved(branch,source,dest);registerScope.Category=Moved(registerScope.Category,source,dest);
                    spendCategory=Moved(spendCategory,source,dest);activityPath=Moved(activityPath,source,dest);
                    if(String.IsNullOrEmpty(spendCategory))spendCategory=null;
                    HideInspector();LoadAccounts();if(tabs.SelectedIndex==2)RefreshForecast();
                }else{ReadCategories();if(tabs.SelectedIndex==0&&!inAnnual)RefreshBudget();}
                done(dest);
            });
        });
        if(remove)f.StartWith(Controls<Button>(f).Single(b=>b.IsCancel));
        f.Closed+=(s,e)=>categoryEditor=null;
        if(!App.Smoke)f.ShowDialog();
    }
    void ManageCategories(){
        if(inlineDraft!=null)throw new Exception("Finish or cancel the open register entry before reorganising categories.");
        ReadCategories();
        var f=new EntryForm("Manage categories","Select a category to plan or report on it. Drag onto a parent to review a move."){Width=810};
        var filter=new TextBox{Name="FindCategory"};
        var view=Choice("CategoryView",new[]{"All","Expense","Income","Unused"},"All");
        var tools=new DockPanel();view.Width=128;DockPanel.SetDock(view,Dock.Right);tools.Children.Add(view);
        tools.Children.Add(Label("Find"));tools.Children.Add(filter);AutomationProperties.SetName(filter,"Find a category or report group");
        f.Detail(tools);
        var grid=GridBase();grid.Name="CategoryList";grid.AutoGenerateColumns=false;grid.Height=Math.Max(154,Math.Min(330,SystemParameters.WorkArea.Height-380));
        grid.HeadersVisibility=DataGridHeadersVisibility.Column;ApplyLedgerSurface(grid);
        AddColumn(grid,"Category","Label",new DataGridLength(1,DataGridLengthUnitType.Star),false);
        AddColumn(grid,"Type","Flow",90,false);AddColumn(grid,"Report group","Group",170,false);AddColumn(grid,"Uses","Uses",66,false);
        foreach(var c in grid.Columns)c.CanUserSort=false;
        FillLedgerColumn(grid,0,270);
        var names=new Style(typeof(TextBlock),DesktopType.Role("MWCellText"));
        names.Setters.Add(new Setter(ToolTipProperty,new System.Windows.Data.Binding("Path")));
        ((DataGridTextColumn)grid.Columns[0]).ElementStyle=names;
        f.Detail(grid);
        var info=Label("");info.TextWrapping=TextWrapping.Wrap;f.Detail(info);
        Func<CategoryNode> chosen=()=>grid.SelectedItem as CategoryNode;
        Action<string> select=p=>{
            string find=filter.Text.Trim(),kind=(string)view.SelectedItem;
            var visible=nodes.Where(n=>(kind=="All"||kind==n.Flow||(kind=="Unused"&&n.Uses==0))&&
                (n.Path.IndexOf(find,StringComparison.OrdinalIgnoreCase)>=0||n.Group.IndexOf(find,StringComparison.OrdinalIgnoreCase)>=0)).ToList();
            grid.ItemsSource=visible;grid.SelectedItem=visible.FirstOrDefault(n=>SamePath(n.Path,p))??visible.FirstOrDefault();
            if(grid.SelectedItem!=null)grid.ScrollIntoView(grid.SelectedItem);
        };
        Action<string> saved=p=>{filter.Clear();view.SelectedIndex=0;select(p);grid.Focus();};
        var actions=new WrapPanel();f.Detail(actions);
        Func<string,Action,Button> command=(label,run)=>{var b=Btn(label,run);actions.Children.Add(b);return b;};
        command("_New...",()=>CategoryForm(f,"new","","",Equals(view.SelectedItem,"Income")?"Income":"Expense",saved));
        var sub=command("New _subcategory...",()=>CategoryForm(f,"new","",chosen().Path,chosen().Flow,saved));
        Action edit=()=>{var n=chosen();if(n!=null&&!n.Locked)CategoryForm(f,"edit",n.Path,ParentPath(n.Path),n.Flow,saved);};
        var modify=command("Rename / _move...",edit);
        var merge=command("Merge...",()=>CategoryForm(f,"merge",chosen().Path,"",chosen().Flow,saved));
        var delete=command("Delete...",()=>CategoryForm(f,"delete",chosen().Path,"",chosen().Flow,saved));
        var plan=command("_Plan...",()=>{string path=chosen().Path;f.Close();OpenMonthly(false);branch=path;RefreshBudget();EditTarget(true,path);});
        var report=command("_Report",()=>{string path=chosen().Path;f.Close();OpenActivity("Category","All",false,path);});
        Action update=()=>{
            var n=chosen();bool available=n!=null&&!n.Locked;
            bool leaf=available&&!nodes.Any(x=>x!=n&&InBranch(x.Path,n.Path));
            plan.IsEnabled=report.IsEnabled=n!=null;sub.IsEnabled=modify.IsEnabled=available;
            merge.IsEnabled=leaf&&n.Targets==0;delete.IsEnabled=leaf&&n.Uses==0;
            info.Text=n==null?"No matches":n.Path+"    ·    "+n.Targets+" budget references    ·    "+(n.Locked?"System category":!leaf?"Includes subcategories":n.Uses>0?"In use":"Unused");
        };
        grid.SelectionChanged+=(s,e)=>update();update();
        filter.TextChanged+=(s,e)=>select("");view.SelectionChanged+=(s,e)=>select("");
        OpenRowOnActivate(grid,edit);
        InstallCategoryDrag(grid,(from,to)=>CategoryForm(f,"edit",from.Path,to.Path,from.Flow,saved));
        var current=categoriesGrid.SelectedItem as BudgetCategory;
        select(branch!=""?branch:current==null?"":current.Name);
        f.CloseOnly();f.StartWith(filter);Present(f);
    }
    void InstallCategoryDrag(DataGrid grid,Action<CategoryNode,CategoryNode> review){
        grid.AllowDrop=true;
        Func<DependencyObject,CategoryNode> row=o=>{var r=ItemsControl.ContainerFromElement(grid,o) as DataGridRow;return r==null?null:r.Item as CategoryNode;};
        Point start=new Point();CategoryNode pending=null;
        grid.PreviewMouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(grid);pending=row(e.OriginalSource as DependencyObject);};
        grid.PreviewMouseMove+=(s,e)=>{
            if(e.LeftButton!=MouseButtonState.Pressed||pending==null||pending.Locked)return;
            var d=e.GetPosition(grid)-start;
            if(Math.Abs(d.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(d.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            var item=pending;pending=null;DragDrop.DoDragDrop(grid,new DataObject(typeof(CategoryNode),item),DragDropEffects.Move);
        };
        DragEventHandler drag=(s,e)=>{
            var from=e.Data.GetData(typeof(CategoryNode)) as CategoryNode;var to=row(e.OriginalSource as DependencyObject);
            bool ok=from!=null&&nodes.Contains(from)&&to!=null&&!to.Locked&&from.Flow==to.Flow&&!InBranch(to.Path,from.Path);
            e.Effects=ok?DragDropEffects.Move:DragDropEffects.None;e.Handled=true;
            if(ok&&e.RoutedEvent==DragDrop.DropEvent)Dispatcher.BeginInvoke(new Action(()=>Safe(()=>review(from,to))));
        };
        grid.DragOver+=drag;grid.Drop+=drag;
    }
 }
}
