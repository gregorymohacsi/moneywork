using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Data;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    sealed class BankOption{
        public long Id;
        public bool Available;
        public Dictionary<string,object> Evidence;
        public string Label{get;set;}
    }
    Window BankImportWindow(long account,Dictionary<string,object> statement){
        var review=Core.Dict(AccountAction(account,"preview_bank_import","statement",statement)["review"]);
        bool akahu=Equals(review["source"],"akahu");
        var data=Core.Dict(review["evidence"]);
        // Reuse statement row parsing, statuses, category overrides and the
        // same Rust posting / inbox paths. Links preserve existing postings.
        var rows=ReviewRows(review);var options=Core.Arr(review["candidates"]);
        foreach(var row in rows)row.Decision=row.Include?"Post":"Hold";
        var w=new Window{Title="Review statement before importing",Width=1060,Height=675,MinWidth=850,MinHeight=545,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink")};
        DesktopType.WindowText(w);if(IsLoaded)w.Owner=this;
        var panel=new DockPanel();w.Content=new Border{Background=w.Background,Padding=new Thickness(12),Child=panel};
        var head=new StackPanel();DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
        head.Children.Add(DesktopType.Text("MWTitle",akahu?"ASB   ·   Settled entries":"ASB   ·   Statement overlap"));
        var caption=Label(Selected.Name+"    |    "+(akahu?"Akahu   …"+((string)data["account"]).Substring(Math.Max(0,((string)data["account"]).Length-6)):(string)data["name"])+
            "    |    NZD    |    "+rows.Count+" rows    |    Source net "+Core.SignedMoney(review["net"]));
        caption.TextWrapping=TextWrapping.Wrap;head.Children.Add(caption);
        string summary=akahu?AsbEvidence(data)+"\nCached data only. The requested window may have gaps. This balance is not a statement closing.":
            review["closing"]==null?"No closing balance provided.":"Statement closing "+Core.Money(review["closing"])+"    ·    Reconcile separately after import.";
        var coverage=Label(summary);coverage.TextWrapping=TextWrapping.Wrap;coverage.Foreground=Appearance.Get("Muted");head.Children.Add(coverage);
        if(akahu && AkahuReader.LocalTime((string)data["transactions_at"]).Date <
            DateTime.ParseExact((string)data["through"],"yyyy-MM-dd",CultureInfo.InvariantCulture)){
            coverage.Foreground=Appearance.Get("Danger");
            coverage.Text+="\nThe last transaction check predates the end of this request. Later entries may be missing.";
        }
        var bar=new DockPanel{Margin=new Thickness(0,6,0,0)};DockPanel.SetDock(bar,Dock.Bottom);panel.Children.Add(bar);
        var cancel=Btn("Cancel",w.Close);cancel.IsCancel=true;DockPanel.SetDock(cancel,Dock.Right);bar.Children.Add(cancel);
        var save=new Button{Content="Import selected",Margin=new Thickness(2),Padding=new Thickness(7,3,7,3)};DockPanel.SetDock(save,Dock.Right);bar.Children.Add(save);
        var totals=Label("");totals.TextWrapping=TextWrapping.Wrap;totals.Name="ImportOutcome";bar.Children.Add(totals);
        var decisions=new StackPanel{Margin=new Thickness(0,6,0,0)};
        DockPanel.SetDock(decisions,Dock.Bottom);panel.Children.Add(decisions);
        var compare=new Grid();
        compare.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
        compare.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(3,GridUnitType.Star)});
        decisions.Children.Add(compare);
        var incoming=Label("");incoming.TextWrapping=TextWrapping.Wrap;incoming.MaxHeight=87;incoming.VerticalAlignment=VerticalAlignment.Top;
        var left=new StackPanel();left.Children.Add(DesktopType.Text("MWPaneTitle","Incoming"));left.Children.Add(incoming);
        compare.Children.Add(left);
        var matches=new ListBox{Name="ExistingPostings",DisplayMemberPath="Label",Height=70,Margin=new Thickness(0,4,0,2)};
        AutomationProperties.SetName(matches,"Existing postings within seven days. Select one to link.");
        var right=new StackPanel();right.Children.Add(DesktopType.Text("MWPaneTitle","Existing postings    ·    same amount within 7 days"));
        right.Children.Add(matches);Grid.SetColumn(right,1);compare.Children.Add(right);
        var actions=new StackPanel{Orientation=Orientation.Horizontal};decisions.Children.Add(actions);
        var dg=GridBase();dg.HeadersVisibility=DataGridHeadersVisibility.Column;dg.Name="BankImportRows";dg.IsReadOnly=false;dg.AutoGenerateColumns=false;dg.ItemsSource=rows;
        dg.SelectionMode=DataGridSelectionMode.Single;dg.CanUserReorderColumns=false;dg.CanUserAddRows=false;
        var cols=new[]{new[]{"Date","Date","90"},new[]{"Incoming payee","Payee","166"},new[]{"Amount","Amount","92"},
            new[]{"Review","ReviewLabel","115"},new[]{"Decision","Decision","86"}};
        foreach(var col in cols){AddColumn(dg,col[0],col[1],int.Parse(col[2]),col[1]=="Amount");dg.Columns.Last().IsReadOnly=true;}
        dg.Columns[1].MinWidth=120;
        dg.SizeChanged+=(s,e)=>dg.Columns[1].Width=Math.Max(120,e.NewSize.Width-90-24-dg.Columns.Skip(2).Sum(c=>c.Width.Value));
        CategoryControls(w,head,dg,()=>rows,false,174,153);
        panel.Children.Add(dg);
        Func<ImportRow> current=()=>dg.SelectedItem as ImportRow;
        Action count=()=>{
            int posted=rows.Count(r=>r.Include),linked=rows.Count(r=>r.LinkedId>0);
            save.IsEnabled=posted+linked>0;totals.Foreground=Appearance.Get("Ink");
            totals.Text=rows.Count==0?"No settled entries returned. No import or balance update.":
                "Post "+posted+"     Link "+linked+"     Hold "+(rows.Count-posted-linked)+(akahu&&Core.Num(review["generation"])==0?"     ·     Approval saves this account mapping.":"");
        };
        Action<string> problem=text=>{totals.Foreground=Appearance.Get("Danger");totals.Text=text;};
        Button hold=null,separate=null,link=null;
        Action show=()=>{
            var row=current();var candidates=new List<BankOption>();
            if(row!=null)foreach(var obj in Core.Arr(options[rows.IndexOf(row)])){
                var d=Core.Dict(obj);long id=Core.Num(d["entry_id"]);
                bool free=(bool)d["available"]&&!rows.Any(r=>r!=row&&r.LinkedId==id);
                candidates.Add(new BankOption{Id=id,Available=free,Label=(free?"":"In use   ")+"#"+id+"    "+d["date"]+
                    "    "+Core.SignedMoney(d["cents"])+"    "+d["payee"]+"    ·    "+d["category"]});
            }
            bool selectable=row!=null&&(row.Status=="new"||row.Status=="possible_duplicate");
            incoming.Text=row==null?"Select a row to review.":row.Date+"    "+row.Amount.ToString("C2",CultureInfo.GetCultureInfo("en-NZ"))+"\n"+row.Payee;
            incoming.ToolTip=incoming.Text;
            matches.ItemsSource=candidates;
            matches.SelectedItem=row==null?null:candidates.FirstOrDefault(c=>c.Id==row.LinkedId);
            separate.IsEnabled=hold.IsEnabled=selectable;
            separate.Content=row!=null&&row.Status=="possible_duplicate"?"Post as _separate":"_Post this entry";
            link.IsEnabled=selectable&&candidates.Any(c=>c.Available);
        };
        Action<string,long> choose=(choice,key)=>{
            var row=current();if(row==null)return;
            dg.CommitEdit();dg.CommitEdit(DataGridEditingUnit.Row,true);
            row.LinkedId=key;row.Include=choice=="Post";row.Decision=key>0?"Link #"+key:choice;
            dg.Items.Refresh();dg.SelectedItem=row;show();count();
        };
        hold=Btn("_Hold",()=>choose("Hold",0));
        separate=Btn("Post as _separate",()=>choose("Post",0));
        link=Btn("_Link selected posting",()=>{
            var match=matches.SelectedItem as BankOption;
            if(match==null||!match.Available){problem("Choose an unused posting. Each posting may be linked only once.");return;}
            choose("Link",match.Id);
        });
        actions.Children.Add(hold);actions.Children.Add(separate);actions.Children.Add(link);
        actions.Children.Add(Label("Links preserve postings. Held rows stay out."));
        dg.SelectionChanged+=(s,e)=>{if(e.OriginalSource==dg)show();};
        dg.SelectedItem=rows.FirstOrDefault(r=>r.Status=="possible_duplicate")??rows.FirstOrDefault();show();count();
        save.Click+=(s,e)=>{
            dg.CommitEdit();dg.CommitEdit(DataGridEditingUnit.Row,true);
            var selected=new List<object>();
            for(int i=0;i<rows.Count;i++){
                var row=rows[i];
                if(row.LinkedId>0)selected.Add(new{index=i,decision="link",entry_id=row.LinkedId});
                else if(row.Include)selected.Add(new{index=i,decision="post",confirm_separate=row.Status=="possible_duplicate",category=row.ReviewedCategory});
            }
            if(selected.Count==0)return;
            save.IsEnabled=false;
            try{
                AccountAction(account,"commit_bank_import","statement",statement,"review",review,"decisions",selected.ToArray(),"approve",true);
            }catch(Exception){
                problem("Import refused or interrupted. Reopen the preview and verify the register before retrying.");return;
            }
            w.Close();LoadAccounts();RefreshBudget();OfferBudgetSetup();
        };
        FocusManager.SetFocusedElement(w,dg);return w;
    }
 }
}
