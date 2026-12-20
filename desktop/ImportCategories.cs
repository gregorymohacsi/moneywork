using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Moneywork {
partial class ImportRow : INotifyPropertyChanged {
    public string Suggestion,Source,Family,Key;
    public int Index,FamilyCount;
    public string GroupKey {get{return Key??"single:"+Index;}}
    public bool Remember,Applied;
    string reviewed;
    public event PropertyChangedEventHandler PropertyChanged;
    public string ReviewedCategory {
        get{return reviewed;}
        set{
            if(reviewed==value)return;
            reviewed=value;Remember=false;Applied=false;
            NotifyCategory();
        }
    }
    public string PostingCategory {
        get{return ReviewedCategory??StagedCategory??Category;}
        set{
            if(value=="Transfer"||value=="Split allocation"||value!=null&&value.StartsWith("Split:"))return;
            if(Accepted&&Target.HasValue&&!Equals(Matches[Target.Value]["kind"],"Scheduled"))return;
            ReviewedCategory=value;
        }
    }
    public bool Eligible {get{return Include&&!Accepted&&!HasRule&&Status=="new"&&Category=="Uncategorised";}}
    public string CategoryHint {
        get{
            if(Accepted)return Target.HasValue?(string)Matches[Target.Value]["source"]:"Accepted";
            if(Remember)return "Remember on import";
            if(ReviewedCategory!=null&&!Applied)return "Edited";
            if(HasRule)return "Rule · preview";
            if(Status!="new")return "";
            if(Source=="transfer")return "Transfer?  Check";
            if(Source=="processor")return "Check individually";
            if(Source=="cash")return "Cash";
            if(Source=="statement")return "From statement";
            if(Suggestion==null)return "";
            string hint=Source=="saved"?"Saved rule":Source=="history"?"Past entries":Family??"Merchant";
            var name=Suggestion.Split('/').Last().Trim();
            return name+"  ·  "+hint+(FamilyCount>1?" ×"+FamilyCount:"");
        }
    }
    public string CategoryHelp {get{return (Suggestion==null?"":Suggestion+"  ·  ")+CategoryHint;}}
    public void NotifyCategory(){
        if(PropertyChanged!=null)foreach(string p in new[]{"PostingCategory","CategoryHint","CategoryHelp"})
            PropertyChanged(this,new PropertyChangedEventArgs(p));
    }
    public Dictionary<string,object> SetupPosting(){
        var copy=new Dictionary<string,object>(Core.Dict(Entry));
        copy["category"]=PostingCategory;return copy;
    }
}
partial class MainWindow {
    sealed class MerchantGroup {
        public List<ImportRow> Members;
        public long Cents {get{return checked((long)(Members.Sum(r=>r.Amount)*100m));}}
        public bool Unknown {get{return Members.Any(r=>r.Suggestion==null&&r.ReviewedCategory==null);}}
        public string Caption {get{
            var first=Members[0];
            return Core.SignedMoney(Cents)+"   ·   "+(first.Key==null?first.Date+"   ":"")+(first.Family??first.Payee)+"   ×"+Members.Count;
        }}
    }
    static List<MerchantGroup> MerchantGroups(List<ImportRow> rows){
        return rows.Where(r=>r.Eligible&&r.Source!="transfer"&&(r.ReviewedCategory==null||r.Applied))
            .GroupBy(r=>r.GroupKey)
            .Select(g=>new MerchantGroup{Members=g.ToList()})
            .OrderByDescending(g=>g.Unknown).ThenByDescending(g=>Math.Abs((decimal)g.Cents))
            .ThenBy(g=>g.Members[0].Index).ToList();
    }
    string[] ImportChoices(List<ImportRow> rows){
        return Categories.Concat(new[]{"Transport / Fuel","Dining / Cafes and restaurants"})
            .Concat(rows.SelectMany(r=>new[]{r.Category,r.Suggestion,r.ReviewedCategory}))
            .Concat(rows.Where(r=>r.Advice!=null).SelectMany(r=>r.Matches.Select(m=>(string)m["category"]).Concat(new[]{(string)Core.Dict(r.Advice["change"])["category"],"Transfer","Split allocation"})))
            .Where(name=>!String.IsNullOrWhiteSpace(name)).Distinct().ToArray();
    }
    static int[] RememberedRows(List<ImportRow> rows){
        return rows.Where(r=>r.Eligible&&r.Remember).Select(r=>r.Index).ToArray();
    }
    static void CheckProposals(List<ImportRow> rows,Dictionary<string,object> draft){
        var actual=ReviewRows(draft);
        if(actual.Count!=rows.Count||rows.Any(r=>{
            var now=actual[r.Index];
            return r.Suggestion!=now.Suggestion||r.Source!=now.Source||r.Key!=now.Key||r.Status!=now.Status;
        }))throw new Exception("The import preview has changed.");
    }
    EntryForm smokeMerchant;
    void EditMerchant(Window owner,DataGrid grid,List<ImportRow> rows,bool remember,Action update){
        var groups=MerchantGroups(rows);if(groups.Count==0)return;
        var form=new EntryForm("Set category by merchant","Included new rows only. Edits take effect when you import."){Width=570};
        if(owner.IsLoaded)form.Owner=owner;
        var merchants=new ComboBox{Name="MerchantGroups",DisplayMemberPath="Caption",ItemsSource=groups};
        form.Field("_Merchant",merchants);
        var names=new ListBox{Name="MerchantNames",MaxHeight=106};
        form.Field("_Payees",names);
        var category=new ComboBox{Name="MerchantCategory",IsEditable=true,ItemsSource=ImportChoices(rows)};
        form.Field("_Category",category);
        var save=new CheckBox{Name="RememberPayees",Content="_Remember these exact payees for this account",VerticalContentAlignment=VerticalAlignment.Center};
        if(remember)form.Field("Future imports",save);
        var explanation=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Appearance.Get("Muted")};
        form.Detail(explanation);
        merchants.SelectionChanged+=(s,e)=>{
            var g=merchants.SelectedItem as MerchantGroup;if(g==null)return;
            var r=g.Members[0];
            if(g.Members.Count==1){
                var memo=Core.Dict(r.Entry)["memo"] as string;
                names.ItemsSource=new[]{r.Payee+"   ·   "+r.Date+(String.IsNullOrWhiteSpace(memo)?"":"   ·   "+memo)};
            }else names.ItemsSource=g.Members.GroupBy(x=>x.Payee).Select(a=>a.Key+"   ×"+a.Count()).ToList();
            category.Text=r.Suggestion??"";
            save.IsChecked=false;save.IsEnabled=r.Key!=null;
            explanation.Text=(r.Key==null?"Individual decision. ":r.Source=="saved"?"Saved exact-payee rule. ":r.Source=="history"?"Same account and payee on at least two earlier dates. ":r.Family!=null?"Recognised merchant. ":"Exact payee. ")+
                g.Members.Count+" selected   ·   "+Core.SignedMoney(g.Cents);
        };
        merchants.SelectedItem=groups.FirstOrDefault(g=>g.Members.Contains(grid.SelectedItem as ImportRow))??groups[0];
        form.Finish("Apply to preview",()=>{
            string value=category.Text.Trim();
            if(value.Length==0||value.Equals("Transfer",StringComparison.OrdinalIgnoreCase)||value.Equals("Uncategorised",StringComparison.OrdinalIgnoreCase))
                throw new Exception("Choose a spending or income category.");
            var g=(MerchantGroup)merchants.SelectedItem;
            bool rule=remember&&save.IsEnabled&&save.IsChecked==true;
            return ()=>{
                var chosen=(DataGridComboBoxColumn)grid.Columns.Last();
                chosen.ItemsSource=ImportChoices(rows).Concat(new[]{value}).Distinct().ToArray();
                foreach(var r in g.Members){
                    r.ReviewedCategory=value;r.Applied=false;r.Remember=rule;r.NotifyCategory();
                }
                grid.SelectedItem=g.Members[0];grid.ScrollIntoView(grid.SelectedItem);grid.Focus();update();
            };
        });
        if(App.Smoke)smokeMerchant=form;else form.ShowDialog();
    }
    // Shared by setup, file comparison and the mapped bank preview.
    Action CategoryControls(Window owner,Panel host,DataGrid grid,Func<List<ImportRow>> get,bool remember,int hintWidth,int categoryWidth){
        var hintStyle=new Style(typeof(TextBlock),DesktopType.Role("MWCellText"));
        hintStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
        hintStyle.Setters.Add(new Setter(ToolTipProperty,new Binding("CategoryHelp")));
        grid.Columns.Add(new DataGridTextColumn{Header="Suggestion / source",Binding=new Binding("CategoryHint"),
            SortMemberPath="CategoryHint",Width=hintWidth,IsReadOnly=true,ElementStyle=hintStyle});
        var category=new DataGridComboBoxColumn{Header="Post as category",Width=categoryWidth,
            SelectedItemBinding=new Binding("PostingCategory"){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged}};
        grid.Columns.Add(category);
        grid.BeginningEdit+=(s,e)=>{
            var r=e.Row.Item as ImportRow;
            if(e.Column==category&&r!=null&&r.Accepted&&r.Target.HasValue&&!Equals(r.Matches[r.Target.Value]["kind"],"Scheduled"))e.Cancel=true;
        };
        var bar=new DockPanel{Margin=new Thickness(0,1,0,3)};
        var status=Label("");status.Name="CategorySummary";status.TextWrapping=TextWrapping.Wrap;
        Action finish=()=>{grid.CommitEdit();grid.CommitEdit(DataGridEditingUnit.Row,true);};
        Action refresh=null;
        var edit=Btn("By _merchant...",()=>{finish();EditMerchant(owner,grid,get(),remember,refresh);});
        var accept=Btn("Use shown suggestions",()=>{
            finish();
            foreach(var row in get().Where(r=>r.Eligible&&r.ReviewedCategory==null&&r.Suggestion!=null)){
                row.ReviewedCategory=row.Suggestion;row.Applied=true;row.NotifyCategory();
            }
            refresh();
        });
        accept.ToolTip="Fill only untouched, included new entries. Review before importing.";
        edit.ToolTip="Review groups by value, correct a merchant or choose a single uncertain purchase.";
        foreach(var button in new[]{edit,accept}){DockPanel.SetDock(button,Dock.Right);bar.Children.Add(button);}
        bar.Children.Add(status);DockPanel.SetDock(bar,Dock.Top);host.Children.Add(bar);
        List<ImportRow> prior=null;
        refresh=()=>{
            var rows=get();
            if(prior!=rows){
                prior=rows;category.ItemsSource=ImportChoices(rows);
                foreach(var r in rows)r.InclusionChanged+=refresh;
            }
            bar.Visibility=rows.Count>0?Visibility.Visible:Visibility.Collapsed;
            var pending=rows.Where(r=>r.Eligible&&r.ReviewedCategory==null).ToList();
            int proposed=pending.Count(r=>r.Suggestion!=null);
            var uncertain=pending.Where(r=>r.Source!="transfer"&&r.Suggestion==null).ToList();
            int transfers=pending.Count(r=>r.Source=="transfer");
            int groups=uncertain.Select(r=>r.GroupKey).Distinct().Count();
            long outflow=checked((long)(-100m*uncertain.Where(r=>r.Amount<0).Sum(r=>r.Amount)));
            long inflow=checked((long)(100m*uncertain.Where(r=>r.Amount>0).Sum(r=>r.Amount)));
            status.Text=proposed+" suggested    ·    "+groups+(groups==1?" decision":" decisions")+
                (uncertain.Count>groups?" ("+uncertain.Count+" rows)":"")+
                (outflow>0?"   "+Core.Money(outflow)+" out":"")+(inflow>0?"   "+Core.Money(inflow)+" in":"")+
                (transfers>0?"    ·    "+transfers+(transfers==1?" possible transfer":" possible transfers"):"");
            status.ToolTip="Uncategorised amounts exclude possible transfers. Included entries still count towards the closing balance.";
            accept.IsEnabled=proposed>0;
            edit.IsEnabled=rows.Any(r=>r.Eligible&&r.Source!="transfer"&&(r.ReviewedCategory==null||r.Applied));
        };
        grid.CurrentCellChanged+=(s,e)=>refresh();
        grid.CellEditEnding+=(s,e)=>{if(e.Column==category)refresh();};
        refresh();
        return refresh;
    }
}
}
