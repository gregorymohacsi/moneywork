using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    Map homeBillCheck;
    Button BillLink(string label,Action action,string hint=null){
        var b=Btn(label,action);
        b.Background=Brushes.Transparent;b.BorderThickness=new Thickness(0);
        b.Foreground=Appearance.Get("Accent");b.FontWeight=FontWeights.SemiBold;
        b.Margin=new Thickness(0);b.Padding=new Thickness(6,2,6,2);
        if(hint!=null){b.ToolTip=hint;AutomationProperties.SetHelpText(b,hint);}
        return b;
    }
    void ChangeBillCheck(Map view,Map decision){
        if(view!=homeBillCheck||Selected==null||Selected.Id!=Core.Num(view["account_id"])||!Equals(view["as_of"],asOf.Text))
            throw new Exception("Refresh Home to review the current account.");
        long id=Selected.Id;
        AccountAction(id,"update_bill_check","as_of",view["as_of"],"stamp",view["stamp"],"approve",true,"decision",decision);
        if(Equals(decision["kind"],"automatic")||Equals(decision["kind"],"dates")){
            automaticCutoffs.Remove(id);paydays.Remove(id);
        }
        RefreshReminderAccount(id);RefreshForecast();BuildHome();
    }
    static string CycleDay(object v){return BudgetDate((string)v).ToString("d MMM");}
    void AddBillCheck(string cut,bool bankWarning){
        var opening=register.ItemsSource==null?null:register.ItemsSource.Cast<Row>().FirstOrDefault(r=>r.Kind=="opening");
        if(opening!=null&&String.CompareOrdinal(opening.Date,cut)>0){
            home.Children.Add(Surface(CaptionText(Selected.Name+" opens on "+opening.Date+". Choose a later date for the bill check.")));
            return;
        }
        try{
            Map outlook=null,view;
            try{
                outlook=Core.Dict(AccountAction(Selected.Id,"spending_outlook","as_of",cut,"buffer",cashBuffer.Text,
                    "scenario_id",CurrentVariant==null?0:CurrentVariant.Id,"anchor_day",budgetDay,
                    "month",BudgetFirst(),"plan_id",FixedBudget?0:PlanId())["outlook"]);
                view=Core.Dict(outlook["check"]);
            }catch(Exception){
                if(App.Smoke)throw;
                view=Core.Dict(AccountAction(Selected.Id,"bill_check","as_of",cut)["check"]);
            }
            homeBillCheck=view;
            bool chosen=Equals(view["basis"],"chosen");
            if(chosen||Equals(view["basis"],"scheduled")&&automaticCutoffs.ContainsKey(Selected.Id)){
                paydays[Selected.Id]=(string)view["next_payday"];
                if(chosen)automaticCutoffs.Remove(Selected.Id);
            }
            var open=Core.Arr(view["open"]).Select(Core.Dict).ToList();
            var paid=Core.Arr(view["paid"]).Select(Core.Dict).ToList();
            var content=new StackPanel();
            var title=new DockPanel{Margin=new Thickness(0,0,0,4)};
            var dates=new WrapPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(0,0,0,6)};
            var first=new DateInput{Name="CycleStart",Text=(string)view["start"],Width=123};
            var end=new DateInput{Name="CycleNext",Text=(string)view["next_payday"],Width=123};
            dates.Children.Add(CaptionText("Last payday  "));dates.Children.Add(first);
            dates.Children.Add(CaptionText("   Next payday  "));dates.Children.Add(end);
            dates.Children.Add(BillLink("Use dates",()=>ChangeBillCheck(view,new Map{{"kind","dates"},{"start",InputDate(first)},{"next",InputDate(end)}})));
            if(chosen)dates.Children.Add(BillLink("Reset",()=>ChangeBillCheck(view,new Map{{"kind","automatic"}})));
            dates.Children.Add(CaptionText("   Sets the cutoff and estimate date. No deposit is recorded.","Muted",12));
            string span=CycleDay(view["start"])+"  →  "+BudgetDate((string)view["next_payday"]).ToString("d MMM yyyy");
            var pick=BillLink(span+(chosen?"":Equals(view["basis"],"scheduled")?"  ·  scheduled":Equals(view["basis"],"budget")?"  ·  budget period":"  ·  estimated")+"  ⌄",
                ()=>dates.Visibility=dates.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible,
                "Choose the last and next payday. Bills on the next payday belong to the next cycle.");
            AutomationProperties.SetName(pick,"Change payday dates. "+span);
            DockAt(title,pick,Dock.Right);
            var heading=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
            heading.Children.Add(CaptionText(Equals(view["basis"],"budget")?"Before the next budget period":"Before next payday","Ink",17,true));
            title.Children.Add(heading);
            content.Children.Add(title);content.Children.Add(dates);
            // A new payroll schedule can have a future deposit but no prior
            // cycle. Never imply that an estimated bill cutoff covers that gap.
            bool checkDates=false;
            if(Equals(view["basis"],"estimate")){
                var expected=IncomeOutlook(cut);
                if(expected["date"]!=null&&expected["net_cents"]!=null&&!Equals(expected["date"],view["next_payday"])){
                    checkDates=true;
                    var warning=CaptionText("Bill cutoff "+CycleDay(view["next_payday"])+"  ·  Pay forecast "+CycleDay(expected["date"]),"Warning",13,true);
                    warning.Margin=new Thickness(14,1,0,1);
                    warning.ToolTip="Bills on or after the cutoff are excluded. Check the cycle dates if payday has moved.";
                    AutomationProperties.SetHelpText(warning,(string)warning.ToolTip);
                    heading.Children.Add(warning);
                }
            }
            var stats=new UniformGrid{Columns=outlook==null?3:4,Margin=new Thickness(0,1,0,5)};
            var fresh=Core.Dict(view["freshness"]);
            Action<string,string,string,string> metric=(name,value,note,tone)=>{
                var box=new StackPanel{Margin=new Thickness(10,7,10,7)};
                box.Children.Add(CaptionText(name,"Muted",13,true));
                box.Children.Add(CaptionText(value,tone,21,true));
                if(!String.IsNullOrEmpty(note))box.Children.Add(CaptionText(note,"Muted",12));
                stats.Children.Add(box);
            };
            Action<string> explain=hint=>{
                var boxElement=stats.Children[stats.Children.Count-1];
                ToolTipService.SetToolTip(boxElement,hint);AutomationProperties.SetHelpText(boxElement,hint);
            };
            var balanceDay=BudgetDate((string)view["balance_date"]);
            var balanceDate=balanceDay.ToString(balanceDay.Year==BudgetDate(cut).Year?"d MMM":"d MMM yyyy");
            bool available=view.ContainsKey("available_balance")&&view["available_balance"]!=null;
            // A current bank screen can include holds before a statement is available.
            // Use the core's overlap-checked result. A statement and a screen can describe the same hold.
            var snapshot=view.ContainsKey("screen")?view["screen"] as Map:null;
            bool hasHolds=snapshot!=null&&Core.Num(snapshot["pending_cents"])>0;
            bool currentHolds=hasHolds&&Equals(snapshot["current"],true)&&Equals(view["pending_review"],false)
                &&view.ContainsKey("after_pending")&&view["after_pending"]!=null&&Equals(view["status"],"calculated");
            if(available||currentHolds){
                var basis=available?view["available_balance"]:(object)checked(Core.Num(view["after_pending"])+Core.Num(view["reserved"]));
                metric("Available  ·  "+balanceDate,Core.Money(basis),
                    Core.Money(view["balance"])+" posted","Ink");
            }else{
                metric((fresh["evidence_date"]==null?"Opening":"Posted")+"  ·  "+balanceDate,Core.Money(view["balance"]),null,"Ink");
            }
            bool review=Equals(view["status"],"review"),pending=Equals(view["status"],"provisional");
            metric("Still to cover"+(open.Count==0?"":"  ·  "+open.Count),review?"Check debits":Core.Money(view["reserved"]),
                pending?"Suggested debit included":null,review?"Warning":"Ink");
            object remaining=view["cash_after_bills"];
            if(available)view.TryGetValue("available_after_bills",out remaining);
            else if(hasHolds)remaining=currentHolds?view["after_pending"]:null;
            string amount=review?"Needs review":remaining==null?(pending?"Confirm debit":"Check bank hold"):Core.Money(remaining);
            string detail=review?null:pending?"Provisional until confirmed":
                available||currentHolds?Core.Money(view["cash_after_bills"])+" after bills (posted)":null;
            metric(available||currentHolds?"Available after bills":"Cash after bills",amount,detail,
                remaining==null?"Warning":Core.Num(remaining)<0?"Danger":"Accent");
            explain("After scheduled bills, before everyday spending, savings and your buffer.");
            if(outlook!=null){
                var margin=Core.Dict(outlook["margin"]);
                var room=margin["room_cents"];
                bool shortfall=room!=null&&Core.Num(room)<0;
                bool provisional=Equals(margin["status"],"provisional");
                metric(shortfall?"Estimated shortfall":checkDates?"Room to cutoff":provisional?"Estimated room":"Safe to spend",
                    room==null?"Needs review":Core.Money(shortfall?margin["shortfall_cents"]:room),null,
                    room==null?"Warning":shortfall?"Danger":provisional?"Ink":"Accent");
                explain("Allows for bills, pending charges, savings, your buffer and estimated everyday costs. Expand the calculation below for details.");
            }
            content.Children.Add(new Border{Background=Appearance.Get("Stripe"),CornerRadius=new CornerRadius(5),Child=stats});
            if(outlook!=null)content.Children.Add(OutlookDetails(outlook,bankWarning));
            else content.Children.Add(CaptionText("Spending checks unavailable. Verify the budget period, scenario and buffer.","Warning",12));
            var list=new StackPanel();
            if(open.Any(r=>Equals(r["status"],"due")||Equals(r["status"],"seen"))){
                var labels=new DockPanel{HorizontalAlignment=HorizontalAlignment.Left};
                // Keep the labels aligned when a scrollbar appears on a long list.
                labels.SetBinding(WidthProperty,new System.Windows.Data.Binding("ActualWidth"){Source=list});
                var amountLabel=CaptionText("Amount","Muted",12);amountLabel.TextAlignment=TextAlignment.Right;
                amountLabel.Width=BillAmountWidth;amountLabel.Margin=new Thickness(0,1,1,1);DockAt(labels,amountLabel,Dock.Right);
                var seen=CaptionText("Seen in bank","Muted",12);seen.TextAlignment=TextAlignment.Center;
                seen.Width=BillSeenWidth;seen.ToolTip=BillSeenHelp;DockAt(labels,seen,Dock.Right);
                var date=CaptionText("Due","Muted",12);date.Width=126;DockAt(labels,date,Dock.Left);
                labels.Children.Add(CaptionText("Bill","Muted",12));content.Children.Add(labels);
            }
            foreach(var row in open)list.Children.Add(BillLine(view,row,false));
            if(open.Count==0)list.Children.Add(CaptionText(paid.Any()?"All scheduled bills covered":"No bills scheduled before payday","Muted",13));
            if(open.Count>5)content.Children.Add(new ScrollViewer{Name="OpenBills",Content=list,MaxHeight=210,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            else content.Children.Add(list);
            var foot=new DockPanel{Margin=new Thickness(0,2,0,0)};
            var completed=new StackPanel{Visibility=Visibility.Collapsed};
            Button fold=null;Action label=()=>fold.Content=(completed.Visibility==Visibility.Visible?"⌄  ":"›  ")+"Paid this cycle  ·  "+paid.Count+"     "+Core.Money(view["paid_total"]);
            fold=BillLink("",()=>{
                if(completed.Children.Count==0)foreach(var row in paid)completed.Children.Add(BillLine(view,row,true));
                completed.Visibility=completed.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;label();
            });
            label();fold.Name="CyclePaid";fold.Visibility=paid.Any()?Visibility.Visible:Visibility.Collapsed;fold.HorizontalAlignment=HorizontalAlignment.Left;
            DockAt(foot,fold,Dock.Left);
            var import=BillLink("Import",()=>{Import();RefreshWorkspace();},"Review a statement or bank screenshots for "+Selected.Name);
            DockAt(foot,import,Dock.Right);
            if(Selected.ToReview>0||register.ItemsSource!=null&&register.ItemsSource.Cast<Row>().Any(r=>r.NeedsReview)){
                var link=BillLink("Review transactions",()=>{
                    tabs.SelectedIndex=1;SetRegisterScope(new RegisterScope{Status="Review",Through=cut},"");FocusResult();
                });
                link.Name="HomeReviewRegister";DockAt(foot,link,Dock.Right);
            }
            foot.Children.Add(new Border());content.Children.Add(foot);content.Children.Add(completed);
            var card=Surface(content);card.Name="HomePayments";card.Padding=new Thickness(12,7,12,5);home.Children.Add(card);
        }catch(Exception ex){
            if(App.Smoke)throw;
            home.Children.Add(Surface(CaptionText("Before next payday is unavailable. "+ex.Message,"Warning")));
        }
    }
    UIElement OutlookDetails(Map outlook,bool bankWarning){
        var body=new StackPanel{Margin=new Thickness(19,3,5,5)};
        var findings=Core.Arr(outlook["findings"]).Select(Core.Dict).OrderByDescending(f=>(bool)f["blocks"]).ToList();
        var margin=Core.Dict(outlook["margin"]);var spending=Core.Dict(outlook["spending"]);
        var model=CurrentVariant==null||CurrentVariant.Id==0?"Baseline":CurrentVariant.Name;
        string variable=margin["everyday_cents"]==null?"Not enough history":Core.Money(margin["everyday_cents"]);
        var forecast=Core.Dict(outlook["forecast"]);
        string span=forecast["from"]==null?"Today":BudgetSpan(BudgetDate(forecast["from"]),BudgetDate(forecast["through"]));
        body.Children.Add(CaptionText(Selected.Name+"   ·   "+model+"   ·   "+span+"   ·   No future deposits counted","Ink",13,true));
        body.Children.Add(CaptionText("Cash after bills excludes everyday costs and savings holds. The spending estimate also allows for those costs, pending charges and your buffer."));
        var maths=CaptionText(Core.Money(margin["posted_cents"])+" posted   −   "+Core.Money(margin["reserved_cents"])+" bills   −   "+
            Core.Money(margin["pending_cents"])+" pending   −   "+Core.Money(margin["goals_cents"])+" for goals   −   "+
            Core.Money(margin["buffer_cents"])+" buffer"+(margin["everyday_cents"]==null?"":"   −   "+variable+" everyday"),"Ink",13);
        maths.TextWrapping=TextWrapping.Wrap;body.Children.Add(maths);
        var groups=Core.Arr(spending["groups"]).Select(Core.Dict).ToList();
        if(groups.Any()){
            body.Children.Add(CaptionText("Everyday spending   ·   Median weekly costs over eight weeks","Ink",13,true));
            foreach(var line in groups){
                string scheduled=Core.Num(line["scheduled_cents"])>0?"   ·   "+Core.Money(line["scheduled_cents"])+" already scheduled":"";
                body.Children.Add(CaptionText(line["group"]+"   "+Core.Money(line["median_week_cents"])+"/week   ·   "+Core.Money(line["additional_cents"])+" extra"+scheduled,"Muted",13));
            }
        }
        var check=Core.Dict(outlook["check"]);
        var screen=check.ContainsKey("screen")?check["screen"] as Map:null;
        if(screen!=null)foreach(var hold in Core.Arr(screen["active"]).Select(Core.Dict))
            body.Children.Add(CaptionText("Pending   ·   "+hold["payee"]+"   "+Core.Money(hold["cents"])+"   ·   "+CycleDay(screen["as_of"]),"Muted",13));
        var sparse=Core.Arr(spending["sparse"]);
        if(sparse.Length>0)body.Children.Add(CaptionText("Too irregular to estimate   ·   "+String.Join(", ",sparse),"Muted",13));
        var budget=Core.Dict(outlook["budget"]);
        var alerts=Core.Arr(budget["alerts"]).Select(Core.Dict).ToList();
        var period=Core.Dict(budget["period"]);
        foreach(var f in findings)body.Children.Add(CaptionText((string)f["message"],(bool)f["blocks"]?"Warning":"Muted",13));
        body.Children.Add(CaptionText("Household budget   ·   "+BudgetSpan(period)+"   ·   "+(WorkingPlan==null||FixedBudget?"Baseline":WorkingPlan.Name),"Ink",13,true));
        foreach(var alert in alerts){
            bool gap=Equals(alert["reason"],"recurring_gap"),over=Equals(alert["reason"],"over_target");
            body.Children.Add(CaptionText(alert["category"]+"   ·   "+(gap?"Regular spending without a target":
                (over?"Spent ":"Projected ")+Core.Money(alert[over?"actual":"projected"])+"   /   "+Core.Money(alert["target"])+" planned"),"Warning",13));
        }
        if(alerts.Count==0)body.Children.Add(CaptionText(Core.Num(budget["targets"])+" categories with targets   ·   "+budget["unclassified"]+" unclassified","Muted",13));
        var first=findings.FirstOrDefault();
        bool blocked=first!=null&&(bool)first["blocks"];
        var message=blocked&&!(bankWarning&&Equals(first["code"],"bank_mismatch"))?CheckCaption(first):"Calculation";
        if(Core.Num(margin["pending_cents"])!=0)message+="   ·   Pending "+Core.Money(margin["pending_cents"]);
        if(findings.Count>0)message+="   ·   "+findings.Count+(findings.Count==1?" check":" checks");
        var summary=CaptionText(message,blocked?"Warning":"Muted",12);
        var expander=new Expander{Name="CashChecks",Header=summary,Content=body,Margin=new Thickness(0,3,0,2)};
        AutomationProperties.SetName(expander,message);
        if(blocked)AutomationProperties.SetHelpText(expander,(string)first["message"]);
        return expander;
    }
    static string CheckCaption(Map finding){
        switch((string)finding["code"]){
            case "history":return "Too little spending history";
            case "after_export":return "Awaiting statement";
            case "bank_mismatch":return "Bank balance differs";
            case "bill_decision":return "Check debit matches";
            case "bill_difference":return "Calendar and bill totals differ";
            case "hold_overlap":return "Possible duplicate charge";
            case "later_entries":return "Newer postings available";
            case "older_balance":return "Check balance date";
            case "unchecked":return "Past bills unconfirmed";
            case "projection_review":return "Check forecast and linked payments";
            case "dated_difference":return "Cash and reserves differ";
            default:return (string)finding["message"];
        }
    }
    const double BillAmountWidth=106,BillSeenWidth=100;
    const string BillSeenHelp="Keep this amount reserved until the debit is imported. No posting or reconciliation is created.";
    UIElement BillLine(Map view,Map row,bool paid){
        var key=Core.Dict(row["key"]);string state=(string)row["status"],name=(string)row["name"];
        var group=new StackPanel();
        var line=new DockPanel{Margin=new Thickness(1,2,1,2)};group.Children.Add(line);
        Func<string,Map> decision=kind=>new Map{{"kind",kind},{"key",key}};
        var amount=CaptionText(Core.Money(row.ContainsKey("actual")?row["actual"]:row["planned"]),"Ink",14,true);
        amount.Width=BillAmountWidth;amount.TextAlignment=TextAlignment.Right;DockAt(line,amount,Dock.Right);
        bool due=state=="due",overdue=(bool)row["overdue"]&&!paid;
        var when=CaptionText(paid?"✓  "+CycleDay(row["posted"]):(overdue?"Overdue  ":"")+CycleDay(row["due"]),
            paid?"Accent":overdue?"Warning":"Muted",13,paid);
        when.Width=120;DockAt(line,when,Dock.Left);
        Action undo=()=>ChangeBillCheck(view,decision("undo"));
        bool dismissed=(bool)row["dismissed"];
        if(paid||state=="later_posting"||dismissed&&!due&&state!="seen")DockAt(line,BillLink("Undo",undo,"Undo this occurrence decision only"),Dock.Right);
        if(due||state=="seen"){
            string hint=due?BillSeenHelp:dismissed?"Undo seen and restore dismissed debit matches for this bill.":"Undo seen for this bill only.";
            var tick=new CheckBox{Name="BillSeen",IsChecked=!due,ToolTip=hint,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            AutomationProperties.SetName(tick,"Seen in bank · "+name+" · "+CycleDay(row["due"]));
            AutomationProperties.SetHelpText(tick,hint);
            tick.Click+=(s,e)=>{
                // Only the refreshed check from the core can change the displayed decision.
                tick.IsChecked=!due;
                Safe(()=>{
                    var prior=Controls<ScrollViewer>(home).FirstOrDefault(v=>v.Name=="OpenBills");
                    double offset=prior==null?0:prior.VerticalOffset;
                    bool focused=tick.IsKeyboardFocused;
                    ChangeBillCheck(view,decision(due?"seen":"undo"));
                    var current=Controls<ScrollViewer>(home).FirstOrDefault(v=>v.Name=="OpenBills");
                    if(current!=null)current.ScrollToVerticalOffset(offset);
                    if(focused){
                        var next=Controls<CheckBox>(home).FirstOrDefault(b=>b.Name=="BillSeen"&&Equals(b.Tag,tick.Tag));
                        if(next!=null)next.Focus();
                    }
                });
            };
            tick.Tag=key["source"]+"/"+key["bill_id"]+"/"+key["date"];
            DockAt(line,new Border{Width=BillSeenWidth,Child=tick},Dock.Right);
            if(!due)DockAt(line,CaptionText("Still reserved","Warning",12,true),Dock.Right);
            else if(dismissed)DockAt(line,BillLink("Undo",undo,"Restore dismissed debit matches"),Dock.Right);
        }else if(state=="later_posting"){
            DockAt(line,CaptionText("Linked for "+CycleDay(row["posted"])+"  ·  Still reserved   ","Muted",12),Dock.Right);
        }else if(paid){
            DockAt(line,BillLink("View debit",()=>RevealPosting(Core.Num(view["account_id"]),Core.Num(row["entry_id"]))),Dock.Right);
        }else{
            var options=Core.Arr(row["choices"]).Select(Core.Dict).ToList();
            var choices=new StackPanel{Margin=new Thickness(16,0,0,3)};
            Action<Map> confirm=item=>{
                var change=decision("confirm");change["entry_id"]=item["id"];change["accept_change"]=item["changed"];
                ChangeBillCheck(view,change);
            };
            bool clear=state=="suggested";
            if(clear){
                var option=options.Single();
                DockAt(line,BillLink("Confirm debit",()=>confirm(option),"Link this imported debit to this bill only."),Dock.Right);
                DockAt(line,CaptionText("Imported "+CycleDay(option["date"])+"  ·  "+option["payee"]+"    ","Accent",12,true),Dock.Right);
            }
            var toggle=BillLink(clear?"Review":"Choose debit  ⌄",()=>choices.Visibility=choices.Visibility==Visibility.Collapsed?Visibility.Visible:Visibility.Collapsed);
            DockAt(line,toggle,Dock.Right);
            choices.Visibility=clear?Visibility.Collapsed:Visibility.Visible;
            if(!clear)choices.Children.Add(CaptionText(options.Count>1?"Several debits could fit. Choose the one that paid this bill.":"Check the amount, date and payee before linking.","Warning",12,true));
            foreach(var item in options){
                var choice=new WrapPanel();bool changed=(bool)item["changed"];
                string desc=CycleDay(item["date"])+"  ·  "+item["payee"]+"  ·  "+Core.Money(item["amount"])+"  ·  #"+item["id"];
                choice.Children.Add(BillLink(desc,()=>RevealPosting(Core.Num(view["account_id"]),Core.Num(item["id"])),"View register entry"));
                if((bool)item["allowed"])choice.Children.Add(BillLink(changed?"Accept changed amount for this bill only":"Confirm this debit",()=>confirm(item)));
                else choice.Children.Add(CaptionText("Check the payee and category in the register before linking a different amount.","Muted",12));
                choices.Children.Add(choice);
            }
            var dismiss=BillLink(options.Count>1?"None of these paid this bill":"This debit is unrelated",()=>ChangeBillCheck(view,decision("dismiss")));
            dismiss.HorizontalAlignment=HorizontalAlignment.Left;choices.Children.Add(dismiss);group.Children.Add(choices);
        }
        if(paid)line.Children.Add(CaptionText(name+"   ·   "+row["payee"],"Ink",13,true));
        else{
            var title=BillLink("",()=>EditMovement(key),"Edit the schedule for "+name);
            var text=CaptionText(name,"Ink",13,true);text.TextWrapping=TextWrapping.NoWrap;text.TextTrimming=TextTrimming.CharacterEllipsis;
            title.Content=text;title.HorizontalContentAlignment=HorizontalAlignment.Left;
            AutomationProperties.SetName(title,name+" · Edit schedule");line.Children.Add(title);
        }
        return new Border{Child=group,BorderBrush=Appearance.Get("Line"),BorderThickness=new Thickness(0,0,0,1)};
    }
 }
}
