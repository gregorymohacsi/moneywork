using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    class Variant {
        public long Id, Revision;
        public string Name { get; set; }
    }
    class Change {
        public string Date { get; set; }
        public string Description { get; set; }
        public decimal Amount { get; set; }
        public string Category {get;set;} public string Flow {get;set;}
    }
    ComboBox variants = new ComboBox { DisplayMemberPath="Name", MinWidth=155 };
    bool loadingVariants;
    long variantAccount;
    Variant CurrentVariant { get { return variants.SelectedItem as Variant; } }

    void LoadVariants(long select) {
        loadingVariants=true;
        try {
            variantAccount=Selected.Id;
            var items=new List<Variant>{new Variant{Name="Baseline"}};
            foreach(var item in Core.Arr(Core.Call(Core.Req("scenarios","id",variantAccount))).Select(Core.Dict))
                items.Add(new Variant{Id=Core.Num(item["id"]),Name=(string)item["name"],Revision=Core.Num(item["revision"])});
            variants.ItemsSource=items;
            variants.SelectedItem=items.FirstOrDefault(x=>x.Id==select)??items[0];
        } finally { loadingVariants=false; }
    }

    void DeleteScenario(){
            var v=EditableVariant();
            if(MessageBox.Show(this,"Delete "+v.Name+" and its forecast changes?","Delete scenario",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            Core.Call(Core.Req("delete_scenario","id",Selected.Id,"scenario_id",v.Id,"revision",v.Revision));
            LoadVariants(0);RefreshForecast();RefreshBudget();
    }
    Variant EditableVariant() {
        if(CurrentVariant==null || CurrentVariant.Id==0)throw new Exception("Select a saved scenario first.");
        return CurrentVariant;
    }

    Window ScenarioEditor(Variant variant) {
        RequireAccount();
        long account=Selected.Id;
        var rows=new ObservableCollection<Change>();
        if(variant!=null) foreach(var d in Core.Arr(Core.Call(Core.Req("scenario_events","id",account,"scenario_id",variant.Id))).Select(Core.Dict))
            rows.Add(new Change{Category=(string)d["category"],Flow=(string)d["flow"],Date=(string)d["date"],Description=(string)d["name"],Amount=Core.Num(d["cents"])/100m});
        var w=new Window{Title="Cash-flow scenario - "+Selected.Name,Width=730,Height=400,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome")};
        if(IsLoaded)w.Owner=this;
        var root=new DockPanel{Margin=new Thickness(8)};w.Content=root;
        var name=new TextBox{Name="ScenarioName",Text=variant==null?"":variant.Name,MinWidth=230};
        var heading=new StackPanel{Orientation=Orientation.Horizontal};heading.Children.Add(Label("Scenario name"));heading.Children.Add(name);
        DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
        var grid=GridBase();grid.AutoGenerateColumns=false;grid.ItemsSource=rows;
        AddColumn(grid,"Date","Date",110,false);AddColumn(grid,"Description","Description",new DataGridLength(1,DataGridLengthUnitType.Star),false);AddColumn(grid,"Amount","Amount",120,true);
        AddColumn(grid,"Budget category","Category",130,false);AddColumn(grid,"Flow","Flow",75,false);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        buttons.Children.Add(Btn("_Save",()=>{
            var events=rows.Select(x=>new Dictionary<string,object>{{"date",x.Date},{"name",x.Description},{"category",x.Category},{"flow",x.Flow},{"cents",checked((long)(100m*x.Amount))}}).ToArray();
            long saved=Core.Num(Core.Dict(Core.Call(Core.Req("save_scenario","id",account,"scenario_id",variant==null?0:variant.Id,"revision",variant==null?0:variant.Revision,"name",name.Text,"events",events)))["id"]);
            LoadVariants(saved);RefreshForecast();w.Close();
        }));
        var cancel=Btn("Cancel",()=>w.Close());cancel.IsCancel=true;buttons.Children.Add(cancel);DockPanel.SetDock(buttons,Dock.Bottom);root.Children.Add(buttons);
        var area=new StackPanel();DockPanel.SetDock(area,Dock.Bottom);root.Children.Add(area);
        var inputs=new WrapPanel();
        TextBox date=new DateInput("Change date"){Name="ChangeDate",Text=start.Text,Width=120};var description=new TextBox{Name="ChangeName",Width=180};var amount=new TextBox{Name="ChangeAmount",Width=90};
        foreach(var field in new[]{new {Label="Date",Box=date},new {Label="Description",Box=description},new {Label="Signed amount",Box=amount}}){inputs.Children.Add(Label(field.Label));inputs.Children.Add(field.Box);}
        area.Children.Add(inputs);var budgetFields=new WrapPanel();area.Children.Add(budgetFields);var cat=new ComboBox{ItemsSource=Categories,Text="Uncategorised",SelectedIndex=0,IsEditable=true,Width=165};var flow=new ComboBox{ItemsSource=new[]{"Auto","Income","Expense"},SelectedIndex=0,Width=95};budgetFields.Children.Add(Label("Budget category"));budgetFields.Children.Add(cat);budgetFields.Children.Add(Label("Adjust"));budgetFields.Children.Add(flow);var actions=new StackPanel{Orientation=Orientation.Horizontal};area.Children.Add(actions);
        Func<Change> read=()=>{
            DateTime.ParseExact(date.Text,"yyyy-MM-dd",CultureInfo.InvariantCulture);
            long n=ParseCents(amount.Text);
            if(n==0 || String.IsNullOrWhiteSpace(description.Text))throw new Exception("Enter a description and a nonzero amount.");
            return new Change{Category=cat.Text,Flow=flow.Text,Date=date.Text,Description=description.Text.Trim(),Amount=n/100m};
        };
        actions.Children.Add(Btn("_Add change",()=>{var row=read();rows.Add(row);grid.SelectedItem=row;}));
        actions.Children.Add(Btn("_Replace selected",()=>{if(grid.SelectedIndex<0)throw new Exception("Select a change first.");rows[grid.SelectedIndex]=read();}));
        actions.Children.Add(Btn("Remove selected",()=>{if(grid.SelectedIndex>=0)rows.RemoveAt(grid.SelectedIndex);}));
        grid.SelectionChanged+=(s,e)=>{var row=grid.SelectedItem as Change;if(row!=null){cat.Text=row.Category;flow.SelectedItem=row.Flow;date.Text=row.Date;description.Text=row.Description;amount.Text=row.Amount.ToString("0.00",CultureInfo.InvariantCulture);}};
        root.Children.Add(grid);return w;
    }

    static IEnumerable<T> Controls<T>(DependencyObject root) where T:DependencyObject {
        foreach(var item in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()){
            if(item is T)yield return (T)item;
            foreach(var child in Controls<T>(item))yield return child;
        }
    }
    static void Click(Window w,string label) {
        Controls<Button>(w).Single(b=>Equals(b.Content,label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static TextBox Field(Window w,string name) {return Controls<TextBox>(w).Single(x=>x.Name==name);}
    void ExerciseScenario(string folder) {
        var w=ScenarioEditor(null);
        Field(w,"ScenarioName").Text="Winter repairs";
        Field(w,"ChangeDate").Text="2027-01-02";Field(w,"ChangeName").Text="Repairs";Field(w,"ChangeAmount").Text="-550.00";Click(w,"_Add change");
        Field(w,"ChangeDate").Text="2027-01-03";Field(w,"ChangeName").Text="Rebate";Field(w,"ChangeAmount").Text="50.00";Click(w,"_Add change");
        RenderElement((FrameworkElement)w.Content,System.IO.Path.Combine(folder,"07-scenario.png"),710,360);Click(w,"_Save");
        long saved=CurrentVariant.Id;LoadVariants(0);RefreshForecast();
        if(!forecastSummary.Text.Contains("Scenario low $300.00"))throw new Exception("Baseline was modified");
        variants.SelectedIndex=1;
        var reopened=ScenarioEditor(CurrentVariant);
        if(saved!=CurrentVariant.Id || Controls<DataGrid>(reopened).Single().Items.Count!=2)throw new Exception("Saved scenario did not reopen");
        reopened.Close();
        ShiftMonth(1);if(!forecastSummary.Text.Contains("Scenario low $1,850.00"))throw new Exception("Lost scenario carry-forward");ShiftMonth(-1);
    }

 }
}
