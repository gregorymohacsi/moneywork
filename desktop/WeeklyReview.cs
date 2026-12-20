using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    // Display adapter only. Membership, current decisions and cents come from the account read.
    sealed class WeeklyItem {
        public long Id;
        public string Series,Detail,Destination,Kind;
        public Dictionary<string,object> PriceWatch;
        public string Date{get;private set;}
        public string Source{get;private set;}
        public string Subject{get;private set;}
        public string Status{get;private set;}
        public decimal Amount{get;private set;}

        public WeeklyItem(Dictionary<string,object> row){
            Date=(string)row["date"];Subject=(string)row["label"];
            Amount=Core.Num(row["cents"])/100m;
            string status=(string)row["status"];
            Kind=(string)row["kind"];
            if(row.ContainsKey("price_watch"))PriceWatch=Core.Dict(row["price_watch"]);
            switch(Kind){
                case "statement":
                    Id=Core.Num(row["batch_id"]);Source="Statement";Destination="statement";
                    Status=status=="balanced"?"Balanced":"Difference";
                    Detail="Bank "+Core.Money(row["bank_cents"])+"    ·    Register "+Core.Money(row["register_cents"])+
                        "    ·    "+(Amount==0?"Balances agree.":Amount<0?"Register below bank close.":"Register above bank close.");
                    break;
                case "bill":
                    Id=Core.Num(row["bill_id"]);Series=(string)row["source"];Source="Bill";Destination="bill";
                    Status=status=="skipped"?"Skipped":status=="matched"?"Matched":"Overdue";
                    if(PriceWatch!=null){Source="Bill + watch";Detail="Recurring bill due "+Date+". No payment matched.";break;}
                    Detail=(Series=="once"?"One-time bill":"Recurring bill")+" due "+Date+". "+
                        (status=="skipped"?"Occurrence skipped in forecast.":status=="matched"?
                         "Matched to posting #"+row["matched_entry_id"]+".":"No match or skip recorded. Check for an existing payment.");
                    break;
                case "price_change":
                    Id=Core.Num(row["entry_id"]);Source="Price watch";Destination="register";Status="Possible rise";
                    Detail="Increase per month. Check the invoice before changing a plan.";
                    break;
                case "posting":
                    Id=Core.Num(row["entry_id"]);Source="Posting";Destination="register";
                    Status=status=="reviewed"?"Reviewed":"To review";
                    Detail="Posting #"+Id+"    ·    "+row["category"]+"    ·    "+
                        (row["cleared_through"]==null?"Uncleared":"Cleared through "+row["cleared_through"])+
                        (status=="pending"?"    ·    Review still required.":".");
                    break;
                default: throw new Exception("Unrecognised review source.");
            }
        }
    }

    Window weeklyWindow,weeklyBillWindow;
    void WeeklySource(long account,WeeklyItem item){
        if(Selected==null||Selected.Id!=account)throw new Exception("Reopen the review for this account.");
        switch(item.Kind){
            case "statement":
                weeklyWindow.Close();OpenInbox(account,item.Id);break;
            case "bill":
                weeklyBillWindow=OccurrenceWindow(item);
                weeklyWindow.Close();
                if(!App.Smoke)weeklyBillWindow.ShowDialog();
                break;
            case "price_change":
            case "posting":
                weeklyWindow.Close();RevealPosting(account,item.Id);break;
        }
    }

    // The optional watch is evidence for review. Opening a payment never
    // invokes the bill matcher, changes a schedule or acknowledges a posting.
    void ShowPriceWatch(StackPanel pane,long account,WeeklyItem row){
        pane.Children.Clear();pane.Visibility=Visibility.Collapsed;
        if(row==null||row.PriceWatch==null)return;
        var watch=row.PriceWatch;
        var payments=Core.Arr(watch["evidence"]).Select(Core.Dict).ToArray();
        Func<object,string> debit=n=>Core.Money(-Core.Num(n));
        var payee=(string)watch["payee"];
        var title=Label("Possible price rise    ·    "+(payee.Length>28?payee.Substring(0,27)+"…":payee)+"      "+debit(payments[1]["cents"])+"  →  "+debit(payments[2]["cents"])+
            "     "+Core.SignedMoney(watch["increase_cents"])+" per month",DesktopType.Pane);
        title.ToolTip=payee+"   ·   "+watch["category"];
        title.Name="PriceChange";title.FontWeight=FontWeights.SemiBold;title.Foreground=Appearance.Get("Warning");
        title.Margin=new Thickness(5,3,5,1);title.TextWrapping=TextWrapping.Wrap;
        var estimate=Label("If repeated     "+Core.Money(watch["calendar_year_extra_cents"])+" extra in "+watch["calendar_year"]+
            " ("+watch["payments_in_year"]+ " including this payment)   ·   "+Core.Money(watch["annualized_extra_cents"])+" over the next 12 payments");
        estimate.Name="PriceEstimate";estimate.TextWrapping=TextWrapping.Wrap;estimate.Margin=new Thickness(5,1,5,3);
        var explanation=new StackPanel{Background=Appearance.Get("WarningPaper")};
        estimate.Foreground=Appearance.Get("Warning");explanation.Children.Add(title);explanation.Children.Add(estimate);
        pane.Children.Add(explanation);
        var links=new WrapPanel{Margin=new Thickness(0,3,0,0)};
        links.Children.Add(Label(payments.All(p=>Equals(p["evidence_type"],"cleared"))?"Cleared payments":"View payments"));
        for(int i=0;i<payments.Length;i++){
            var payment=payments[i];long id=Core.Num(payment["entry_id"]);
            string text=payment["date"]+"   "+debit(payment["cents"]);
            string proof=(string)payment["evidence_type"];
            string why=proof=="cleared"?"Cleared":proof=="matched"?"Matched to bill":"Reviewed import";
            var link=Btn(text,()=>{
                if(Selected==null||Selected.Id!=account)throw new Exception("Reopen Weekly review for this account.");
                weeklyWindow.Close();RevealPosting(account,id);
            });
            link.Name="WatchPayment"+i;
            link.Tag=id;link.ToolTip=watch["payee"]+"   ·   "+watch["category"]+"   ·   "+why+"   ·   Posting #"+id;
            AutomationProperties.SetName(link,"Open "+text+" in register. "+link.ToolTip);
            links.Children.Add(link);
        }
        pane.Children.Add(links);pane.Visibility=Visibility.Visible;
    }

    DataGrid WeeklyPage(TabItem page,string help){
        var grid=GridBase();grid.Name=page.Name+"Items";grid.AutoGenerateColumns=false;
        AutomationProperties.SetName(grid,"Review items. Press Enter to open the selected source.");
        grid.HeadersVisibility=DataGridHeadersVisibility.Column;
        ApplyLedgerSurface(grid);
        grid.EnableColumnVirtualization=false;
        AddColumn(grid,"Date","Date",103,false);AddColumn(grid,"Source","Source",108,false);
        AddColumn(grid,"Description","Subject",216,false);
        AddColumn(grid,Core.Unit,"Amount",122,true);AddColumn(grid,"Status","Status",115,false);
        // Leave room for the scrollbar even when the list is short.
        grid.SizeChanged+=(s,e)=>{
            if(e.WidthChanged)grid.Columns[2].Width=Math.Max(166,e.NewSize.Width-103-108-122-115-SystemParameters.VerticalScrollBarWidth-4);
        };
        double[] widths={99,98,166,114,110};
        for(int i=0;i<widths.Length;i++)grid.Columns[i].MinWidth=widths[i];
        var content=new DockPanel();page.Content=content;
        System.Windows.Documents.TextElement.SetFontWeight(content,FontWeights.Normal);
        page.ToolTip=help;AutomationProperties.SetHelpText(page,help);
        content.Children.Add(grid);
        return grid;
    }

    void OpenWeeklyReview(){
        RequireAccount();long account=Selected.Id;
        var w=new Window{Title="Weekly review — "+Selected.Name,Width=852,Height=486,MinWidth=704,MinHeight=398,
            Background=Appearance.Get("Chrome"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        if(IsLoaded)w.Owner=this;
        weeklyWindow=w;w.Closed+=(s,e)=>weeklyWindow=null;
        var root=new DockPanel();
        w.Content=new Border{Background=w.Background,Padding=new Thickness(12,9,12,10),Child=root};
        Action<UIElement,Dock> dock=(control,side)=>{DockPanel.SetDock(control,side);root.Children.Add(control);};
        var top=DesktopChrome.Bar();dock(top,Dock.Top);
        var period=new StackPanel{Orientation=Orientation.Horizontal};
        DockPanel.SetDock(period,Dock.Right);top.Children.Add(period);
        var end=new DateInput{Name="WeekEnding",Width=120,Text=asOf.Text,VerticalAlignment=VerticalAlignment.Center,
            ToolTip="Use "+Core.Formats.Hint+". The starting date is six days earlier."};
        AutomationProperties.SetName(end,"Week ending, "+Core.Formats.Hint+"");
        var endLabel=new Label{Content="Week _ending",Target=end,VerticalAlignment=VerticalAlignment.Center};
        period.Children.Add(endLabel);period.Children.Add(end);
        var title=DesktopType.Text("MWDialogTitle","Weekly review");top.Children.Add(title);
        var accountLine=Label("");accountLine.TextWrapping=TextWrapping.Wrap;accountLine.FontWeight=FontWeights.SemiBold;
        dock(accountLine,Dock.Top);
        var coverage=Label("");coverage.Name="WeeklyCoverage";coverage.TextWrapping=TextWrapping.Wrap;
        dock(coverage,Dock.Top);
        var pages=new TabControl{Name="WeeklyPages",Margin=new Thickness(0,6,0,0),Padding=new Thickness(0),
            Background=Appearance.Get("Paper"),BorderBrush=Appearance.Get("Line")};
        AutomationProperties.SetName(pages,"Weekly review views");
        var pending=new TabItem{Name="WeeklyOpen",Header="_Open"};
        var done=new TabItem{Name="WeeklyResolved",Header="_Resolved"};
        var selectedStyle=new Style(typeof(TabItem),(Style)FindResource(typeof(TabItem)));
        var selected=new Trigger{Property=TabItem.IsSelectedProperty,Value=true};
        selected.Setters.Add(new Setter(Control.FontWeightProperty,FontWeights.SemiBold));
        selected.Setters.Add(new Setter(Control.ForegroundProperty,Appearance.Get("Accent")));
        selectedStyle.Triggers.Add(selected);
        pending.Style=done.Style=selectedStyle;
        var openGrid=WeeklyPage(pending,"Includes unresolved items from earlier weeks.");

        var resolvedGrid=WeeklyPage(done,"Current decisions for sources dated in this week.");
        pages.Items.Add(pending);pages.Items.Add(done);pages.SelectedIndex=0;
        var grid=openGrid;

        var footer=new DockPanel{Margin=new Thickness(0,8,0,0)};dock(footer,Dock.Bottom);
        var close=Btn("Close",()=>w.Close());close.IsCancel=true;close.MinWidth=76;
        DockPanel.SetDock(close,Dock.Right);footer.Children.Add(close);
        Action follow=()=>{var item=grid.SelectedItem as WeeklyItem;if(item!=null)WeeklySource(account,item);};
        var open=DesktopChrome.Tool(Btn("Open _source",follow),DesktopChrome.Open,"Enter or double-click to inspect without resolving");open.MinWidth=128;open.IsEnabled=false;
        DockPanel.SetDock(open,Dock.Right);footer.Children.Add(open);OpenRowOnActivate(openGrid,follow);OpenRowOnActivate(resolvedGrid,follow);
        var hint=Label("");
        hint.Foreground=Appearance.Get("Muted");hint.TextWrapping=TextWrapping.Wrap;footer.Children.Add(hint);
        var detail=new StackPanel{Margin=new Thickness(6,3,6,4)};
        var summary=Label("");summary.FontWeight=FontWeights.SemiBold;summary.TextWrapping=TextWrapping.Wrap;
        var why=Label("");why.Name="WeeklyEvidence";why.TextWrapping=TextWrapping.Wrap;
        detail.Children.Add(summary);detail.Children.Add(why);
        var evidence=new StackPanel{Name="PriceWatch",Visibility=Visibility.Collapsed};
        detail.Children.Add(evidence);
        dock(new Border{Background=Appearance.Get("Paper"),BorderBrush=Appearance.Get("Line"),
            BorderThickness=new Thickness(1,0,1,1),Child=detail},Dock.Bottom);
        root.Children.Add(pages);

        var current=new List<WeeklyItem>();var resolved=new List<WeeklyItem>();
        bool unknown=true;
        Action showEvidence=()=>{
            var row=grid.SelectedItem as WeeklyItem;
            bool watching=row!=null&&row.PriceWatch!=null;
            summary.Visibility=why.Visibility=watching?Visibility.Collapsed:Visibility.Visible;
            hint.Text=watching?(row.Kind=="bill"?"Prior payments matched. This bill is still overdue. Check the invoice.":"Check the invoice before changing a plan. No bill has been edited."):
                "";
            ShowPriceWatch(evidence,account,row);
            open.IsEnabled=row!=null;
            open.Content=row==null?"Open _source":row.Destination=="register"?"Open re_gister":"Open _"+row.Destination;
            if(row==null){
                summary.Text=grid.Items.Count>0?"Select a source":done.IsSelected?
                    "No resolved sources dated this week":"No open items in the available records";
                why.Text=unknown?"Bank coverage is unknown. Supply a dated closing balance to compare.":"Review reflects the current file.";
            }else{
                summary.Text=row.Subject;
                why.Text=row.Detail;
            }
        };
        openGrid.SelectionChanged+=(s,e)=>showEvidence();
        resolvedGrid.SelectionChanged+=(s,e)=>showEvidence();
        pages.SelectionChanged+=(s,e)=>{
            if(e.OriginalSource!=pages)return;
            grid=done.IsSelected?resolvedGrid:openGrid;
            showEvidence();
        };
        foreach(var tab in new[]{pending,done}){
            tab.PreviewKeyDown+=(s,e)=>{
                if(e.OriginalSource!=tab||!pages.IsEnabled)return;
                if(e.Key==Key.Left||e.Key==Key.Right){
                    e.Handled=true;
                    var target=e.Key==Key.Left?pending:done;
                    target.IsSelected=true;
                    FocusManager.SetFocusedElement(w,target);
                    if(w.IsVisible)target.Focus();
                }else if(e.Key==Key.Enter){
                    e.Handled=true;FocusManager.SetFocusedElement(w,grid);if(w.IsVisible)grid.Focus();
                }
            };
        }
        Action invalidate=()=>{
            openGrid.ItemsSource=resolvedGrid.ItemsSource=null;pages.IsEnabled=false;
            pending.Header="_Open";done.Header="_Resolved";accountLine.Text=Selected.Name;
            summary.Text="";why.Text="";open.IsEnabled=false;
            ShowPriceWatch(evidence,account,null);
            hint.Text="";
            coverage.Foreground=Appearance.Get("Ink");coverage.Text="Load the week to review this date.";
        };
        Action load=()=>{
            invalidate();
            try{
                var data=Core.Dict(AccountAction(account,"weekly_review","as_of",end.Text.Trim())["review"]);
                if(Core.Num(data["account_id"])!=account)throw new Exception("Review returned a different account.");
                var dates=Core.Dict(data["coverage"]);
                current=Core.Arr(data["open"]).Select(x=>new WeeklyItem(Core.Dict(x))).ToList();
                resolved=Core.Arr(data["resolved"]).Select(x=>new WeeklyItem(Core.Dict(x))).ToList();
                unknown=dates["latest_bank_date"]==null;
                long missing=Core.Num(dates["imports_without_comparable_close"]);
                accountLine.Text=Selected.Name+"    ·    "+data["week_start"]+"  –  "+data["as_of"]+"    ·    "+data["currency"];
                coverage.Text=(unknown?"Bank coverage unknown":"Last bank close "+dates["latest_bank_date"])+
                    "    ·    Last posting "+(dates["latest_posting"]??"unknown")+"    ·    "+
                    (dates["reconciled_through"]==null?"No completed reconciliation":"Reconciled through "+dates["reconciled_through"])+
                    (missing==0?"":"    ·    "+missing+(missing==1?" import":" imports")+" without a comparable close");
                pending.Header="_Open ("+current.Count+")";done.Header="_Resolved ("+resolved.Count+")";
                coverage.Foreground=Appearance.Get(unknown||missing>0?"Warning":"Muted");
                pages.IsEnabled=true;
                openGrid.ItemsSource=current;resolvedGrid.ItemsSource=resolved;
                if(current.Count>0)openGrid.SelectedIndex=0;
                if(resolved.Count>0)resolvedGrid.SelectedIndex=0;
                showEvidence();
                FocusManager.SetFocusedElement(w,grid);
                if(w.IsVisible)grid.Focus();
            }catch(Exception ex){
                coverage.Foreground=Appearance.Get("Danger");coverage.Text=ex.Message;
                FocusManager.SetFocusedElement(w,end);
            }
        };
        end.TextChanged+=(s,e)=>invalidate();
        end.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;load();}};
        period.Children.Add(DesktopChrome.Tool(Btn("_Load week",load),DesktopChrome.Refresh,"Review the selected week (Enter)"));
        load();
        if(!App.Smoke)w.ShowDialog();
    }
 }
}
