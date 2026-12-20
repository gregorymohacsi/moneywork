using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    sealed partial class Programme {
        // The wizard and the single-page editor read exactly the same fields.
        // Keep the proposal separate until the user accepts the review page.
        void ProjectWizard(EntryForm form,long id,TextBlock step,Control[] basics,FrameworkElement[] details,
            Func<bool,Map> proposed,Func<GuideTopic> fieldHelp){
            int page=0;
            Map reviewed=null,answer=null;
            var guidance=Hint("");form.Detail(guidance);
            var review=new StackPanel();
            var project=DesktopType.Text("MWPaneTitle");
            var result=DesktopType.Text("MWFigure");
            var numbers=Hint("");var dates=Hint("");var impact=Hint("");
            var acceptRisk=new CheckBox{Name="AcceptShortfall",Content="Keep the proposed date for review despite the shortfall",Margin=new Thickness(0,15,0,3)};
            foreach(var line in new[]{project,dates,result,numbers,impact}){
                line.TextWrapping=TextWrapping.Wrap;line.Margin=new Thickness(0,2,0,8);review.Children.Add(line);
            }
            review.Children.Add(acceptRisk);form.Detail(review);
            Action<int> show=null;
            var back=form.ActionButton("_Back",()=>show(page-1));
            var next=form.ActionButton("_Next",()=>{
                var proposal=proposed(page==1);
                var preview=Call("preview","plan",proposal);
                if(page==0){
                    if(Core.Num(preview["stale"])>0)throw new Exception("Review inactive payments and use Clear moves before scheduling a project.");
                    show(1);return;
                }
                var solved=Call("solve","plan",proposal,"item",id);
                if(!Equals(solved["stamp"],preview["stamp"]))throw new Exception("The forecast changed. Choose Next to check again.");
                reviewed=proposal;answer=solved;
                var solution=Core.Dict(solved["solution"]);
                var item=Item(proposal,id);
                var span=Maps(preview["spans"]).Single(s=>Core.Num(s["id"])==id);
                var low=Core.Arr(preview["future_low"]);
                bool ok=solution["start"]!=null;
                project.Text=item["name"]+"    ·    "+Core.Money(span["total"])+"    ·    "+item["duration"]+
                    (Core.Num(item["duration"])==1?" day":" days")+"    ·    "+Maps(span["points"]).Count+
                    (Maps(span["points"]).Count==1?" payment":" payments");
                dates.Text="Proposed start   "+ComparisonDay.Full(span["start"])+"     •     Lowest close   "+Core.Money(low[0])+" on "+ComparisonDay.Full(low[1]);
                result.Text=ok?"Earliest start   "+ComparisonDay.Full(solution["start"])+"  –  "+ComparisonDay.Full(solution["finish"]):
                    "No start meets the reserve";
                result.Foreground=Appearance.Get(ok?"ResultGain":"Danger");
                numbers.Text=(ok?"Lowest close   ":"Lowest close for the closest start   ")+Core.Money(solution["low"])+" on "+ComparisonDay.Full(solution["when"])+
                    "\nMinimum reserve   "+Core.Money(preview["reserve"])+(ok?"     •     Headroom   "+Core.Money(solution["headroom"]):
                    "\nClosest start   "+ComparisonDay.Full(solution["closest"])+"     •     Shortfall   "+Core.Money(solution["shortfall"]));
                numbers.Text+="\n"+Constraint(solution);
                impact.Text=ok?"Add project uses the earliest affordable date and this reserve in your draft. Choose Save later to keep the plan.":
                    "Go Back to revise the payments, cost or dates. You can also keep the proposed start to investigate the shortfall on the chart.";
                acceptRisk.IsChecked=false;
                acceptRisk.Visibility=ok?Visibility.Collapsed:Visibility.Visible;
                show(2);
            });
            var add=form.Finish("_Add project",()=>{
                if(page!=2||reviewed==null||answer==null)throw new Exception("Review the project first.");
                var solution=Core.Dict(answer["solution"]);
                if(solution["start"]==null&&acceptRisk.IsChecked!=true)throw new Exception("Review the shortfall before adding this project.");
                var again=Call("solve","plan",reviewed,"item",id);
                if(!Equals(again["stamp"],answer["stamp"])||!Equals(Core.Dict(again["solution"])["start"],solution["start"]))
                    throw new Exception("The forecast changed. Choose Back and then Next to check the figures again.");
                var plan=Copy(reviewed);
                if(solution["start"]!=null)Item(plan,id)["scheduled"]=solution["start"];
                Change(plan);plot.SelectItem(id);return null;
            });
            acceptRisk.Checked+=(s,e)=>add.IsEnabled=true;
            acceptRisk.Unchecked+=(s,e)=>add.IsEnabled=false;
            show=index=>{
                page=index;
                step.Text=new[]{"1 of 3     Project and reserve","2 of 3     Payments and dependencies","3 of 3     Review the start date"}[page];
                foreach(var field in basics)form.ShowField(field,page==0);
                foreach(var section in details)section.Visibility=page==1?Visibility.Visible:Visibility.Collapsed;
                review.Visibility=page==2?Visibility.Visible:Visibility.Collapsed;
                back.IsEnabled=page>0;
                next.Visibility=page==2?Visibility.Collapsed:Visibility.Visible;
                add.Visibility=page==2?Visibility.Visible:Visibility.Collapsed;
                add.IsEnabled=page==2&&acceptRisk.Visibility!=Visibility.Visible;
                next.IsDefault=page<2;add.IsDefault=page==2;
                guidance.Text=page==0?"Bills and budget allowances already count. Enter only the additional cost. Duration includes the first and last day. The reserve applies to combined cash throughout the forecast.":
                    page==1?"For example, pay a 30% deposit on day 0 and 70% on Finish. "+
                        (Core.Arr(draft["items"]).Length>0?"A finish-to-start link lets work begin the day after the predecessor ends.":"Once you have another activity, you can link this project to it.") :
                    "Moneywork checked each daily close after Actuals to, including days before the project and after it finishes. The reserve applies across the selected accounts.";
                if(form.IsLoaded){
                    var focus=page==0?basics[0]:page==1?next:add.IsEnabled?add:(Control)back;
                    focus.Focus();step.BringIntoView();
                }
            };
            show(0);
            ShowForm(form,()=>page==0?GuideTopic.Start:page==2?GuideTopic.Solve:
                fieldHelp()==GuideTopic.Links?GuideTopic.Links:GuideTopic.Payments,464);
        }
    }
 }
}
