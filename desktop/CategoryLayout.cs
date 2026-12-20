using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace Moneywork {
 partial class MainWindow {
    // Only real rows belong to the grid's Items. Headers never enter the
    // export, selection, chart, posting, or target-editing paths.
    class CategoryGridRow {
        public CategoryBand Side{get;set;}
        public CategoryBand Section{get;set;}
        public string Caption{get;set;}
        public Thickness Indent{get;set;}
        public void Reveal(){
            if(Side!=null)Side.Expanded=true;
            if(Section!=null)Section.Expanded=true;
        }
    }
    class CategoryBand : INotifyPropertyChanged {
        public DataGrid Owner{get;set;}
        public string Title{get;set;}
        public bool Summary{get;set;}
        readonly decimal?[] amounts;
        public bool Nested{get;set;}
        public IEnumerable<object> Cells{
            get{
                foreach(var column in Owner.Columns.OrderBy(c=>c.DisplayIndex)){
                    int i=Owner.Columns.IndexOf(column)-1;
                    yield return new{Column=column,Label=i<0,Inset=new Thickness(Nested?22:8,0,4,0),
                        Text=i<0?Title:i<amounts.Length&&amounts[i].HasValue?Core.Money(amounts[i].Value*100m):""};
                }
            }
        }
        public void Reorder(){
            if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Cells"));
        }
        public event PropertyChangedEventHandler PropertyChanged;
        bool expanded=true;
        public bool Expanded {
            get{return expanded;}
            set{
                if(expanded==value)return;
                expanded=value;
                var selected=Owner.SelectedItem as CategoryGridRow;
                if(!expanded&&selected!=null&&(selected.Side==this||selected.Section==this)){
                    Owner.SelectedItem=null;Owner.CurrentCell=new DataGridCellInfo();
                }
                if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Expanded"));
            }
        }
        public CategoryBand(DataGrid grid,string title,bool summary,params decimal?[] amounts){
            Owner=grid;Title=title;Summary=summary;
            this.amounts=amounts;
        }
    }
    static void CategoryText(DataGrid grid,string path){
        var column=(DataGridTextColumn)grid.Columns[0];
        column.Binding=new Binding("Caption");
        column.ClipboardContentBinding=new Binding(path);
        var style=new Style(typeof(TextBlock),column.ElementStyle);
        style.Setters.Add(new Setter(MarginProperty,new Binding("Indent")));
        style.Setters.Add(new Setter(ToolTipProperty,new Binding(path)));
        column.ElementStyle=style;
    }
    void InstallCategoryLayout(DataGrid grid){
        grid.GroupStyle.Add(new GroupStyle{ContainerStyle=(Style)FindResource("MWCategoryBand")});
        VirtualizingPanel.SetIsVirtualizingWhenGrouping(grid,true);
        VirtualizingPanel.SetScrollUnit(grid,ScrollUnit.Pixel);
        grid.ColumnReordered+=(s,e)=>{
            foreach(var band in grid.Items.OfType<CategoryGridRow>().SelectMany(x=>new[]{x.Side,x.Section}).Distinct())
                if(band!=null)band.Reorder();
        };
        grid.SelectionChanged+=(s,e)=>{var row=grid.SelectedItem as CategoryGridRow;if(row!=null)row.Reveal();};
        grid.PreviewKeyDown+=(s,e)=>{
            var toggle=e.OriginalSource as ToggleButton;
            if(toggle!=null&&toggle.Name=="FoldCategory"&&e.Key==System.Windows.Input.Key.Enter){
                toggle.IsChecked=toggle.IsChecked!=true;e.Handled=true;
            }
        };
    }
    static string HeadingPath(string path){
        int index=path.IndexOf(PathSep,StringComparison.Ordinal);
        return index<0?path:path.Substring(0,index);
    }
    // One definition for the category column on the budget and both reports.
    // Preserve complete paths on the models for filtering, clipboard and F2.
    void CategoryLayout<T>(DataGrid grid,List<T> items,Func<T,string> path,
        Func<string,List<T>,CategoryBand> subtotal) where T:CategoryGridRow {
        var view=CollectionViewSource.GetDefaultView(items);
        using(view.DeferRefresh()){
            if(grid==categoriesGrid){
                var side=new PropertyGroupDescription("Side");
                foreach(var group in items.Select(x=>x.Side).Distinct())side.GroupNames.Add(group);
                view.GroupDescriptions.Add(side);
            }
            foreach(var side in items.GroupBy(x=>x.Side)){
                foreach(var group in side.GroupBy(x=>HeadingPath(path(x)),StringComparer.OrdinalIgnoreCase)){
                    string root=group.Key;
                    bool children=group.Any(x=>!SamePath(root,path(x)));
                    bool merge=side.Key!=null&&SamePath(side.Key.Title,root)&&
                        side.All(x=>SamePath(HeadingPath(path(x)),root))&&!group.Any(x=>SamePath(root,path(x)));
                    var band=children&&!merge?subtotal(root,group.ToList()):new CategoryBand(grid,null,false);
                    band.Nested=side.Key!=null;
                    foreach(var row in group){
                        row.Section=band;
                        string name=path(row);
                        row.Caption=!children?name:SamePath(name,root)?name+" (direct)":name.Substring(root.Length+PathSep.Length);
                        row.Indent=new Thickness((side.Key==null?18:32)+(children&&!merge?16:0),0,0,0);
                    }
                }
            }
            view.GroupDescriptions.Add(new PropertyGroupDescription("Section"));
        }
        grid.ItemsSource=items;
    }
    void LayoutBudget(List<BudgetCategory> shown){
        var rows=shown.OrderByDescending(x=>x.IncomeFlag).ToList();
        foreach(var flow in rows.GroupBy(x=>x.Flow)){
            bool income=flow.Key=="Income";
            var sums=Core.Dict(workingTotals[income?"income":"expenses"]);
            var band=new CategoryBand(categoriesGrid,income?"Income":"Spending",true,null,
                branch==""?ReportMoney(sums["planned"]):null,branch==""?ReportMoney(sums["actual"]):null,
                null,branch==""?ReportMoney(sums["forecast"]):null);
            foreach(var row in flow)row.Side=band;
        }
        CategoryLayout(categoriesGrid,rows,x=>x.Name,(root,part)=>{
            Dictionary<string,object> allocation=null;
            if(!part[0].IncomeFlag&&(branch==""||SamePath(branch,root)))groups.TryGetValue(root,out allocation);
            return new CategoryBand(categoriesGrid,root,false,null,GroupPlan(part,allocation),
                ObservedMonth?(decimal?)part.Sum(x=>x.Actual):null,null,
                part.Any(x=>x.Observed||x.Baseline!=0)?(decimal?)part.Sum(x=>x.Baseline):null);
        });
    }
    void LayoutActivity(List<ActivityLine> lines){
        if(activity.Rows!="Category"){
            foreach(var line in lines)line.Caption=line.Name;
            activityGrid.ItemsSource=lines;return;
        }
        CategoryLayout(activityGrid,lines,x=>x.Name,(root,part)=>new CategoryBand(activityGrid,root,false,
            null,part.Sum(x=>x.Income),part.Sum(x=>x.Spent),part.Sum(x=>x.Net),
            part.Sum(x=>x.Previous),part.Sum(x=>x.Change)));
    }
 }
}
