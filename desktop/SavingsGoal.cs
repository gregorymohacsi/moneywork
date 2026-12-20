using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    Window goalWindow;
    sealed class GoalDay {
        public string Payday{get;set;}
        public decimal Proposed{get;set;}
        public decimal Left{get;set;}
        public static GoalDay Read(object value){
            var row=Core.Dict(value);
            return new GoalDay {
                Payday=DateTime.ParseExact((string)row["date"],"yyyy-MM-dd",CultureInfo.InvariantCulture)
                    .ToString("ddd d MMM yyyy",Core.MoneyCulture),
                Proposed=Core.Num(row["proposed_cents"])/100m,Left=Core.Num(row["remaining_if_saved_cents"])/100m
            };
        }
    }
    static Grid GoalLine(params FrameworkElement[] fields){
        var line=new Grid{Margin=new Thickness(0,0,0,8)};
        foreach(var field in fields){
            line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            Grid.SetColumn(field,line.ColumnDefinitions.Count-1);line.Children.Add(field);
        }
        return line;
    }
    static string GoalStatus(Dictionary<string,object> goal){
        switch((string)goal["status"]){
            case "overdue":return "Overdue";
            case "due_today":return "Due today";
            case "no_schedule":return "Choose recurring income to see paydays.";
            case "no_paydays":return "No available payday by the due date.";
            case "earmarked":return "Target met by your reported earmark.";
            case "underfunded":
                if((bool)goal["exceeds_pay"])return "Required amount exceeds scheduled pay.";
                var count=Core.Arr(goal["paydays"]).Length;
                return count==1?"1 payday":count+" paydays";
            default:throw new InvalidOperationException("Unknown goal state.");
        }
    }
    void OpenSavingsGoal(){
        var cash=accounts.Where(a=>CashKind(a.Type)).ToList();
        if(cash.Count==0)throw new Exception("Add a cash account before planning a savings goal.");
        var w=new Window{Title="Savings goal",Width=646,Height=528,MinWidth=550,MinHeight=472,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink")};
        DesktopType.WindowText(w);if(IsLoaded)w.Owner=this;
        var root=new DockPanel();
        w.Content=new Border{Background=w.Background,Padding=new Thickness(13),Child=root};
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        var heading=DesktopChrome.Bar();top.Children.Add(heading);
        var unit=DesktopType.Text("MWHelper",Core.Unit);unit.VerticalAlignment=VerticalAlignment.Center;unit.Margin=new Thickness(8,0,10,0);
        DockPanel.SetDock(unit,Dock.Right);heading.Children.Add(unit);
        var stored=new ComboBox{Name="SavedGoals",Width=246,MinHeight=26,Margin=new Thickness(0,2,5,2)};
        AutomationProperties.SetName(stored,"Load a savings goal in this account");
        DockPanel.SetDock(stored,Dock.Right);heading.Children.Add(stored);
        heading.Children.Add(DesktopChrome.Section("Savings goal"));
        Func<string,string,TextBox> field=(name,text)=>new TextBox{Name=name,Text=text,MinHeight=27,VerticalContentAlignment=VerticalAlignment.Center};
        var title=field("GoalName","");title.MaxLength=80;
        var target=field("GoalTarget","");var earmark=field("GoalEarmark","0.00");
        target.TextAlignment=earmark.TextAlignment=TextAlignment.Right;
        earmark.ToolTip="Enter the total to hold, not an additional payment. Enter zero to release a saved hold.";
        top.Children.Add(GoalLine(EntryField("_Name",title),EntryField("_Target",target),EntryField("Total to _hold",earmark)));
        var scope=new ComboBox{Name="GoalAccount",ItemsSource=cash,DisplayMemberPath="Name",MinHeight=27,VerticalContentAlignment=VerticalAlignment.Center};
        var source=new ComboBox{Name="GoalSchedule",MinHeight=27,VerticalContentAlignment=VerticalAlignment.Center};
        top.Children.Add(GoalLine(EntryField("_Account",scope),EntryField("Payday _schedule (optional)",source)));
        var date=new DateInput{Name="GoalAsOf",Text=asOf.Text,MinHeight=27};var due=new DateInput{Name="GoalDue",MinHeight=27};
        due.ToolTip="Paydays after the as-of date through the due date, inclusive.";
        var footer=new DockPanel{Margin=new Thickness(0,9,0,0)};
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var close=Btn("_Close",w.Close);close.IsCancel=true;DockPanel.SetDock(close,Dock.Right);footer.Children.Add(close);
        var review=Btn("_Review hold...",()=>{});review.IsEnabled=false;review.MinHeight=27;
        DockPanel.SetDock(review,Dock.Right);footer.Children.Add(review);
        var note=DesktopType.Text("MWHelper","Preview makes no changes. Review to save or release a hold.");
        note.TextWrapping=TextWrapping.Wrap;note.VerticalAlignment=VerticalAlignment.Center;note.Margin=new Thickness(3,0,10,0);footer.Children.Add(note);

        var band=DesktopChrome.Bar();
        var figure=DesktopType.Text("MWFigure");figure.Name="GoalNeeded";figure.Margin=new Thickness(8,4,8,4);
        var status=MixText("","Muted");status.Name="GoalStatus";status.Margin=new Thickness(8,4,8,4);
        DockPanel.SetDock(figure,Dock.Right);band.Children.Add(figure);band.Children.Add(status);
        var grid=GridBase();grid.Name="GoalPaydays";grid.AutoGenerateColumns=false;grid.CanUserSortColumns=false;
        grid.HeadersVisibility=DataGridHeadersVisibility.Column;ApplyLedgerSurface(grid);
        AutomationProperties.SetName(grid,"Suggested savings on scheduled paydays");
        AddColumn(grid,"Payday","Payday",158,false);
        AddColumn(grid,"Suggested","Proposed",158,true);
        AddColumn(grid,"Left if saved","Left",158,true);
        grid.SizeChanged+=(s,e)=>{
            double width=Math.Floor((grid.ActualWidth-SystemParameters.VerticalScrollBarWidth-4)/3);
            foreach(var column in grid.Columns)column.Width=new DataGridLength(Math.Max(150,width));
        };
        var body=new Grid{Background=Appearance.Get("Paper")};body.Children.Add(grid);root.Children.Add(body);
        var empty=MixText("","Muted");empty.Margin=new Thickness(18);empty.HorizontalAlignment=HorizontalAlignment.Center;body.Children.Add(empty);
        Action invalidate=()=>{
            review.IsEnabled=false;
            grid.Tag=null;grid.ItemsSource=null;grid.Visibility=Visibility.Collapsed;
            figure.Text="";status.Text="";status.ToolTip=null;band.Visibility=Visibility.Collapsed;
            empty.Visibility=Visibility.Visible;empty.Foreground=Appearance.Get("Muted");
            empty.Text="Enter your goal and choose Preview.";
        };
        Action<string> problem=message=>{invalidate();empty.Foreground=Appearance.Get("Warning");empty.Text=message;};
        var preview=Btn("_Preview",()=>{
            invalidate();
            try{
                var selected=scope.SelectedItem as Account;
                var opt=source.SelectedItem as ComboBoxItem;
                if(selected==null||opt==null)throw new Exception("Choose a cash account and check its paydays.");
                var rule=opt.Tag as Dictionary<string,object>;
                var goal=Core.Dict(AccountAction(selected.Id,"savings_goal","name",title.Text,"target",Core.WireNumber(target.Text),
                    "earmarked",Core.WireNumber(earmark.Text),"as_of",date.Text,"due",due.Text,"schedule_id",rule==null?null:rule["id"])["goal"]);
                if(rule!=null){
                    var current=Core.Dict(goal["schedule"]);
                    if(rule.Any(x=>!Equals(x.Value,current[x.Key])))
                        throw new Exception("The schedule changed. Reopen the planner to refresh paydays.");
                }
                var days=Core.Arr(goal["paydays"]).Select(GoalDay.Read).ToList();
                var excluded=Core.Arr(goal["excluded"]).Select(Core.Dict).ToList();
                string label=GoalStatus(goal);
                if(excluded.Count>0){
                    label+="   ·   "+excluded.Count+" matched or skipped";
                    status.ToolTip=String.Join("\n",excluded.Select(r=>r["date"]+"   "+r["reason"]));
                }
                var state=(string)goal["status"];
                status.Text=label;
                status.Foreground=Appearance.Get((bool)goal["exceeds_pay"]||state=="overdue"||state=="due_today"||state=="no_paydays"?"Warning":"Ink");
                figure.Text=Core.Money(goal["still_needed_cents"])+" still needed";
                band.Visibility=Visibility.Visible;grid.Tag=goal;review.IsEnabled=true;
                if(days.Count==0){
                    empty.Text=state=="earmarked"?"No further contribution needed.":state=="no_schedule"?
                        "Use a schedule from Bills to spread the remaining amount.":"No future contribution dates in this period.";
                }else{
                    empty.Visibility=Visibility.Collapsed;grid.ItemsSource=days;grid.Visibility=Visibility.Visible;
                }
            }catch(Exception ex){problem(ex.Message);}
        });
        preview.IsDefault=true;preview.MinHeight=28;preview.VerticalAlignment=VerticalAlignment.Bottom;
        top.Children.Add(GoalLine(EntryField("As _of ("+Core.Formats.Hint+")",date),EntryField("_Due ("+Core.Formats.Hint+")",due),preview));
        top.Children.Add(band);
        foreach(var item in new[]{title,target,earmark,date,due})item.TextChanged+=(s,e)=>invalidate();
        source.SelectionChanged+=(s,e)=>{
            invalidate();var option=source.SelectedItem as ComboBoxItem;
            source.ToolTip=option==null?null:option.ToolTip;
        };
        stored.SelectionChanged+=(s,e)=>{
            var item=stored.SelectedItem as ComboBoxItem;
            if(item==null)return;
            invalidate();
            var row=item.Tag as Dictionary<string,object>;
            title.IsReadOnly=row!=null;
            if(row==null){
                note.Text="Preview makes no changes. Review to save or release a hold.";
                title.Text=target.Text=due.Text="";earmark.Text="0.00";source.SelectedIndex=0;return;
            }
            var goal=Core.Dict(row["goal"]);
            title.Text=(string)goal["name"];target.Text=(string)goal["target"];due.Text=(string)goal["due"];earmark.Text=(string)goal["earmarked"];
            var match=source.Items.Cast<ComboBoxItem>().FirstOrDefault(o=>o.Tag!=null&&Equals(Core.Dict(o.Tag)["id"],goal["schedule_id"]));
            source.SelectedIndex=0;
            if(match!=null)source.SelectedItem=match;
            else if(goal["schedule_id"]!=null)problem("The saved payday is unavailable. Check the schedule before saving.");
            string held=Core.Money(row["held_cents"])+" held from "+goal["as_of"];
            if(row["bill"]!=null)held+=" for "+Core.Dict(row["bill"])["name"];
            note.Text=held+". Set zero to release.";
        };
        Action loadSaved=()=>{
            var a=(Account)scope.SelectedItem;
            stored.Items.Clear();stored.Items.Add(new ComboBoxItem{Content="New goal"});
            stored.SelectedIndex=0;
            var book=Core.Dict(AccountAction(a.Id,"reserve_book","as_of",date.Text)["book"]);
            foreach(var row in Core.Arr(book["goals"]).Select(Core.Dict)){
                string label=Core.Dict(row["goal"])["name"]+"  /  "+Core.Money(row["held_cents"]);
                stored.Items.Add(new ComboBoxItem{Content=label,ToolTip=label,Tag=row});
            }
        };
        stored.DropDownOpened+=(s,e)=>{
            if(stored.SelectedIndex!=0||title.Text!="")return;
            try{loadSaved();}catch(Exception ex){problem(ex.Message);}
        };
        review.Click+=(s,e)=>{
            if(!review.IsEnabled||grid.Tag==null)return;
            try{
                var item=stored.SelectedItem as ComboBoxItem;
                var previous=item==null?null:item.Tag as Dictionary<string,object>;
                ReviewHold(w,(Account)scope.SelectedItem,Core.Dict(grid.Tag),previous,()=>{w.Close();RefreshBudget();BuildHome();});
            }catch(Exception ex){problem(ex.Message);}
        };
        scope.SelectionChanged+=(s,e)=>{
            invalidate();source.Items.Clear();
            if(e.RemovedItems.Count>0)earmark.Text="0.00";
            try{
                var a=(Account)scope.SelectedItem;
                var choices=Core.Arr(AccountAction(a.Id,"income_schedules")["schedules"]).Select(Core.Dict).ToList();
                source.Items.Add(new ComboBoxItem{Content=choices.Count==0?"No recurring income":"None"});
                var duplicates=choices.GroupBy(r=>(string)r["name"],StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>g.Key).ToList();
                foreach(var row in choices){
                    string timing=Equals(row["frequency"],"monthly_previous_weekday")?"monthly, previous weekday":(string)row["frequency"];
                    string suffix=duplicates.Contains((string)row["name"],StringComparer.OrdinalIgnoreCase)?" #"+row["id"]:"";
                    var option=new ComboBoxItem{Content=row["name"]+suffix+"   ·   "+timing,Tag=row,
                        ToolTip=row["name"]+"   #"+row["id"]+"\n"+Core.Money(row["cents"])+" from "+row["start"]+"   ·   "+timing};
                    source.Items.Add(option);
                }
                source.SelectedIndex=0;
                loadSaved();
            }catch(Exception ex){problem(ex.Message);}
        };
        if(cash.Contains(Selected))scope.SelectedItem=Selected;
        else {invalidate();empty.Text="Choose a cash account for the preview.";}
        FocusManager.SetFocusedElement(w,title);goalWindow=w;
        w.Closed+=(s,e)=>goalWindow=null;
        if(!App.Smoke)w.ShowDialog();
    }
 }
}
