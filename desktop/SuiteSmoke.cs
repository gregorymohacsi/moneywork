using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace Moneywork {
 partial class MainWindow {
    internal void ExerciseSuite(string folder){
        if(!App.Smoke)throw new InvalidOperationException();
        var hash=Digest();Appearance.Apply("Classic",true);
        Action<string> render=title=>{
            var root=(FrameworkElement)Content;
            root.Measure(new Size(1440,845));root.Arrange(new Rect(0,0,1440,845));root.UpdateLayout();
            Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            RenderElement(root,Path.Combine(folder,title+".png"),1440,845,96);
        };
        tabs.SelectedIndex=4;render("Home");
        var menuRow=Controls<DockPanel>(this).Single(p=>p.Name=="MenuBar");
        Check(menuRow.Children.OfType<Menu>().Count()==1&&menuRow.ActualHeight<=32&&
            Controls<Button>(menuRow).Where(b=>b.Parent is StackPanel).Count(b=>b.BorderThickness==new Thickness(0)&&b.ToolTip!=null)==6,
            "Keep the menu and unboxed shortcuts on a single line");
        Check(Controls<TextBlock>(home).Any(t=>t.Text=="+$497.44")&&Controls<TextBlock>(home).Any(t=>t.Text=="Low $2,593.17"),"Home totals");
        OpenStatement();render("Statement");
        var report=ReadStatement(2027,BudgetDate(asOf.Text));
        var net=report.Lines.Single(l=>l.IsSummary&&l.Category=="Surplus");
        Check(report.Number(net,1,0)==49744&&report.Number(net,2,0)==null,"Statement cutoff or net");
        var grid=Controls<DataGrid>(analysisHost).Single(g=>g.Name=="StatementYear");
        grid.CurrentCell=new DataGridCellInfo(grid.Items.Cast<AnnualLine>().Single(l=>l.Category=="Surplus"&&l.IsSummary),grid.Columns[3]);
        Check(Controls<DataGrid>(analysisHost).Single(g=>g.Name=="StatementEntries").Items.Cast<BudgetPosting>().Sum(p=>p.Amount)==497.44m,"Statement postings");
        render("Transactions");
        WriteStatement(report,Path.Combine(folder,"Statement.xlsx"));
        var terms=new MortgageTerms{Rate=6,Payment=110};
        var loan=EstimateLoan(1200m,terms,0);var faster=EstimateLoan(1200m,terms,100);
        Check(loan.FirstInterest==6m&&loan.FirstPrincipal==104m&&faster.Months<loan.Months&&faster.Interest<loan.Interest&&
            EstimateLoan(24000m,terms,0)==null&&EstimateLoan(300m,new MortgageTerms{Payment=100},0).Months==3,"Loan calculation");
        var balances=new long[]{100,40,40,80};
        Check(PreviewCloses(balances,1,3,-60).SequenceEqual(new long[]{100,100,100,80})&&
            PreviewCloses(balances,1,0,-60).SequenceEqual(new long[]{40,40,40,80})&&balances[1]==40,"Move preview changed wrong days");
        OpenMovements();render("Changes");
        OpenMonthReview();render("Review");
        Check(Controls<CheckBox>(analysisHost).Count()==6,"Review checklist");
        var search=SearchItems().ToList();
        search.First(h=>h.Display.EndsWith("Financial statement")).Open();
        Check(reportTitle.Text=="Financial statement","Search missed report");
        ToggleFullScreen();Check(WindowStyle==WindowStyle.None,"Full screen");ToggleFullScreen();
        Check(WindowStyle!=WindowStyle.None,"Full screen restore");
        search.First(h=>h.Display.StartsWith("2027-")).Open();
        Check(tabs.SelectedIndex==1&&register.SelectedItem is Row,"Search missed posting");
        BudgetCalendarOpen();dayMode.SelectedIndex=1;dayMode.SelectedIndex=2;dayMode.SelectedIndex=0;
        Check(hash.SequenceEqual(Digest()),"Report changed the money file");
        OpenAccount(accounts.First());ResetRegisterFilters();showInspector=true;SizeInspector(1000);
        var existing=register.Items.Cast<Row>().First(r=>r.CanCategorise);
        register.SelectedItem=existing;
        var category=Controls<ComboBox>(registerInspector).Single(c=>c.Name=="InspectorCategory");
        category.Text="Fictional / Test category";
        Controls<Button>(registerInspector).Single(b=>Equals(b.Content,"Save category")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var result=register.Items.Cast<Row>().Single(r=>r.Id==existing.Id);
        Check(result.Category=="Fictional / Test category"&&result.Balance==existing.Balance&&result.Date==existing.Date&&
            result.Deposit==existing.Deposit&&result.Payment==existing.Payment&&result.Cleared==existing.Cleared,"Inspector category changed the posting");
    }
 }
}
