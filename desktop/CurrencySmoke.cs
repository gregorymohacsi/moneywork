using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    internal static void ExerciseCurrency(string folder){
        Appearance.Apply("Classic",true);
        string[] codes={"NZD","AUD","CAD","EUR","GBP","USD"};
        foreach(string expected in codes){
            string path=Path.Combine(Path.GetTempPath(),"Moneywork-Unit-"+Guid.NewGuid().ToString("N")+".sqlite");
            string chosen=null;FileFormats formats=null;
            MainWindow window=null;
            try {
                var choose=App.CurrencyWindow((code,f)=>{chosen=code;formats=f;});
                var picker=Controls<ComboBox>(choose).Single(box=>box.Name=="FileCurrency");
                picker.SelectedIndex=Array.IndexOf(codes,expected);
                bool comma=expected=="EUR";
                var datePicker=Controls<ComboBox>(choose).Single(box=>box.Name=="FileDates");
                datePicker.SelectedIndex=expected=="USD"?2:expected=="CAD"?0:1;
                Controls<ComboBox>(choose).Single(box=>box.Name=="FileNumbers").SelectedIndex=comma?1:0;
                Controls<ComboBox>(choose).Single(box=>box.Name=="FileWeek").SelectedIndex=expected=="USD"?1:0;
                if(comma)RenderElement((FrameworkElement)choose.Content,Path.Combine(folder,"picker.png"),494,369);
                Click(choose,"_Continue");
                Check(chosen==expected,"Currency selection did not stick.");
                window=App.OpenFixtureThroughWelcome(path,true,chosen,formats);
                Check(Core.Unit==expected&&window.fileStatus.Content.ToString().Contains(expected),"Wrong file currency.");
                var wizard=window.SetupWindow();
                Field(wizard,"AccountName").Text="Practice "+expected;
                Field(wizard,"OpeningDate").Text=Core.DateText("2027-01-01");
                Field(wizard,"OpeningBalance").Text=Core.LocalAmount("500.00");
                Check(Controls<TextBlock>(wizard).Any(t=>t.Text=="Account details   ·   "+expected),"Wizard lost the file currency.");
                if(expected=="EUR")RenderElement((FrameworkElement)wizard.Content,Path.Combine(folder,"account.png"),530,273);
                Click(wizard,"_Next >");
                Field(wizard,"StatementPath").Text=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Example statement.csv");
                Click(wizard,"_Next >");
                Field(wizard,"ExpectedClosing").Text=Core.LocalAmount("1600.00");
                Click(wizard,"_Finish");
                Check(window.accounts.Count==1,"Practice CSV failed to import for "+expected);
                window.Close();window=null;
                Core.UseUnit("NZD");
                window=App.OpenFixtureThroughWelcome(path,false);
                string symbol=expected=="EUR"?"€":expected=="GBP"?"£":"$";
                Check(Core.Unit==expected&&window.Selected.DisplayBalance==symbol+(comma?"1.600,00":"1,600.00"),"Wrong display after reopening "+expected);
                Check(Core.WorkdayOptions.Length==(expected=="NZD"?3:1),"Wrong holiday options.");
                decimal parsed;
                Check(Core.Formats.Key==formats.Key&&Core.WeekIndex(new DateTime(2027,1,3))==(expected=="USD"?0:6),"Regional settings did not persist.");
                Check(BudgetAmount(window.Selected.DisplayBalance,out parsed)&&parsed==1600m&&
                    BudgetAmount("12,34",out parsed)==comma&&(!comma||parsed==12.34m),"Invalid number format.");
                var dateBox=new DateInput{Text="2027-03-24"};
                Check(((TextBox)dateBox).Text==(expected=="USD"?"03/24/2027":expected=="CAD"?"2027-03-24":"24/03/2027")&&InputDate(dateBox)=="2027-03-24","Date did not round trip.");
                var change=App.CurrencyWindow((code,f)=>formats=f,true);
                Check(!Controls<ComboBox>(change).Single(box=>box.Name=="FileCurrency").IsEnabled,"Currency editable after creation.");
                Click(change,"_Save");
                Check(formats.Key==Core.Formats.Key,"Settings changed unexpectedly.");
                window.OpenAccount(window.Selected);
                RenderElement((FrameworkElement)window.Content,Path.Combine(folder,expected+".png"),1280,720);
                if(expected=="GBP"||expected=="EUR"){
                    Check(VisualControls<TextBlock>(window.register).Any(t=>t.Text.Contains(symbol+Core.LocalAmount("64.25"))),"Grid did not use "+expected);
                    Check(VisualControls<TextBlock>(window.register).Any(t=>t.Text=="05/01/2027"),"Grid date format wrong.");
                    window.tabs.SelectedIndex=5;
                    RenderElement((FrameworkElement)window.Content,Path.Combine(folder,expected+"-investing.png"),1280,720);
                }
                if(comma){
                    FileFormats revised=null;
                    var settings=App.CurrencyWindow((code,f)=>revised=f,true);
                    Controls<ComboBox>(settings).Single(box=>box.Name=="FileDates").SelectedIndex=2;
                    Controls<ComboBox>(settings).Single(box=>box.Name=="FileNumbers").SelectedIndex=0;
                    Controls<ComboBox>(settings).Single(box=>box.Name=="FileWeek").SelectedIndex=1;
                    Click(settings,"_Save");
                    Core.Call(Core.Req("save_regional_settings","formats",revised));
                    window.Close();window=null;
                    window=App.OpenFixtureThroughWelcome(path,false);
                    Check(Core.Unit=="EUR"&&Core.Formats.Key=="mdy:dot:sun"&&
                        window.Selected.DisplayBalance=="€1,600.00"&&window.Selected.Balance==160000,
                        "Changing regional settings changed the ledger.");
                }
            }finally{
                if(window!=null)window.Close();
                Core.Db=null;Core.UseUnit("NZD");File.Delete(path);
            }
        }
    }
 }
}
