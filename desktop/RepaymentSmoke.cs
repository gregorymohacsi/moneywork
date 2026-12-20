using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    internal static void ExerciseComponents(string folder){
        string old=Core.Db;
        var path=Path.Combine(Path.GetTempPath(),"Moneywork-Repayment-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;
        try{
            Core.Db=path;
            Core.Call(Core.Req("new_account","name","Everyday","kind","Everyday","date","2025-12-31","amount","2000.00"));
            Core.Call(Core.Req("new_account","name","Loan","kind","Loan","date","2025-12-31","amount","-5000.00"));
            w=new MainWindow(false);
            var credits=StatementHeader+"2026-01-12,common,Lender principal,100.00";
            var payments=StatementHeader+"2026-01-10,common,Principal debit,-100.00\n2026-01-11,interest,Interest debit,-48.22";
            w.ChooseFixtureAccount("Loan");w.ImportFiction(credits);
            w.ChooseFixtureAccount("Everyday");w.ImportFiction(payments);
            w.register.SelectedItem=w.FixturePosting("Principal debit");
            var form=w.LoanWindow();Combo(form,"InterestSource").SelectedIndex=1;
            Check(Field(form,"Principal").Text=="100.00"&&Field(form,"Interest").Text=="48.22","Component selection lost the source cents.");
            Click(form,"Find credits");Controls<DataGrid>(form).Single().SelectedIndex=0;
            RenderElement((FrameworkElement)form.Content,Path.Combine(folder,"component-match.png"),772,362,120);
            Click(form,"_Confirm allocation");w.Close();w=new MainWindow(false);
            w.ChooseFixtureAccount("Everyday");w.register.SelectedItem=w.FixturePosting("Principal debit");
            Check(w.Selected.Balance==185178&&w.accounts[1].Balance==-490000,"Cash or lender register disagrees after reopen.");
            var linked=w.LoanWindow();
            RenderElement((FrameworkElement)linked.Content,Path.Combine(folder,"components.png"),772,362,120);
            Check(Controls<TextBlock>(linked).Any(b=>b.Text.Contains("Separate interest")&&b.Text.Contains("2026-01-11")),"Interest date missing.");
            Click(linked,"Open interest");Check(((Row)w.register.SelectedItem).Payee=="Interest debit","Wrong linked posting.");
            foreach(var key in new[]{"Everyday","Loan"}){
                w.ChooseFixtureAccount(key);var preview=w.PreviewWindow("Overlap.csv","csv",key=="Loan"?credits:payments,"auto");
                Check(Controls<DataGrid>(preview).Single().Items.Cast<ImportRow>().All(x=>!x.Include&&x.Status=="duplicate"),"Repeat offered a new payment.");
                preview.Close();
            }
            w.ChooseFixtureAccount("Everyday");w.budgetMonth.Text="2026-01";w.asOf.Text="2026-01-31";w.tabs.SelectedIndex=0;w.RefreshBudget();
            Check(w.categoryRows.Sum(r=>r.Actual)==48.22m,"Reopened budget counted principal as spending.");
            var before=Digest();w.OpenYearReview();var report=w.smokeYear;
            Combo(report,"ReviewYear").Text="2026";Field(report,"ReviewCut").Text="2026-01-31";Click(report,"_Show");
            Click(report,"Coverage & cash bridge");var sheet=w.smokeCoverage;
            RenderElement((FrameworkElement)sheet.Content,Path.Combine(folder,"coverage.png"),1020,534,120);
            var text=String.Join(" ",Controls<TextBlock>(sheet).Select(b=>b.Text));
            Check(text.Contains("$100.00")&&text.Contains("$48.22")&&text.Contains("-$148.22")&&text.Contains("Net worth change    -$48.22")&&text.Contains("no positive income"),"Year bridge did not reconcile. "+text);
            sheet.Close();report.Close();
            Check(before.SequenceEqual(Digest()),"Review changed the file.");
        }finally{if(w!=null)w.Close();Core.Db=old;File.Delete(path);}
    }
 }
}
