using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    const string SampleBroker="Fictional Summit Funds",SampleSaver="Fictional Leaf Savings",SampleBank="Fictional Bridge Bank";
    internal static void ExerciseAccountValues(string folder){
        string old=Core.Db,path=Path.Combine(Path.GetTempPath(),"Moneywork-Values-"+Guid.NewGuid().ToString("N")+".sqlite");
        string mode=Appearance.Mode;bool teal=Appearance.Teal;MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(path,true);
            w.FixtureAccount(SampleBank,"Everyday","3000");
            w.FixtureAccount(SampleBroker,"Investment","0");
            w.FixtureAccount(SampleSaver,"Savings","500");
            w.FixtureAccount("Separate Wallet","Cash","50");
            w.ChooseFixtureAccount(SampleBank);
            w.ValueTransfer(SampleBroker,13,"500");
            w.ValueTransfer(SampleSaver,14,"200");
            w.CalendarBill(IsoDay(19),"Sample power bill","-90","Utilities");
            w.FixtureBudget(IsoDay(15));w.RememberBudget();
            w.ValuesJourney(folder);
            var after=Digest();w.Close();w=App.OpenFixtureThroughWelcome(path,false);
            w.FixtureReport(IsoDay(15));
            Check(w.PositionRow(SampleBroker).Worth==537.65m&&w.PositionRow(SampleSaver).Worth==702.03m&&
                w.reportTotals.Text.Contains("Net worth $3,589.68"),"Valuation changed on reopen.");
            w.worthGrid.SelectedItem=w.PositionRow(SampleBroker);Press(w.worthGrid,Key.Enter,Keyboard.PreviewKeyDownEvent);
            Check(Controls<DataGrid>(w.valueWindow).Single().Items.Count==3,"Missing revision on reopen.");
            Click(w.valueWindow,"_Close");Check(after.SequenceEqual(Digest()),"Viewing history changed the file.");
            File.Copy(path,Path.Combine(Directory.CreateDirectory(Path.Combine(folder,"walkthrough")).FullName,"Fictional-values.sqlite"),true);
            w.CheckInvestmentRegister(folder);
            w.tabs.SelectedIndex=5;
            Combo(w,"InvestmentPicker").SelectedItem=w.accounts.Single(a=>a.Name==SampleBroker);
            Check(Controls<TextBlock>(w.holdings).Single(t=>t.Name=="InvestmentWorth").Text=="$537.65"&&
                Controls<TrendLine>(w.holdings).Count()==1,"Selecting a portfolio lost the corrected value or dated series.");
            RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"investing-multiple.png"),1270,790);
            Click(w,"All records");
            Check(((Account)Combo(w.valueWindow,"ValueAccount").SelectedItem).Name==SampleBroker,"Wrong portfolio history.");
            Click(w.valueWindow,"_Close");
        }finally{
            Appearance.Apply(mode,teal);if(w!=null)w.Close();
            Core.Db=old;File.Delete(path);
        }
    }
    void CheckInvestmentRegister(string folder){
        FixtureAccount("Sample investments","Investment","0");
        FixtureBudget(IsoDay(15));
        ChooseFixtureAccount("Sample investments");
        Check(investmentBar.Visibility==Visibility.Visible&&investmentLabel.Text.Contains("No valuation"),"Missing value shown as zero.");
        SearchClick(investmentBar.Children.OfType<Button>().Single());
        Check(((Account)Combo(valueWindow,"ValueAccount").SelectedItem)==Selected,"Wrong investment history opened.");
        Click(ValueForm(IsoDay(15),"321.45","0","Estimate excluding wallet"),"_Save value");
        Click(valueWindow,"_Close");
        Check(Selected.DisplayBalance=="$321.45"&&investmentLabel.Text.Contains("$321.45 in net worth")&&
            investmentLabel.Text.Contains(IsoDay(15))&&investmentLabel.Text.Contains("Estimate excluding wallet")&&
            postedLabel.Text.Contains("$0.00")&&register.Items.Count==1,"Investment value obscured or turned into a posting.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"investment-register.png"),1180,600);
        ChooseFixtureAccount(SampleBank);
        Check(investmentBar.Visibility==Visibility.Collapsed,"Investment caption leaked into a bank register.");
    }
    void ValueTransfer(string destination,int day,string amount){
        InvokeMenu(this,"_Transfer...");
        Combo(openEntry,"Destination").SelectedItem=accounts.Single(a=>a.Name==destination);
        Field(openEntry,"EntryDate").Text=IsoDay(day);Field(openEntry,"EntryAmount").Text=amount;
        Click(openEntry,"Save transfer");
        Check(openEntry==null&&Selected.Name==SampleBank,"Transfer form failed.");
    }
    EntryForm ValueForm(string day,string amount,string wallet,string source){
        Click(valueWindow,"_Record value...");
        var f=valueEntry;
        Field(f,"ValueDate").Text=day;Field(f,"ValueSource").Text=source;Field(f,"ValueTotal").Text=amount;
        if(wallet!=null)Field(f,"ValueWallet").Text=wallet;
        else Check(!Controls<TextBox>(f).Any(t=>t.Name=="ValueWallet"),"Savings requested wallet.");
        Press(Controls<Button>(f).Single(b=>b.IsDefault),Key.Enter,Keyboard.KeyDownEvent);
        return f;
    }
    void ValuesJourney(string folder){
        var proof=new Dictionary<string,object>();var json=new JavaScriptSerializer();
        BudgetCalendarOpen();string forecast=json.Serialize(baseDays);
        Check(DailyClose(baseDays,IsoDay(19))==221000,"Unexpected cash before observations.");
        FixtureReport(IsoDay(15));
        Check(!PositionRow(SampleBroker).Worth.HasValue&&reportTotals.Text.Contains("unavailable"),"Missing portfolio became zero.");
        var before=Digest();
        worthGrid.SelectedItem=PositionRow(SampleBroker);
        InvokeMenu(this,"Account _values...");
        var history=Controls<DataGrid>(valueWindow).Single();
        var picker=Combo(valueWindow,"ValueAccount");
        Check(((Account)picker.SelectedItem).Name==SampleBroker&&picker.Items.Count==2,"Wrong account in value history.");
        proof["missing"]=history.Tag;
        var draft=ValueForm(IsoDay(13),"550","551","Sample statement");
        var save=Controls<Button>(draft).Single(b=>Equals(b.Content,"_Save value"));
        Check(!save.IsEnabled,"Wallet above total accepted.");
        Field(draft,"ValueWallet").Text="50";Click(draft,"_Preview");
        Check(save.IsEnabled,"Preview did not enable Save.");
        Field(draft,"ValueTotal").Text="550.01";Check(!save.IsEnabled,"Changed input kept old approval.");
        Click(draft,"Cancel");
        Check(valueEntry==null&&before.SequenceEqual(Digest()),"Preview or cancel changed file.");
        Click(ValueForm(IsoDay(13),"550.00","50.00","Sample statement"),"_Save value");
        Check(valueEntry==null&&history.Items.Count==1&&PositionRow(SampleBroker).Worth==500m,"Initial value was added to register.");
        Click(ValueForm(IsoDay(15),"587.60","50.00","Sample statement"),"_Save value");
        var corrected=ValueForm(IsoDay(15),"587.65","50.00","Corrected statement");
        var review=Controls<TextBlock>(corrected).Single(t=>t.Name=="ValueReview");
        Check(review.Text.Contains("$537.65")&&review.Text.Contains("replaces $537.60")&&review.Text.Contains("stays $500.00"),"Correction was not disclosed.");
        proof["correction"]=review.Tag;
        CaptureEntry(corrected,Path.Combine(folder,"values-review.png"));
        Click(corrected,"_Save value");
        Check(history.Items.Count==3&&history.Items.Cast<ValueLine>().Count(r=>r.Status=="Replaced")==1,"Revision history lost.");
        proof["portfolio"]=history.Tag;
        var content=(FrameworkElement)valueWindow.Content;
        foreach(var theme in new[]{"Classic","Dark","Light"}){
            Appearance.Apply(theme,false);
            foreach(int dpi in new[]{96,120,144}){
                RenderElement(content,Path.Combine(folder,"values-"+theme+"-"+dpi+".png"),dpi==144?636:715,385,dpi);
                Check(history.Columns.All(c=>c.ActualWidth>=105)&&history.Columns.Sum(c=>c.ActualWidth)<=history.ActualWidth&&
                    history.ActualHeight>=3*DesktopType.Row+24,"History clipped.");
            }
        }
        picker.SelectedItem=accounts.Single(a=>a.Name==SampleSaver);
        Check(history.Items.Count==0,"Portfolio history leaked into Savings.");
        Click(ValueForm(IsoDay(15),"702.03",null,"Sample bank statement"),"_Save value");
        proof["savings"]=history.Tag;
        RenderElement(content,Path.Combine(folder,"values-savings.png"),715,365,120);
        Click(valueWindow,"_Close");
        var readonlyHash=Digest();
        Check(PositionRow(SampleSaver).Balance==700m&&PositionRow(SampleSaver).Worth==702.03m&&PositionRow(SampleBroker).Balance==500m&&
            PositionRow(SampleBroker).Worth==537.65m&&reportTotals.Text.Contains("Net worth $3,589.68")&&
            reportTotals.Text.Contains("Income $0.00")&&reportTotals.Text.Contains("Spending $0.00"),"Posted or valued amounts wrong.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"values-household.png"),1010,535,120);
        FixtureReport(IsoDay(14));Check(reportTotals.Text.Contains("Net worth $3,550.00"),"A later value leaked into the past.");
        FixtureReport("2027-03-01");
        Check(reportTotals.Text.Contains("stale value")&&PositionRow(SampleBroker).Worth==537.65m,"Stale evidence missing.");
        worthGrid.SelectedItem=PositionRow(SampleBroker);Press(worthGrid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        proof["stale"]=Controls<DataGrid>(valueWindow).Single().Tag;
        RenderElement((FrameworkElement)valueWindow.Content,Path.Combine(folder,"values-stale.png"),715,385,120);
        Click(valueWindow,"_Close");
        OpenWorthHistory();
        ApplyWorth(new WorthSettings{From="2027-01-01",Through="2027-03-01",Interval="Weekly",View="Line"});
        Check(worthPoints.Any(p=>p.Date=="2027-01-10"&&p.Net==null)&&
              worthPoints.Any(p=>p.Date=="2027-01-17"&&p.Net==3589.68m&&p.Change==null)&&
              worthSelected.Net==3589.68m&&worthSelected.Status.Contains("Stale"),"Historical values leaked across dates or lost stale evidence.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"values-history.png"),1080,710,96);
        InvokeMenu(this,"_Overview");
        Check(overviewValues["accounts"].Contains("$3,050.00 posted cash")&&overviewValues["accounts"].Contains("$3,589.68"),"Portfolio counted as cash.");
        BudgetCalendarOpen();
        Check(json.Serialize(baseDays)==forecast&&readonlyHash.SequenceEqual(Digest()),"Valuing assets changed cash forecast or browsing changed file.");
        File.WriteAllText(Path.Combine(folder,"values-native.json"),json.Serialize(proof));
    }
 }
}
