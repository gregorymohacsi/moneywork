using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    // Display-only evidence. Only the Rust draft decides which rows can post.
    sealed class ComparisonSide {
        public readonly Border Frame;
        readonly TextBlock date,description,source;
        public ComparisonSide(string heading,string id){
            var body=new DockPanel();
            var bar=DesktopChrome.Bar();
            DockPanel.SetDock(bar,Dock.Top);body.Children.Add(bar);
            date=DesktopChrome.Section("");date.Name=id+"Date";date.Margin=new Thickness(6,0,8,0);
            DockPanel.SetDock(date,Dock.Right);bar.Children.Add(date);
            bar.Children.Add(DesktopChrome.Section(heading));
            description=DesktopType.Text("MWPaneTitle");description.Name=id+"Description";
            source=DesktopType.Text("MWHelper");source.Name=id+"Source";
            var lines=new StackPanel{Margin=new Thickness(9,3,8,5)};
            foreach(var t in new[]{description,source}){
                t.TextWrapping=TextWrapping.Wrap;lines.Children.Add(t);
            }
            source.Margin=new Thickness(0,3,0,0);
            body.Children.Add(new ScrollViewer{Content=lines,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=true});
            Frame=new Border{Child=body,Background=Appearance.Get("Paper"),BorderBrush=Appearance.Get("Line"),
                BorderThickness=new Thickness(1),Height=123};
        }
        public void Display(Dictionary<string,object> entry,string origin){
            date.Text=entry==null?"":Core.DateText((string)entry["date"])+"     "+Core.SignedMoney(entry["cents"]);
            description.Text=entry==null?"":(string)entry["payee"];
            string memo=entry==null?null:entry["memo"] as string;
            source.Text=(String.IsNullOrWhiteSpace(memo)?"":"Memo   "+memo+"\n")+origin;
            ((ScrollViewer)((DockPanel)Frame.Child).Children[1]).ScrollToTop();
            Frame.ToolTip=(date.Text+"\n"+description.Text+"\n"+source.Text).Trim();
            AutomationProperties.SetName(Frame,(string)Frame.ToolTip);
        }
    }

    Window CompareStatement(long account,string label,string format,string raw,string order,object mapping){
        var data=Core.Dict(AccountAction(account,"preview_import","format",format,"source_name",label,"text",raw,"date_order",order,"csv_mapping",mapping)["review"]);
        var rows=ReviewRows(data);var evidence=Core.Arr(data["rows"]).Select(Core.Dict).ToArray();
        var source=Core.Dict(data["source"]);
        string origin=format.ToUpperInvariant()+"   "+source["name"];
        foreach(var row in rows)row.BindAdvice(evidence[row.Index]);
        var w=new Window{Title="Review statement",Width=1160,Height=744,MinWidth=874,MinHeight=565,MaxHeight=SystemParameters.WorkArea.Height,MaxWidth=SystemParameters.WorkArea.Width,
            Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        DesktopType.WindowText(w);if(IsLoaded)w.Owner=this;
        var body=new DockPanel();w.Content=new Border{Child=body,Padding=new Thickness(12),Background=Appearance.Get("Chrome")};
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);body.Children.Add(top);
        var title=DesktopChrome.Bar();
        var net=DesktopChrome.Section("File net   "+Core.SignedMoney(data["net"]));DockPanel.SetDock(net,Dock.Right);title.Children.Add(net);
        title.Children.Add(DesktopChrome.Section( "Statement review     ·     "+data["account"]+"     ·     "+Core.Unit));
        top.Children.Add(title);
        string context=origin+"     ·     "+rows.Count+" rows";
        if(data["date_order"]!=null)context+="     ·     "+data["date_order"].ToString().ToUpperInvariant();
        if(data["closing"]!=null){
            context+="     ·     Bank balance "+Core.Money(data["closing"])+(source["bank_date"]==null?" (undated)":" on "+source["bank_date"]);
            if(rows.Count==0)context+="     ·     No postings";
            if(rows.Count!=0)context+="     ·     Implied opening "+Core.Money(data["inferred_opening"]);
        }
        var file=Label(context);file.TextWrapping=TextWrapping.Wrap;
        file.ToolTip="File amounts are before selection. Check the statement period and reconcile separately.";
        top.Children.Add(file);
        var coverage=Core.Dict(data["coverage"]);
        bool datesOnly=(bool)coverage["adds_coverage"]&&rows.All(r=>r.Status=="duplicate")
            &&evidence.All(v=>Core.Dict(v["entry"])["source_id"]!=null);
        if(format=="ofx"||format=="qfx"){
            var dates=Label("");ShowCoverage(dates,data,true);top.Children.Add(dates);
        }

        var footer=new DockPanel{Margin=new Thickness(0,7,0,0)};DockPanel.SetDock(footer,Dock.Bottom);body.Children.Add(footer);
        var cancel=Btn("Cancel",w.Close);cancel.IsCancel=true;DockPanel.SetDock(cancel,Dock.Right);footer.Children.Add(cancel);
        var save=new Button{Content="Import selected",Name="ApplyImport",Margin=new Thickness(2),Padding=new Thickness(10,3,10,3)};
        DockPanel.SetDock(save,Dock.Right);footer.Children.Add(save);
        if(mapping!=null){
            var remap=Btn("Change columns...",()=>{w.Tag="remap";w.Close();});
            remap.ToolTip="Return to the CSV layout. Unsaved row choices will reset.";
            DockAt(footer,remap,Dock.Right);
        }
        var totals=Label("");totals.Name="ImportOutcome";totals.TextWrapping=TextWrapping.Wrap;footer.Children.Add(totals);
        var bottom=new StackPanel{Margin=new Thickness(0,4,0,0)};
        DockPanel.SetDock(bottom,Dock.Bottom);body.Children.Add(bottom);
        var reasonBar=new DockPanel{Margin=new Thickness(0,1,0,5)};
        var options=new ComboBox{Name="ExistingPostings",Width=315,MinHeight=26,VerticalContentAlignment=VerticalAlignment.Center,DisplayMemberPath="Label"};
        AutomationProperties.SetName(options,"Choose existing register posting to compare");
        DockPanel.SetDock(options,Dock.Right);reasonBar.Children.Add(options);
        var reason=Label("");reason.Name="MatchReason";reason.TextWrapping=TextWrapping.Wrap;reasonBar.Children.Add(reason);
        bottom.Children.Add(reasonBar);
        var panels=new Grid();
        panels.ColumnDefinitions.Add(new ColumnDefinition());panels.ColumnDefinitions.Add(new ColumnDefinition());
        var left=new ComparisonSide("Incoming","Incoming");var right=new ComparisonSide("Proposed match","Existing");
        left.Frame.Margin=new Thickness(0,0,4,0);right.Frame.Margin=new Thickness(4,0,0,0);
        panels.Children.Add(left.Frame);Grid.SetColumn(right.Frame,1);panels.Children.Add(right.Frame);bottom.Children.Add(panels);
        var commands=new DockPanel{Margin=new Thickness(0,6,0,0)};bottom.Children.Add(commands);
        var actions=new WrapPanel();DockPanel.SetDock(actions,Dock.Left);commands.Children.Add(actions);

        var grid=GridBase();grid.AutoGenerateColumns=false;grid.IsReadOnly=false;grid.Name="StatementImportRows";
        grid.SelectionMode=DataGridSelectionMode.Extended;grid.HeadersVisibility=DataGridHeadersVisibility.Column;
        grid.CanUserReorderColumns=true;ApplyLedgerSurface(grid);
        AutomationProperties.SetName(grid,"Incoming statement entries. F8 moves to the next undecided entry.");
        AddColumn(grid,"Date","Date",85,false);AddColumn(grid,"Payee","Payee",new DataGridLength(1,DataGridLengthUnitType.Star),false);
        grid.Columns[1].MinWidth=135;
        AddColumn(grid,"Amount","Amount",94,true);
        AddColumn(grid,"Proposal","ProposalLabel",125,false);
        AddColumn(grid,"Fit","Score",49,false);
        AddColumn(grid,"Decision","DecisionLabel",124,false);
        foreach(var col in grid.Columns)col.IsReadOnly=true;
        Action onShow=null;
        ReviewFilters(top,grid,rows,Core.Dict(data["summary"]),()=>{if(onShow!=null)onShow();});
        var refreshCategory=CategoryControls(w,top,grid,()=>rows,true,142,147);
        Action adapt=()=>{
            if(grid.ActualWidth<960)grid.Columns[6].Visibility=Visibility.Collapsed;
            else if(grid.Columns[6].Visibility==Visibility.Collapsed&&grid.Tag==null)grid.Columns[6].Visibility=Visibility.Visible;
            grid.Columns[3].Width=grid.ActualWidth<900?108:130;
            grid.Columns[5].Width=grid.ActualWidth<900?108:124;
            grid.Columns[1].Width=new DataGridLength(Math.Max(135,grid.ActualWidth-22-grid.Columns.Where(c=>c!=grid.Columns[1]&&c.Visibility==Visibility.Visible).Sum(c=>c.Width.Value)));
        };
        grid.SizeChanged+=(s,e)=>adapt();
        grid.ItemsSource=rows;body.Children.Add(grid);

        Button keep=null,exclude=null,undo=null,next=null,accept=null;
        var pick=new ComboBox{Name="ProposedMatches",MinHeight=26,Width=289,DisplayMemberPath="Label",VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(3,0,3,0)};
        AutomationProperties.SetName(pick,"Reassign to a proposed match");
        DockPanel.SetDock(pick,Dock.Right);reasonBar.Children.Insert(0,pick);
        Func<ImportRow> current=()=>grid.SelectedItem as ImportRow;
        bool changing=false,refused=false;
        Action count=()=>{
            int posted=rows.Count(r=>r.Include),waiting=rows.Count(r=>r.Decision=="Undecided");
            int locked=rows.Count(r=>r.Status!="new"&&r.Status!="possible_duplicate");
            next.IsEnabled=waiting>0;
            if(datesOnly)save.Content="Save coverage only";
            save.IsEnabled=(posted>0||datesOnly)&&!refused;
            if(refused)return;
            string caption=posted+" included   ·   "+rows.Count(r=>r.Accepted)+" accepted   ·   "+(posted-rows.Count(r=>r.Accepted))+" for inbox";
            totals.ToolTip="Includes all groups. File amounts "+Core.SignedMoney((long)(rows.Where(r=>r.Include).Sum(r=>r.Amount)*100m))+". A register match updates an existing posting.";
            if(waiting>0)caption+="     ·     "+waiting+" undecided, left out";
            if(locked>0)caption+="     ·     "+locked+" blocked";
            int excluded=rows.Count-posted-waiting-locked;
            if(excluded>0)caption+="     ·     "+excluded+" excluded";
            totals.Text=caption;
            totals.Foreground=Appearance.Get(waiting>0?"Warning":"Ink");
        };
        Action showExisting=()=>{
            if(changing)return;
            var r=current();var item=options.SelectedItem as BankOption;
            bool canDecide=r!=null&&(r.Status=="new"||r.Status=="possible_duplicate");
            keep.IsEnabled=canDecide;
            accept.IsEnabled=canDecide&&(grid.SelectedItems.Count>1||r.Matches.Length>0&&pick.SelectedIndex>=0||r.Matches.Length==0&&r.Status=="new");
            undo.IsEnabled=canDecide&&r.Decision!="Undecided";
            exclude.IsEnabled=canDecide&&(options.Items.Count==0||item!=null&&item.Available);
            if(r!=null&&r.Advice!=null&&(pick.SelectedIndex>=0||options.Items.Count==0)){
                var a=Core.Dict(r.Advice["change"]);
                string details=ProposedChange(a);
                var selected=pick.SelectedIndex<0?null:r.Matches[pick.SelectedIndex];
                reason.Foreground=Appearance.Get(r.Exception?"Warning":"Ink");
                reason.Text=(string)r.Advice["reason"];
                if(selected!=null){
                    string action=(string)selected["kind"];
                    if(action=="Manual")details="Keep existing payee, category, splits and memo";
                    else if(action=="Transfer"||action=="Card repayment")details="Both postings kept   ·   Household spending "+Core.Symbol+"0.00";
                    if(Equals(a["conflict"],""))reason.Text=selected["confidence"]+"%   ·   "+selected["reason"];
                    right.Display(selected,action+"   ·   "+selected["source"]+"   ·   "+selected["category"]+"\n"+details);
                }else{
                    var d=new Dictionary<string,object>(Core.Dict(r.Entry));
                    if(!Equals(a["payee"],""))d["payee"]=a["payee"];
                    d["memo"]="";
                    right.Display(d,r.ReviewedCategory!=null?"Category override   "+r.ReviewedCategory+"\n"+details:details==""?"Keep as new   ·   "+r.PostingCategory:details);
                }
                return;
            }
            if(item==null){
                string note=r==null?"Select a row to compare.":options.Items.Count>0?"Choose a posting above.":
                    r.Status=="duplicate"?"This bank ID is already in the register.":r.Status=="new"?"No matching register entry.":
                    r.Status=="possible_duplicate"?"Compare the repeated entries in this file before deciding.":"This row cannot be posted.";
                right.Display(null,note);
            }else{
                var d=item.Evidence;
                string detail="#"+item.Id+"   ·   "+d["format"].ToString().ToUpperInvariant()+"   "+d["source"]+"   ·   "+d["category"];
                right.Display(d,detail);
                if(!item.Available){reason.Text="Already used by another row. Select a different posting or undo the earlier choice.";reason.Foreground=Appearance.Get("Warning");}
                else if(r!=null){reason.Text=(string)Core.Dict(evidence[rows.IndexOf(r)]["comparison"])["reason"];reason.Foreground=Appearance.Get("Ink");}
            }
        };
        Action show=()=>{
            if(changing)return;
            changing=true;
            var r=current();var candidates=new List<BankOption>();
            if(r!=null){
                var d=evidence[rows.IndexOf(r)];
                left.Display(Core.Dict(d["entry"]),origin+"   ·   "+r.Category);
                reason.Text=r.Status=="new"?"New entry. Check the details before importing.":r.Decision;
                if(d.ContainsKey("comparison")){
                    var comparison=Core.Dict(d["comparison"]);reason.Text=(string)comparison["reason"];
                    foreach(var choice in Core.Arr(comparison["candidates"]).Select(Core.Dict)){
                        long id=Core.Num(choice["entry_id"]);
                        bool free=(bool)choice["available"]&&!rows.Any(other=>other!=r&&other.LinkedId==id);
                        candidates.Add(new BankOption{Id=id,Available=free,Evidence=choice,Label=(free?"":"In use   ")+"#"+id+"    "+choice["payee"]});
                    }
                }
            }else{left.Display(null,"");reason.Text="Select an incoming entry.";}
            reason.Foreground=Appearance.Get("Ink");
            options.ItemsSource=candidates;
            options.Visibility=candidates.Count>1?Visibility.Visible:Visibility.Collapsed;
            options.SelectedItem=r!=null&&r.LinkedId>0?candidates.FirstOrDefault(v=>v.Id==r.LinkedId):candidates.Count==1?candidates[0]:null;
            var suggestions=r==null?new Dictionary<string,object>[0]:r.Matches;
            pick.ItemsSource=suggestions.Select(m=>new{Label=m["kind"]+"   ·   "+m["payee"]+"   "+m["date"]+"   "+Core.Money(m["cents"])}).ToArray();
            pick.Visibility=suggestions.Length>1?Visibility.Visible:Visibility.Collapsed;
            pick.SelectedIndex=r!=null&&r.Target.HasValue?r.Target.Value:suggestions.Length==1?0:-1;
            if(suggestions.Length>1&&pick.SelectedIndex<0)reason.Text="Choose a match or keep a separate posting.";
            changing=false;
            showExisting();count();
        };
        Action<string> choose=decision=>{
            var r=current();if(r==null||refused||!(r.Status=="new"||r.Status=="possible_duplicate"))return;
            var match=options.SelectedItem as BankOption;
            bool excluding=decision=="Excluded";
            if(excluding&&options.Items.Count>0&&(match==null||!match.Available))return;
            grid.CommitEdit();grid.CommitEdit(DataGridEditingUnit.Row,true);
            r.ExplicitChoice=true;r.Accepted=false;r.Target=null;
            r.Include=decision=="Keep as new";r.LinkedId=excluding&&match!=null?match.Id:0;
            r.Decision=decision;
            r.NotifyCategory();changing=true;grid.Items.Refresh();grid.SelectedItem=r;changing=false;show();refreshCategory();
            grid.ScrollIntoView(r);grid.Focus();
        };
        Action advance=()=>{
            var sorted=grid.Items.Cast<ImportRow>().ToList();int index=sorted.IndexOf(current())+1;
            var item=sorted.Skip(index).Concat(sorted.Take(index)).FirstOrDefault(r=>r.Decision=="Undecided");
            if(item!=null){grid.SelectedItem=item;grid.ScrollIntoView(item);grid.Focus();}
        };
        onShow=show;
        Action<string> decide=verb=>{
            if(refused)return;
            grid.CommitEdit();grid.CommitEdit(DataGridEditingUnit.Row,true);
            var selected=grid.SelectedItems.Cast<ImportRow>().Where(r=>r.Advice!=null).ToArray();
            if(selected.Length==0)return;
            if(selected.Length==1&&verb!="Accept"&&verb!="Correct"&&verb!="Reassign"){choose(verb);return;}
            string reassign=null;
            if(verb=="Reassign"){
                var f=new Form("Reassign selected matches"){Owner=w};
                f.Add("Use the single matching target of this type","Scheduled",new[]{"Scheduled","Manual","Transfer","Card repayment"});
                f.Finish("Review selection");if(f.ShowDialog()!=true)return;
                reassign=f.Val("Use the single matching target of this type");verb="Accept";
            }
            string correction=null;
            if(verb=="Correct"){
                var f=new Form("Correct selected categories"){Owner=w};
                var choices=ImportChoices(rows).Where(c=>c!="Transfer"&&c!="Split allocation"&&!c.StartsWith("Split:")).ToArray();
                f.Add("Category",choices.Contains(selected[0].PostingCategory)?selected[0].PostingCategory:"Uncategorised",choices);f.Finish("Apply to selection");
                if(f.ShowDialog()!=true)return;correction=f.Val("Category").Trim();
                if(correction==""||correction=="Split allocation"||correction.StartsWith("Split:")||correction.Equals("Transfer",StringComparison.OrdinalIgnoreCase))throw new Exception("Choose an income or expense category.");
                var combo=(DataGridComboBoxColumn)grid.Columns.Last();
                combo.ItemsSource=ImportChoices(rows).Concat(new[]{correction}).Distinct().ToArray();
            }
            var reserved=rows.Where(r=>!selected.Contains(r)&&r.Target.HasValue).Select(r=>r.Matches[r.Target.Value]).ToList();
            var used=new HashSet<long>(rows.Where(r=>!selected.Contains(r)&&r.LinkedId!=0).Select(r=>r.LinkedId));
            var planned=new List<Action>();
            foreach(var item in selected){
                var row=item;
                int index=selected.Length==1?pick.SelectedIndex:row.Matches.Length==1?0:-1;
                if(reassign!=null){
                    if(row.Matches.Count(m=>Equals(m["kind"],reassign))!=1)throw new Exception("Each selected row needs exactly one "+reassign+" match. No assignments changed.");
                    index=Array.FindIndex(row.Matches,m=>Equals(m["kind"],reassign));
                }
                if(verb=="Accept"){
                    if(row.Matches.Length>1&&index<0||index<0&&row.Status!="new")throw new Exception("Choose a specific match or use Keep as new for each repeated purchase.");
                    if(reassign==null&&selected.Length>1&&row.Exception)throw new Exception("Review competing matches individually. Use Accept confident for the rest.");
                    var target=index<0?null:row.Matches[index];
                    if(target!=null){
                        if(reserved.Any(m=>SameChoice(m,target))||Equals(target["kind"],"Manual")&&!used.Add(Core.Num(target["key"])))throw new Exception("Already used by another row. Choose a different match.");
                        reserved.Add(target);
                    }
                    planned.Add(()=>{
                        row.Target=index<0?(int?)null:index;
                        row.Include=true;row.Accepted=true;row.LinkedId=target!=null&&Equals(target["kind"],"Manual")?Core.Num(target["key"]):0;
                        if(target!=null&&!Equals(target["kind"],"Scheduled"))row.ReviewedCategory=null;
                        row.Decision=target==null?"Accepted":"Matched";
                    });
                }else if(verb=="Correct"){
                    if(row.Target.HasValue&&!Equals(row.Matches[row.Target.Value]["kind"],"Scheduled"))throw new Exception("A register or transfer match keeps its own categories.");
                    planned.Add(()=>{row.ReviewedCategory=correction;row.NotifyCategory();});
                }else{
                    long link=0;
                    var evidenceRow=evidence[row.Index];
                    if(verb=="Excluded"&&evidenceRow.ContainsKey("comparison")){
                        var matches=Core.Arr(Core.Dict(evidenceRow["comparison"])["candidates"]).Select(Core.Dict).ToArray();
                        if(matches.Length>0){
                            if(matches.Length!=1||!(bool)matches[0]["available"]||!used.Add(link=Core.Num(matches[0]["entry_id"])))throw new Exception("Resolve competing register entries individually.");
                        }
                    }
                    planned.Add(()=>{row.Accepted=false;row.Target=null;row.LinkedId=link;row.Decision=verb;row.Include=verb=="Keep as new";});
                }
            }
            changing=true;foreach(var apply in planned)apply();foreach(var row in selected){row.ExplicitChoice=true;row.NotifyCategory();}
            grid.Items.Refresh();changing=false;show();refreshCategory();grid.Focus();
        };
        accept=Btn("_Accept (Enter)",()=>decide("Accept"));
        var confident=Btn("Accept confident",()=>{
            var high=grid.Items.Cast<ImportRow>().Where(r=>r.Advice!=null&&!r.Exception&&!r.Accepted&&!r.ExplicitChoice&&r.ReviewedCategory==null&&r.Decision!="Excluded").ToArray();
            if(high.Length==0){totals.Text="No confident proposals in this view.";return;}
            grid.UnselectAll();foreach(var item in high)grid.SelectedItems.Add(item);decide("Accept");
        });
        confident.ToolTip="Stage untouched, visible proposals scoring 80% or higher without exceptions. Your own choices stay in place.";
        keep=Btn("_Keep as new",()=>decide("Keep as new"));
        exclude=Btn("E_xclude from import",()=>decide("Excluded"));
        exclude.ToolTip="Leave this row out. The register posting will not change.";
        undo=Btn("_Undecided",()=>decide("Undecided"));
        next=Btn("_Next undecided (F8)",advance);
        foreach(var b in new[]{accept,confident,keep,exclude,Btn("_Correct…",()=>decide("Correct")),Btn("Reassign…",()=>decide("Reassign")),undo,next})actions.Children.Add(b);
        pick.SelectionChanged+=(s,e)=>{
            if(changing)return;
            var r=current();
            if(r!=null&&r.Accepted&&r.Target!=pick.SelectedIndex){
                r.Include=false;r.Accepted=false;r.LinkedId=0;r.Target=null;r.Decision="Undecided";
                changing=true;grid.Items.Refresh();changing=false;
            }
            showExisting();count();
        };
        grid.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Enter&&!(e.OriginalSource is ComboBox)&&!(e.OriginalSource is TextBox)){
                e.Handled=true;if(accept.IsEnabled)Safe(()=>{decide("Accept");advance();});
            }
        };
        options.SelectionChanged+=(s,e)=>{
            if(changing)return;
            var row=current();var item=options.SelectedItem as BankOption;
            if(row!=null&&row.LinkedId!=0&&(item==null||row.LinkedId!=item.Id)){
                // A different piece of evidence needs a fresh explicit exclusion.
                grid.CommitEdit();grid.CommitEdit(DataGridEditingUnit.Row,true);
                row.LinkedId=0;row.Decision="Undecided";
                changing=true;grid.Items.Refresh();grid.SelectedItem=row;changing=false;count();
            }
            showExisting();
        };
        grid.SelectionChanged+=(s,e)=>{if(e.OriginalSource==grid)show();};
        w.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F8){advance();e.Handled=true;}};
        grid.SelectedItem=rows.FirstOrDefault(r=>r.Status=="possible_duplicate")??rows.FirstOrDefault();
        show();FocusManager.SetFocusedElement(w,grid);
        save.Click+=(s,e)=>{
            if(refused)return;
            grid.CommitEdit();grid.CommitEdit(DataGridEditingUnit.Row,true);
            var selected=Enumerable.Range(0,rows.Count).Where(i=>rows[i].Include).ToArray();
            if(selected.Length==0){
                if(!datesOnly)return;
                save.IsEnabled=false;
                try{
                    AccountAction(account,"save_statement_coverage","input",new{format=format,text=raw,source_name=label,date_order=order,csv_mapping=mapping},
                        "span",coverage["incoming"],"revision",data["revision"],"approve",true);
                    w.Close();
                }catch(Exception){
                    refused=true;totals.Foreground=Appearance.Get("Danger");
                    totals.Text="Coverage not saved. Reopen the statement to check dates.";
                }
                return;
            }
            var decisions=new List<object>();
            for(int i=0;i<rows.Count;i++){
                var r=rows[i];
                if(r.Accepted){decisions.Add(new{index=i,decision="accept",target=r.Target});continue;}
                if(r.Status=="new"){
                    if(r.Decision=="Excluded")decisions.Add(new{index=i,decision="exclude"});
                    if(r.Include&&r.Matches.Length>0)decisions.Add(new{index=i,decision="keep_new"});
                    continue;
                }
                if(r.Status!="possible_duplicate")continue;
                if(r.Include)decisions.Add(new{index=i,decision="keep_new"});
                else if(r.Decision=="Excluded")decisions.Add(new{index=i,decision="exclude",existing_id=r.LinkedId>0?(long?)r.LinkedId:null});
            }
            var categories=selected.Where(i=>rows[i].ReviewedCategory!=null).ToDictionary(i=>i.ToString(),i=>rows[i].ReviewedCategory);
            save.IsEnabled=false;
            try{
                var draft=AccountAction(account,"draft_import","format",format,"text",raw,"source_name",label,
                    "date_order",order,"csv_mapping",mapping,"expected_revision",data["revision"],"fingerprint",data["fingerprint"]);
                CheckProposals(rows,draft);
                AccountAction(account,"commit","token",draft["token"],"rows",selected,"approve",true,
                    "decisions",decisions.ToArray(),"categories",categories,"remember_payees",RememberedRows(rows));
            }catch(Exception ex){
                refused=true;totals.Foreground=Appearance.Get("Danger");
                totals.Text="Import not confirmed. Check the register and reopen the statement. "+ex.Message;
                return;
            }
            w.Close();LoadAccounts();RefreshBudget();OfferBudgetSetup();
        };
        return w;
    }
 }
}
