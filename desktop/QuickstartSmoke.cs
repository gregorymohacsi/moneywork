using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    // Run against the actual portable folder, including its example statement.
    internal static void ExerciseQuickstart(string folder){
        Appearance.Apply("Classic",true);
        var path=Path.Combine(Path.GetTempPath(),"Moneywork-Quickstart-"+Guid.NewGuid().ToString("N")+".sqlite");
        string samplePath=null;
        MainWindow demoWindow=null,blank=null,reopened=null;
        try{
            var welcome=App.Welcome(w=>demoWindow=w);
            RenderElement((FrameworkElement)welcome.Content,Path.Combine(folder,"welcome.png"),430,268);
            InvokeSample(welcome);
            samplePath=Core.Db;
            Check(demoWindow.demo && demoWindow.Selected.Name=="Sample everyday" &&
                demoWindow.Selected.Balance==288448,"Unexpected opening demo account.");
            demoWindow.tabs.SelectedIndex=4;
            Check(demoWindow.overviewValues["low"].Contains("$2,697.48"),"Demo forecast does not match the guide.");
            Check(demoWindow.homeBillCheck!=null&&Core.Num(demoWindow.homeBillCheck["cash_after_bills"])==269748&&
                Equals(demoWindow.homeBillCheck["next_payday"],"2027-02-19"),"Demo checklist must use the next scheduled pay.");
            RenderElement((FrameworkElement)demoWindow.Content,Path.Combine(folder,"home.png"),1366,768);
            demoWindow.Close();demoWindow=null;

            blank=App.OpenFixtureThroughWelcome(path,true);
            Check(blank.accounts.Count==0,"The new file should start empty.");
            var setup=blank.SetupWindow();
            Field(setup,"AccountName").Text="Practice";
            Field(setup,"OpeningDate").Text="2027-01-01";
            Field(setup,"OpeningBalance").Text="500.00";
            Click(setup,"_Next >");
            Field(setup,"StatementPath").Text=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Example statement.csv");
            Click(setup,"_Next >");
            var grid=Controls<DataGrid>(setup).Single();
            Check(grid.Items.Cast<ImportRow>().Count(row=>row.Include)==5,"Check the bundled CSV.");
            Field(setup,"ExpectedClosing").Text="1600.00";
            Click(setup,"_Finish");
            Check(blank.accounts.Count==1,"Account setup did not finish.");
            blank.Close();blank=null;
            reopened=App.OpenFixtureThroughWelcome(path,false);
            Check(reopened.Selected.Name=="Practice" && reopened.Selected.Balance==160000 &&
                reopened.register.Items.Cast<Row>().Count(row=>row.Id!=0)==5,"Practice entries were not saved.");
        }finally{
            if(demoWindow!=null)demoWindow.Close();
            if(blank!=null)blank.Close();
            if(reopened!=null)reopened.Close();
            Core.Db=null;
            if(samplePath!=null)File.Delete(samplePath);
            File.Delete(path);
        }
    }
 }
}
