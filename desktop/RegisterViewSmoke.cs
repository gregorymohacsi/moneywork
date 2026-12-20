using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    static System.Collections.Generic.IEnumerable<T> VisualControls<T>(DependencyObject root) where T:DependencyObject{
        for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);i++){var item=System.Windows.Media.VisualTreeHelper.GetChild(root,i);
            if(item is T)yield return (T)item;foreach(var child in VisualControls<T>(item))yield return child;}
    }
    void RegisterViewAcceptance(string folder){
        tabs.SelectedIndex=1;var hash=Digest();var rows=register.Items.Cast<Row>().ToDictionary(r=>r.Id,r=>r.Balance);
        var target=FixturePosting("Fictional shoe repair");register.SelectedItem=target;
        InvokeMenu(this,"_Find transactions");search.Text="sole repair";InvokeMenu(this,"Register filters...");
        Field(openEntry,"FilterFrom").Text="2027-02-08";Field(openEntry,"FilterTo").Text="2027-02-08";
        Combo(openEntry,"FilterCategory").Text="Other";Combo(openEntry,"FilterStatus").SelectedItem="Outstanding";Click(openEntry,"Apply filters");
        Check(register.Items.Count==1&&register.SelectedItem==target&&filterSummary.Text=="1 of "+(rows.Count-1)+" postings","Inclusive filter, memo search or selection failed.");
        InvokeMenu(this,"Register filters...");Field(openEntry,"FilterTo").Text="2027-02-07";Click(openEntry,"Apply filters");
        Check(openEntry.HasProblem&&register.Items.Count==1,"Invalid range changed the view.");Click(openEntry,"Cancel");
        InvokeMenu(this,"Register layout...");var order=Controls<ListBox>(registerLayoutWindow).Single();
        Combo(registerLayoutWindow,"RegisterDensity").SelectedIndex=1;order.SelectedIndex=1;Click(registerLayoutWindow,"Move _up");
        ((CheckBox)order.Items.Cast<CheckBox>().Single(c=>Equals(c.Content,"Status"))).IsChecked=false;Click(registerLayoutWindow,"Cancel");
        Check(register.RowDetailsVisibilityMode==DataGridRowDetailsVisibilityMode.Collapsed&&!File.Exists(PreferenceFile("register-v1")),"Cancelled register preference was saved.");
        InvokeMenu(this,"Register layout...");order=Controls<ListBox>(registerLayoutWindow).Single();Combo(registerLayoutWindow,"RegisterDensity").SelectedIndex=1;
        order.SelectedIndex=1;Click(registerLayoutWindow,"Move _up");order.Items.Cast<CheckBox>().Single(c=>Equals(c.Content,"Status")).IsChecked=false;
        Click(registerLayoutWindow,"_Save");Check(register.RowDetailsVisibilityMode==DataGridRowDetailsVisibilityMode.Visible&&register.Columns[1].DisplayIndex==0&&
            register.SelectedItem==target&&register.Items.Count==1,"Layout changed filter, selection or lost order.");
        InvokeMenu(this,"Register filters...");Click(openEntry,"_Clear all filters");Click(openEntry,"Apply filters");
        Check(search.Text==""&&register.Items.Count==rows.Count&&register.SelectedItem==target,"Clear lost rows or selected posting.");
        var column=register.Columns.Single(c=>c.SortMemberPath=="Payment");
        register.UpdateLayout();
        var head=VisualControls<System.Windows.Controls.Primitives.DataGridColumnHeader>(register).Single(h=>h.Column==column);
        Press(head,Key.Enter,Keyboard.PreviewKeyDownEvent);Press(head,Key.Enter,Keyboard.PreviewKeyDownEvent);
        var orderByPayment=register.Items.Cast<Row>().Select(r=>r.Id).ToArray();
        var expected=register.Items.Cast<Row>().OrderByDescending(r=>r.Payment).ThenBy(r=>r.Date).ThenBy(r=>r.Id).Select(r=>r.Id).ToArray();
        Check(column.SortDirection==ListSortDirection.Descending&&orderByPayment.SequenceEqual(expected)&&register.Items.Cast<Row>().All(r=>rows[r.Id]==r.Balance)
            &&register.SelectedItem==target,"Sorting changed order, selection or running balances.");
        register.ScrollIntoView(target);register.UpdateLayout();
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"46-detailed-register.png"),1100,700,120);
        var again=new MainWindow(true);try{Check(again.registerPrefs.Detailed&&again.register.Columns[1].DisplayIndex==0&&again.register.Columns.Single(c=>c.SortMemberPath=="State").Visibility==Visibility.Collapsed,"Reopened register lost layout.");}finally{again.Close();File.Delete(PreferenceFile("register-v1"));}
        search.Text="No such synthetic payee";Check(register.Items.Count==0&&registerAdd.IsTabStop,"Empty register lost entry affordance.");
        Press(registerAdd,Key.Space,Keyboard.KeyDownEvent);Press(registerAdd,Key.Space,Keyboard.KeyUpEvent);
        Check(inlineDraft!=null,"Space did not open new entry on an empty register.");Press(inlineDraft.Date,Key.Escape,Keyboard.PreviewKeyDownEvent);
        InvokeMenu(this,"Register filters...");Field(openEntry,"FilterFrom").Text="2099-01-01";Click(openEntry,"Apply filters");
        InvokeMenu(this,"Review register");Check(register.Items.Cast<Row>().Any(r=>r.Id==target.Id),"Budget drill-down inherited an unrelated date filter.");ResetRegisterFilters();
        Check(hash.SequenceEqual(Digest()),"Register layout, filtering or sorting wrote to ledger.");
    }
 }
}
