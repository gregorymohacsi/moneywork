using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    const string TargetsOnly="Only budget targets change. Bills keep their dates and amounts. No payments are posted.";
    readonly RoutedUICommand moveBudgetTarget=new RoutedUICommand("Move target between months","MoveBudgetTarget",typeof(MainWindow));
    bool CanMoveTarget{get{
        return !FixedBudget&&inAnnual&&CanEditAnnual&&SelectedMonth.Plan==null&&Core.Num(SelectedLine.Cells[annualIndex].Planned)>0&&
            annualMonths.Any(m=>m!=SelectedMonth&&m.Plan==null&&SelectedLine.Cells[m.Date.Month-1].Planned!=null);
    }}
    void BudgetViewCommands(MenuItem menu){
        AddMenu(menu,"Budget _basis…",BudgetBasisForm);
        var annual=new RoutedUICommand("Annual budget","AnnualBudget",typeof(MainWindow));
        CommandBindings.Add(new CommandBinding(annual,(s,e)=>Safe(OpenAnnual),(s,e)=>e.CanExecute=Selected!=null));
        InputBindings.Add(new KeyBinding(annual,Key.B,ModifierKeys.Control|ModifierKeys.Shift));
        CommandBindings.Add(new CommandBinding(moveBudgetTarget,(s,e)=>Safe(MoveTarget),(s,e)=>e.CanExecute=CanMoveTarget));
        InputBindings.Add(new KeyBinding(moveBudgetTarget,Key.M,ModifierKeys.Control));
        menu.Items.Add(WorkflowItem("_Annual budget",annual,"Ctrl+Shift+B"));
        AddMenu(menu,"Open _Monthly budget",()=>OpenMonthly(false),"Enter");
        BindAnnualDetails();
        menu.Items.Add(WorkflowItem("Annual cell deta_ils",annualDetailsCommand,"F4"));
        menu.Items.Add(WorkflowItem("Annual chart",annualChartCommand,"Ctrl+G"));
        AddMenu(menu,"Target _history and undo...",BudgetHistory);
        menu.Items.Add(WorkflowItem("Mo_ve target between months...",moveBudgetTarget,"Ctrl+M"));
        menu.Items.Add(new Separator());
    }
    static DataGridCell AnnualCellAt(DependencyObject start){
        for(var n=start;n!=null;n=VisualTreeHelper.GetParent(n)){
            var cell=n as DataGridCell;if(cell!=null)return cell;
            if(!(n is Visual))break;
        }
        return null;
    }
    bool HasOverride(){
        if(!CanEditAnnual)return false;
        var cell=SelectedLine.Cells[annualIndex];
        return cell.Layers[SelectedMonth.Plan==null?"this_month":"scenario"]!=null;
    }
    void AnnualGridCommands(){
        var menu=new ContextMenu();annualGrid.ContextMenu=menu;
        menu.Items.Add(WorkflowItem("Cell details",annualDetailsCommand,"F4"));
        var edit=WorkflowItem("Edit target...",editBudgetTarget,"F2");menu.Items.Add(edit);
        Func<string,string,Action,MenuItem> item=(name,keys,act)=>{
            var command=new MenuItem{Header=name,InputGestureText=keys};
            command.Click+=(s,e)=>Safe(act);menu.Items.Add(command);return command;
        };
        var reset=item("Reset override...","Delete",()=>EditAnnualTarget(true));
        menu.Items.Add(WorkflowItem("Move target between months...",moveBudgetTarget,"Ctrl+M"));
        menu.Items.Add(new Separator());
        item("Open Monthly","Enter",()=>OpenMonthly(false));
        var actual=item("View postings","Shift+Enter",()=>OpenMonthly(true));
        menu.Items.Add(WorkflowItem("Show or hide chart",annualChartCommand,"Ctrl+G"));
        var fold=item("Expand or collapse group","Space",()=>{
            if(SelectedLine!=null)FoldAnnual(SelectedLine,SelectedLine.Caption.Expanded,YearCell.Column.DisplayIndex);
        });
        item("Target history and undo...","",BudgetHistory);
        menu.Opened+=(s,e)=>{
            fold.Visibility=SelectedLine!=null&&SelectedLine.Children.Count>0?Visibility.Visible:Visibility.Collapsed;
            reset.IsEnabled=HasOverride();
            actual.IsEnabled=CanInspectAnnual;
        };
        annualGrid.PreviewMouseRightButtonDown+=(s,e)=>{
            var cell=AnnualCellAt(e.OriginalSource as DependencyObject);
            if(cell==null)return;
            annualGrid.CurrentCell=new DataGridCellInfo(cell);
            annualGrid.SelectedCells.Clear();annualGrid.SelectedCells.Add(annualGrid.CurrentCell);cell.Focus();
        };
        annualGrid.MouseDoubleClick+=(s,e)=>{
            var cell=AnnualCellAt(e.OriginalSource as DependencyObject);
            if(cell==null || !HasMonthCell)return;
            e.Handled=true;
            if(CanEditAnnual&&e.GetPosition(cell).Y<cell.ActualHeight/2)Safe(()=>EditAnnualTarget(false));
            else Safe(()=>OpenMonthly(CanInspectAnnual));
        };
        annualGrid.PreviewTextInput+=(s,e)=>{
            if(!CanEditAnnual||annualMode.SelectedIndex>1||!BudgetKeystroke(e))return;
            e.Handled=true;Safe(()=>EditAnnualTarget(false,e.Text));
        };
        annualGrid.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.F2&&CanEditAnnual){e.Handled=true;Safe(()=>EditAnnualTarget(false));}
            else if(e.Key==Key.Delete){e.Handled=true;if(HasOverride())Safe(()=>EditAnnualTarget(true));}
            else if(e.Key==Key.Enter){
                e.Handled=true;bool postings=Keyboard.Modifiers==ModifierKeys.Shift;
                if(!postings||CanInspectAnnual)
                    Safe(()=>OpenMonthly(postings));
            }
            else if(e.Key==Key.Escape){
                e.Handled=true;
                if(annualDetails.Visibility==Visibility.Visible)Safe(ToggleAnnualDetails);
                else Safe(ReturnMonthly);
            }
        };
    }

    void EditAnnualTarget(bool reset,string first=null){
        if(!CanEditAnnual)throw new Exception("Select a category in a month column.");
        var m=SelectedMonth;var row=SelectedLine;var value=row.Cells[annualIndex];
        var form=new EntryForm(reset?"Reset budget override":FixedBudget?"Edit cycle target":"Edit monthly target",
            m.Display+"    |    "+m.Name+"\n"+row.Flow+"    ·    "+row.Category);
        var fields=new LimitFields(form,m.Plan!=null,()=>value.Layers,false,true,FixedBudget,
            ()=>value.Actual==null?(decimal?)null:Core.Num(value.Actual)/100m);
        BeginBudgetTyping(form,fields.Amount,first);
        if(reset)fields.ReviewReset(form);
        form.Detail(new TextBlock{Text=TargetsOnly,TextWrapping=TextWrapping.Wrap,Foreground=Appearance.Get("Muted")});
        long revision=annualRevision;
        form.Finish(reset?"Reset target":"Save target",()=>{
            Action after=()=>Safe(()=>RefreshAnnual(m.Date,row));
            if(fields.Recurring)return PreviewRate(m.Code,row.Category,row.Flow,fields.RateAmount,revision,after);
            EditPlan(m.Code,fields.Change(row.Category,row.Flow,"category",m.Plan),revision);
            return after;
        });
        if(reset)form.StartOnDefault();
        Present(form);
    }

    void MoveTarget(){
        if(FixedBudget || !inAnnual || !CanEditAnnual || SelectedMonth.Plan!=null)
            throw new Exception("In Annual, select a baseline category and month.");
        var source=SelectedMonth;var row=SelectedLine;var start=row.Cells[annualIndex];
        var choices=annualMonths.Where(m=>m.Plan==null&&m!=source&&row.Cells[m.Date.Month-1].Planned!=null).ToList();
        if(start.Planned==null||Core.Num(start.Planned)<=0||choices.Count==0)
            throw new Exception("Choose a positive baseline target. A second month with a baseline target is required.");
        var form=new EntryForm("Move part of a target","Baseline    |    "+row.Flow+"    ·    "+row.Category+
            "\nFrom "+source.Date.ToString("MMMM yyyy")+"    "+Core.Money(start.Planned));
        var dest=new ComboBox{Name="MoveToMonth",ItemsSource=choices.Select(m=>m.Date.ToString("MMMM yyyy")+"    "+Core.Money(row.Cells[m.Date.Month-1].Planned)).ToArray()};
        var after=choices.FirstOrDefault(m=>m.Date>source.Date);
        dest.SelectedIndex=after==null?choices.Count-1:choices.IndexOf(after);
        var amount=new TextBox{Name="TargetMoveAmount"};
        form.Field("_To month",dest);form.Field("_Amount ("+Core.Unit+")",amount);
        form.Detail(new TextBlock{Text="The annual category total stays the same. "+TargetsOnly,TextWrapping=TextWrapping.Wrap});
        form.Finish("Preview move",()=>{
            var to=choices[dest.SelectedIndex];
            var review=Core.Dict(AccountAction(0,"preview_budget_move","month",source.Code,"to_month",to.Code,
                "category",row.Category,"flow",row.Flow,"amount",InputAmount(amount,false).ToString("0.00",CultureInfo.InvariantCulture))["review"]);
            if(Core.Num(review["revision"])!=annualRevision)throw new Exception("The budget changed. Refresh Annual before moving targets.");
            return ()=>ReviewMove(source,to,row,review);
        });
        Present(form);
    }
    void ReviewMove(AnnualMonth source,AnnualMonth dest,AnnualLine row,Dictionary<string,object> review){
        var form=new EntryForm("Review target move","Baseline    |    "+row.Category+"    |    "+row.Flow+
            "\nMove "+Core.Money(review["amount_cents"])+" within "+source.Date.Year+".");
        Func<AnnualMonth,string,string> change=(m,key)=>m.Date.ToString("MMMM yyyy")+"     "+Core.Money(review[key+"_before"])+"   →   "+Core.Money(review[key+"_after"]);
        form.Detail(new TextBlock{Text=change(source,"from")+"\n"+change(dest,"to"),FontWeight=FontWeights.SemiBold,FontSize=DesktopType.Pane,TextWrapping=TextWrapping.Wrap});
        form.Detail(new TextBlock{Text="Year target stays "+Core.Money(row.Total.Planned)+". Both months will have explicit targets.\n"+TargetsOnly,TextWrapping=TextWrapping.Wrap});
        form.Finish("Move target",()=>{
            EditPlan(source.Code,new Dictionary<string,object>{{"operation","move"},{"review",review}},annualRevision);
            return ()=>Safe(()=>RefreshAnnual(source.Date,row));
        });
        form.StartOnDefault();Present(form);
    }

    sealed class TargetEdit {
        public long Id;public string Month,Detail;
        public string Title{get;set;}
        public static TargetEdit Read(object raw){
            var entry=Core.Dict(raw);var changes=Core.Arr(entry["changes"]).Select(Core.Dict).ToList();
            var first=changes[0];long id=Core.Num(entry["id"]);
            string action=(string)entry["action"];
            string state=entry["undone_by"]==null?"":"   (undone by #"+entry["undone_by"]+")";
            string title="#"+id+"    "+((string)entry["created_utc"]).Substring(0,16).Replace('T',' ')+" UTC    "+
                (action=="undo"?"undo #"+entry["reverses"]:action)+"    "+((action=="copy"||action=="setup")?changes.Count+" targets":first["category"])+state;
            Func<Dictionary<string,object>,string,string> value=(d,key)=>d[key]!=null?Core.Money(d[key]):
                d["inherited"]==null?"unset":Core.Money(d["inherited"])+" inherited";
            string detail=String.Join("\n",changes.Select(d=>
                (Equals(d["period"],"monthly_default")?"Shared default (fallback)":(Equals(d["period"],"from_month")?"Recurring from ":"")+(((string)d["month"]).EndsWith("-01")?((string)d["month"]).Substring(0,7):"Cycle starting "+d["month"]))+"    ·    "+
                (Core.Num(d["plan_id"])==0?"Baseline":"Scenario #"+d["plan_id"])+"    ·    "+
                (Equals(d["kind"],"group_cap")?"Group cap":d["flow"])+"    "+d["category"]+
                "\n"+value(d,"before")+"    →    "+value(d,"after")));
            return new TargetEdit{Id=id,Month=(string)first["month"],Title=title,Detail=detail};
        }
    }
    void BudgetHistory(){
        RequireAccount();
        var f=new EntryForm("Budget target history","Household edits across all years. Only the latest outstanding edit can be undone. Unset removes a setting and allows inheritance.");
        f.Width=635;
        var entries=new ListBox{Name="TargetEdits",Height=172,DisplayMemberPath="Title"};
        AutomationProperties.SetName(entries,"Budget target edits, newest first");
        var changes=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4)};
        var older=new Button{Content="Load _older edits",HorizontalAlignment=HorizontalAlignment.Left,Padding=new Thickness(6,2,6,2)};
        long? cursor=null;long revision=0,undoId=0;
        entries.SelectionChanged+=(s,e)=>{var row=entries.SelectedItem as TargetEdit;
            if(row!=null)changes.Text=(row.Id==undoId?"Available to undo\n":"")+row.Detail;};
        Action load=()=>{
            var data=Core.Dict(AccountAction(0,"budget_history","before",cursor)["history"]);
            if(cursor.HasValue&&revision!=Core.Num(data["revision"]))throw new Exception("The history changed. Reopen it.");
            revision=Core.Num(data["revision"]);undoId=Core.Num(data["undo_id"]);
            int start=entries.Items.Count;
            foreach(var item in Core.Arr(data["edits"]))entries.Items.Add(TargetEdit.Read(item));
            cursor=data["next_before"]==null?(long?)null:Core.Num(data["next_before"]);
            older.Visibility=cursor.HasValue?Visibility.Visible:Visibility.Collapsed;
            if(entries.Items.Count==0){changes.Text="No recorded target edits in this file.";return;}
            var undo=entries.Items.Cast<TargetEdit>().Skip(start).FirstOrDefault(t=>t.Id==undoId);
            entries.SelectedItem=undo??entries.Items[Math.Min(start,entries.Items.Count-1)];entries.ScrollIntoView(entries.SelectedItem);
        };
        older.Click+=(s,e)=>Safe(load);
        load();f.Detail(entries);f.Detail(older);
        f.Detail(new ScrollViewer{Content=changes,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Height=100});
        if(undoId==0)f.CloseOnly();
        else f.Finish("Review undo...",()=>{
            var row=entries.SelectedItem as TargetEdit;
            if(row==null||row.Id!=undoId)throw new Exception("Select the latest outstanding edit, #"+undoId+".");
            return ()=>ConfirmTargetUndo(row,revision);
        });
        if(entries.Items.Count>0)f.StartWith(entries);
        Present(f);
    }
    void ConfirmTargetUndo(TargetEdit row,long revision){
        var f=new EntryForm("Undo target edit #"+row.Id,"Restore the value on the left of each change. The original edit and its reversal will remain in history.");
        f.Detail(new ScrollViewer{Content=new TextBlock{Text=row.Detail,TextWrapping=TextWrapping.Wrap},MaxHeight=200,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        f.Detail(new TextBlock{Text=TargetsOnly,TextWrapping=TextWrapping.Wrap});
        f.Finish("Undo edit",()=>{
            EditPlan(row.Month,new Dictionary<string,object>{{"operation","undo"},{"edit_id",row.Id},{"revision",revision}},revision);
            return ()=>Safe(()=>{ReadMonthPlans(true);RefreshBudget();if(tabs.SelectedIndex==3)RefreshReport();if(tabs.SelectedIndex==4)BuildHome();});
        });f.StartOnDefault();Present(f);
    }
 }
}
