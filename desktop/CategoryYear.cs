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
    EntryForm smokeAmounts;
    // Each box is an override for an exact Rust period. The inherited value
    // is displayed beside an empty box, never copied into an untouched field.
    sealed class PeriodInput {
        public string Start;
        public TextBox Box;
        public string Original;
        public long? Inherited;
        public bool Changed {get{return Box.Text.Trim()!=Original;}}
        public string Amount {get{return String.IsNullOrWhiteSpace(Box.Text)?null:BudgetInput(Box);}}
    }
    void PlanAmounts(EntryForm owner,string month,int anchor,long planId,string name,string flow,
                     string seed,long revision,Action done){
        var review=Core.Dict(AccountAction(0,"category_year","month",month,"anchor_day",anchor,
            "plan_id",planId,"category",name,"flow",flow)["review"]);
        if(revision!=Core.Num(review["revision"]))throw new Exception("The budget changed. Reopen this category.");
        var periods=Core.Arr(review["periods"]).Select(Core.Dict).ToArray();
        bool cycle=anchor!=1;
        string basis=cycle?"Cycles starting on day "+anchor:"Calendar months";
        var form=new EntryForm(name+"   ·   "+month.Substring(0,4),review["plan"]+"    ·    "+flow+"    ·    "+basis+"    ·    "+Core.Unit);
        form.Width=cycle?650:540;
        if(owner.IsLoaded)form.Owner=owner;
        var fillRow=new DockPanel();
        string filled=null;
        var amount=new TextBox{Name="YearFill",Text=seed,Width=118,MinHeight=25,TextAlignment=TextAlignment.Right,VerticalContentAlignment=VerticalAlignment.Center};
        var cells=new List<PeriodInput>();
        var summary=DesktopType.Text("MWPaneTitle","");summary.Name="PlannedTotal";summary.TextWrapping=TextWrapping.Wrap;
        Action update=null;
        var fill=Btn("_Fill all 12",()=>{
            decimal n;
            if(!BudgetAmount(amount.Text,out n)){summary.Text="Enter a nonnegative amount with up to two decimal places.";amount.Focus();return;}
            filled=n.ToString("0.00",CultureInfo.InvariantCulture);
            foreach(var cell in cells)cell.Box.Text=filled;
            update();
            cells[0].Box.Focus();cells[0].Box.SelectAll();
        });
        var reset=Btn("_Reset draft",()=>{
            filled=null;
            foreach(var cell in cells)cell.Box.Text=cell.Original;
            update();
            amount.Focus();amount.SelectAll();
        });
        DockPanel.SetDock(reset,Dock.Right);fillRow.Children.Add(reset);
        fillRow.Children.Add(new Label{Content=cycle?"Per _cycle":"Per _month",Target=amount,VerticalAlignment=VerticalAlignment.Center});
        fillRow.Children.Add(amount);fill.HorizontalAlignment=HorizontalAlignment.Left;fillRow.Children.Add(fill);
        form.Detail(fillRow);
        var halves=new Grid();
        halves.ColumnDefinitions.Add(new ColumnDefinition());halves.ColumnDefinitions.Add(new ColumnDefinition());
        var cols=new[]{new Grid{Margin=new Thickness(0,0,10,0)},new Grid{Margin=new Thickness(10,0,0,0)}};
        Grid.SetColumn(cols[1],1);
        foreach(var col in cols){
            halves.Children.Add(col);col.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            col.ColumnDefinitions.Add(new ColumnDefinition());
        }
        form.Detail(halves);
        update=()=>{
            decimal total=0;int count=0,exceptions=0;
            foreach(var cell in cells){
                decimal value;
                decimal parsed;
                bool exception=filled!=null&&(!BudgetAmount(cell.Box.Text,out parsed)||parsed!=decimal.Parse(filled,CultureInfo.InvariantCulture));
                cell.Box.FontWeight=exception?FontWeights.Bold:FontWeights.Normal;
                if(exception)exceptions++;
                if(String.IsNullOrWhiteSpace(cell.Box.Text)){
                    if(!cell.Inherited.HasValue)continue;
                    value=cell.Inherited.Value/100m;
                }else if(!BudgetAmount(cell.Box.Text,out value)){
                    summary.Text="Check the amount for "+BudgetDate(cell.Start).ToString("MMMM")+".";return;
                }
                count++;total+=value;
            }
            summary.Text=String.Format(CultureInfo.InvariantCulture,"{0} of 12 planned     "+Core.Symbol+"{1:N2}",count,total)+(exceptions==0?"":"      ·      "+exceptions+(exceptions==1?" exception":" exceptions"));
        };
        for(int i=0;i<periods.Length;i++){
            var p=periods[i];var col=cols[i/6];var start=(string)p["start"];
            var date=BudgetDate(start);
            string caption=cycle?date.ToString("d MMM")+" – "+BudgetDate(p["end"]).ToString("d MMM"):date.ToString("MMM");
            var box=new TextBox{Name="Period"+(i+1).ToString("00"),TextAlignment=TextAlignment.Right,
                VerticalContentAlignment=VerticalAlignment.Center,MinHeight=25,Margin=new Thickness(0,2,0,2)};
            var cell=new PeriodInput{Start=start,Box=box,Original=p["target"]==null?"":(Core.Num(p["target"])/100m).ToString("0.00",CultureInfo.InvariantCulture),
                Inherited=p["inherited"]==null?(long?)null:Core.Num(p["inherited"])};
            cells.Add(cell);
            string fallback=cell.Inherited.HasValue?"Default "+Core.Money(p["inherited"]):"No plan";
            var line=new Grid();line.Children.Add(box);
            var hint=new TextBlock{Text=fallback,IsHitTestVisible=false,TextAlignment=TextAlignment.Right,Foreground=Appearance.Get("Muted"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,6,0)};
            line.Children.Add(hint);box.Text=cell.Original;
            var label=new Label{Content=caption,Target=box,Padding=new Thickness(0,1,8,1),VerticalAlignment=VerticalAlignment.Center};
            string range=BudgetSpan(p);
            AutomationProperties.SetName(box,range+" target in "+Core.Unit);
            box.ToolTip=range+"    ·    Blank: "+fallback;
            AutomationProperties.SetHelpText(box,(string)box.ToolTip);
            Action refresh=()=>{
                label.FontWeight=cell.Changed?FontWeights.Bold:FontWeights.Normal;
                hint.Visibility=String.IsNullOrWhiteSpace(box.Text)&&!box.IsKeyboardFocusWithin?Visibility.Visible:Visibility.Collapsed;
            };
            box.TextChanged+=(s,e)=>{refresh();update();};
            box.IsKeyboardFocusWithinChanged+=(s,e)=>refresh();
            box.GotKeyboardFocus+=(s,e)=>box.SelectAll();
            refresh();
            col.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            Grid.SetRow(label,i%6);Grid.SetColumn(line,1);Grid.SetRow(line,i%6);
            col.Children.Add(label);col.Children.Add(line);
        }
        form.Detail(summary);
        form.Detail(new TextBlock{Text=cycle?"December ends "+BudgetDate(periods[11]["end"]).ToString("d MMM yyyy")+". Clear a box to use the default, if set.":
            planId==0?"A blank uses the default, if set. Enter 0 to plan zero.":"Blank removes the target from this plan. Zero sets a target.",
            Foreground=Appearance.Get("Muted"),TextWrapping=TextWrapping.Wrap});
        form.Finish("Save targets",()=>{
            var edits=cells.Where(cell=>cell.Changed).Select(cell=>new Dictionary<string,object>{{"start",cell.Start},{"amount",cell.Amount}}).ToArray();
            if(edits.Length==0)throw new Exception("Change an amount or cancel.");
            AccountAction(0,"save_category_year","review",review,"edits",edits,"approve",true);
            return ()=>{owner.Close();done();};
        });
        amount.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;if(!e.IsRepeat)fill.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}};
        fill.ToolTip="Replace all 12 draft amounts, including existing exceptions.";
        KeyboardNavigation.SetTabIndex(amount,0);KeyboardNavigation.SetTabIndex(fill,1);
        KeyboardNavigation.SetTabIndex(reset,2);
        update();amount.SelectAll();form.StartWith(amount);
        if(App.Smoke)smokeAmounts=form;else form.ShowDialog();
    }
 }
}
