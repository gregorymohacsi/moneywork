using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Data;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class ImportRow {
    public Map Advice;
    public Map[] Matches=new Map[0];
    public int? Target;
    public bool Accepted,ExplicitChoice;
    public bool HasRule{get{return Advice!=null&&!Equals(Core.Dict(Advice["change"])["rule"],"");}}
    public bool Exception{get{return Advice==null?Status!="duplicate":(bool)Advice["exception"];}}
    public string StagedCategory{get{
        if(!Accepted||Advice==null)return null;
        var a=Core.Dict(Advice["change"]);
        var target=Target.HasValue?Matches[Target.Value]:null;
        if(target!=null&&!Equals(target["kind"],"Scheduled"))return Equals(target["kind"],"Manual")?(string)target["category"]:"Transfer";
        if(Core.Arr(a["parts"]).Length!=0)return "Split allocation";
        if(!Equals(a["category"],""))return (string)a["category"];
        return target==null?null:(string)target["category"];
    }}
    public string Score{get{return Advice==null||Core.Num(Advice["confidence"])==0?"—":Advice["confidence"]+"%";}}
    public string ProposalName{get{
        if(Advice==null)return Status=="duplicate"?"Already posted":Status;
        if(Matches.Length>0)return (string)Matches[Target??0]["kind"];
        var a=Core.Dict(Advice["change"]);
        return !Equals(a["rule"],"")?(string)a["rule"]:Equals(Advice["group"],"Categorised")?"Category":Status=="possible_duplicate"?"Check repeat":"Unmatched";
    }}
    public string ProposalLabel{get{return (Exception?"!  ":"")+ProposalName;}}
    public bool InGroup(string filter){
        if(filter=="All")return true;
        if(filter=="Exceptions")return Exception;
        if(filter=="Duplicates")return Status.Contains("duplicate")||Status.Contains("ID");
        if(Advice==null)return false;
        if(filter=="Categorised")return (bool)Advice["auto_category"];
        if(filter=="Matched")return Matches.Any(m=>Equals(m["kind"],"Scheduled")||Equals(m["kind"],"Manual"));
        if(filter=="Transfers")return Matches.Any(m=>Equals(m["kind"],"Transfer")||Equals(m["kind"],"Card repayment"));
        return Equals(Advice["group"],filter);
    }
    public void BindAdvice(Map raw){
        if(raw.ContainsKey("advice")){
            Advice=Core.Dict(raw["advice"]);Matches=Core.Arr(Advice["choices"]).Select(Core.Dict).ToArray();
            var a=Core.Dict(Advice["change"]);
            if(Matches.Length!=0||!Equals(a["conflict"],"")||(bool)a["flag"]||(bool)a["transfer"]||!Equals(a["recurring"],""))Include=false;
        }
        Decision=Include?"Keep as new":Advice!=null?"Undecided":Status=="duplicate"?"Already posted":Status;
    }
 }
 partial class MainWindow {
    static string ProposedChange(Map a){
        var parts=new List<string>();
        if(!Equals(a["rule"],""))parts.Add("Rule   "+a["rule"]);
        if(!Equals(a["payee"],""))parts.Add("Payee   "+a["payee"]);
        if(!Equals(a["category"],""))parts.Add((string)a["category"]);
        foreach(var o in Core.Arr(a["parts"]).Select(Core.Arr))parts.Add(o[0]+"  "+Core.Money(o[1]));
        foreach(var t in Core.Arr(a["tags"]))parts.Add("#"+t);
        if((bool)a["flag"])parts.Add("Flag for review");
        if((bool)a["transfer"])parts.Add("Suggest transfer");
        if(!Equals(a["recurring"],""))parts.Add("Match "+a["recurring"]);
        if(!Equals(a["conflict"],""))parts.Add((string)a["conflict"]);
        return String.Join("   ·   ",parts);
    }
    static bool SameChoice(Map a,Map b){
        return Equals(a["kind"],b["kind"])&&Equals(a["key"],b["key"])&&Equals(a["source"],b["source"])&&Equals(a["date"],b["date"]);
    }
    void ReviewFilters(Panel host,DataGrid grid,List<ImportRow> rows,Map summary,Action show){
        var band=new DockPanel{Margin=new Thickness(0,1,0,3)};
        var searchBox=new TextBox{Width=123,Margin=new Thickness(3,2,3,2),MinHeight=24,VerticalContentAlignment=VerticalAlignment.Center,ToolTip="Find payee, category, match or memo (Ctrl+F)"};
        AutomationProperties.SetName(searchBox,"Filter statement");
        var columns=Btn("Columns",delegate{});
        var menu=new ContextMenu();columns.ContextMenu=menu;
        foreach(var col in grid.Columns.Where(x=>!Equals(x.Header,"Payee")&&!Equals(x.Header,"Decision"))){
            var column=col;
            var visible=new MenuItem{Header=col.Header,IsCheckable=true,IsChecked=true};
            visible.Click+=(s,e)=>{grid.Tag="manual";column.Visibility=visible.IsChecked?Visibility.Visible:Visibility.Collapsed;};
            menu.Opened+=(s,e)=>visible.IsChecked=column.Visibility==Visibility.Visible;
            menu.Items.Add(visible);
        }
        columns.Click+=(s,e)=>{menu.PlacementTarget=columns;menu.IsOpen=true;};
        foreach(var control in new FrameworkElement[]{columns,searchBox,Label("Find")}){DockPanel.SetDock(control,Dock.Right);band.Children.Add(control);}
        var group=new WrapPanel();band.Children.Add(group);
        string filter="All";var buttons=new List<Button>();
        Action refresh=()=>{
            grid.CommitEdit();grid.CommitEdit(DataGridEditingUnit.Row,true);
            var q=searchBox.Text.Trim();
            var view=CollectionViewSource.GetDefaultView(rows);
            view.Filter=item=>{var r=(ImportRow)item;return r.InGroup(filter)&&(q==""||Includes(r.Payee,q)||Includes(r.PostingCategory,q)||Includes(r.ProposalName,q)||Includes((string)Core.Dict(r.Entry)["memo"],q));};
            foreach(var b in buttons){bool active=(string)b.Tag==filter;b.FontWeight=active?FontWeights.Bold:FontWeights.Normal;b.BorderBrush=Appearance.Get(active?"Accent":"Line");}
            if(grid.Items.Count>0){grid.SelectedIndex=0;grid.ScrollIntoView(grid.SelectedItem);}
            show();
        };
        foreach(string name in new[]{"All","Exceptions","Matched","Categorised","Transfers","Duplicates","Unmatched"}){
            string key=name;
            var b=Btn(name+"  "+(name=="All"?rows.Count:summary.ContainsKey(name)?Core.Num(summary[name]):0),()=>{filter=key;refresh();});
            b.Tag=key;b.Padding=new Thickness(5,1,5,1);
            b.ToolTip="Filter proposals. Groups can overlap. Import includes decisions in every group.";
            if(name=="All"){b.FontWeight=FontWeights.Bold;b.BorderBrush=Appearance.Get("Accent");}
            buttons.Add(b);group.Children.Add(b);
        }
        searchBox.TextChanged+=(s,e)=>refresh();
        grid.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;searchBox.Focus();searchBox.SelectAll();}};
        host.Children.Add(band);
    }
 }
}
