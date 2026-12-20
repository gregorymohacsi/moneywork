using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    internal static void ExerciseCsvMapping(string folder){
        Appearance.Apply("Classic",true);
        string file=Path.Combine(folder,"Fictional ledger.sqlite");
        string statement=Path.Combine(folder,"Example account.csv");
        string data="Sample export\r\nBooked on;Narrative;Column A;Column B;Note;Record;Currency\r\n"+
            "24.03.2027;Station Café;12,50;;Breakfast;bank-22;EUR\r\n"+
            "25.03.2027;Harbour Studio;;1.050,00;First week;bank-23;EUR\r\n"+
            "26.03.2027;\"Baker; West\";22,75;;Lunch;bank-24;EUR\r\n";
        File.WriteAllText(statement,data,Encoding.GetEncoding(1252));
        string pref=null;MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(file,true,"EUR",new FileFormats{dates="dmy",numbers="dot",week="mon"});
            var setup=w.SetupWindow();
            Field(setup,"AccountName").Text="Practice";Field(setup,"OpeningDate").Text="01/01/2027";Field(setup,"OpeningBalance").Text="100.00";
            Click(setup,"_Next >");
            var example=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Example split columns.csv");
            Field(setup,"StatementPath").Text=example;
            var before=Digest();
            w.csvExercise=dialog=>Click(dialog,"Cancel");
            Click(setup,"_Next >");
            Check(before.SequenceEqual(Digest())&&w.accounts.Count==0,"Cancelling the mapper changed the ledger.");
            w.csvExercise=null;
            Click(setup,"_Next >");Field(setup,"ExpectedClosing").Text="1200.00";Click(setup,"_Finish");
            Check(w.accounts.Count==1&&w.Selected.Balance==120000,"Setup did not use the shared mapper.");
            before=Digest();
            w.csvExercise=dialog=>{
                var map=(CsvWindow)dialog;
                Check(!map.Ready&&Field(dialog,"CsvSkip").Text=="1","Incomplete mapping should pause.");
                Combo(dialog,"Csv_date").SelectedIndex=1;
                Combo(dialog,"CsvMode").SelectedIndex=1;
                Combo(dialog,"Csv_debit").SelectedIndex=3;
                Combo(dialog,"Csv_credit").SelectedIndex=3;
                Combo(dialog,"Csv_id").SelectedIndex=6;
                Combo(dialog,"CsvNumbers").SelectedIndex=1;
                map.RefreshNow();
                Check(!map.Ready&&map.Problem.Contains("different"),"Overlapping indices were accepted.");
                Combo(dialog,"Csv_credit").SelectedIndex=4;map.RefreshNow();
                Check(map.Ready,"Mapped CSV rejected. "+map.Problem);
                Check(Controls<DataGrid>(dialog).Single().Items.Count==3,"Missing CSV samples.");
                var remember=Controls<CheckBox>(dialog).Single(x=>x.Name=="CsvRemember");
                remember.IsChecked=true;
                RenderElement((FrameworkElement)dialog.Content,Path.Combine(folder,"mapper.png"),978,626);
                var grid=Controls<DataGrid>(dialog).Single();
                Check(grid.Columns[1].ActualWidth>=156&&grid.Columns[2].ActualWidth>=104,"Collapsed preview columns.");
                Click(dialog,"_Review statement");
            };
            var key=Core.Dict(AccountAction(0,"inspect_csv","text",data)["columns"])["key"];
            pref=PreferenceFile("csv-v1-"+key);
            var review=w.PreviewFixtureFile(statement);
            Check(review!=null&&before.SequenceEqual(Digest()),"Preview changed the ledger.");
            string saved=File.ReadAllText(pref);
            Check(!saved.Contains("Studio")&&!saved.Contains("Record")&&!saved.Contains("bank-"),"Layout stored private values.");
            var rows=Controls<DataGrid>(review).Single().Items.Cast<ImportRow>().ToList();
            Check(rows.Count==3&&rows[0].Payee=="Station Café"&&rows[0].Amount==-12.50m&&rows[1].Amount==1050m,"Incorrect preview values.");
            Click(review,"Import selected");
            Check(w.Selected.Balance==221475,"Wrong posted balance.");
            before=Digest();
            w.csvExercise=dialog=>{
                var map=(CsvWindow)dialog;
                Check(map.Ready&&Combo(dialog,"Csv_debit").SelectedIndex==3,"Saved mapping not restored.");
                var remember=Controls<CheckBox>(dialog).Single(x=>x.Name=="CsvRemember");
                Check(remember.IsChecked==true,"Layout is not remembered.");
                remember.IsChecked=false;Click(dialog,"_Review statement");
            };
            var repeat=w.PreviewFixtureFile(statement);
            Check(Controls<DataGrid>(repeat).Single().Items.Cast<ImportRow>().All(r=>!r.Include&&r.Status=="duplicate"),"Duplicate IDs eligible for repost.");
            Click(repeat,"Cancel");
            Check(!File.Exists(pref)&&before.SequenceEqual(Digest()),"Repeat changed ledger or retained settings.");
        }finally{
            if(w!=null)w.Close();
            Core.Db=null;Core.UseUnit("NZD");
            if(pref!=null&&File.Exists(pref))File.Delete(pref);
        }
    }
 }
}
