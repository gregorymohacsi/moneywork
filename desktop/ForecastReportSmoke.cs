using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    static void ForecastButton(Button b){
        Check(b.IsEnabled,"A forecast command was disabled: "+b.Content);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static long ForecastFixtureBill(string name,int day,string amount,bool monthly=false,long edit=0){
        var data=Core.Dict(Core.Call(Core.Req("save_bill","id",1,"source",monthly?"recurring":"once",
            "bill_id",edit,"name",name,"start",IsoDay(day),"amount",amount,"category","Other",
            "frequency",monthly?"monthly":"once")));
        return Core.Num(data["id"]);
    }
    static long ForecastFixturePosting(string name,int day,string amount){
        return Core.Num(Core.Dict(Core.Call(Core.Req("add_entry","id",1,"date",IsoDay(day),
            "payee",name,"amount",amount,"category","Other")))["id"]);
    }
    static void ForecastLink(long bill,long entry,int due,string name,long cents,bool monthly=false){
        Core.Call(Core.Req("match_bill","id",1,"source",monthly?"recurring":"once","bill_id",bill,
            "entry_id",entry,"name",name,"date",IsoDay(due),"cents",cents));
    }
    void ForecastPreview(int scenario,string cutoff="2027-01-17",string through="2027-01-22"){
        ForecastButton(saveForecast);
        Check(FocusManager.GetFocusedElement(openEntry)==Field(openEntry,"ForecastAsOf"),"Cutoff did not receive initial focus.");
        Field(openEntry,"ForecastAsOf").Text=cutoff;
        Field(openEntry,"ForecastThrough").Text=through;
        Combo(openEntry,"ForecastScenario").SelectedIndex=scenario;
        Click(openEntry,"Review forecast");
        Check(openEntry!=null&&!openEntry.HasProblem&&openEntry.Title=="Review forecast","Forecast review did not open.");
    }
    void SaveFixtureForecast(){
        Click(openEntry,"Save forecast");
        Check(openEntry==null&&comparison!=null,"Forecast approval did not open the report.");
    }
    void ComparisonFrame(string path,int width,int height,int dpi){
        // WPF distributes star columns and brings virtualized rows into view
        // on queued layout passes. Wait for them just as an open window would.
        var content=(FrameworkElement)Content;
        content.Measure(new Size(width,height));content.Arrange(new Rect(0,0,width,height));
        for(int i=0;i<3;i++){
            content.UpdateLayout();
            content.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        }
        RenderElement(content,path,width,height,dpi);
        var row=comparisonTable.ItemContainerGenerator.ContainerFromItem(ChosenDay) as DataGridRow;
        double top=row==null?-1:row.TranslatePoint(new Point(0,0),comparisonTable).Y;
        var scroll=VisualControls<ScrollViewer>(comparisonTable).FirstOrDefault();
        Check(row!=null&&top>=20&&top+row.ActualHeight<=comparisonTable.ActualHeight+1,
            "Selected day hidden at "+width+" width. Row "+comparisonTable.SelectedIndex+" Y "+top+
            " table height "+comparisonTable.ActualHeight+(scroll==null?"":" offset "+scroll.VerticalOffset+" viewport "+scroll.ViewportHeight+" extent "+scroll.ExtentHeight));
    }
    void RenderComparison(string folder,string state){
        foreach(var dpi in new[]{96,120,144}){
            int width=dpi==144?900:dpi==120?1000:1130;
            int height=dpi==144?620:dpi==120?675:730;
            ComparisonFrame(Path.Combine(folder,"70-forecast-"+state+"-"+dpi+".png"),width,height,dpi);
            Check(comparisonPlot.ActualHeight>=150&&sourceTable.ActualHeight>=94&&comparisonTable.ActualHeight>=94,
                "Chart or grid clipped at "+dpi+" DPI.");
            Check(comparisonHeadline.ActualHeight>20&&comparisonHeadline.ActualHeight<34&&comparisonLows.ActualHeight<26,
                "Forecast headline wrapped at "+dpi+" DPI.");
        }
    }
    public static void ExerciseForecastReview(string folder){
        string old=Core.Db,path=Path.Combine(Path.GetTempPath(),"Moneywork-Forecast-"+Guid.NewGuid().ToString("N")+".sqlite");
        var samples=Directory.CreateDirectory(Path.Combine(folder,"walkthrough")).FullName;
        MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(path,true);
            w.FixtureAccount("Fictional everyday","Everyday","600");
            w.FixtureAccount("Fictional savings","Savings","140");
            w.ChooseFixtureAccount("Fictional everyday");
            w.FixtureBudget("2027-01-17");
            long market=ForecastFixtureBill("Market",18,"-50");
            long fees=ForecastFixtureBill("School fees",19,"-100",true);
            long savings=ForecastFixtureBill("From savings",19,"50");
            long refund=ForecastFixtureBill("Refund",20,"60");
            Core.Call(Core.Req("save_scenario","id",1,"scenario_id",0,"revision",0,"name","Car repair",
                "events",new[]{new {date=IsoDay(21),name="Workshop",cents=-12000}}));
            var original=Digest();
            InvokeMenu(w,"Forecast vs _Actual");
            Check(w.tabs.SelectedIndex==3&&w.reportSections.SelectedIndex==2&&w.comparison==null&&w.saveForecast.IsEnabled,
                "Reports did not show the empty history.");
            RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"69-forecast-empty.png"),1040,670);
            ForecastButton(w.saveForecast);
            Field(w.openEntry,"ForecastAsOf").Text=IsoDay(17);Field(w.openEntry,"ForecastThrough").Text=IsoDay(17);
            Click(w.openEntry,"Review forecast");Check(w.openEntry.HasProblem,"Zero-day period allowed.");Click(w.openEntry,"Cancel");
            w.ForecastPreview(1);Click(w.openEntry,"Cancel");
            Check(original.SequenceEqual(Digest()),"Forecast preview or cancel changed the ledger.");
            w.ForecastPreview(0);
            Check(Controls<DataGrid>(w.openEntry).Single().Items.Count==4,"Missing forecast occurrence.");
            CaptureEntry(w.openEntry,Path.Combine(folder,"69-forecast-review.png"));
            Check(Controls<DataGrid>(w.openEntry).Single().Columns[1].ActualWidth>=148,"Review item column is too narrow.");
            w.SaveFixtureForecast();
            Check(w.comparison.Observed==0&&w.comparison.Days.All(d=>!d.Posted.HasValue)&&
                w.comparison.Days.Select(d=>d.SavedCents).SequenceEqual(new long[]{55000,50000,56000,56000,56000}),
                "Saved forecast disagrees with the independent daily series.");
            Check(w.ChosenSource!=null&&!w.ChosenSource.Effect.HasValue&&!w.openSource.IsEnabled,"Missing actual was treated as a known gap.");
            Press(w.sourceTable,Key.Enter,Keyboard.PreviewKeyDownEvent);
            Check(w.openEntry!=null&&w.openEntry.Title=="Forecast source","Unposted item did not open its saved details.");
            Click(w.openEntry,"Close");
            w.RenderComparison(folder,"before");
            w.ForecastPreview(1);w.SaveFixtureForecast();
            Check(w.savedChoices.Items.Count==2&&w.comparison.Days[3].SavedCents==44000,"Named change did not save independently.");
            w.savedChoices.SelectedIndex=1;
            Check(w.comparisonSnapshotId==1&&w.comparison.Days[3].SavedCents==56000,"Scenario overwrote the baseline.");
            w.Close();w=null;
            File.Copy(path,Path.Combine(samples,"Fictional-forecast-before.sqlite"),true);
            long shop=ForecastFixturePosting("Market",18,"-50");
            long early=ForecastFixturePosting("School fees",18,"-100");
            long cost=ForecastFixturePosting("Bike repair",18,"-30");
            Core.Call(Core.Req("save_split","id",1,"entry_id",cost,"revision",0,
                "parts",new[]{new{category="Parts",amount="19.99"},new{category="Labour",amount="10.01"}}));
            var transfer=Core.Dict(Core.Call(Core.Req("transfer","from",2,"to",1,"date",IsoDay(19),"amount","50")));
            long peer=Core.Num(transfer["peer"]);
            long credit=ForecastFixturePosting("Refund",20,"60");
            ForecastLink(market,shop,18,"Market",-5000);
            ForecastLink(fees,early,19,"School fees",-10000,true);
            ForecastLink(savings,peer,19,"From savings",5000);
            ForecastLink(refund,credit,20,"Refund",6000);
            Core.Call(Core.Req("finish_statement","id",1,"start",IsoDay(12),"end",IsoDay(21),
                "opening","600","closing","530","cleared",new long[]{shop,early,cost,peer,credit}));
            ForecastFixtureBill("Updated school fees",19,"-125",true,fees);
            var beforeRead=Digest();
            w=App.OpenFixtureThroughWelcome(path,false);
            w.ChooseFixtureAccount("Fictional everyday");
            w.CheckComparisonJourney(folder,early);
            Check(beforeRead.SequenceEqual(Digest()),"Opening, comparing or following evidence changed the money file.");
            w.Close();w=null;
            File.Copy(path,Path.Combine(samples,"Fictional-forecast.sqlite"),true);
            w=App.OpenFixtureThroughWelcome(path,false);
            w.ChooseFixtureAccount("Fictional everyday");
            w.CheckForecastMonth(folder,fees);
            File.Copy(path,Path.Combine(samples,"Fictional-forecast-month.sqlite"),true);
            w.CheckLongForecast(folder);
            w.Close();w=null;
        }finally{if(w!=null)w.Close();Core.Db=old;if(File.Exists(path))File.Delete(path);}
    }
    void CheckLongForecast(string folder){
        comparisonAccount.SelectedIndex=1;
        ForecastPreview(0,"2027-02-28","2028-02-29");
        Check(!Controls<DataGrid>(openEntry).Any(),"Empty savings assumption carried another account's bills.");
        SaveFixtureForecast();
        var before=Digest();
        Check(comparison.Observed==0&&comparison.Days.Count==366&&comparison.Days.All(d=>d.SavedCents==9000&&!d.Posted.HasValue),
            "Flat savings projection invented cash or an observed day.");
        Press(comparisonPlot,Key.End,Keyboard.KeyDownEvent);
        ComparisonFrame(Path.Combine(folder,"73-forecast-year.png"),1010,680,120);
        Check(ChosenDay.Date=="2028-02-29"&&comparisonPlot.PostedRuns==0&&sourceTable.Items.Count==0&&!openSource.IsEnabled,
            "Leap day missing, false actual series or cross-account evidence.");
        var peer=UIElementAutomationPeer.CreatePeerForElement(comparisonPlot);
        Check(peer!=null&&peer.GetName().Contains("29 Feb 2028")&&peer.GetName().Contains("No actual close"),
            "Accessible chart description lost the last date.");
        comparisonPlot.ChooseAt(comparisonPlot.Center(0));
        Check(ChosenDay.Date=="2027-03-01"&&before.SequenceEqual(Digest()),"Year-scale click failed or changed the file.");
    }
    // The first statement ended on 21 January. Continue the same disposable
    // household with delayed income, a surprise repair, a negative day and
    // two gaps after the following statement. All amounts below are cents.
    void CheckForecastMonth(string folder,long fees){
        var events=new[]{
            Tuple.Create("Market",1,1,-10000),Tuple.Create("Fuel",2,2,-7000),
            Tuple.Create("Contract income",4,6,75000),Tuple.Create("Rates",5,5,-58000),
            Tuple.Create("Internet",8,8,-11000),Tuple.Create("Reimbursement",10,10,16000),
            Tuple.Create("Power",12,12,-23500),Tuple.Create("Unexpected repair",0,12,-19550),
            Tuple.Create("Market",15,15,-11000),Tuple.Create("Salary",18,18,500000),
            Tuple.Create("Updated school fees",19,19,-12500),Tuple.Create("Mortgage",19,19,-240000),
            Tuple.Create("Car loan",20,20,-35000),Tuple.Create("School camp",21,21,-85000),
            Tuple.Create("Utilities",22,22,-25000),Tuple.Create("Market",24,24,-13000),Tuple.Create("Fuel",26,27,-18000)
        };
        Func<int,string> feb=day=>ForecastDate(new DateTime(2027,2,day));
        Func<int,string> amount=cents=>(cents/100m).ToString("0.00",System.Globalization.CultureInfo.InvariantCulture);
        var bills=new List<long>();
        foreach(var item in events){
            if(item.Item2==0){bills.Add(0);continue;}
            if(item.Item1=="Updated school fees"){bills.Add(fees);continue;}
            bills.Add(Core.Num(Core.Dict(Core.Call(Core.Req("save_bill","id",1,"source","once","bill_id",0,
                "name",item.Item1,"start",feb(item.Item2),"amount",amount(item.Item4),"category","Other","frequency","once")))["id"]));
        }
        InvokeMenu(this,"Forecast vs _Actual");
        ForecastPreview(0,IsoDay(31),feb(28));
        long extra=ForecastFixtureBill("Review conflict",31,"-10");
        Core.Call(Core.Req("save_bill","id",1,"source","once","bill_id",extra,"name","Review conflict",
            "start",feb(1),"amount","-10","category","Other","frequency","once"));
        var changed=Digest();Click(openEntry,"Save forecast");
        Check(openEntry!=null&&openEntry.HasProblem&&changed.SequenceEqual(Digest()),"Saving stale review added a snapshot.");
        Click(openEntry,"Cancel");
        Core.Call(Core.Req("remove_bill","id",1,"source","once","bill_id",extra));
        ForecastPreview(0,IsoDay(31),feb(28));SaveFixtureForecast();
        Check(comparisonSnapshotId==3&&comparison.Days.Count==28&&comparison.Days[17].SavedCents==523500,"February capture or payday differed.");
        var cleared=new List<long>();
        for(int i=0;i<events.Length;i++){
            var e=events[i];
            long entry=Core.Num(Core.Dict(Core.Call(Core.Req("add_entry","id",1,"date",feb(e.Item3),
                "payee",e.Item1,"amount",amount(e.Item4),"category","Other")))["id"]);
            if(e.Item3<=22)cleared.Add(entry);
            if(bills[i]!=0)Core.Call(Core.Req("match_bill","id",1,"bill_id",bills[i],"entry_id",entry,"date",feb(e.Item2),
                "source",e.Item1=="Updated school fees"?"recurring":"once","name",e.Item1,"cents",e.Item4));
        }
        Core.Call(Core.Req("finish_statement","id",1,"start",IsoDay(22),"end",feb(22),
            "opening","530","closing","1064.50","cleared",cleared.ToArray()));
        var before=Digest();RefreshWorkspace();
        Check(comparison.Days[4].PostedCents==-22000&&comparison.Days[4].SavedCents==53000&&
            comparison.Days[17].PostedCents==503950&&comparison.Days[26].PostedCents==75450&&
            comparison.Observed==24&&comparisonHeadline.Text.Contains("$455.00")&&comparisonHeadline.Text.Contains("10 days earlier"),
            "Delayed income, surprise cost or payday disagrees with the February fixture.");
        comparisonTable.SelectedIndex=4;
        Check(ChosenSource.Item=="Rates","Daily sources should show the payment due today.");
        explainGap.IsChecked=true;
        Check(sourceTable.Items.Count==1&&ChosenSource.Item=="Contract income"&&ChosenSource.Effect==-750m&&
            ChosenSource.Due=="4 Feb"&&ChosenSource.Posted=="6 Feb","Why did cash dip? Prior-day timing evidence is missing.");
        RenderComparison(folder,"month");
        Check(comparisonPlot.PostedRuns==3,"Posted line bridged a missing date.");
        Press(comparisonPlot,Key.PageDown,Keyboard.KeyDownEvent);
        Check(ChosenDay.Date==feb(12)&&ChosenDay.GapCents==-19550,"Week navigation missed the repair.");
        Check(ChosenSource.Item=="Unexpected repair"&&ChosenSource.Effect==-195.50m,"Resolved timing still in the difference.");
        Press(comparisonPlot,Key.PageUp,Keyboard.KeyDownEvent);
        Check(ChosenDay.Date==feb(5),"Week navigation did not return.");
        explainGap.IsChecked=false;
        comparisonPlot.ChooseAt(comparisonPlot.Center(17));
        Check(ChosenDay.Date==feb(18)&&ChosenDay.PostedCents==503950,"Payday hit test failed.");
        ComparisonFrame(Path.Combine(folder,"73-forecast-payday.png"),1180,740,120);
        Check(before.SequenceEqual(Digest()),"Monthly inspection modified ledger.");
    }
    void CheckComparisonJourney(string folder,long early){
        InvokeMenu(this,"Forecast vs _Actual");
        Check(savedChoices.Items.Count==2&&comparison.Days[3].SavedCents==44000,"Saved scenario missing after reopen.");
        savedChoices.SelectedIndex=1;
        Check(comparisonAccountId==1&&comparisonSnapshotId==1&&comparison.Observed==4&&
            comparisonHeadline.Text.Contains("fell by $80.00")&&comparisonHeadline.Text.Contains("1 day earlier"),"Low comparison disagrees with the fixture.");
        Check(comparison.Days.Select(d=>d.PostedCents).SequenceEqual(new long?[]{42000,47000,53000,53000,null})&&
            comparison.Days.Select(d=>d.SavedCents).SequenceEqual(new long[]{55000,50000,56000,56000,56000}),
            "Reopened series no longer agrees with the reference closes.");
        Check(ChosenDay.Date==IsoDay(18)&&ChosenDay.GapCents==-13000&&ChosenDay.Sources.Count==3&&
            breakdownLabel.Text.Contains("$100.00")&&breakdownLabel.Text.Contains("$30.00")&&
            ChosenDay.Sources.Single(x=>x.Item=="Bike repair").Amount==-30m,"Timing and extra cost not explained.");
        RenderComparison(folder,"after");
        RenderMatrix(folder,"forecast",(FrameworkElement)Content,1100,700);
        Check(comparisonPlot.PostedRuns==1&&comparisonPlot.SelectedIndex==0,"Unexpected initial selection or step runs.");
        comparisonPlot.HoverAt(new Point(comparisonPlot.Center(1),60));
        Check(ChosenDay.Date==IsoDay(18)&&Convert.ToString(comparisonPlot.ToolTip).Contains("$470.00"),"Hover lost selection or posted balance.");
        Press(comparisonPlot,Key.Right,Keyboard.KeyDownEvent);
        Check(ChosenDay.Date==IsoDay(19)&&ChosenDay.GapCents==-3000&&breakdownLabel.Text.Contains("Timing $0.00")&&
            sourceTable.Items.Count==2&&AutomationProperties.GetName(comparisonPlot).Contains("$470.00"),"Chart key did not select the cleared timing gap.");
        ComparisonFrame(Path.Combine(folder,"71-forecast-timing.png"),1130,730,96);
        comparisonTable.SelectedIndex=3;
        Check(comparisonPlot.SelectedIndex==3&&ChosenDay.PostedCents==53000&&!openSource.IsEnabled&&sourceTable.Items.Count==0,
            "Covered quiet day or table-to-chart selection failed.");
        Press(comparisonPlot,Key.End,Keyboard.KeyDownEvent);Press(comparisonPlot,Key.Right,Keyboard.KeyDownEvent);
        Check(comparisonPlot.SelectedIndex==4&&ChosenDay.PostedCents==null&&ChosenDay.GapCents==null,"Missing balance was filled.");
        comparisonPlot.ChooseAt(comparisonPlot.Center(1));
        Check(ChosenDay.Date==IsoDay(19),"Pointer hit testing did not select day two.");
        Press(comparisonPlot,Key.Home,Keyboard.KeyDownEvent);Press(comparisonPlot,Key.Left,Keyboard.KeyDownEvent);
        Check(comparisonPlot.SelectedIndex==0&&ChosenDay.Date==IsoDay(18),"Keyboard escaped the left bound.");
        Click(this,"_Dates...");Field(openEntry,"ZoomFrom").Text=IsoDay(17);Click(openEntry,"Apply dates");
        Check(openEntry.HasProblem,"Zoom outside snapshot was accepted.");Click(openEntry,"Cancel");
        Click(this,"_Dates...");Field(openEntry,"ZoomFrom").Text=IsoDay(19);Field(openEntry,"ZoomThrough").Text=IsoDay(19);
        Click(openEntry,"Apply dates");
        Check(resetWindow.IsEnabled&&comparisonTable.Items.Count==1&&ChosenDay.GapCents==-3000&&
            comparisonHeadline.Text.Contains("fell by $30.00"),"Single-day zoom lost the original opening or low.");
        explainGap.IsChecked=true;
        Check(sourceTable.Items.Count==1&&ChosenSource.Item=="Bike repair"&&ChosenSource.Effect==-30m,"Zoom lost a prior unlinked cost.");
        ComparisonFrame(Path.Combine(folder,"71-forecast-zoom.png"),1000,675,120);
        explainGap.IsChecked=false;
        ForecastButton(resetWindow);
        Check(!resetWindow.IsEnabled&&comparisonTable.Items.Count==5&&ChosenDay.Date==IsoDay(19),"Reset lost selected date.");
        Click(this,"D_etails...");CaptureEntry(openEntry,Path.Combine(folder,"71-forecast-details.png"));Click(openEntry,"Close");
        comparisonAccount.SelectedIndex=1;
        Check(comparison==null&&savedChoices.Items.Count==0&&comparisonTable.Items.Count==0&&!openSource.IsEnabled,"Other account retained the first history.");
        comparisonAccount.SelectedIndex=0;savedChoices.SelectedIndex=1;
        comparisonTable.SelectedIndex=1;
        sourceTable.SelectedItem=ChosenDay.Sources.Single(x=>x.EntryId==early);
        Press(comparisonPlot,Key.Enter,Keyboard.KeyDownEvent);Press(sourceTable,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(tabs.SelectedIndex==1&&Selected.Id==1&&((Row)register.SelectedItem).Id==early&&
            ((Row)register.SelectedItem).Date==IsoDay(18),"Due-date evidence did not open the actual register posting.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"72-forecast-register.png"),1100,680);
        InvokeMenu(this,"Forecast vs _Actual");
        Check(comparisonSnapshotId==1&&ChosenDay.Date==IsoDay(19),"Report lost its snapshot or selected date on return.");
    }
 }
}
