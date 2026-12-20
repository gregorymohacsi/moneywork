using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    class TransferCandidate{
        public long Id;public string Date{get;set;}public string Account{get;set;}public string Description{get;set;}public string Category{get;set;}public decimal Amount{get;set;}
    }
    Window TransferReviewWindow(){
        RequireAccount();var selected=register.SelectedItem as Row;
        if(register.SelectedItems.Count!=1||selected==null||selected.Id==0)throw new Exception("Select one register posting to review.");
        var w=new Window{Title="Review transfer - "+Selected.Name,Width=800,Height=375,Background=Appearance.Get("Chrome"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        if(IsLoaded)w.Owner=this;var root=new DockPanel{Margin=new Thickness(8)};w.Content=root;
        var head=new StackPanel();DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
        string signed=(selected.Deposit??-(selected.Payment??0m)).ToString("C2",System.Globalization.CultureInfo.GetCultureInfo("en-NZ"));
        head.Children.Add(Label(Selected.Name+"    "+selected.Date+"    "+selected.Payee+"    "+signed));
        var bar=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);
        bool standalone=selected.Kind=="transfer"&&selected.Peer==0;
        long revision=registerRevision,account=Selected.Id;
        Action<string> classify=purpose=>{
            if(Selected==null||Selected.Id!=account||register.SelectedItem!=selected)throw new Exception("Select this payment again.");
            AccountAction(account,"classify_transfer","entry_ids",new[]{selected.Id},"payee",selected.Payee,"memo",selected.Memo??"",
              "purpose",purpose,"expected_revision",revision,"approve",true);
            w.Close();LoadAccounts();
        };
        if(standalone){
            head.Children.Add(Label(selected.Category+"    ·    No linked credit. Excluded from spending."));
            bar.Children.Add(Btn("_Restore category",()=>classify("restore")));
        }else if(selected.Kind=="unreviewed"&&selected.MissingCategory&&selected.Payment.HasValue&&selected.StatementReviewed!=null){
            var choice=new ComboBox{ItemsSource=new[]{"Own savings","Credit card payment"},MinWidth=150,Margin=new Thickness(4,0,0,0)};
            var mark=Btn("Mark transfer",()=>classify(choice.SelectedIndex==0?"savings":"card_payment"));
            mark.IsEnabled=false;choice.SelectionChanged+=(s,e)=>mark.IsEnabled=choice.SelectedIndex>=0;
            var opt=new StackPanel{Orientation=Orientation.Horizontal};opt.Children.Add(Label("Own transfer without a receiving entry"));opt.Children.Add(choice);opt.Children.Add(mark);head.Children.Add(opt);
        }
        if(selected.Kind=="transfer"&&!standalone){
            head.Children.Add(Label("Linked account: "+selected.PeerName));
            if(selected.ReviewLink)bar.Children.Add(Btn("_Restore original categories",()=>{
                Core.Call(Core.Req("unlink_transfer","id",Selected.Id,"entry_id",selected.Id,"peer_id",selected.Peer));w.Close();LoadAccounts();
            }));
        }else{
            var grid=GridBase();grid.AutoGenerateColumns=false;
            AddColumn(grid,"Account","Account",155,false);AddColumn(grid,"Date","Date",98,false);AddColumn(grid,"Description","Description",190,false);AddColumn(grid,"Original category","Category",145,false);AddColumn(grid,"Amount","Amount",92,true);
            var rows=Core.Arr(Core.Call(Core.Req("transfer_candidates","id",Selected.Id,"entry_id",selected.Id))).Select(Core.Dict).Select(d=>new TransferCandidate{Id=Core.Num(d["id"]),Date=(string)d["date"],Account=(string)d["account"],Description=(string)d["payee"],Category=(string)d["category"],Amount=Core.Num(d["cents"])/100m}).ToList();
            head.Children.Add(Label(rows.Count==0?"No opposite amount in another account within seven days.":"Select the other posting. Linking excludes both sides from household income and expenses."));
            grid.ItemsSource=rows;grid.SelectedIndex=-1;root.Children.Add(grid);
            bar.Children.Add(Btn("_Link selected postings",()=>{
                var target=grid.SelectedItem as TransferCandidate;if(target==null)throw new Exception("Choose the matching posting in the other account.");
                Core.Call(Core.Req("link_transfer","id",Selected.Id,"entry_id",selected.Id,"peer_id",target.Id));w.Close();LoadAccounts();
            }));
        }
        var close=Btn("Close",()=>w.Close());close.IsCancel=true;bar.Children.Add(close);return w;
    }
    void ExerciseTransferReview(string folder){
        long source=Selected.Id;var dest=accounts.First(x=>x.Id!=source);
        const string header="Date,Unique Id,Payee,Amount\n";
        ImportFiction(header+"2027-02-01,from-fixture,Fictional transfer out,-125.00");
        list.SelectedItem=accounts.Single(x=>x.Id==dest.Id);ImportFiction(header+"2027-02-02,to-fixture,Fictional transfer in,125.00");
        list.SelectedItem=accounts.Single(x=>x.Id==source);tabs.SelectedIndex=1;string name="Fictional transfer out";
        Action select=()=>{register.SelectedItem=register.Items.Cast<Row>().Single(x=>x.Payee==name);};select();
        long before=Selected.Balance;var review=TransferReviewWindow();var grid=Controls<DataGrid>(review).Single();
        if(grid.Items.Count!=1||grid.SelectedItem!=null)throw new Exception("Transfer candidates were preselected or incorrectly scoped");
        grid.SelectedIndex=0;RenderElement((FrameworkElement)review.Content,System.IO.Path.Combine(folder,"22-transfer-review.png"),780,335);
        Click(review,"_Link selected postings");select();var linked=(Row)register.SelectedItem;
        if(Selected.Balance!=before||linked.Kind!="transfer"||!linked.ReviewLink||linked.PeerName!=dest.Name)throw new Exception("Transfer review modified cash or failed to link accounts");
        var result=Core.Dict(Core.Call(Core.Req("monthly_report","month","2027-02-01")));if(Core.Num(result["spent"])!=0||Core.Num(result["received"])!=0)throw new Exception("Confirmed transfer counted in household activity");
        var undo=TransferReviewWindow();Click(undo,"_Restore original categories");select();if(((Row)register.SelectedItem).Kind!="unreviewed")throw new Exception("Restored transfer lost prior review status");
    }
 }
}
