using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    // Structural rows only. Rust supplies the numbers, including parent caps,
    // the exact split posting IDs and months where actuals are unknown.
    readonly HashSet<string> foldedAnnual=new HashSet<string>();
    readonly List<AnnualLine> annualTree=new List<AnnualLine>();
    static string AnnualBasis(string source,bool cycle=false){
        if(cycle&&source=="this_month")return "Cycle override";
        if(cycle&&source=="monthly_default")return "Shared default";
        if(source=="this_month")return "Month override";
        if(source=="scenario")return "Scenario override";
        return source=="cap"?"Group cap":source=="subtotal"?"Subtotal":Basis(source);
    }
    // Match SQLite NOCASE, including its treatment of non-ASCII names.
    static string AnnualKey(string flow,string name){
        return flow+" / "+new String(name.Select(c=>c>='A'&&c<='Z'?(char)(c+32):c).ToArray());
    }
    void ReadAnnualTree(Dictionary<string,object> sheet,AnnualMonth[] months,List<AnnualLine> summaries){
        annualTree.Clear();
        annualTree.AddRange(HouseholdTree(sheet,months,summaries));
    }
    static List<AnnualLine> HouseholdTree(Dictionary<string,object> sheet,AnnualMonth[] months,List<AnnualLine> summaries){
        var parents=new Dictionary<string,AnnualLine>();
        var nodes=new List<AnnualLine>();
        foreach(var d in Core.Arr(sheet["groups"]).Concat(Core.Arr(sheet["rows"])).Select(Core.Dict)){
            string name=(string)d["category"],flow=(string)d["flow"];
            bool group=Equals(d["kind"],"group");
            var cells=Core.Arr(d["cells"]);
            var line=new AnnualLine{Category=name,Flow=flow,IsGroup=group,
                Caption=new AnnualValue{Label=true,Group=group,Top=name.Split(new[]{" / "},StringSplitOptions.None).Last(),
                    Hint=flow+"    "+name+(group?"    ·    Read-only subtotal":"")},
                Total=AnnualValue.Amount(d["totals"],false,true,name+"   ·   Year total"),
                Cells=months.Select((m,i)=>AnnualValue.Amount(cells[i],false,false,name+"   ·   "+m.Display+"   ·   "+m.Name,false,m.Fixed)).ToArray()};
            if(group){
                line.Total.Group=true;
                foreach(var value in line.Cells)value.Group=true;
                line.Caption.Bottom=line.Cells.Any(c=>c.Source=="cap")?"Includes group cap":null;
                parents.Add(AnnualKey(flow,name),line);
            }
            nodes.Add(line);
        }
        foreach(var node in nodes){
            int split=node.Category.LastIndexOf(" / ",StringComparison.Ordinal);
            AnnualLine parent;
            if(!node.IsGroup&&parents.TryGetValue(AnnualKey(node.Flow,node.Category),out parent)){
                node.Caption.Bottom="Direct category";
            }else if(split<0||!parents.TryGetValue(AnnualKey(node.Flow,node.Category.Substring(0,split)),out parent)){
                parent=summaries[node.Flow=="Income"?0:1];
            }
            parent.Children.Add(node);
        }
        var tree=new List<AnnualLine>();
        foreach(var root in summaries){
            // Avoid an identical "Income" band under the household Income line.
            var only=root.Children.Count==1?root.Children[0]:null;
            if(only!=null&&only.IsGroup&&only.Category==root.Category&&only.Flow=="Income"){
                root.Children.Clear();root.Children.AddRange(only.Children);
            }
            AppendAnnual(root,null,0,tree);
        }
        return tree;
    }
    static void AppendAnnual(AnnualLine row,AnnualLine parent,int depth,List<AnnualLine> tree){
        row.Parent=parent;
        row.Caption.Expandable=row.Children.Count!=0;
        row.Caption.Indent=new Thickness(Math.Min(78,depth*15)+(row.Caption.Expandable?0:21),0,4,0);
        tree.Add(row);
        foreach(var child in row.Children.OrderBy(x=>x.Caption.Top,StringComparer.CurrentCultureIgnoreCase))
            AppendAnnual(child,row,depth+1,tree);
    }
    List<AnnualLine> VisibleAnnualLines(){
        var visible=new List<AnnualLine>();
        foreach(var row in annualTree){
            var p=row.Parent;
            while(p!=null&&!foldedAnnual.Contains(p.Key))p=p.Parent;
            if(p!=null)continue;
            row.Caption.Expanded=!foldedAnnual.Contains(row.Key);
            visible.Add(row);
        }
        return visible;
    }
    void FoldAnnual(AnnualLine line,bool collapse,int column){
        if(line==null||line.Children.Count==0||foldedAnnual.Contains(line.Key)==collapse)return;
        if(collapse)foldedAnnual.Add(line.Key);else foldedAnnual.Remove(line.Key);
        loadingAnnual=true;
        try{
            annualGrid.ItemsSource=VisibleAnnualLines();
            var cell=new DataGridCellInfo(line,annualGrid.Columns[column]);
            annualGrid.CurrentCell=cell;annualGrid.SelectedCells.Clear();annualGrid.SelectedCells.Add(cell);
        }finally{loadingAnnual=false;}
        AnnualSelectionChanged();FocusAnnual();
    }
    void AnnualTreeCommands(){
        annualGrid.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((s,e)=>{
            var toggle=e.OriginalSource as ToggleButton;
            if(toggle==null||toggle.Name!="AnnualExpander")return;
            var cell=AnnualCellAt(toggle);if(cell==null)return;
            var line=cell.DataContext as AnnualLine;
            if(line==null)return;
            e.Handled=true;Safe(()=>FoldAnnual(line,line.Caption.Expanded,0));
        }));
        annualGrid.PreviewKeyDown+=(s,e)=>{
            if(e.Handled||Keyboard.Modifiers!=ModifierKeys.None)return;
            var line=SelectedLine;if(line==null||line.Children.Count==0)return;
            int column=YearCell.Column.DisplayIndex;
            bool collapse=e.Key==Key.Subtract||e.Key==Key.OemMinus||(column==0&&e.Key==Key.Left&&line.Caption.Expanded);
            bool expand=e.Key==Key.Add||e.Key==Key.OemPlus||(column==0&&e.Key==Key.Right&&!line.Caption.Expanded);
            if(e.Key!=Key.Space&&!collapse&&!expand)return;
            e.Handled=true;
            if(!e.IsRepeat)Safe(()=>FoldAnnual(line,e.Key==Key.Space?line.Caption.Expanded:collapse,column));
        };
    }
 }
}
