using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    Window holdWindow;
    // The goal plan stays a pure query. Only a separately reviewed hold is saved.
    void ReviewHold(Window planner,Account account,Dictionary<string,object> plan,Dictionary<string,object> previous,Action saved){
        string cut=(string)plan["as_of"],due=(string)plan["due"],next;
        var book=Core.Dict(AccountAction(account.Id,"reserve_book","as_of",cut,"due",due)["book"]);
        var schedule=plan["schedule"] as Dictionary<string,object>;
        var goal=new Dictionary<string,object>{
            {"name",plan["name"]},{"target",AmountText(Core.Num(plan["target_cents"]))},
            {"earmarked",AmountText(Core.Num(plan["reported_earmarked_cents"]))},{"as_of",cut},{"due",due},
            {"schedule_id",schedule==null?null:schedule["id"]}
        };
        var w=new Window{Title="Review savings hold",Width=596,Height=500,MinWidth=480,MinHeight=380,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink")};
        DesktopType.WindowText(w);if(planner.IsLoaded)w.Owner=planner;
        var root=new DockPanel();
        w.Content=new Border{Background=Appearance.Get("Chrome"),Padding=new Thickness(14),Child=root};
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
        DockPanel.SetDock(actions,Dock.Bottom);root.Children.Add(actions);
        var stack=new StackPanel();
        root.Children.Add(new ScrollViewer{Content=stack,Focusable=false,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var heading=DesktopChrome.Bar();heading.Children.Add(DesktopChrome.Section("Savings hold   /   "+Core.Unit));stack.Children.Add(heading);
        var name=DesktopType.Text("MWPaneTitle",plan["name"]+"   /   "+account.Name);
        name.TextWrapping=TextWrapping.Wrap;stack.Children.Add(name);
        long prior=previous==null?0:Core.Num(previous["held_cents"]),amount=Core.Num(plan["reported_earmarked_cents"]);
        var line=MixText("As of "+cut+"    ·    Target "+Core.Money(plan["target_cents"])+" by "+due,"Muted");
        line.Margin=new Thickness(0,2,0,8);line.TextWrapping=TextWrapping.Wrap;stack.Children.Add(line);
        var link=new ComboBox{Name="HoldLink",MinHeight=27,VerticalContentAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(link,"Scheduled bill covered by this hold");
        link.Items.Add(new ComboBoxItem{Content=amount==0?"No bill link":"Separate from scheduled bills"});
        if(amount>0){
            foreach(var b in Core.Arr(book["bills"]).Select(Core.Dict).Where(b=>Core.Num(b["cents"])== -Core.Num(plan["target_cents"]))){
                string text=b["name"]+"   /   "+b["date"]+"   /   "+Core.Money(b["cents"])+"   /   "+b["source"]+" #"+b["bill_id"];
                link.Items.Add(new ComboBoxItem{Content=text,ToolTip=text,Tag=b});
            }
        }
        var former=previous==null?null:previous["bill"] as Dictionary<string,object>;
        string context=former==null?"Covered _bill (same date and target)":"Review _bill link for "+former["date"];
        if(former!=null)link.ToolTip="Previously linked to "+former["name"]+" on "+former["date"];
        stack.Children.Add(EntryField(context,link));
        var payday=new DateInput{Name="HoldPayday",MinHeight=27,VerticalContentAlignment=VerticalAlignment.Center};
        if(paydays.TryGetValue(account.Id,out next)&&String.CompareOrdinal(next,cut)>0)payday.Text=next;
        var buffer=new TextBox{Name="HoldBuffer",Text=cashBuffer.Text,MinHeight=27,VerticalContentAlignment=VerticalAlignment.Center};
        var check=Btn("_Update preview",()=>{});check.MinHeight=28;check.IsDefault=true;check.VerticalAlignment=VerticalAlignment.Bottom;
        var inputs=GoalLine(EntryField("Next _payday (optional)",payday),EntryField("Preview bu_ffer",buffer),check);
        inputs.Margin=new Thickness(0,7,0,10);stack.Children.Add(inputs);
        var result=new StackPanel();
        stack.Children.Add(new Border{Background=Appearance.Get("Paper"),Padding=new Thickness(11,8,11,9),Child=result});
        var summary=DesktopType.Text("MWFigure");summary.Name="HoldAmount";summary.TextWrapping=TextWrapping.Wrap;result.Children.Add(summary);
        var margin=DesktopType.Text("MWPaneTitle");margin.Name="HoldMargin";margin.Margin=new Thickness(0,5,0,2);
        margin.TextWrapping=TextWrapping.Wrap;result.Children.Add(margin);
        var details=MixText("");details.Name="HoldEvidence";details.TextWrapping=TextWrapping.Wrap;result.Children.Add(details);
        var note=MixText("Only spending room changes. No payment or transfer. Release holds manually.","Muted");
        note.Margin=new Thickness(0,8,0,0);note.TextWrapping=TextWrapping.Wrap;stack.Children.Add(note);
        var save=Btn(amount==0&&prior>0?"_Release hold":amount==0?"_Save goal":"_Save hold",()=>{});
        var cancel=Btn("_Cancel",w.Close);cancel.IsCancel=true;actions.Children.Add(save);actions.Children.Add(cancel);
        Action clear=()=>{
            save.IsEnabled=false;save.Tag=null;summary.Text="";
            margin.Foreground=Appearance.Get("Muted");margin.Text=link.SelectedIndex<0?"Choose a bill or confirm a separate goal.":"Update the preview before saving.";
            details.Text="";
        };
        Action<string> error=text=>{clear();margin.Foreground=Appearance.Get("Warning");margin.Text=text;};
        Action update=()=>{
            clear();var opt=link.SelectedItem as ComboBoxItem;if(opt==null)return;
            try{
                var r=Core.Dict(AccountAction(account.Id,"preview_reserve","goal",goal,"previous",previous==null?null:previous["revision"],
                    "bill",opt.Tag,"separate",opt.Tag==null,"payday",payday.Text.Trim()==""?null:payday.Text.Trim(),"buffer",Core.WireNumber(buffer.Text))["review"]);
                summary.Text="Hold   "+Core.Money(r["previous_cents"])+"  →  "+Core.Money(r["held_cents"]);
                margin.Foreground=Appearance.Get("Ink");
                string evidence=Core.Money(r["total_held_cents"])+" held across goals    ·    "+Core.Money(r["cash_cents"])+" posted cash";
                if(!(bool)r["approved_if_unchanged"]){
                    summary.Text="Current hold   "+Core.Money(r["previous_cents"]);
                    margin.Text=(string)r["reason"];margin.Foreground=Appearance.Get("Warning");
                    details.Text="Hold unchanged. Check the as-of date.";return;
                }
                var impact=r["impact"] as Dictionary<string,object>;
                if(impact==null)margin.Text="Enter a payday to compare spending room.";
                else{
                    var after=Core.Dict(impact["after"]);
                    var view=new PaydayView(after,"Baseline");
                    Func<object,string> room=n=>n==null?"Unavailable":Core.Num(n)<0?"Gap "+Core.Money(Math.Abs(Core.Num(n))):Core.Money(n);
                    margin.Text=after["daily_headroom"]==null?view.Margin:"Before payday   "+room(impact["before_headroom"])+"  →  "+room(after["daily_headroom"]);
                    if(view.Warning||view.Negative)margin.Foreground=Appearance.Get(view.Negative?"Danger":"Warning");
                    evidence+="\nBaseline    ·    Outflows "+Core.Money(after["reserved"])+"    ·    Buffer "+Core.Money(after["buffer"])+
                        "\nAlready in bills "+Core.Money(after["goal_overlap_cents"])+"    ·    Additional hold "+Core.Money(after["additional_goal_cents"]);
                    if(view.Projection!="")evidence+="\n"+view.Projection+" (unchanged)";
                }
                details.Text=evidence;save.Tag=r;save.IsEnabled=true;
            }catch(Exception ex){error(ex.Message);}
        };
        save.Click+=(s,e)=>{
            if(!save.IsEnabled||save.Tag==null)return;
            save.IsEnabled=false;
            try{AccountAction(account.Id,"save_reserve","reviewed",save.Tag,"approve",true);}
            catch(Exception ex){error(ex.Message);return;}
            w.Close();saved();
        };
        check.Click+=(s,e)=>update();link.SelectionChanged+=(s,e)=>update();
        payday.TextChanged+=(s,e)=>clear();buffer.TextChanged+=(s,e)=>clear();clear();
        if((link.Items.Count==1&&former==null)||amount==0)link.SelectedIndex=0;
        FocusManager.SetFocusedElement(w,link);holdWindow=w;w.Closed+=(s,e)=>holdWindow=null;
        if(!App.Smoke)w.ShowDialog();
    }
 }
}
