using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    class PaydayEvent {
        public Dictionary<string,object> Evidence;public string Date{get;set;} public string Description{get;set;} public decimal Amount{get;set;} public string Source{get;set;}
    }

    // Presentation only. Rust decides which figures are supported by the selected file.
    sealed class PaydayView {
        public string Title,Margin,Projection,OverviewNote,Note,Signal,Evidence,Outflows,Context,Detail,Ledger;
        public bool Warning,Negative;
        public List<PaydayEvent> Rows;
        static string Reason(Dictionary<string,object> d){
            switch((string)d["margin_status"]){
                case "review_bank_holds": return "Check pending charges against bills";
                case "review_goal_link": return "Check the saved goal's bill link";
                case "stale_ledger": return "Stale data · update the register";
                case "no_dated_activity": return "No dated balance evidence";
                case "awaiting_statement": return "New entries since bank export";
                case "bank_mismatch": return "Bank and register disagree";
                case "review_later_postings": return "Check later postings ("+d["later_entries"]+")";
                case "no_intervening_day": return "Payday is tomorrow";
                case "no_scheduled_activity": return "No scheduled activity";
                case "no_outflows_recorded": return "No outflows recorded";
                case "review_due": return "Review past bills ("+d["unchecked_due"]+")";
                case "review_imports": return (Core.Num(d["register_review"])>0?"Review transactions (":"Review imports (")+d["pending_review"]+")";
                case "outstanding_postings": return "Check uncleared entries ("+d["outstanding"]+")";
                case "partial_coverage": return "Reconcile through "+d["as_of"];
                case "scenario_projection_only": return "Scenario projection only";
                default: return "Check the account and buffer";
            }
        }
        static string EventSource(Dictionary<string,object> e){
            switch((string)e["source"]){
                case "matched": return Equals(e["linked_transfer"],true)?"Matched transfer":Core.Num(e["cents"])<0?"Matched bill":"Matched deposit";
                case "scenario": return "Scenario change";
                case "recurring": return "Recurring";
                default: return "One-time";
            }
        }
        public PaydayView(Dictionary<string,object> d,string model){
            var fresh=Core.Dict(d["freshness"]);
            var low=(d["projected_low"]??d["unverified_negative_low"]) as Dictionary<string,object>;
            bool blocked=d["available"]==null;
            bool gap=!blocked&&Core.Num(d["daily_headroom"])<0;
            Negative=low!=null&&Core.Num(low["cents"])<0;
            Warning=blocked||gap;
            string end=(string)d["payday"];
            bool held=Core.Num(d["goal_holds_cents"])>0;
            string margin=blocked?Reason(d):"";
            string projection=low==null?"":(d["projected_low"]==null?"Unverified low ":"Projected low ")+Core.Money(low["cents"])+" on "+low["date"];
            Projection=projection;
            if(d["daily_headroom"]!=null){
                long room=Core.Num(d["daily_headroom"]);
                margin=(room<0?"Shortfall ":"Scheduled margin ")+Core.Money(Math.Abs(room));
            }
            Margin=margin;
            Title=Negative?projection:margin;
            string second=Negative?margin:projection;
            Evidence=fresh["evidence_date"]==null?"Opening balance only":
                (Equals(fresh["evidence_date"],fresh["reconciled_through"])?"Reconciled ":"Last posting ")+fresh["evidence_date"];
            if(Core.Num(fresh["age_days"])>0)Evidence+=" ("+fresh["age_days"]+(Core.Num(fresh["age_days"])==1?" day old)":" days old)");
            Outflows="Scheduled "+Core.Money(d["scheduled_outflows"])+"   ·   Matched bills "+Core.Money(d["confirmed_bills"]);
            if(Core.Num(d["matched_transfers"])>0)Outflows+="   ·   Transfers "+Core.Money(d["matched_transfers"]);
            if(Core.Num(d["scenario_expenses"])>0)Outflows+="   ·   Extra costs "+Core.Money(d["scenario_expenses"]);
            if(Core.Arr(d["events"]).Length==0)Outflows="No movements recorded in this interval";
            Ledger=(Core.Num(fresh["age_days"])>0?"Carried balance ":"Ledger ")+Core.Money(d["cash"]);
            Context=model+"   ·   Before "+end;
            string goals=held?"Goals held "+Core.Money(d["goal_holds_cents"]):"Other reserves excluded";
            string breakdown=held?goals+"   ·   In bills "+Core.Money(d["goal_overlap_cents"])+"   ·   Extra hold "+Core.Money(d["additional_goal_cents"]):goals;
            string limitation="Buffer "+Core.Money(d["buffer"])+"   ·   "+breakdown;
            if(d.ContainsKey("bank_holds_cents")&&Core.Num(d["bank_holds_cents"])>0)limitation+="   ·   Pending "+Core.Money(d["bank_holds_cents"]);
            limitation+="   ·   Excludes unscheduled spending";
            if(held)limitation+="\n"+String.Join("   ·   ",Core.Arr(d["goal_holds"]).Select(Core.Dict).Select(h=>
                h["name"]+" "+Core.Money(h["held_cents"])+(Equals(h["status"],"review_link")?" (check bill)":Equals(h["status"],"already_in_outflows")?" (in bills)":"")));
            string confidence=blocked?"Margin unavailable":"Lowest daily cash less buffer and extra holds · Limit "+d["limit_day"];
            string detail=second==""?"":second+"   ·   ";
            // The full evidence stays in Overview details and the Budget inspector.
            OverviewNote=(Negative?margin+"   ·   ":"")+(blocked?"Margin unavailable"+(held?"   ·   "+goals:""):goals)+
                (blocked&&Core.Num(fresh["age_days"])>0?"\n"+Evidence:
                low!=null&&!Negative?"\n"+projection:"");
            Note=Context+"   ·   "+Ledger+"\n"+Evidence+(blocked?"   ·   Margin unavailable":"")+(second==""?"":"\n"+second)+"\n"+Outflows+"\n"+limitation;
            Detail=detail+confidence+"   ·   "+limitation;
            Signal="Before "+end+"   ·   "+Title+(blocked?"   ·   Margin unavailable":held?"   ·   "+goals:"   ·   Reserves excluded");
            Rows=Core.Arr(d["events"]).Select(Core.Dict).Select(e=>new PaydayEvent{
                Evidence=e,Date=(string)e["date"],Description=(string)e["name"],Amount=Core.Num(e["cents"])/100m,Source=EventSource(e)
            }).ToList();
        }
    }
    string paydayCutoff;
    PaydayView ReadPayday(string cut,string end,string buffer){
        var variant=CurrentVariant;
        var d=Core.Dict(Assistant("payday","as_of",cut,"payday",end,"buffer",buffer,
            "scenario_id",variant==null?0:variant.Id)["estimate"]);
        return new PaydayView(d,variant==null||variant.Id==0?"Baseline":variant.Name);
    }
    void SetPaydaySignal(PaydayView view){
        paydaySignal.Text=view.Signal;paydaySignal.ToolTip=view.Note;
        paydaySignal.Foreground=Appearance.Get(view.Negative?"Danger":view.Warning?"Warning":"Accent");
        paydaySignal.TextWrapping=TextWrapping.Wrap;
    }
    Window PaydayWindow(){
        RequireAccount();var w=new Window{Title="Cash before payday - "+Selected.Name,Width=810,Height=450,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome")};
        if(IsLoaded)w.Owner=this;
        w.Content=PaydayContent(()=>w.Close(), false);return w;
    }
    UIElement PaydayContent(Action dismiss,bool inBudget){
        var root=new DockPanel{Margin=new Thickness(5,2,5,3)};
        var form=new StackPanel();DockPanel.SetDock(form,Dock.Top);root.Children.Add(form);
        if(IncompletePlan())form.Children.Add(CaptionText("Pay amount unknown. The date below is a cutoff only. Unconfirmed pay is excluded.","Warning"));
        var line=new WrapPanel();form.Children.Add(line);
        var cut=new DateInput{Name="PaydayCutoff",Text=inBudget?paydayCutoff??asOf.Text:asOf.Text,Width=120};
        var end=new DateInput{Name="NextPayday",Width=120,ToolTip="Enter a date as "+Core.Formats.Hint+". The calculation stops the day before."};
        var reserve=new TextBox{Text=cashBuffer.Text,Width=82};
        foreach(var box in new[]{cut,end,reserve}){
            string caption=box==cut?"Ledger through":box==end?"Next payday":"Buffer ("+Core.Unit+")";
            AutomationProperties.SetName(box,caption);
            line.Children.Add(Label(caption));line.Children.Add(box);
            if(inBudget&&box!=end){box.IsReadOnly=true;box.IsTabStop=false;box.ToolTip="Change in Budget → Period and buffer";}
        }
        string saved;
        if(!inBudget&&CurrentVariant!=null&&CurrentVariant.Id!=0)
            end.Text=(string)IncomeOutlook(cut.Text)["date"]??NextPay(cut.Text);
        else if(paydays.TryGetValue(Selected.Id,out saved))end.Text=saved;
        else if(!inBudget)end.Text=NextPay(cut.Text);
        var summary=Label("Enter the next payday as "+Core.Formats.Hint+".",DesktopType.Pane);
        summary.Name="PaydayResult";summary.TextWrapping=TextWrapping.Wrap;summary.FontWeight=FontWeights.SemiBold;
        summary.Margin=new Thickness(4,3,4,1);form.Children.Add(summary);
        var details=Label("");details.Name="PaydayDetails";details.TextWrapping=TextWrapping.Wrap;
        details.Margin=new Thickness(4,1,4,5);form.Children.Add(details);
        var grid=GridBase();grid.Name="PaydayMovements";grid.AutoGenerateColumns=false;
        AutomationProperties.SetName(grid,"Account movements before payday");
        AddColumn(grid,"Date","Date",107,false);
        AddColumn(grid,"Description","Description",new DataGridLength(1,DataGridLengthUnitType.Star),false);
        grid.Columns[1].MinWidth=255;grid.MaxHeight=340;
        AddColumn(grid,"Amount ("+Core.Unit+")","Amount",125,true);AddColumn(grid,"Source","Source",156,false);
        Action calculate=null;Action correct=()=>{
            var r=grid.SelectedItem as PaydayEvent;if(r==null)return;
            if(r.Evidence.ContainsKey("entry_id")&&r.Evidence["entry_id"]!=null){dismiss();RevealPosting(Selected.Id,Core.Num(r.Evidence["entry_id"]));return;}
            EditMovement(r.Evidence);calculate();
        };
        grid.MouseDoubleClick+=(s,e)=>Safe(correct);
        grid.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Safe(correct);}};
        calculate=()=>{
            try{
                var view=ReadPayday(cut.Text,end.Text,reserve.Text);
                summary.Foreground=Appearance.Get(view.Negative?"Danger":view.Warning?"Warning":"Accent");
                summary.Text=view.Title+"   ·   "+view.Ledger+"   ·   "+view.Evidence;
                details.Text=Selected.Name+"   ·   "+view.Context+"   ·   "+view.Outflows+"\n"+view.Detail;
                if(inBudget){if(!paydays.ContainsKey(Selected.Id)||paydays[Selected.Id]!=end.Text)automaticCutoffs.Remove(Selected.Id);paydays[Selected.Id]=end.Text;SetPaydaySignal(view);}
                grid.ItemsSource=view.Rows;
            }catch(Exception ex){
                summary.Foreground=Appearance.Get("Danger");summary.Text=ex.Message;
                details.Text="";grid.ItemsSource=null;
            }
        };
        var check=Btn("_Calculate",calculate);check.IsDefault=!inBudget;line.Children.Add(check);line.Children.Add(Btn("Open selected",correct));
        end.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;calculate();}};
        foreach(var box in new[]{cut,end,reserve})box.TextChanged+=(s,e)=>{
            summary.Foreground=Appearance.Get("Muted");summary.Text="Calculate to update the estimate.";details.Text="";grid.ItemsSource=null;
            if(inBudget){paydaySignal.Text="";paydaySignal.ToolTip=null;}
        };
        if(!inBudget){
            var close=Btn("Close",dismiss);close.IsCancel=true;close.HorizontalAlignment=HorizontalAlignment.Right;
            DockPanel.SetDock(close,Dock.Bottom);root.Children.Add(close);
        }
        root.Children.Add(grid);
        if(end.Text!=""&&String.CompareOrdinal(end.Text,cut.Text)>0)calculate();
        if(!inBudget)return root;
        root.MinHeight=190;
        return new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false};
    }
 }
}
