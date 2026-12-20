using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    public static void ExerciseWorthHistory(string folder){
        if(!App.Smoke)throw new InvalidOperationException();
        string old=Core.Db,db=Path.Combine(Path.GetTempPath(),"Moneywork-Worth-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;string mode=Appearance.Mode;bool teal=Appearance.Teal;
        try{
            Core.Db=db;Core.Call(Core.Req("sample_household"));Appearance.Apply("Dark",true);
            w=new MainWindow(true);w.WorthJourney(folder);
        }finally{if(w!=null)w.Close();Core.Db=old;Appearance.Apply(mode,teal);File.Delete(db);}
    }
    void WorthJourney(string folder){
        var before=Digest();
        Action<string,int,int> capture=(name,width,height)=>{
            var surface=(FrameworkElement)Content;
            surface.Measure(new Size(width,height));surface.Arrange(new Rect(0,0,width,height));surface.UpdateLayout();
            Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            RenderElement(surface,Path.Combine(folder,name+".png"),width,height,96);
        };
        Activate(navigation[3]);
        Check(reportSections.SelectedIndex==CentreIndex&&pageMenu.Items.Count==0&&pageMenuButton.Visibility==Visibility.Collapsed,"Report centre or shortcuts");
        capture("centre-dark",1366,768);
        Appearance.Apply("Classic",true);
        capture("centre",1366,768);
        Activate(Controls<Button>(reportLibrary).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Net worth over time"));
        Check(worthView.SelectedItem.ToString()=="Line","Net worth did not default to a line");
        capture("default",1366,768);
        var expand=VisualControls<Button>(worthComparison).First(b=>b.DataContext is WorthRow&&((WorthRow)b.DataContext).Group=="Assets");
        Activate(expand);Check(!expandAssets&&worthComparison.Items.Count==3,"Assets did not collapse");
        capture("collapsed",1024,630);
        Activate(VisualControls<Button>(worthComparison).First(b=>b.DataContext is WorthRow&&((WorthRow)b.DataContext).Group=="Assets"));
        var periodHeader=VisualControls<System.Windows.Controls.Primitives.DataGridColumnHeader>(worthComparison).First(h=>h.Column!=null&&h.Column.DisplayIndex==2);
        periodHeader.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(worthSelected==worthPoints[1],"Clicking a column did not update chart");
        ChooseWorth(worthPoints.Count-1);
        Activate(worthAccounts);Click(openEntry,"Asset types");Click(openEntry,"Apply");
        Check(openEntry==null&&worthOptions.Accounts==null,"Quick account chooser");
        Check(worthComparison.Columns.Count==worthPoints.Count+1&&worthComparison.Items.Count==5,"Missing comparison data");
        Check(worthComparison.Items.Cast<WorthRow>().Last().Cells.Last()==WorthMoney(worthSelected.Net),"Comparison disagrees with chart");
        ShowPeriodDetails(true);
        Appearance.Apply("Dark",true);
        InvokeMenu(this,"Net _worth over time");
        worthView.SelectedItem="Bars";
        Check(worthSelected.Date=="2027-02-08"&&worthPoints.Count==7,"Demo dates or period count");
        capture("bars",1120,680);
        Check(worthPlot.Children.Count>10&&worthDetail.Items.Count==2,"Missing chart or breakdown");
        Check(worthSelected.Net==worthSelected.Assets-worthSelected.Debts&&worthSelected.Net==accounts.Sum(x=>x.Balance)/100m,"Closing balance differs from sample registers");
        var everyday=accounts.Single(x=>x.Type=="Everyday").Balance/100m;
        ChooseWorth(4);
        Check(worthDetail.Items.Cast<WorthDetail>().Sum(x=>x.Change)==worthSelected.Change,"Account changes do not add up");
        var pages=((System.Windows.Documents.IDocumentPaginatorSource)WorthPages()).DocumentPaginator;
        pages.PageSize=new Size(794,1123);pages.ComputePageCount();
        Check(pages.PageCount==1,"Print layout failed");
        RenderElement(new System.Windows.Controls.Primitives.DocumentPageView{DocumentPaginator=pages,PageNumber=0},Path.Combine(folder,"print.png"),794,1123,96);
        worthView.SelectedItem="Line";capture("line",900,610);
        worthView.SelectedItem="Table";capture("table",1060,650);
        Check(worthTable.SelectedIndex==4&&worthTable.Items.Count==7,"Table did not follow chart");
        worthTable.SelectedIndex=3;
        Check(worthSelected==worthPoints[3],"Table selection");
        worthView.SelectedItem="Bars";
        WorthCustomise();
        var root=(FrameworkElement)openEntry.Content;root.Measure(new Size(openEntry.Width,Double.PositiveInfinity));
        RenderElement(root,Path.Combine(folder,"options.png"),(int)openEntry.Width,(int)Math.Ceiling(root.DesiredSize.Height),96);
        Click(openEntry,"Clear all");Click(openEntry,"Apply");
        Check(openEntry.HasProblem,"Empty account filter was accepted");
        Click(openEntry,"Select all");Field(openEntry,"WorthFrom").Text="2027-03-01";Click(openEntry,"Apply");
        Check(openEntry.HasProblem,"Reversed dates were accepted");
        Click(openEntry,"Cancel");Check(worthOptions.From=="2027-01-01","Cancel did not discard filter");
        WorthCustomise();
        var savings=Controls<CheckBox>(openEntry).Single(b=>b.Content.ToString().Contains("Sample savings"));
        savings.IsChecked=false;Combo(openEntry,"WorthPeriod").SelectedItem="Monthly";
        Click(openEntry,"Apply");
        Check(worthPoints.Count==2&&worthSelected.Net==everyday,"Account scope or interval incorrect");
        WorthFavourites();Field(openEntry,"WorthName").Text="Everyday only";Click(openEntry,"Save current");
        OpenReportCentre();RefreshFavouritesMenu();
        favouritesMenu.Items.OfType<MenuItem>().Single().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(worthSelected.Net==everyday&&reportSections.SelectedIndex==4,"Favourite not reachable from Reports menu");
        ApplyWorth(DefaultWorth());WorthFavourites();Controls<ListBox>(openEntry).Single().SelectedIndex=0;Click(openEntry,"Open selected");
        Check(worthSelected.Net==everyday&&worthInterval.SelectedIndex==1,"Favourite lost scope or dates");
        Check(WorthCsv().Contains("Sample everyday")&&!WorthCsv().Contains("Sample savings"),"CSV scope incorrect");
        worthGroup.SelectedItem="Assets and debts";
        Check(worthDetail.Items.Cast<WorthDetail>().Single().Name=="Assets","Sign grouping incorrect");
        ApplyWorth(DefaultWorth());Appearance.Apply("Light",false);worthView.SelectedItem="Line";
        capture("light",1090,670);
        Click(this,"All balances");Check(reportThrough=="2027-02-08"&&reportSections.SelectedIndex==1,"Did not open corresponding balances");
        Check(before.SequenceEqual(Digest()),"Viewing report changed the money file");
        Appearance.Apply("Dark",true);
        OpenWorthHistory("2027-02-08");capture("gaps",1100,675);
        Check(worthPoints.Count==12&&worthPoints.Take(10).All(p=>p.Net==null),"Pre-opening balances became zeros");
        Core.Call(Core.Req("new_account","name","Fictional loan","kind","Loan","date","2027-01-12","amount","-6000.00"));
        LoadAccounts();ApplyWorth(DefaultWorth());ChooseWorth(4);ShowPeriodDetails(false);capture("debt",1100,685);
        Check(worthComparison.Items.Cast<WorthRow>().Single(r=>r.Group=="Liabilities").Cells[4]==WorthMoney(-6000m),"Wrong signed liability");
        Check(worthSelected.Net==-362.96m&&worthSelected.Debts==6000m,"Negative net worth or debt sign incorrect");
        var switching=new WorthItem{Id=9999999,Name="Test overdraft",Type="Everyday",Value=-15};
        var credit=new WorthItem{Id=switching.Id,Name=switching.Name,Type=switching.Type,Value=20};
        worthPoints[0].Items.Add(switching);worthPoints[1].Items.Add(credit);FillWorthRows();
        var switched=worthComparison.Items.Cast<WorthRow>().Where(row=>row.Title==switching.Name).ToArray();
        Check(switched.Length==2&&switched[0].Cells[0]=="—"&&switched[0].Cells[1]==WorthMoney(20)&&
            switched[1].Cells[0]==WorthMoney(-15)&&switched[1].Cells[1]=="—","A change of sign duplicated the account");
        worthPoints[0].Items.Remove(switching);worthPoints[1].Items.Remove(credit);FillWorthRows();
        worthMeasure.SelectedItem="Debts";worthGroup.SelectedItem="Account types";
        Check(worthDetail.Items.Cast<WorthDetail>().Single(r=>r.Name=="Loan").Close==-6000m,"Liability type lost its signed contribution");
        var everydayId=accounts.Single(x=>x.Type=="Everyday").Id;
        var payments=new[]{"1285.00","949.50","-372.25","1150.00","647.40","-245.80","960.00","400.00","-165.48","590.00"};
        for(int i=0;i<payments.Length;i++)Core.Call(Core.Req("add_entry","id",everydayId,"date",Iso(new DateTime(2027,i+3,20)),"payee","Sample transaction","category","Sample","amount",payments[i]));
        asOf.Text="2027-12-31";LoadAccounts();ApplyWorth(DefaultWorth());ShowPeriodDetails(false);
        var ledger=Digest();Appearance.Apply("Classic",true);
        capture("monthly",1740,940);
        Check(worthComparison.Columns.Count==13&&worthPoints.Count==12,"Monthly report did not show 12 months");
        capture("compact",800,510);
        capture("laptop",1280,720);
        var scroll=VisualControls<ScrollViewer>(worthComparison).First();
        Check(scroll.HorizontalOffset>0&&scroll.ScrollableWidth-scroll.HorizontalOffset<2,"Latest period is off screen");
        worthRange.SelectedItem="Last 5 years";
        Check(worthPoints.Count==20&&worthOptions.Interval=="Quarterly","Date preset not applied");
        worthRange.SelectedItem="Year to date";Check(worthPoints.Count==12,"Year to date");
        Activate(worthSwitch);Check(periodDetails&&worthDetail.Visibility==Visibility.Visible,"Period detail hidden");
        Activate(worthSwitch);
        OpenReportCentre();capture("favourites",1366,768);
        foreach(var link in StandardReports()){
            link.Open();
            if(link.Title==PaydownTitle){Check(activeCardWizard!=null,"Card tool missing");activeCardWizard.Window.Close();}
            else if(link.Title=="Year review"){Check(smokeYear!=null,"Year review missing");smokeYear.Close();}
            else Check(tabs.SelectedIndex!=3||reportSections.SelectedIndex!=CentreIndex,"Could not open "+link.Title);
            OpenReportCentre();
        }
        Check(ledger.SequenceEqual(Digest()),"Report navigation modified test ledger");
    }
 }
}
