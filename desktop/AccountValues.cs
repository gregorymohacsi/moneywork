using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    Window valueWindow;
    EntryForm valueEntry;

    static bool ValueKind(string type){return type=="Investment"||type=="Savings";}
    static string InvestmentSummary(Dictionary<string,object> line,string cutoff){
        var basis=Core.Dict(line["valuation"]);
        if(line["worth_cents"]==null)return "No valuation through "+cutoff;
        var snapshot=Core.Dict(basis["snapshot"]);
        string summary=Core.Money(line["worth_cents"])+" in net worth   ·   "+BasisLabel(basis);
        if(Core.Num(basis["age_days"])>0){
            summary+="   ·   Through "+cutoff;
            if(Core.Num(basis["later_postings_cents"])!=0)summary+=" including "+Core.SignedMoney(basis["later_postings_cents"])+" in later postings";
        }
        return summary+"   ·   "+snapshot["source"];
    }
    static string WorthLabel(Dictionary<string,object> p){
        var counts=Core.Dict(p["value_status"]);
        if(p["worth"]==null)return "unavailable (missing valuation)";
        string total=Core.Money(p["worth"]);
        if(Core.Num(counts["check"])>0)return total+" (check negative value)";
        if(Core.Num(counts["stale"])>0)return total+" (stale value)";
        if(Core.Num(counts["carried"])>0)return total+" (carried forward)";
        return total;
    }
    static string BasisLabel(Dictionary<string,object> basis){
        if(basis==null||Equals(basis["state"],"register"))return "Register";
        if(Equals(basis["state"],"missing"))return "No valuation";
        string date=(string)Core.Dict(basis["snapshot"])["as_of"];
        switch((string)basis["state"]){
            case "dated":return "Valued "+date;
            case "stale":return "Stale · "+date;
            case "check":return "Check "+date;
            default:return "From "+date;
        }
    }
    bool CanOpenValueRow(){
        var row=worthGrid.SelectedItem as BalanceLine;return row!=null&&ValueKind(row.Type);
    }
    void BindValues(Dictionary<string,object> data){
        var keep=worthGrid.SelectedItem as BalanceLine;
        var rows=Core.Arr(data["balances"]).Select(Core.Dict).Select(d=>new BalanceLine{
            Id=Core.Num(d["id"]),Account=(string)d["name"],Type=(string)d["kind"],Balance=Core.Num(d["balance"])/100m,
            Worth=d["worth_cents"]==null?(decimal?)null:Core.Num(d["worth_cents"])/100m,
            Basis=BasisLabel(d.ContainsKey("valuation")?Core.Dict(d["valuation"]):null),
            Limit=d["limit"]==null?(decimal?)null:Core.Num(d["limit"])/100m,
            Undrawn=d["undrawn"]==null?(decimal?)null:Core.Num(d["undrawn"])/100m
        }).ToList();
        bool hasValues=rows.Any(r=>r.Basis!="Register"),credit=rows.Any(r=>r.Limit.HasValue);
        foreach(var column in worthGrid.Columns){
            if(column.SortMemberPath=="Worth"||column.SortMemberPath=="Basis")column.Visibility=hasValues?Visibility.Visible:Visibility.Collapsed;
            if(column.SortMemberPath=="Limit"||column.SortMemberPath=="Undrawn")column.Visibility=credit?Visibility.Visible:Visibility.Collapsed;
        }
        worthGrid.ItemsSource=rows;
        FitBalanceAccount();
        if(keep!=null)worthGrid.SelectedItem=rows.FirstOrDefault(r=>r.Id==keep.Id);
    }

    void FitBalanceAccount(){
        var account=worthGrid.Columns[0];
        var other=worthGrid.Columns.Skip(1).Where(c=>c.Visibility==Visibility.Visible).Sum(c=>c.ActualWidth>20?c.ActualWidth:c.Width.Value);
        account.Width=new DataGridLength(Math.Max(176,Math.Floor(worthGrid.ActualWidth-other-SystemParameters.VerticalScrollBarWidth-5)));
    }

    sealed class ValueLine {
        public long Id;
        public string Date{get;set;} public string Source{get;set;} public string Status{get;set;}
        public decimal Amount{get;set;} public string Detail;
        public static ValueLine Read(object input){
            var r=Core.Dict(input);
            return new ValueLine{Id=Core.Num(r["id"]),Date=(string)r["as_of"],Source=(string)r["source"],
                Status=(bool)r["superseded"]?"Replaced":r["supersedes"]==null?"Recorded":"Correction",
                Amount=Core.Num(r["value_cents"])/100m,
                Detail="Total "+Core.Money(r["total_cents"])+(Core.Num(r["wallet_elsewhere_cents"])==0?"":"   ·   Wallet elsewhere "+Core.Money(r["wallet_elsewhere_cents"]))+
                    "   ·   Recorded "+r["saved_utc"]+" UTC"};
        }
    }
    void OpenAccountValues(){
        bool inReport=tabs.SelectedIndex==3&&reportSections.SelectedIndex==1;
        var eligible=accounts.Where(a=>ValueKind(a.Type)).ToList();
        if(eligible.Count==0)throw new Exception("Add an Investment or Savings account in Banking first.");
        var w=new Window{Title="Account values",Width=734,Height=487,MinWidth=648,MinHeight=423,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink")};
        DesktopType.WindowText(w);if(IsLoaded)w.Owner=this;
        var layout=new DockPanel();w.Content=new Border{Padding=new Thickness(12),Background=w.Background,Child=layout};
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);layout.Children.Add(top);
        var scope=new ComboBox{Name="ValueAccount",ItemsSource=eligible,DisplayMemberPath="Name",MinHeight=27,VerticalContentAlignment=VerticalAlignment.Center};
        var through=new DateInput{Name="ValueThrough",Text=inReport?reportThrough??spendThrough:asOf.Text,
            MinHeight=27,VerticalContentAlignment=VerticalAlignment.Center};
        var head=DesktopChrome.Bar();head.Children.Add(DesktopChrome.Section("Account values   ·   "+Core.Unit));top.Children.Add(head);
        var metric=DesktopType.Text("MWFigure");metric.Name="ValueWorth";metric.Margin=new Thickness(4,6,4,2);
        var context=MixText("","Muted");context.Name="ValueContext";context.Margin=new Thickness(4,0,4,7);
        var table=GridBase();table.AutoGenerateColumns=false;table.CanUserSortColumns=false;
        table.Name="ValueHistory";table.HeadersVisibility=DataGridHeadersVisibility.Column;
        ApplyLedgerSurface(table);AutomationProperties.SetName(table,"Valuation history, newest first");
        AddColumn(table,"As of","Date",112,false);AddColumn(table,"Source","Source",225,false);
        AddColumn(table,"In net worth","Amount",135,true);AddColumn(table,"Record","Status",113,false);
        table.SizeChanged+=(s,e)=>table.Columns[1].Width=new DataGridLength(Math.Max(160,table.ActualWidth-383));
        var detail=MixText("","Muted");detail.Margin=new Thickness(3,5,3,3);
        table.SelectionChanged+=(s,e)=>{
            var row=table.SelectedItem as ValueLine;
            detail.Text=row==null?"":row.Detail;detail.ToolTip=row==null?null:row.Source;
        };
        Action<long> refresh=keep=>{
            table.Tag=null;table.ItemsSource=null;metric.Text="";detail.Text="";
            try{
                var account=(Account)scope.SelectedItem;
                var values=Core.Dict(AccountAction(account.Id,"account_values","through",InputDate(through))["values"]);
                var basis=Core.Dict(values["basis"]);string state=(string)basis["state"];
                var history=Core.Arr(values["history"]).Select(ValueLine.Read).ToList();
                var amount=basis["worth_cents"];
                metric.Text=amount==null?"No valuation through "+values["through"]:Core.Money(amount)+" in net worth";
                context.Foreground=Appearance.Get(state=="stale"||state=="check"||state=="missing"?"Warning":"Muted");
                context.Text="Posted balance "+Core.Money(values["register_cents"]);
                if(basis["snapshot"]==null)context.Text+=state=="register"?"   ·   Using register until a value is recorded.":"   ·   Record a closing value to complete household net worth.";
                else{
                    var snap=Core.Dict(basis["snapshot"]);
                    context.Text+="   ·   "+BasisLabel(basis);
                    if(Core.Num(basis["age_days"])>0)context.Text+="   ·   "+basis["age_days"]+(Core.Num(basis["age_days"])==1?" day old":" days old")+"   ·   Later postings "+Core.SignedMoney(basis["later_postings_cents"]);
                }
                if((bool)values["truncated"])context.Text+="   ·   Latest 120 records. Choose an earlier date for older values.";
                table.ItemsSource=history;table.Tag=values;
                var selected=history.FirstOrDefault(r=>r.Id==keep)??history.FirstOrDefault();
                if(selected!=null){table.SelectedItem=selected;table.ScrollIntoView(selected);}
            }catch(Exception ex){context.Foreground=Appearance.Get("Danger");context.Text=ex.Message;}
        };
        var show=Btn("_Show",()=>refresh(0));show.IsDefault=true;show.VerticalAlignment=VerticalAlignment.Bottom;
        var fields=new Grid{Margin=new Thickness(0,4,0,0)};
        fields.ColumnDefinitions.Add(new ColumnDefinition());fields.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(166)});
        fields.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(90)});
        fields.Children.Add(EntryField("_Account",scope));var date=EntryField("_Through ("+Core.Formats.Hint+")",through);Grid.SetColumn(date,1);
        fields.Children.Add(date);Grid.SetColumn(show,2);fields.Children.Add(show);top.Children.Add(fields);top.Children.Add(metric);top.Children.Add(context);
        var footer=new DockPanel{Margin=new Thickness(0,6,0,0)};
        var close=Btn("_Close",w.Close);close.IsCancel=true;DockPanel.SetDock(close,Dock.Right);footer.Children.Add(close);
        var record=DesktopChrome.Tool(Btn("_Record value...",()=>{
            var account=(Account)scope.SelectedItem;
            if(table.Tag==null){refresh(0);if(table.Tag==null)return;}
            string day=InputDate(through);
            EditAccountValue(w,account,day,(saved,id)=>{
                if(String.CompareOrdinal(saved,day)>0)through.Text=saved;
                refresh(id);table.Focus();
                RefreshBar();
                if(tabs.SelectedIndex==5)ShowInvestments();
                if(inReport)RefreshReport();else if(tabs.SelectedIndex==4)BuildHome();
            });
        }),DesktopChrome.Add,"Record a closing value after preview");
        DockPanel.SetDock(record,Dock.Left);footer.Children.Add(record);
        footer.Children.Add(MixText("  Values affect net worth only.","Muted"));
        DockPanel.SetDock(footer,Dock.Bottom);layout.Children.Add(footer);
        DockPanel.SetDock(detail,Dock.Bottom);layout.Children.Add(detail);layout.Children.Add(table);
        scope.SelectionChanged+=(s,e)=>refresh(0);
        through.TextChanged+=(s,e)=>{
            table.Tag=null;table.ItemsSource=null;metric.Text="";detail.Text="";context.Foreground=Appearance.Get("Muted");
            context.Text="Choose Show for this date.";
        };
        long selectedId=inReport&&CanOpenValueRow()?((BalanceLine)worthGrid.SelectedItem).Id:Selected==null?0:Selected.Id;
        if(tabs.SelectedIndex==5)selectedId=investingId;
        scope.SelectedItem=eligible.FirstOrDefault(a=>a.Id==selectedId)??eligible[0];
        FocusManager.SetFocusedElement(w,scope);valueWindow=w;
        w.Closed+=(s,e)=>{valueWindow=null;if(inReport)worthGrid.Focus();};
        if(!App.Smoke)w.ShowDialog();
    }

    void EditAccountValue(Window owner,Account account,string day,Action<string,long> saved){
        bool portfolio=account.Type=="Investment";
        string help=portfolio?"Use the same basis each time. For investments excluding wallet cash, enter zero for wallet. For a total including cash, deduct only the wallet amount already tracked separately.":
            "Use the closing balance from your statement. The register and spending room will stay unchanged.";
        var f=new EntryForm("Record account value",account.Name+"   ·   "+Core.Unit+"\n"+help);
        var date=new DateInput{Name="ValueDate",Text=day};
        var source=new TextBox{Name="ValueSource",MaxLength=80};
        var total=new TextBox{Name="ValueTotal",TextAlignment=TextAlignment.Right};
        var wallet=new TextBox{Name="ValueWallet",TextAlignment=TextAlignment.Right};
        f.Field("_As of ("+Core.Formats.Hint+")",date);f.Field("S_ource",source);
        f.Field(portfolio?"Portfolio _total":"Closing _balance",total);
        if(portfolio)f.Field("_Wallet counted elsewhere",wallet);
        var status=MixText("","Muted");status.Name="ValueReview";
        var preview=new Button{Content="_Preview",HorizontalAlignment=HorizontalAlignment.Left,MinWidth=94,Padding=new Thickness(8,3,8,3)};
        f.Detail(preview);f.Detail(status);
        f.Finish("_Save value",()=>{
            if(status.Tag==null)throw new Exception("Preview the value before saving.");
            string effective=InputDate(date);
            var result=AccountAction(account.Id,"save_account_value","reviewed",status.Tag,"approve",true);
            return ()=>saved(effective,Core.Num(result["value_id"]));
        });
        var save=Controls<Button>(f).Single(b=>b.IsDefault);
        save.IsDefault=false;save.IsEnabled=false;preview.IsDefault=true;
        Action clear=()=>{
            save.IsEnabled=false;status.Tag=null;status.Text="";
            Controls<TextBlock>(f).Single(t=>t.Name=="Validation").Visibility=Visibility.Collapsed;
        };
        foreach(var field in new[]{date,source,total,wallet})field.TextChanged+=(s,e)=>clear();
        preview.Click+=(s,e)=>{
            clear();
            try{
                var r=Core.Dict(AccountAction(account.Id,"preview_account_value","as_of",InputDate(date),"source",source.Text,
                    "total",Core.ExactAmount(total.Text),"wallet_elsewhere",portfolio?Core.ExactAmount(wallet.Text):null)["review"]);
                status.Tag=r;status.Foreground=Appearance.Get("Ink");
                status.Text="In net worth   "+Core.Money(r["value_cents"])+"   ·   Posted balance stays "+Core.Money(r["register_cents"])+
                    (r["supersedes"]!=null?"\nCorrection replaces "+Core.Money(r["previous_worth_cents"])+" for this date. Both records are kept.":"");
                save.IsEnabled=true;
            }catch(Exception ex){status.Foreground=Appearance.Get("Danger");status.Text=ex.Message;}
        };
        valueEntry=f;f.Closed+=(s,e)=>valueEntry=null;
        if(!App.Smoke){f.Owner=owner;f.ShowDialog();}
    }
 }
}
