using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    long investingId;
    string investingFile;
    static string InvestmentDate(string day){return OverviewDate(day,"d MMM yyyy");}

    void ShowInvestments(string savedDay=null){
        string day=asOf.Text;
        var page=new StackPanel{Margin=new Thickness(10,8,10,14),MaxWidth=1500};
        holdings.Content=new ScrollViewer{Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        var head=new DockPanel{Margin=new Thickness(5,3,5,10)};
        DockAt(head,DesktopChrome.Tool(Btn("Add investment",NewInvestment),DesktopChrome.Add),Dock.Right);
        DockAt(head,DesktopChrome.Tool(Btn("Net worth history",()=>OpenWorthHistory(day)),DesktopChrome.History),Dock.Right);
        var title=new WrapPanel();
        title.Children.Add(CaptionText("Investing    ","Ink",22,true));
        title.Children.Add(CaptionText(InvestmentDate(day)+"    ·    "+Core.Unit));
        head.Children.Add(title);page.Children.Add(head);
        if(savedDay!=null&&String.CompareOrdinal(savedDay,day)>0)
            page.Children.Add(CaptionText("Saved the value for "+InvestmentDate(savedDay)+". This view ends on "+InvestmentDate(day)+".","Warning",14,true));
        var funds=accounts.Where(a=>a.Type=="Investment").ToList();
        if(funds.Count==0){
            var start=new StackPanel{Margin=new Thickness(8,14,8,14)};
            start.Children.Add(CaptionText("Track an investment account","Ink",19,true));
            start.Children.Add(CaptionText("Add your account, then record the date, source and value from your statement. Each new date adds a point to your history."));
            var add=Btn("Add investment…",NewInvestment);
            add.HorizontalAlignment=HorizontalAlignment.Left;add.Margin=new Thickness(0,14,0,0);
            start.Children.Add(add);page.Children.Add(Surface(start));return;
        }
        var pos=Core.Dict(AccountAction(0,"accounts","through",day)["position"]);
        var balances=Core.Arr(pos["balances"]).Select(Core.Dict).ToDictionary(r=>Core.Num(r["id"]));
        var active=funds.Where(a=>balances.ContainsKey(a.Id)).ToList();
        var picked=funds.FirstOrDefault(a=>a.Id==investingId)??active.FirstOrDefault()??funds[0];
        investingId=picked.Id;
        var body=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        Action draw=()=>{
            investingId=picked.Id;
            var left=InvestmentDetails(picked,day,balances.ContainsKey(picked.Id));
            var right=InvestmentPayments(picked,day,balances);
            var grid=new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(39,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(61,GridUnitType.Star)});
            grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            grid.Children.Add(left);grid.Children.Add(right);
            Action<double> arrange=width=>{
                bool narrow=width<825;
                Grid.SetColumnSpan(left,narrow?2:1);
                Grid.SetColumn(right,narrow?0:1);Grid.SetColumnSpan(right,narrow?2:1);Grid.SetRow(right,narrow?1:0);
            };
            arrange(body.ActualWidth);
            grid.SizeChanged+=(s,e)=>arrange(e.NewSize.Width);
            body.Content=grid;
        };
        if(funds.Count>1){
            var line=new DockPanel{Margin=new Thickness(5,0,5,6)};
            var available=active.Select(a=>balances[a.Id]["worth_cents"]).ToArray();
            string total=available.Length==0?"No open accounts":available.Any(v=>v==null)?"Portfolio total unavailable · missing value":
                "Portfolio total   "+ReportDollars(available.Sum(v=>Core.Num(v)/100m));
            var label=CaptionText(total,"Ink",15,true);label.Margin=new Thickness(14,0,2,0);
            DockAt(line,label,Dock.Right);
            var picker=new ComboBox{Name="InvestmentPicker",ItemsSource=funds,DisplayMemberPath="Display",SelectedItem=picked,MinHeight=29};
            AutomationProperties.SetName(picker,"Investment account");
            picker.SelectionChanged+=(s,e)=>{picked=(Account)picker.SelectedItem;Safe(draw);};
            line.Children.Add(picker);page.Children.Add(line);
        }
        page.Children.Add(body);draw();
    }

    StackPanel InvestmentDetails(Account fund,string day,bool open){
        Map values=open?Core.Dict(AccountAction(fund.Id,"account_values","through",day)["values"]):null;
        var basis=open?Core.Dict(values["basis"]):null;
        var snap=open?Core.Dict(basis["snapshot"]):null;
        var column=new StackPanel();
        var summary=new StackPanel();
        summary.Children.Add(CaptionText(fund.Name,"LedgerBandInk",18,true));
        string amount=snap==null?(open?"No valuation":"Not open yet"):Core.Money(basis["worth_cents"]);
        var value=CaptionText(amount,"LedgerBandInk",snap==null?25:36,true);
        value.Name="InvestmentWorth";value.Margin=new Thickness(0,8,0,1);summary.Children.Add(value);
        string note=!open?"This account opens after "+InvestmentDate(day)+".":snap==null?"Record a value to include this account in net worth.":
            "In net worth on "+InvestmentDate(day);
        summary.Children.Add(CaptionText(note,"LedgerBandInk",14));
        var actions=new WrapPanel{Margin=new Thickness(-2,16,0,0)};
        if(open){
            var update=Btn("Record value…",()=>EditAccountValue(this,fund,day,(saved,id)=>{
                RefreshBar();ShowInvestments(saved);
            }));
            update.Name="RecordInvestment";update.FontWeight=FontWeights.SemiBold;
            update.Padding=new Thickness(12,6,12,6);
            actions.Children.Add(update);
        }
        var registerLink=Btn("Open register",()=>OpenAccount(fund));
        registerLink.Name="InvestmentRegister";registerLink.Padding=new Thickness(12,6,12,6);
        actions.Children.Add(registerLink);summary.Children.Add(actions);
        var banner=Surface(summary);banner.Background=Appearance.Get("LedgerBand");banner.Padding=new Thickness(20,16,18,16);
        column.Children.Add(banner);
        if(!open)return column;
        var history=new StackPanel();
        var top=new DockPanel();
        DockAt(top,DesktopChrome.Tool(Btn("All records",OpenAccountValues),DesktopChrome.History),Dock.Right);
        top.Children.Add(CaptionText("Valuation history","Ink",16,true));history.Children.Add(top);
        var rows=Core.Arr(values["history"]).Select(Core.Dict).Where(r=>!(bool)r["superseded"]).ToList();
        if(rows.Count>1){
            var points=rows.AsEnumerable().Reverse().ToArray();
            var labels=points.Select(r=>InvestmentDate((string)r["as_of"])).ToArray();
            history.Children.Add(Trend(points.Select(r=>ReportMoney(r["value_cents"])).ToArray(),labels.First(),labels.Last(),"SliceTeal",labels));
            history.Children.Add(CaptionText("Recorded values in date order. Deposits and withdrawals can change the value.","Muted",12));
        }
        if(snap!=null){
            long age=Core.Num(basis["age_days"]);
            if(Equals(basis["state"],"check"))history.Children.Add(CaptionText("Check the negative value after later postings.","Warning",13,true));
            if(age>31)history.Children.Add(CaptionText("Last valued "+age+" days ago. Check for a newer statement.","Warning",13,true));
            foreach(var row in rows.Take(3)){
                var item=new DockPanel{Margin=new Thickness(0,11,0,1)};
                DockAt(item,CaptionText(Core.Money(row["value_cents"]),"Ink",15,true),Dock.Right);
                item.Children.Add(CaptionText(InvestmentDate((string)row["as_of"]),"Ink",14,true));history.Children.Add(item);
                history.Children.Add(CaptionText((string)row["source"]));
                if(Core.Num(row["wallet_elsewhere_cents"])>0)
                    history.Children.Add(CaptionText("After deducting "+Core.Money(row["wallet_elsewhere_cents"])+" of wallet cash tracked elsewhere."));
            }
            if(rows.Count==1){
                var hint=CaptionText("Record a value on another date to see the trend.");
                hint.Margin=new Thickness(0,10,0,3);history.Children.Add(hint);
            }
            if(Core.Num(basis["later_postings_cents"])!=0)
                history.Children.Add(CaptionText("Later postings included in net worth    "+Core.SignedMoney(basis["later_postings_cents"]),"Accent",13,true));
        }else history.Children.Add(CaptionText("Use the "+Core.Unit+" closing value from your investment provider."));
        history.Children.Add(new Border{Background=Appearance.Get("Line"),Height=1,Margin=new Thickness(0,13,0,10)});
        var posted=new DockPanel{Margin=new Thickness(0,0,0,3)};
        DockAt(posted,CaptionText(Core.Money(values["register_cents"]),"Ink",14,true),Dock.Right);
        posted.Children.Add(CaptionText("Posted balance","Ink",14,true));history.Children.Add(posted);
        history.Children.Add(CaptionText("This balance comes from the register. Recording a valuation leaves it unchanged."));
        column.Children.Add(Surface(history));return column;
    }

    // Payee search is for reviewing bank evidence only. Matching a name does
    // not link transfers, establish cost basis or change the account value.
    sealed class InvestmentPayment {
        public Account Bank;
        public long Id;
        public string Day,Payee,Category;
        public decimal Paid;
    }
    IEnumerable<InvestmentPayment> FindInvestmentPayments(string term,string from,string day,Dictionary<long,Map> balances){
        foreach(var bank in accounts.Where(a=>CashKind(a.Type)||a.Type=="Credit card")){
            Map line;
            if(!balances.TryGetValue(bank.Id,out line))continue;
            string opening=(string)line["opening_date"];
            string start=String.CompareOrdinal(from,opening)<0?opening:from;
            long after=0;
            do{
                var result=AccountAction(bank.Id,"query","start",start,"end",day,"search",term,"after_id",after);
                foreach(var row in Core.Arr(result["rows"]).Select(Core.Dict)){
                    string payee=(string)row["payee"];
                    if(Core.Num(row["cents"])>=0||!Includes(payee,term))continue;
                    yield return new InvestmentPayment{Bank=bank,Id=Core.Num(row["id"]),Day=(string)row["date"],
                        Payee=payee,Category=(string)row["category"],Paid=-(Core.Num(row["cents"])/100m)};
                }
                after=Core.Num(result["next_after_id"]);
            }while(after!=0);
        }
    }
    FrameworkElement InvestmentPayments(Account fund,string day,Dictionary<long,Map> balances){
        var start=MonthDate(day.Substring(0,7)).AddMonths(-11);
        var panel=new StackPanel();
        var head=new DockPanel();
        DockAt(head,CaptionText(OverviewDate(Iso(start),"MMM yyyy")+" – "+InvestmentDate(day)),Dock.Right);
        head.Children.Add(CaptionText("Bank payments","Ink",17,true));
        panel.Children.Add(head);
        var find=new DockPanel{Margin=new Thickness(0,9,0,6)};
        string hint=System.Text.RegularExpressions.Regex.Replace(fund.Name,@"\s+(investments?|portfolio|funds?)$","",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        var term=new TextBox{Name="InvestmentPayee",Text=hint,MinHeight=28,Margin=new Thickness(9,0,5,0)};
        AutomationProperties.SetName(term,"Bank payee contains");
        var results=new StackPanel();
        Action searchPayments=()=>{
            results.Children.Clear();
            string keyword=term.Text.Trim();
            if(keyword.Length==0){results.Children.Add(CaptionText("Enter part of the investment provider’s name."));return;}
            var payments=FindInvestmentPayments(keyword,Iso(start),day,balances).OrderByDescending(r=>r.Day).ThenByDescending(r=>r.Id).ToList();
            if(payments.Count==0){
                results.Children.Add(CaptionText("No payments to a payee containing “"+keyword+"” in this period.","Ink",15,true));
                results.Children.Add(CaptionText("Try the name on your bank statement. This search covers cash, bank and credit card registers."));
                return;
            }
            PaymentChart(results,payments,start,keyword);
        };
        DockAt(find,CaptionText("Payee contains"),Dock.Left);
        DockAt(find,Btn("Search",searchPayments),Dock.Right);find.Children.Add(term);
        term.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Safe(searchPayments);}};
        panel.Children.Add(find);panel.Children.Add(results);searchPayments();
        var card=Surface(panel);card.VerticalAlignment=VerticalAlignment.Top;card.Padding=new Thickness(18,15,18,15);
        return card;
    }
    void PaymentChart(StackPanel panel,List<InvestmentPayment> payments,DateTime start,string keyword){
        var total=CaptionText(ReportDollars(payments.Sum(p=>p.Paid))+" paid out   ·   "+payments.Count+(payments.Count==1?" match":" matches")+" for “"+keyword+"”","Ink",16,true);
        total.Name="InvestmentPaymentsTotal";panel.Children.Add(total);
        panel.Children.Add(CaptionText("These payments match by name only. Choose a month to review the bank entries.","Muted",12));
        var chart=new UniformGrid{Rows=1,Columns=12,Margin=new Thickness(0,12,0,6)};
        var caption=new DockPanel{Margin=new Thickness(0,8,0,4)};
        var period=CaptionText("","Ink",15,true);
        var list=new StackPanel();
        var months=Enumerable.Range(0,12).Select(i=>Iso(start.AddMonths(i)).Substring(0,7)).ToArray();
        var totals=months.Select(m=>payments.Where(p=>p.Day.StartsWith(m,StringComparison.Ordinal)).Sum(p=>p.Paid)).ToArray();
        decimal max=totals.Max();
        int selected=-1;
        Action<int> show=null;
        var all=Btn("All months",()=>show(-1));
        DockAt(caption,all,Dock.Right);caption.Children.Add(period);
        show=index=>{
            selected=index;
            var rows=payments.Where(p=>index<0||p.Day.StartsWith(months[index],StringComparison.Ordinal)).ToList();
            period.Text=(index<0?"Payments":OverviewDate(months[index]+"-01","MMMM yyyy")+"    "+ReportDollars(totals[index]))+"   ("+rows.Count+")";
            all.Visibility=index<0?Visibility.Collapsed:Visibility.Visible;
            for(int i=0;i<chart.Children.Count;i++){
                var b=(Button)chart.Children[i];
                b.Background=i==index?Appearance.Get("Editor"):Brushes.Transparent;
                AutomationProperties.SetItemStatus(b,i==index?"Selected":"");
            }
            list.Children.Clear();
            int count=0;
            Action more=null;
            more=()=>{
                foreach(var row in rows.Skip(count).Take(8))list.Children.Add(PaymentLink(row));
                count+=8;
                if(count<rows.Count){
                    Button next=null;
                    next=Btn("Show more payments",()=>{list.Children.Remove(next);more();});
                    list.Children.Add(next);
                }
            };
            more();
        };
        for(int i=0;i<12;i++){
            int index=i;
            var month=OverviewDate(months[i]+"-01","MMM");
            var column=new StackPanel();
            var area=new Grid{Height=126};
            if(totals[i]>0){
                var bar=new StackPanel{VerticalAlignment=VerticalAlignment.Bottom};
                var figure=CaptionText(ReportDollars(totals[i]),"Ink",12,true);
                figure.TextWrapping=TextWrapping.NoWrap;
                bar.Children.Add(new Viewbox{Child=figure,StretchDirection=StretchDirection.DownOnly,Margin=new Thickness(1,0,1,3)});
                bar.Children.Add(new Border{Height=Math.Max(2,97*(double)(totals[i]/max)),MaxWidth=37,
                    Margin=new Thickness(4,0,4,0),Background=Appearance.Get("SliceTeal"),CornerRadius=new CornerRadius(3,3,0,0)});
                area.Children.Add(bar);
            }
            area.Children.Add(new Border{Height=1,Background=Appearance.Get("Line"),VerticalAlignment=VerticalAlignment.Bottom});
            column.Children.Add(area);
            var label=CaptionText(month,"Muted",12);label.HorizontalAlignment=HorizontalAlignment.Center;
            column.Children.Add(label);
            var button=Btn("",()=>show(selected==index?-1:index));
            button.Content=column;button.Margin=new Thickness(0);button.Padding=new Thickness(0);button.BorderThickness=new Thickness(0);
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.IsEnabled=totals[i]>0;
            button.ToolTip=OverviewDate(months[i]+"-01","MMMM yyyy")+"    "+ReportDollars(totals[i]);
            AutomationProperties.SetName(button,(string)button.ToolTip);chart.Children.Add(button);
        }
        panel.Children.Add(chart);panel.Children.Add(caption);panel.Children.Add(list);show(-1);
    }
    Button PaymentLink(InvestmentPayment row){
        var line=new DockPanel();
        var amount=CaptionText(ReportDollars(row.Paid),"Ink",15,true);
        var arrow=DesktopChrome.Symbol(DesktopChrome.Forward,11);arrow.Foreground=Appearance.Get("Muted");arrow.Margin=new Thickness(12,0,0,0);
        DockAt(line,arrow,Dock.Right);DockAt(line,amount,Dock.Right);
        var date=CaptionText(InvestmentDate(row.Day),"Muted",13);date.Width=96;DockAt(line,date,Dock.Left);
        var detail=new StackPanel{Margin=new Thickness(2,0,8,0)};
        detail.Children.Add(CaptionText(row.Payee,"Ink",13,true));
        detail.Children.Add(CaptionText(row.Bank.Name+"   ·   "+row.Category,row.Category=="Uncategorised"?"Warning":"Muted",12));
        line.Children.Add(detail);
        var link=Btn("",()=>RevealPosting(row.Bank.Id,row.Id));
        link.Name="InvestmentPayment";link.Content=line;link.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        link.Margin=new Thickness(0,1,0,1);link.Padding=new Thickness(8,6,8,6);
        link.Background=Appearance.Get("Stripe");link.BorderThickness=new Thickness(0);
        link.ToolTip="Open this payment in "+row.Bank.Name;
        AutomationProperties.SetName(link,date.Text+", "+row.Payee+", "+amount.Text+", "+row.Bank.Name+", "+row.Category);
        return link;
    }
 }
}
