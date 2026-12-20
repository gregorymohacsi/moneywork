using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow{
    class SplitLine{public string Category{get;set;}public decimal Amount{get;set;}}
    Window SplitWindow(){
        RequireAccount();var selected=register.SelectedItem as Row;
        if(register.SelectedItems.Count!=1||selected==null||selected.Id==0||selected.Kind=="transfer")throw new Exception("Select one ordinary transaction to split.");
        return SplitWindow(Selected.Id,selected.Id,selected.Date,selected.Payee);
    }
    Window SplitWindow(long account,long entryId,string day,string payee){
        var data=Core.Dict(Core.Call(Core.Req("read_split","id",account,"entry_id",entryId)));
        long revision=Core.Num(data["revision"]);decimal total=Math.Abs(Core.Num(data["total"])/100m);
        var rows=new ObservableCollection<SplitLine>(Core.Arr(data["parts"]).Select(Core.Dict).Select(d=>new SplitLine{Category=(string)d["category"],Amount=Math.Abs(Core.Num(d["cents"])/100m)}));
        var w=new Window{Title="Split transaction - "+Selected.Name,Width=650,Height=395,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome")};
        if(IsLoaded)w.Owner=this;var root=new DockPanel{Margin=new Thickness(8)};w.Content=root;
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);top.Children.Add(Label(day+"   "+payee+"   Register "+Core.Money(data["total"])));
        var remaining=Label("");remaining.Name="Unallocated";remaining.FontWeight=FontWeights.SemiBold;
        remaining.HorizontalAlignment=HorizontalAlignment.Right;
        var grid=GridBase();ApplyLedgerSurface(grid);grid.HeadersVisibility=DataGridHeadersVisibility.Column;
        grid.AutoGenerateColumns=false;AddColumn(grid,"Category","Category",new DataGridLength(1,DataGridLengthUnitType.Star),false);AddColumn(grid,"Allocation","Amount",145,true);grid.ItemsSource=rows;
        var cat=new ComboBox{Name="SplitCategory",ItemsSource=Categories,IsEditable=true,Width=190,Text=(string)data["category"]};var amount=new TextBox{Name="SplitAmount",Width=100};
        Action update=()=>{decimal left=total-rows.Sum(x=>x.Amount);remaining.Foreground=Appearance.Get(left<0?"Danger":left>0?"Warning":"ResultGain");remaining.Text="To allocate "+left.ToString("C2",CultureInfo.GetCultureInfo("en-NZ"));amount.Text=left>0?left.ToString("0.00",CultureInfo.InvariantCulture):"";};
        var fields=new WrapPanel();fields.Children.Add(Label("Category"));fields.Children.Add(cat);fields.Children.Add(Label("Amount"));fields.Children.Add(amount);
        Func<SplitLine> read=()=>{long n=ParseCents(amount.Text);if(n<=0||String.IsNullOrWhiteSpace(cat.Text))throw new Exception("Enter a positive amount and category.");return new SplitLine{Category=cat.Text.Trim(),Amount=n/100m};};
        fields.Children.Add(Btn("_Add line",()=>{rows.Add(read());update();}));fields.Children.Add(Btn("_Replace line",()=>{if(grid.SelectedIndex<0)throw new Exception("Choose a line.");rows[grid.SelectedIndex]=read();update();}));fields.Children.Add(Btn("Remove line",()=>{if(grid.SelectedIndex>=0){rows.RemoveAt(grid.SelectedIndex);update();}}));
        grid.SelectionChanged+=(s,e)=>{var row=grid.SelectedItem as SplitLine;if(row!=null){cat.Text=row.Category;amount.Text=row.Amount.ToString("0.00",CultureInfo.InvariantCulture);}};
        var save=new WrapPanel();save.Children.Add(Btn("_Save split",()=>{
            var parts=rows.Select(x=>new Dictionary<string,object>{{"category",x.Category},{"amount",x.Amount.ToString("0.00",CultureInfo.InvariantCulture)}}).ToArray();
            Core.Call(Core.Req("save_split","id",account,"entry_id",entryId,"revision",revision,"parts",parts));w.Close();LoadAccounts();
        }));
        if(rows.Count>0)save.Children.Add(Btn("Restore original category",()=>{Core.Call(Core.Req("clear_split","id",account,"entry_id",entryId,"revision",revision));w.Close();LoadAccounts();}));
        var cancel=Btn("Cancel",()=>w.Close());cancel.IsCancel=true;save.Children.Add(cancel);DockPanel.SetDock(save,Dock.Bottom);root.Children.Add(save);DockPanel.SetDock(remaining,Dock.Bottom);root.Children.Add(remaining);DockPanel.SetDock(fields,Dock.Bottom);root.Children.Add(fields);root.Children.Add(grid);update();return w;
    }
    void ExerciseSplit(string folder){
        budgetMonth.Text="2027-02";asOf.Text="2027-02-08";tabs.SelectedIndex=1;var before=Selected.Balance;
        register.SelectedItem=register.Items.Cast<Row>().Single(x=>x.Payee=="Harbour Books");var w=SplitWindow();var category=Controls<ComboBox>(w).Single(x=>x.Name=="SplitCategory");
        category.Text="Education / Supplies";Field(w,"SplitAmount").Text="13.00";Click(w,"_Add line");
        category.Text="Household / Groceries";Click(w,"_Add line");
        if(!Controls<TextBlock>(w).Single(x=>x.Name=="Unallocated").Text.Contains("$0.00"))throw new Exception("Split has a nonzero remainder");
        RenderElement((FrameworkElement)w.Content,System.IO.Path.Combine(folder,"29-split.png"),630,350);Click(w,"_Save split");
        tabs.SelectedIndex=0;RefreshBudget();if(Selected.Balance!=before||categoryRows.Single(x=>x.Name=="Household / Groceries").Actual!=153.49m||categoryRows.Single(x=>x.Name=="Education / Supplies").Actual!=13m)throw new Exception("Split did not flow to the correct budget cells");
        OpenBudgetRegister("Education / Supplies",false);if(register.Items.Count!=1||((Row)register.Items[0]).Payee!="Harbour Books")throw new Exception("Split posting absent from category drill-down");
        register.SelectedIndex=0;var undo=SplitWindow();Click(undo,"Restore original category");OpenBudgetRegister("",true);
        if(register.Items.Count!=1||((Row)register.Items[0]).Kind!="unreviewed")throw new Exception("Removing a split failed to restore review status");
    }
 }
}
