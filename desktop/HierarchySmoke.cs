using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    Form smokeCategoryEditor;
    const string HomeBill="Home / Insurance";
    public static void ExerciseHierarchy(string folder){
        if(!App.Smoke)throw new InvalidOperationException();
        var old=Core.Db;var path=Path.Combine(Path.GetTempPath(),"Moneywork-Groups-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(path,true);
            w.MakeCashAccount("2027-01-01","2000");
            w.ImportFiction(StatementHeader+String.Concat(Enumerable.Range(1,5).Select(m=>ShopRows(m,1,22,"-1"))));
            long id=Core.Num(Core.Dict(Core.Call(Core.Req("add_entry","id",w.Selected.Id,"date","2027-11-09","payee","Fictional electricity","category","Home / Power","amount","-19.50")))["id"]);
            w.LoadAccounts();
            w.PaydayPeriod("2027-11-15","100");
            var f=w.BillEditor(w,null);
            ((TextBox)f.FieldControl("Description")).Text="Fictional insurance";
            ((TextBox)f.FieldControl("First date")).Text="2027-11-18";
            ((TextBox)f.FieldControl("Amount (negative for bill)")).Text="-90";
            ((ComboBox)f.FieldControl("Budget category")).Text=HomeBill;
            ((ComboBox)f.FieldControl("Frequency")).SelectedItem="monthly";Click(f,"_Save");
            w.FixtureDefault("Income","Income / Salary","2500");
            w.FixtureDefault("Expense","Home / Fees","10");
            w.FixtureDefault("Expense","Home / Power","45");
            w.FixtureDefault("Expense",HomeBill,"90");
            w.HomeGroupJourney(folder,id);
        }finally{if(w!=null)w.Close();Core.Db=old;File.Delete(path);}
    }
    AnnualLine HomeSubtotal(){
        return annualGrid.Items.Cast<AnnualLine>().Single(r=>r.IsGroup&&r.Category=="Home");
    }
    void CheckHome(long nov,long dec){
        var home=HomeSubtotal();
        Check(Core.Num(home.Cells[10].Planned)==nov&&Core.Num(home.Cells[11].Planned)==dec&&Core.Num(home.Total.Planned)==174000&&
            Core.Num(home.Cells[10].Actual)==1950&&home.Cells[11].Actual==null,"Home plan, coverage or annual total changed.");
        var due=Core.Arr(Assistant("bills_due","from","2027-11-01","through","2027-12-31")["events"]).Select(Core.Dict).ToList();
        Check(due.Count==2&&due.All(d=>Core.Num(d["cents"])==-9000)&&Equals(due[0]["date"],"2027-11-18")&&
            Equals(due[1]["date"],"2027-12-18")&&Selected.Balance==187050,"Budget action changed cash or a bill.");
    }
    static void AssertLedgerThumb(DataGrid grid,Orientation direction){
        var bar=VisualControls<ScrollBar>(grid).First(b=>b.Orientation==direction&&b.Visibility==Visibility.Visible);
        var grip=VisualControls<Thumb>(bar).Single();
        var template=bar.FindResource("MWThinThumb");
        Check((direction==Orientation.Horizontal?grip.ActualHeight:grip.ActualWidth)>=14&&
            (direction==Orientation.Horizontal?grip.ActualWidth:grip.ActualHeight)>0,"Thumb hit area is too small.");
        if(SystemParameters.HighContrast){Check(grip.Template!=template,"High contrast needs the system template.");return;}
        Check(grip.Template==template,"Missing scoped thumb template.");
        // Exercise the fallback trigger locally without changing OS preferences.
        bar.Resources["MWLedgerScrollMode"]="System";bar.UpdateLayout();
        Check(VisualControls<Thumb>(bar).All(t=>t.Template!=template),"Native fallback retained slim visual.");
        bar.Resources.Remove("MWLedgerScrollMode");bar.UpdateLayout();
        Check(VisualControls<Thumb>(bar).Any(t=>t.Template==template),"Slim thumb did not return.");
    }
    void HomeGroupJourney(string folder,long posting){
        var digest=Digest();InvokeMenu(this,"_Annual budget");CheckHome(14500,14500);
        var home=HomeSubtotal();
        SelectMonthCell(home,11);
        AnnualShot(folder,"101-home-december",120,910);
        AssertLedgerThumb(annualGrid,Orientation.Horizontal);
        var pinned=annualGrid.Columns[0].GetCellContent(home);
        var p=pinned.TranslatePoint(new Point(),annualGrid);
        Check(p.X>=0&&p.X<5&&VisualControls<ScrollViewer>(annualGrid).First().HorizontalOffset>0,
            "December displaced its pinned category.");
        Press(annualGrid,Key.F2,Keyboard.PreviewKeyDownEvent);Press(annualGrid,Key.Delete,Keyboard.PreviewKeyDownEvent);
        Check(openEntry==null&&!CanEditAnnual&&!moveBudgetTarget.CanExecute(null,this),"A subtotal allowed editing.");
        Press(annualGrid,Key.Space,Keyboard.PreviewKeyDownEvent);
        Check(SelectedLine==home&&annualIndex==11&&FocusManager.GetFocusedElement(this) is DataGridCell&&
            !annualGrid.Items.Cast<AnnualLine>().Any(r=>r.Parent==home),"Collapse lost group/column/focus or left children.");
        AnnualShot(folder,"102-home-collapsed",96,910);
        Press(annualGrid,Key.Add,Keyboard.PreviewKeyDownEvent);
        Check(SelectedLine==home&&annualIndex==11&&FocusManager.GetFocusedElement(this) is DataGridCell&&
            annualGrid.Items.Cast<AnnualLine>().Count(r=>r.Parent==home)==3,"Expansion failed.");
        for(int i=0;i<2;i++){
            var caption=annualGrid.Columns[0].GetCellContent(home);
            var toggle=VisualControls<ToggleButton>(caption).Single();
            toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,toggle));
            Check(SelectedLine==home&&home.Caption.Expanded==(i==1),"Caption disclosure did not target Home.");
        }
        Check(digest.SequenceEqual(Digest()),"Group navigation wrote to the file.");
        SelectMonthCell(AnnualRow(HomeBill),10);MoveInsurance(true);Click(openEntry,"Move target");CheckHome(10000,19000);
        AnnualShot(folder,"103-home-move",96,1330);
        var output=Directory.CreateDirectory(Path.Combine(folder,"walkthrough"));
        File.Copy(Core.Db,Path.Combine(output.FullName,"Fictional-home-move.sqlite"),true);
        AnnualContext("Target history and undo...");Click(openEntry,"Review undo...");Click(openEntry,"Undo edit");
        CheckHome(14500,14500);File.Copy(Core.Db,Path.Combine(output.FullName,"Fictional-home-undo.sqlite"),true);
        digest=Digest();SelectMonthCell(HomeSubtotal(),10);AnnualContext("View postings");
        var grid=Controls<DataGrid>(inspectorHost).Single(d=>d.Name=="BudgetPostingRows");
        var row=grid.Items.Cast<BudgetPosting>().Single();
        Check(row.Id==posting&&row.Amount==-19.50m,"Group posting evidence changed.");
        grid.SelectedItem=row;Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(tabs.SelectedIndex==1&&((Row)register.SelectedItem).Id==posting,"Wrong posting from Home.");
        var content=(FrameworkElement)Content;
        // Drain the normal WPF bring-into-view request before checking the
        // realised row. A selected object alone does not prove visibility.
        content.Measure(new Size(1110,670));content.Arrange(new Rect(0,0,1110,670));content.UpdateLayout();
        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        RenderElement(content,Path.Combine(folder,"104-home-register.png"),1110,670,120);
        var selected=register.ItemContainerGenerator.ContainerFromItem(register.SelectedItem) as DataGridRow;
        var top=selected==null?-1:selected.TranslatePoint(new Point(),register).Y;
        var viewer=VisualControls<ScrollViewer>(register).First();
        Check(selected!=null&&top>=0&&top+selected.ActualHeight<=register.ActualHeight+1,
            "Drill-down left the posting outside the viewport at "+top+" offset "+viewer.VerticalOffset+
            " height "+viewer.ViewportHeight+" scroll "+viewer.CanContentScroll+" units "+VirtualizingPanel.GetScrollUnit(register)+
            " index "+register.SelectedIndex+" length "+register.Items.Count);
        AssertLedgerThumb(register,Orientation.Vertical);
        Check(register.EnableRowVirtualization&&annualGrid.EnableRowVirtualization&&
            VisualControls<DataGridRow>(register).Count()<register.Items.Count,"Register rows no longer virtualized.");
        Press(registerAdd,Key.Enter,Keyboard.KeyDownEvent);
        var draft=inlineDraft;draft.Date.Text="2027-11-15";draft.Payee.Text="Fictional draft";
        draft.Payment.Text="7.25";draft.Category.Text="Home / Fees";draft.Memo.Text="Test only";
        RenderElement(content,Path.Combine(folder,"105-home-inline.png"),1110,670,144);
        AssertAligned(draft);Press(draft.Payee,Key.Escape,Keyboard.PreviewKeyDownEvent);
        Check(inlineDraft==null&&((Row)register.SelectedItem).Id==posting&&digest.SequenceEqual(Digest()),
            "Register draft cancel changed selection or file.");
        InvokeMenu(this,"Categorise postings...");
        ((ComboBox)smokeCategoryEditor.FieldControl("Category")).Text="Home / Fees";
        Click(smokeCategoryEditor,"_Apply");
        var changed=register.Items.Cast<Row>().Single(r=>r.Id==posting);
        Check(changed.Category=="Home / Fees"&&changed.Payment==19.50m&&Selected.Balance==187050,
            "Register category edit changed the wrong posting or cash balance.");
        InvokeMenu(this,"_Annual budget");
        CheckHome(14500,14500);
        Check(AnnualRow("Home / Fees").Cells[10].PostingIds.Single()==posting&&
            AnnualRow("Home / Power").Cells[10].PostingIds.Length==0,
            "Annual did not follow the posting's new category.");
    }
 }
}
