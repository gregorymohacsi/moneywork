using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    class Occurrence{
        public string Date{get;set;}public string Name{get;set;}public string Category{get;set;}public decimal Amount{get;set;}public string Status{get;set;}public string Posted{get;set;}
        public string Source;public long BillId;public long? Entry;
    }
    class BillMatch{public long Id;public decimal Amount{get;set;}public bool Changed;public string Date{get;set;}public string Payee{get;set;}public string Category{get;set;}}
    Window OccurrenceWindow(WeeklyItem target=null){
        RequireAccount();long account=Selected.Id;var cut=DateTime.ParseExact(target==null?asOf.Text:target.Date,"yyyy-MM-dd",CultureInfo.InvariantCulture);
        var w=new Window{Title="Review bill occurrences - "+Selected.Name,Width=910,Height=520,Background=Appearance.Get("Chrome"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        if(IsLoaded)w.Owner=this;
        var root=new DockPanel();w.Content=new Border{Child=root,Background=Appearance.Get("Chrome"),Padding=new Thickness(8)};
        DesktopType.WindowText(w);w.Foreground=Appearance.Get("Ink");
        var bounds=new WrapPanel();DockPanel.SetDock(bounds,Dock.Top);root.Children.Add(bounds);
        var from=new DateInput("Due from"){Name="DueFrom",Width=120,Text=cut.AddDays(-30).ToString("yyyy-MM-dd")};var end=new DateInput("Due through"){Name="DueEnd",Width=120,Text=cut.AddDays(31).ToString("yyyy-MM-dd")};
        if(target!=null)from.Text=end.Text=target.Date;
        bounds.Children.Add(Label("Due from"));bounds.Children.Add(from);bounds.Children.Add(Label("Through"));bounds.Children.Add(end);
        var list=GridBase();list.Name="DueList";list.AutoGenerateColumns=false;
        AddColumn(list,"Due","Date",95,false);AddColumn(list,"Bill or deposit","Name",195,false);AddColumn(list,"Scheduled","Amount",100,true);AddColumn(list,"Category","Category",160,false);AddColumn(list,"Status","Status",88,false);AddColumn(list,"Register date","Posted",110,false);
        var choices=GridBase();choices.Name="PossiblePostings";choices.AutoGenerateColumns=false;
        AddColumn(choices,"Posting date","Date",105,false);AddColumn(choices,"Payee","Payee",245,false);AddColumn(choices,"Posted","Amount",110,true);AddColumn(choices,"Register category","Category",200,false);
        var hint=Label("Select a bill to review register postings.");hint.TextWrapping=TextWrapping.Wrap;
        Dictionary<string,object> review=null;
        var matchButton=Btn("_Match selected posting",()=>{});matchButton.IsEnabled=false;
        string prompt="";
        choices.SelectionChanged+=(s,e)=>{
            var row=choices.SelectedItem as BillMatch;
            matchButton.IsEnabled=row!=null;
            bool changed=row!=null&&row.Changed;
            matchButton.Content=changed?"_Confirm changed amount":"_Match selected posting";
            hint.Foreground=Appearance.Get(changed?"Warning":"Ink");
            hint.Text=changed?"Scheduled "+Core.SignedMoney(review["cents"])+"   ·   Posted "+Core.SignedMoney((long)(row.Amount*100m))+
                " on "+row.Date+". Match this occurrence only. The schedule stays as set.":prompt;
        };
        Func<Occurrence> selected=()=>{var item=list.SelectedItem as Occurrence;if(item==null)throw new Exception("Select a dated bill.");return item;};
        Func<string,Occurrence,Dictionary<string,object>> req=(cmd,item)=>Core.Req(cmd,"id",account,"source",item.Source,"bill_id",item.BillId,"date",item.Date,"cents",(long)(item.Amount*100m),"name",item.Name);
        Action load=()=>{
            list.ItemsSource=Core.Arr(Core.Call(Core.Req("bill_occurrences","id",account,"from",from.Text,"through",end.Text))).Select(Core.Dict).Select(d=>new Occurrence{Date=(string)d["date"],Name=(string)d["name"],Amount=Core.Num(d["cents"])/100m,Category=(string)d["category"],Status=(string)d["status"],Source=(string)d["source"],BillId=Core.Num(d["bill_id"]),Posted=d.ContainsKey("posted")?(string)d["posted"]:null,Entry=d.ContainsKey("entry_id")&&d["entry_id"]!=null?(long?)Core.Num(d["entry_id"]):null}).ToList();
            choices.ItemsSource=null;
        };
        bounds.Children.Add(Btn("_Load dates",load));
        list.SelectionChanged+=(s,e)=>Safe(()=>{choices.ItemsSource=null;var item=list.SelectedItem as Occurrence;if(item==null)return;
            if(item.Status!="Unreviewed"){hint.Text=item.Status=="Matched"?"This occurrence uses the linked register posting's date and amount.":"This occurrence is skipped in forecasts.";return;}
            review=Core.Dict(AccountAction(account,"bill_posting_review","source",item.Source,"bill_id",item.BillId,"date",item.Date)["review"]);
            if(Core.Num(review["cents"])!=(long)(item.Amount*100m)||!Equals(review["name"],item.Name)||!Equals(review["category"],item.Category))
                throw new Exception("Bill changed. Reload dates before matching.");
            var options=Core.Arr(review["choices"]).Select(Core.Dict).Select(d=>new BillMatch{Id=Core.Num(d["id"]),Date=(string)d["date"],Payee=(string)d["payee"],Category=(string)d["category"],Amount=Core.Num(d["cents"])/100m,Changed=(bool)d["changed"]}).ToList();
            prompt=options.Count+" possible postings. Exact amount within 31 days, or the same payee and category within 7 days for a changed debit.";
            choices.ItemsSource=options;choices.SelectedIndex=-1;hint.Text=prompt;
        });
        var bar=new WrapPanel();DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);
        bar.Children.Add(matchButton);
        matchButton.Click+=(s,e)=>Safe(()=>{
            var row=choices.SelectedItem as BillMatch;
            if(row==null||review==null)throw new Exception("Choose a posting first.");
            AccountAction(account,"confirm_bill_posting","review",review,"entry_id",row.Id,"approve",true,"accept_change",row.Changed);
            RefreshReminderAccount(account);load();RefreshBudget();RefreshForecast();
        });
        bar.Children.Add(Btn("_Skip this occurrence",()=>{var item=selected();if(item.Status!="Unreviewed")throw new Exception("Undo the previous decision first.");Core.Call(req("skip_bill",item));RefreshReminderAccount(account);load();RefreshBudget();RefreshForecast();}));
        bar.Children.Add(Btn("_Undo decision",()=>{var item=selected();if(item.Status=="Unreviewed")throw new Exception("Select a matched or skipped bill.");var command=req("undo_bill_review",item);command["entry_id"]=item.Entry;Core.Call(command);RefreshReminderAccount(account);load();RefreshBudget();RefreshForecast();}));
        bar.Children.Add(Btn("Close",()=>w.Close()));
        var split=new Grid();split.RowDefinitions.Add(new RowDefinition{Height=new GridLength(3,GridUnitType.Star)});split.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});split.RowDefinitions.Add(new RowDefinition{Height=new GridLength(2,GridUnitType.Star)});
        split.Children.Add(list);Grid.SetRow(hint,1);split.Children.Add(hint);Grid.SetRow(choices,2);split.Children.Add(choices);root.Children.Add(split);load();
        if(target!=null){
            var found=list.Items.Cast<Occurrence>().SingleOrDefault(o=>o.Date==target.Date&&o.Source==target.Series&&o.BillId==target.Id);
            if(found==null||found.Name!=target.Subject||found.Amount!=target.Amount)
                throw new Exception("The bill has changed. Reload the review.");
            list.SelectedItem=found;list.ScrollIntoView(found);
            System.Windows.Input.FocusManager.SetFocusedElement(w,list);
        }
        return w;
    }
 }
}
