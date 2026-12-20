using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    class InboxAccount {
        public Account Account;public Dictionary<string,object> Data;
        public string Name{get{return Account.Name;}} public long Pending{get{return Core.Num(Data["pending"]);}}
        public string ReviewCount{get{return Pending.ToString()+(Core.Num(Data["unlinked_unreviewed"])==0?"":" + earlier");}}
        public string Updated{get{return Data["latest_import_utc"] as string??"—";}}
        Dictionary<string,object> Bank{get{return Data["bank"] as Dictionary<string,object>;}}
        public string BankDate{get{return Bank==null?"—":(string)Bank["date"];}}
        public string BankBalance{get{return Bank==null?"—":Core.Money(Bank["cents"]);}}
        public string Adjusted{get{return Bank==null||Bank["register_cents"]==null?"—":Core.Money(Bank["register_cents"]);}}
        public string Closed{get{var last=Data["last_reconciliation"] as Dictionary<string,object>;return last==null?"—":(string)last["date"];}}
    }
    class InboxBatch {
        public Dictionary<string,object> Data;
        public long Id{get{return Core.Num(Data["id"]);}}
        public string Source{get{return Data["source"] as string??"Earlier import";}}
        public string Dates{get{return Data["first"]+" – "+Data["last"];}}
        string Count(string key){return Data[key]==null?"—":Data[key].ToString();}
        public string Posted{get{return Count("posted");}} public string New{get{return Count("new");}}
        public string Possible{get{return Count("possible");}} public string Exact{get{return Count("exact");}}
        public string Matched{get{return Count("matched");}} public string Pending{get{return Count("pending");}}
        public string Cleared{get{return Count("cleared");}}
    }
    class InboxItem {
        public long Id;public bool Done;public string Explanation;
        public string Date{get;set;}public string Payee{get;set;}public decimal Amount{get;set;}
        public string Category{get;set;}public string Status{get;set;}public string Review{get;set;}public string Cleared{get;set;}
    }
    Window inboxWindow,inboxHandoff;
    void OpenInbox(){OpenInbox(0,0);}
    void OpenInbox(long onlyAccount,long initialBatch){
        RequireAccount();
        if(onlyAccount!=0 && Selected.Id!=onlyAccount)throw new Exception("Select the original account and reopen the review.");
        var w=new Window{Title="Statement review inbox",Width=1080,Height=650,MinWidth=760,MinHeight=500,
            Background=Appearance.Get("Chrome"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        if(IsLoaded)w.Owner=this;inboxWindow=w;w.Closed+=(s,e)=>inboxWindow=null;
        var root=new DockPanel();w.Content=new Border{Padding=new Thickness(10),Background=Appearance.Get("Chrome"),Child=root};
        var bar=DesktopChrome.Bar();DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);
        var audit=DesktopChrome.Tool(Btn("Audit trail…",delegate{}),DesktopChrome.History);
        var variance=DesktopChrome.Tool(Btn("Planned vs actual…",delegate{}),DesktopChrome.Chart);
        var take=DesktopChrome.Tool(Btn("_Import statement…",delegate{}),DesktopChrome.Open);
        foreach(var command in new[]{audit,variance,take})ReviewDock(bar,command,Dock.Right);
        bar.Children.Add(DesktopType.Text("MWDialogTitle","Statement review inbox"));
        var note=Label("");note.TextWrapping=TextWrapping.Wrap;
        var actions=new WrapPanel();DockPanel.SetDock(actions,Dock.Bottom);root.Children.Add(actions);
        DockPanel.SetDock(note,Dock.Bottom);root.Children.Add(note);
        var dates=Label("");var rangeBar=new DockPanel();
        DockPanel.SetDock(rangeBar,Dock.Top);root.Children.Add(rangeBar);
        Dictionary<string,object> pendingGap=null;
        var acknowledge=new Button{Content="_Acknowledge gap",Margin=new Thickness(2),Padding=new Thickness(8,2,8,2),Visibility=Visibility.Collapsed,
            ToolTip="Silence the displayed gap only. The dates stay uncovered."};
        DockPanel.SetDock(acknowledge,Dock.Right);rangeBar.Children.Add(acknowledge);rangeBar.Children.Add(dates);
        var body=new Grid();root.Children.Add(body);
        Action<int,double> row=(i,weight)=>body.RowDefinitions.Add(new RowDefinition{Height=weight==0?GridLength.Auto:new GridLength(weight,GridUnitType.Star)});
        row(0,0);row(1,0.8);row(2,0);row(3,1);row(4,0);row(5,1.5);
        Action<UIElement,int> place=(control,i)=>{Grid.SetRow(control,i);body.Children.Add(control);};
        Func<string,string[][],DataGrid> grid=(name,cols)=>{
            var g=GridBase();ApplyLedgerSurface(g);g.Name=name;AutomationProperties.SetName(g,name);g.AutoGenerateColumns=false;
            foreach(var col in cols)AddColumn(g,col[0],col[1],new DataGridLength(Double.Parse(col[2],System.Globalization.CultureInfo.InvariantCulture)),col[1]=="Amount");
            g.HeadersVisibility=DataGridHeadersVisibility.Column;
            foreach(var c in g.Columns.OfType<DataGridTextColumn>().Where(c=>c.SortMemberPath!="Amount")){
                var cell=new Style(typeof(TextBlock),DesktopType.Role("MWCellText"));
                cell.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
                cell.Setters.Add(new Setter(ToolTipProperty,new System.Windows.Data.Binding(c.SortMemberPath)));
                c.ElementStyle=cell;
            }
            return g;
        };
        Func<string,TextBlock> section=DesktopChrome.Section;
        place(section("Accounts"),0);var acct=grid("InboxAccounts",new[]{new[]{"Account","Name","155"},new[]{"To review","ReviewCount","85"},new[]{"Last import (UTC)","Updated","155"},new[]{"Bank as of","BankDate","100"},new[]{"Bank balance","BankBalance","108"},new[]{"Ledger at bank date","Adjusted","145"},new[]{"Reconciled through","Closed","140"}});place(acct,1);
        place(section("Imported statements"),2);var batches=grid("InboxBatches",new[]{new[]{"File","Source","185"},new[]{"File transaction dates","Dates","190"},new[]{"New","New","50"},new[]{"Possible dup.","Possible","93"},new[]{"Exact dup.","Exact","77"},new[]{"Posted","Posted","58"},new[]{"Transfer matches","Matched","122"},new[]{"To review","Pending","76"},new[]{"Closed","Cleared","66"}});place(batches,3);
        place(section("Statement rows"),4);var items=grid("InboxRows",new[]{new[]{"Date","Date","91"},new[]{"Original payee","Payee","172"},new[]{"Amount","Amount","87"},new[]{"At import","Status","136"},new[]{"Current category","Category","238"},new[]{"Review","Review","106"},new[]{"Cleared / closed","Cleared","120"}});items.SelectionMode=DataGridSelectionMode.Extended;AutomationProperties.SetHelpText(items,"Enter or double-click opens a posting in Banking.");place(items,5);
        audit.Click+=(s,e)=>Safe(()=>{w.Close();RulesWindow(((InboxAccount)acct.SelectedItem).Account.Id,1).ShowDialog();LoadAccounts();});
        variance.Click+=(s,e)=>Safe(()=>{w.Close();RulesWindow(((InboxAccount)acct.SelectedItem).Account.Id,2).ShowDialog();LoadAccounts();});
        take.Click+=(s,e)=>Safe(()=>{var a=(InboxAccount)acct.SelectedItem;w.Close();list.SelectedItem=accounts.Single(x=>x.Id==a.Account.Id);Import();});
        var explanation=Label("Select a statement row to see its evidence.");explanation.TextWrapping=TextWrapping.Wrap;
        DockPanel.SetDock(explanation,Dock.Bottom);root.Children.Insert(root.Children.IndexOf(body),explanation);
        items.SelectionChanged+=(s,e)=>{
            var r=items.SelectedItem as InboxItem;
            explanation.Text=r==null?"Select a statement row to see its evidence.":r.Explanation;
        };
        long revision=0;
        Action refreshItems=()=>{
            var a=acct.SelectedItem as InboxAccount;var b=batches.SelectedItem as InboxBatch;
            items.ItemsSource=null;note.Foreground=Appearance.Get("Ink");note.FontWeight=FontWeights.Normal;
            note.Text="Select an import to review.";
            if(a==null)return;
            string earlier=Core.Num(a.Data["unlinked_unreviewed"])==0?"":"   Earlier unlinked postings flagged for classification: "+a.Data["unlinked_unreviewed"]+".";
            if(b==null){note.Text="No statements imported for this account."+earlier;return;}
            var detail=Core.Dict(AccountAction(a.Account.Id,"statement_batch","batch_id",b.Id)["batch"]);revision=Core.Num(detail["revision"]);
            items.ItemsSource=Core.Arr(detail["rows"]).Select(Core.Dict).Select(r=>{
                var original=Core.Dict(r["original"]);long id=Core.Num(r["entry_id"]);bool done=(bool)r["reviewed"];
                string status=((string)r["status"]).Replace('_',' ');
                if(r.ContainsKey("comparison_decision")){
                    var choice=Core.Dict(r["comparison_decision"]);
                    status=Equals(choice["decision"],"accept")?"Accepted":Equals(choice["decision"],"keep_new")?"Kept as new":"Excluded"+(choice["existing_id"]==null?"":" (#"+choice["existing_id"]+")");
                }
                if(r.ContainsKey("match_kind")&&r["match_kind"]!=null)status=(string)r["match_kind"];
                var evidence=r.ContainsKey("evidence")?r["evidence"] as Dictionary<string,object>:null;
                var match=evidence==null?null:evidence["match"] as Dictionary<string,object>;
                string why=evidence==null?status:evidence["confidence"]+"%    "+(match==null?evidence["reason"]:match["reason"]);
                if(evidence!=null&&!Equals(evidence["rule"],""))why+="    ·    "+evidence["rule"];
                if(match!=null)why+="    ·    "+match["date"]+"    "+match["payee"]+"    "+Core.Money(match["cents"]);
                return new InboxItem{Id=id,Done=done,Explanation=why,Date=(string)original["date"],Payee=(string)original["payee"],Amount=Core.Num(original["cents"])/100m,
                    Category=(string)r["category"]??"—",Status=status,Review=id==0?"Not posted":done?"Reviewed":"To review",Cleared=(string)r["cleared_through"]??(r.ContainsKey("bank_cleared")&&(bool)r["bank_cleared"]?"Cleared · open":"—")};
            }).ToList();
            note.Text=b.Data["source"]==null?"Earlier import · No row links or bank balance. Check the register.":"Marking rows reviewed doesn’t reconcile the balance.";
            note.Text+=earlier;
            if(b.Data["bank_cents"]!=null){
                note.Text+="    File closing "+Core.Money(b.Data["bank_cents"])+(b.Data["bank_date"]==null?" (date not supplied).":" on "+b.Data["bank_date"]+".");
                if(b.Data["register_at_bank_date"]!=null){
                    decimal gap=(Core.Num(b.Data["register_at_bank_date"])-(decimal)Core.Num(b.Data["bank_cents"]))/100m;
                    if(gap==0)note.Text+="    Balances agree at the bank date.";
                    else{
                        note.Text+="    Ledger is "+Math.Abs(gap).ToString("C2",System.Globalization.CultureInfo.GetCultureInfo("en-NZ"))+
                            (gap>0?" above":" below")+" the bank balance. Check missing or duplicate postings.";
                        note.Foreground=Appearance.Get("Danger");note.FontWeight=FontWeights.SemiBold;
                    }
                }
            }
        };
        Action<long> refreshAccounts=preferred=>{
            long account=acct.SelectedItem is InboxAccount?((InboxAccount)acct.SelectedItem).Account.Id:Selected.Id;
            var all=accounts.Where(a=>onlyAccount==0||a.Id==onlyAccount).Select(a=>new InboxAccount{Account=a,Data=Core.Dict(AccountAction(a.Id,"statement_inbox")["inbox"])}).ToList();
            acct.ItemsSource=all;acct.SelectedItem=all.Single(a=>a.Account.Id==account);
            if(preferred!=0){
                var target=batches.Items.Cast<InboxBatch>().SingleOrDefault(b=>b.Id==preferred);
                if(target==null)throw new Exception("Statement no longer available. Reload the review.");
                batches.SelectedItem=target;batches.ScrollIntoView(target);
            }
        };
        acknowledge.Click+=(s,e)=>Safe(()=>{
            var a=acct.SelectedItem as InboxAccount;if(a==null||pendingGap==null)return;
            var gap=new{start=pendingGap["start"],end=pendingGap["end"]};
            a.Data["coverage"]=AccountAction(a.Account.Id,"acknowledge_gap","gap",gap,"approve",true)["coverage"];
            pendingGap=ShowCoverage(dates,a.Data,false);
            acknowledge.Visibility=pendingGap==null?Visibility.Collapsed:Visibility.Visible;
            acct.Focus();
        });
        acct.SelectionChanged+=(s,e)=>{var a=acct.SelectedItem as InboxAccount;
            dates.Text="";pendingGap=a==null?null:ShowCoverage(dates,a.Data,false);
            acknowledge.Visibility=pendingGap==null?Visibility.Collapsed:Visibility.Visible;
            batches.ItemsSource=a==null?null:Core.Arr(a.Data["batches"]).Select(Core.Dict).Select(b=>new InboxBatch{Data=b}).ToList();if(batches.Items.Count>0)batches.SelectedIndex=0;refreshItems();};
        batches.SelectionChanged+=(s,e)=>refreshItems();
        actions.Children.Add(Btn("Mark selected _reviewed",()=>{
            var a=acct.SelectedItem as InboxAccount;var b=batches.SelectedItem as InboxBatch;
            var selected=items.SelectedItems.Cast<InboxItem>().ToList();
            if(a==null||b==null||selected.Count==0||selected.Any(x=>x.Id==0)){note.Text="Select posted rows from one statement.";return;}
            try{AccountAction(a.Account.Id,"review_statement_rows","batch_id",b.Id,"entry_ids",selected.Select(x=>x.Id).ToArray(),"revision",revision,"approve",true);}
            catch(Exception ex){note.Text=ex.Message;return;}
            LoadAccounts();refreshAccounts(b.Id);
        }));
        Action openPosting=()=>{
            var a=(InboxAccount)acct.SelectedItem;var item=items.SelectedItem as InboxItem;
            if(item!=null&&item.Id==0){note.Text="This file row was excluded. Choose a posted row to open it.";return;}
            var batch=batches.SelectedItem as InboxBatch;bool earlier=batch==null||batch.Data["source"]==null;
            w.Close();if(item!=null)RevealPosting(a.Account.Id,item.Id);else{list.SelectedItem=accounts.Single(x=>x.Id==a.Account.Id);tabs.SelectedIndex=1;SetRegisterScope(new RegisterScope{Status=earlier&&Core.Num(a.Data["unlinked_unreviewed"])>0?"Review":"All"},"");}
        };
        actions.Children.Add(DesktopChrome.Tool(Btn("Open in _register",openPosting),DesktopChrome.Open,"Open in Banking (Enter or double-click)"));
        OpenRowOnActivate(items,openPosting);
        actions.Children.Add(Btn("Reconcile statement…",()=>{
            var a=(InboxAccount)acct.SelectedItem;var b=batches.SelectedItem as InboxBatch;
            string date=b==null?null:b.Data["bank_date"] as string;
            var period=Core.Dict(Core.Call(Core.Req("statement_period","id",a.Account.Id)));
            if(date!=null&&String.CompareOrdinal(date,(string)period["start"])<0){note.Text="This bank date is before the next reconciliation period beginning "+period["start"]+". See reconciliation history.";return;}
            w.Close();list.SelectedItem=accounts.Single(x=>x.Id==a.Account.Id);tabs.SelectedIndex=1;
            inboxHandoff=StatementWindow(date,b!=null&&b.Data["bank_cents"]!=null?(long?)Core.Num(b.Data["bank_cents"]):null);if(!App.Smoke)inboxHandoff.ShowDialog();
        }));
        actions.Children.Add(Btn("Reconciliation history…",()=>{var a=(InboxAccount)acct.SelectedItem;w.Close();list.SelectedItem=accounts.Single(x=>x.Id==a.Account.Id);inboxHandoff=HistoryWindow();if(!App.Smoke)inboxHandoff.ShowDialog();}));
        var close=Btn("Close",()=>w.Close());close.IsCancel=true;actions.Children.Add(close);
        refreshAccounts(initialBatch);FocusManager.SetFocusedElement(w,initialBatch==0?acct:batches);if(!App.Smoke)w.ShowDialog();
    }
 }
}
