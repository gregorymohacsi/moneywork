using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    void SetReportScope(string from,string through,string account,string category){
        InvokeMenu(this,"Spending report _filters...");Field(openEntry,"ReportFrom").Text=from;Field(openEntry,"ReportThrough").Text=through;
        Combo(openEntry,"ReportAccount").SelectedItem=account??"All accounts";Combo(openEntry,"ReportCategory").Text=category??"";Click(openEntry,"Apply filters");
        Check(openEntry==null,"Report filters were not applied.");
    }
    public static void ExerciseSpendingCharts(string folder){
        Directory.CreateDirectory(Path.Combine(folder,"walkthrough"));
        ExerciseBudgetAllocation(folder);ExerciseSpendingReport(folder);
    }
    static void ExerciseSpendingReport(string folder){
        string previous=Core.Db,path=Path.Combine(Path.GetTempPath(),"Moneywork-Spending-"+Guid.NewGuid().ToString("N")+".sqlite");MainWindow w=null;
        try{
            var samples=Path.Combine(folder,"walkthrough");
            File.Copy(Path.Combine(samples,"Fictional-budget-caps.sqlite"),path);
            w=App.OpenFixtureThroughWelcome(path,false);w.ChooseFixtureAccount("Fictional everyday");
            foreach(var item in new[]{new[]{"2027-01-01","Fictional rail pass","Transport / Rail","-34.50"},new[]{"2027-01-18","Fictional grocer","Household / Groceries","-60"},new[]{"2027-01-31","Fictional wages","Income / Salary","80"}})
                Core.Call(Core.Req("add_entry","id",w.Selected.Id,"date",item[0],"payee",item[1],"category",item[2],"amount",item[3]));
            w.LoadAccounts();w.ReportJourney(folder);w.Close();w=null;
            File.Copy(path,Path.Combine(samples,"Fictional-spending-report.sqlite"),true);
            File.Delete(path);Core.Db=path;Core.Call(Core.Req("sample_household"));
            w=App.OpenFixtureThroughWelcome(path,false);w.SampleSpending(folder);
        }finally{if(w!=null)w.Close();Core.Db=previous;File.Delete(path);}
    }
    void SampleSpending(string folder){
        var hash=Digest();InvokeMenu(this,"Spending by _category");SetReportScope("2027-01-01","2027-01-31",null,null);
        Check(spendRing.Count==8&&flowLabels[0].Text=="$2,600.00"&&flowLabels[1].Text=="$1,762.96"&&flowLabels[2].Text=="+$837.04",
            "Sample cash movement counted transfer or missed posting.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"116-spending-sample.png"),1250,824,96);
        Press(spendRing,Key.End,Keyboard.KeyDownEvent);
        var root=(FrameworkElement)Content;
        root.Measure(new Size(940,586));root.Arrange(new Rect(0,0,940,586));root.UpdateLayout();
        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        RenderElement(root,Path.Combine(folder,"117-spending-last.png"),940,586,120);
        Check(spendBars.SelectedIndex==7&&((SpendLine)spendGrid.SelectedItem).Category=="Transport / Bus"&&spendEntries.Items.Count==7,
            "Small category unreachable.");
        var last=(ListBoxItem)spendBars.SelectedItem;
        var pos=last.TranslatePoint(new Point(),spendBars);
        Check(pos.Y>=0&&pos.Y+last.ActualHeight<=spendBars.ActualHeight+1,"Selected legend item scrolled offscreen at "+pos.Y+"/"+spendBars.ActualHeight+" "+String.Join(",",VisualControls<ScrollViewer>(spendBars).Select(v=>v.CanContentScroll+" offset "+v.VerticalOffset+" visible "+v.ViewportHeight+" total "+v.ExtentHeight)));
        var row=spendGrid.ItemContainerGenerator.ContainerFromItem(spendGrid.SelectedItem) as DataGridRow;
        var area=VisualControls<ScrollContentPresenter>(spendGrid).First();
        Check(row!=null&&row.TranslatePoint(new Point(0,row.ActualHeight),area).Y<=area.ActualHeight+.5,"Last category not visible.");
        Check(hash.SequenceEqual(Digest()),"Sample chart navigation wrote data.");
    }
    void ReportJourney(string folder){
        var original=Digest();InvokeMenu(this,"Spending by _category");SetReportScope("2027-01-01","2027-01-31",null,null);
        var row=spendGrid.Items.Cast<SpendLine>().Single(r=>r.Category==BookCategory);
        Check(spendTitle.Text=="$116.84 spent"&&row.Spent==12.34m&&row.Planned==40m&&row.TargetNote=="Monthly default"&&row.Remaining==27.66m&&spendPlan.Text.Contains("$70.00")&&spendPlan.Text.Contains("$20.00"),"Household spending or baseline envelope differs from the fixture.");
        var bars=spendBars.Items.Cast<ListBoxItem>().ToArray();Check(bars.Length==4&&((SpendLine)bars[0].Tag).Spent==60m,"Ranked chart omits or duplicates spending.");
        var bookBar=bars.Single(b=>((SpendLine)b.Tag).Category==BookCategory);
        Check(AutomationProperties.GetName(bookBar).Contains("$12.34"),"Chart label disagrees with Books.");
        row.Section.Expanded=false;
        spendBars.SelectedItem=bookBar;Check(row.Section.Expanded,"Chart did not reveal its category.");Check(spendGrid.SelectedItem==row,"Chart selection did not select table category.");
        var share=spendEntries.Items.Cast<BudgetPosting>().Single();Check(share.Amount==-12.34m&&share.Account=="Fictional wallet"&&share.Date=="2027-01-31","Wrong split share or account.");
        Check(flowLabels[0].Text=="$80.00"&&flowLabels[1].Text=="$116.84"&&flowLabels[2].Text=="-$36.84",
            "Posted comparison is out of scope: "+String.Join(" / ",flowLabels.Select(l=>l.Text)));
        RenderMatrix(folder,"reports",(FrameworkElement)Content,1060,620);
        Check(spendRing.Count==4&&spendRing.Selected==2&&spendRing.Share(2)=="10.6%","Ring sector differs from the legend.");
        spendRing.Pick(spendRing.Sample(0));
        Check(spendGrid.SelectedItem==bars[0].Tag&&spendBars.SelectedIndex==0&&spendRing.Selected==0,"Slice did not select its category.");
        Press(spendRing,Key.End,Keyboard.KeyDownEvent);Check(spendBars.SelectedIndex==3,"End did not select the last slice.");
        Press(spendRing,Key.Home,Keyboard.KeyDownEvent);Press(spendRing,Key.Right,Keyboard.KeyDownEvent);
        Check(spendBars.SelectedIndex==1&&spendGrid.SelectedItem==bars[1].Tag,"Keyboard lost report selection.");
        spendGrid.SelectedItem=row;
        Check(spendRing.Selected==2&&spendBars.SelectedItem==bookBar&&((BudgetPosting)spendEntries.SelectedItem).Id==share.Id,
            "Table did not select its sector, legend and split share.");
        foreach(int dpi in new[]{96,120,144}){
            int width=dpi==144?900:1060;RenderElement((FrameworkElement)Content,Path.Combine(folder,"66-spending-"+dpi+".png"),width,620,dpi);
            Check(spendGrid.ActualWidth>=450&&spendRing.ActualWidth>=170&&spendBars.ActualWidth>=190&&spendEntries.ActualHeight>=80&&spendGrid.Columns[0].ActualWidth>=170&&spendEntries.Columns[1].ActualWidth>=175&&spendEntries.Columns[2].ActualWidth>=225&&spendOpen.IsEnabled,"Spending controls clipped or unusable at "+dpi+" DPI.");
        }
        Press(spendGrid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Press(spendBars,Key.Enter,Keyboard.PreviewKeyDownEvent);
        spendRing.Pick(spendRing.Sample(2));Press(spendRing,Key.Enter,Keyboard.KeyDownEvent);
        Check(FocusManager.GetFocusedElement(this)==spendEntries,"Enter did not focus the posting list.");
        Press(spendEntries,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(tabs.SelectedIndex==1&&Selected.Id==share.AccountId&&((Row)register.SelectedItem).Id==share.Id&&((Row)register.SelectedItem).Payment==22.34m,"Report did not open the exact source transaction.");
        InvokeMenu(this,"Spending by _category");Check(((SpendLine)spendGrid.SelectedItem).Category==BookCategory,"Returning lost the selected report category.");
        InvokeMenu(this,"Spending report _filters...");Field(openEntry,"ReportFrom").Text="2027-02-02";Click(openEntry,"Apply filters");Check(openEntry.HasProblem,"Reversed dates accepted.");Click(openEntry,"Cancel");
        Check(spendTitle.Text=="$116.84 spent","Cancelled filter changed scope.");
        SetReportScope("2027-01-31","2027-02-01","Fictional wallet",BookCategory);
        Check(spendTitle.Text=="$19.34 spent"&&spendEntries.Items.Count==2&&spendMonth==null&&spendGrid.Columns[2].Visibility==Visibility.Collapsed,"Cross-month scoped detail or target suppression failed.");
        SetReportScope("2027-01-01","2027-01-31","Fictional everyday",BookCategory);Check(spendTitle.Text=="$0.00 spent"&&!spendOpen.IsEnabled&&spendEntries.Items.Count==0,"Empty account scope retained postings.");
        Check(spendRing.Count==0&&spendRing.Visibility==Visibility.Collapsed&&flowLabels[2].Text=="$0.00","Empty scope retained slices or net.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"114-spending-empty.png"),900,574,96);
        SetReportScope("2027-01-01","2027-01-31",null,BookCategory);Check(spendTitle.Text=="$12.34 spent"&&spendPlan.Text.Contains("$40.00")&&spendEntries.Items.Count==1,"Exact category scope includes unrelated amounts.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"115-spending-one.png"),1060,620,96);
        Check(spendRing.Count==1&&spendRing.Share(0)=="100%"&&flowLabels[2].Text=="-$12.34","Single-slice report wrong.");
        SetReportScope("2027-01-31","2027-01-31","Fictional everyday",null);
        Check(flowLabels[2].Text=="+$80.00"&&spendRing.Count==0,"Income-only report drew spending.");
        Check(original.SequenceEqual(Digest()),"Report filtering, chart selection or register drill-down modified the ledger.");
    }
 }
}
