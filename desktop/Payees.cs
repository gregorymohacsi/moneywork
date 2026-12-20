using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow{
    class PayeeRule{public string Payee{get;set;}public string Category{get;set;}}
    Window PayeeWindow(){
        RequireAccount();long id=Selected.Id;
        var w=new Window{Title="Payee category suggestions - "+Selected.Name,Width=685,Height=380,Background=Appearance.Get("Chrome"),WindowStartupLocation=WindowStartupLocation.CenterOwner};if(IsLoaded)w.Owner=this;
        var root=new DockPanel{Margin=new Thickness(8)};w.Content=root;var intro=Label("Suggest a category when the same payee appears in this account's import preview.");DockPanel.SetDock(intro,Dock.Top);root.Children.Add(intro);
        var grid=GridBase();grid.AutoGenerateColumns=false;AddColumn(grid,"Exact payee","Payee",300,false);AddColumn(grid,"Suggested category","Category",240,false);
        var inputs=new WrapPanel();var name=new TextBox{Name="RulePayee",Width=175};var category=new ComboBox{Name="RuleCategory",Width=180,IsEditable=true,ItemsSource=Categories};inputs.Children.Add(Label("Payee"));inputs.Children.Add(name);inputs.Children.Add(Label("Suggest"));inputs.Children.Add(category);
        Action load=()=>grid.ItemsSource=Core.Arr(Core.Call(Core.Req("payee_rules","id",id))).Select(Core.Dict).Select(r=>new PayeeRule{Payee=(string)r["payee"],Category=(string)r["category"]}).ToList();
        grid.SelectionChanged+=(s,e)=>{var r=grid.SelectedItem as PayeeRule;if(r!=null){name.Text=r.Payee;category.Text=r.Category;}};
        var bar=new WrapPanel();bar.Children.Add(Btn("_Save rule",()=>{Core.Call(Core.Req("save_payee_rule","id",id,"payee",name.Text,"category",category.Text));load();}));
        bar.Children.Add(Btn("_Remove selected rule",()=>{var row=grid.SelectedItem as PayeeRule;if(row==null)throw new Exception("Select a saved payee rule.");Core.Call(Core.Req("remove_payee_rule","id",id,"payee",row.Payee,"category",row.Category));load();name.Clear();category.Text="";}));
        var close=Btn("Close",()=>w.Close());close.IsCancel=true;bar.Children.Add(close);DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);DockPanel.SetDock(inputs,Dock.Bottom);root.Children.Add(inputs);root.Children.Add(grid);load();return w;
    }
    void ExercisePayeeRule(string folder){
        OpenBudgetRegister("",true);register.SelectedItem=register.Items.Cast<Row>().Single(x=>x.Payee=="Harbour Books");
        var form=CategoryEditor();((ComboBox)form.FieldControl("Category")).Text="Education / Supplies";((ComboBox)form.FieldControl("Future imports")).SelectedIndex=1;Click(form,"_Apply");
        const string csv="Date,Unique Id,Payee,Amount\n2027-02-09,payee-test,Harbour Books,-9.95\n2027-02-10,payee-other,Harbour Books Annex,-2.00";
        var w=PreviewWindow("Fictional payee review.csv","csv",csv,"auto");var grid=Controls<DataGrid>(w).Single();var rows=grid.Items.Cast<ImportRow>().ToArray();
        if(rows[0].Suggestion!="Education / Supplies"||rows[0].ReviewedCategory!=null||rows[1].Suggestion!=null)throw new Exception("Payee suggestion applied silently or matched another merchant");
        Click(w,"Use shown suggestions");RenderElement((FrameworkElement)w.Content,System.IO.Path.Combine(folder,"30-payee-import.png"),1120,570);Click(w,"Import selected");
        var report=Core.Dict(Core.Call(Core.Req("register","id",Selected.Id)));
        var added=Core.Arr(report["rows"]).Select(Core.Dict).First(r=>(string)r["Date"]=="2027-02-09"&&(string)r["Payee"]=="Harbour Books");
        if((string)added["Category"]!="Education / Supplies"||(string)added["Kind"]!="classified")throw new Exception("Reviewed suggestion failed to reach register");
        var manager=PayeeWindow();Controls<DataGrid>(manager).Single().SelectedIndex=0;Click(manager,"_Remove selected rule");if(Controls<DataGrid>(manager).Single().Items.Count!=0)throw new Exception("Payee rule was not removed");manager.Close();
    }
 }
}
