using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Moneywork {
 partial class MainWindow {
    static void InvokeMenu(Window w,string title){
        var menu=Controls<Menu>(w).Single();
        var item=menu.Items.OfType<MenuItem>().SelectMany(m=>m.Items.OfType<MenuItem>()).Single(m=>Equals(m.Header,title));
        var workflow=item as WorkflowMenuItem;if(workflow!=null)workflow.InvokeItem();else item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
    static void Press(UIElement element,Key key,RoutedEvent routed){
        using(var source=new HwndSource(new HwndSourceParameters("Offscreen Moneywork key"){WindowStyle=0,Width=0,Height=0})){
            element.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=routed});
        }
    }
    static byte[] Digest(){using(var sha=SHA256.Create())using(var file=File.OpenRead(Core.Db))return sha.ComputeHash(file);}
    void ExerciseRefinement(string folder){
        var before=Digest();string effective=cashBuffer.Text;string account=Selected.Name;
        if(!forecastSummary.Text.Contains("Baseline low $2,697.48"))throw new Exception("Calendar headline included pre-cutoff cash.");
        InvokeMenu(this,"Forecast _settings...");if(Field(openEntry,"ViewReserve").Text!=effective)throw new Exception("Calendar reserve differs from Budget.");
        Field(openEntry,"ViewReserve").Text="2345.67";Click(openEntry,"Apply view");
        if(graph.Buffer!=234567||cashBuffer.Text!="2345.67")throw new Exception("Forecast applied the wrong reserve");
        InvokeMenu(this,"Forecast _settings...");Field(openEntry,"ViewReserve").Text=effective;Click(openEntry,"Apply view");
        var cells=calendar.Children.OfType<Button>().ToList();cells[16].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(graph.SelectedIndex!=16||selectedDate!="2027-02-17"||!explanation.Text.Contains("$2,217.48"))throw new Exception("Calendar selection and chart disagree.");
        Press(graph,Key.Right,Keyboard.KeyDownEvent);
        if(graph.SelectedIndex!=17||selectedCell!=cells[17]||!explanation.Text.StartsWith("2027-02-18"))throw new Exception("Chart navigation did not select the calendar date.");
        Press(this,Key.F5,Keyboard.KeyDownEvent);if(graph.SelectedIndex!=17)throw new Exception("Recalculation lost selected date.");
        Press(graph,Key.Home,Keyboard.KeyDownEvent);Press(graph,Key.Left,Keyboard.KeyDownEvent);
        if(graph.SelectedIndex!=0)throw new Exception("Month boundary did not clamp.");
        cells=calendar.Children.OfType<Button>().ToList();cells[16].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        RenderElement((FrameworkElement)Content,System.IO.Path.Combine(folder,"35-linked-forecast.png"),1140,760,120);
        InvokeMenu(this,"_Period and buffer");Click(openEntry,"Cancel");if(cashBuffer.Text!=effective)throw new Exception("Period inspector lost the active buffer.");
        InvokeMenu(this,"Cash-flow _scenario comparison");if(CurrentVariant.Id==0||budgetVariant.SelectedItem!=CurrentVariant)throw new Exception("Scenario inspector lost selection.");
        InvokeMenu(this,"_Review budget");if(!budgetWarnings.Text.Contains("buffer breach"))throw new Exception("Review inspector lost action details.");
        InvokeMenu(this,"Before _payday");Field(this,"NextPayday").Text="2027-02-20";Click(this,"_Calculate");
        if(!paydaySignal.Text.Contains("2027-02-20"))throw new Exception("Payday estimate missing from workspace.");
        Click(this,"Close pane");categoriesGrid.SelectedItem=categoryRows.First(x=>x.Name=="Household / Groceries");
        var inspect=categoriesGrid.ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"Inspect category"));
        inspect.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Click(this,"Close pane");
        Press(categoriesGrid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        if(inspectorMode!="Category"||!categoryDetail.Text.StartsWith("Household / Groceries"))throw new Exception("Keyboard did not open selected category.");
        string selected="Household / Groceries";RefreshBudget();
        if(categoriesGrid.SelectedItem==null||((BudgetCategory)categoriesGrid.SelectedItem).Name!=selected)throw new Exception("Category selection was not retained.");
        RenderElement((FrameworkElement)Content,System.IO.Path.Combine(folder,"34-category-inspector.png"),1000,680,144);
        if(categoriesGrid.ActualHeight<125||categoriesGrid.Columns[0].ActualWidth<195||inspectorHost.ActualHeight<100)throw new Exception("Compact layout lost inspector or table.");
        Press(inspectorHost,Key.Escape,Keyboard.PreviewKeyDownEvent);
        if(inspectorMode!=""||Selected.Name!=account)throw new Exception("Closing inspector lost account context.");
        if(!Digest().SequenceEqual(before))throw new Exception("Read-only chart or inspector changed the synthetic database.");
        File.WriteAllLines(System.IO.Path.Combine(folder,"chart-benchmark.txt"),new[]{BenchmarkPlot(31),BenchmarkPlot(3653)});
    }
    static string BenchmarkPlot(int count){
        const int runs=32;var start=new DateTime(2026,1,1);
        var days=Enumerable.Range(0,count).Select(i=>start.AddDays(i)).ToArray();
        var a=Enumerable.Range(0,count).Select(i=>200000L+(i%14)*7500-(i%31)*5081).ToArray();
        int past=count/3;var b=a.Select((v,i)=>i>past?v-40000:v).ToArray();
        var plot=new ForecastPlot();var bmp=new RenderTargetBitmap(1000,180,96,96,PixelFormats.Pbgra32);
        Action render=()=>{plot.Measure(new Size(1000,180));plot.Arrange(new Rect(0,0,1000,180));plot.UpdateLayout();bmp.Render(plot);};
        Action bind=()=>plot.SetDays(days,a,b,100000,days[past],"USD");
        bind();render();var full=new double[runs];var cursor=new double[runs];var timer=new Stopwatch();
        for(int i=0;i<runs;i++){
            timer.Restart();bind();render();timer.Stop();full[i]=timer.Elapsed.TotalMilliseconds;
            int builds=plot.SceneBuilds;timer.Restart();plot.Select((i*103)%count);render();timer.Stop();cursor[i]=timer.Elapsed.TotalMilliseconds;
            if(plot.SceneBuilds!=builds)throw new Exception("Cursor move rebuilt the forecast scene.");
        }
        if(plot.SceneBuilds!=runs+1)throw new Exception("Full repaint benchmark did not execute.");
        Array.Sort(full);Array.Sort(cursor);
        var text=String.Format(CultureInfo.InvariantCulture,"{0} days, 1000 x 180 DIPs, 96 DPI, {1} warm samples. WPF render tier {2}, software RenderTargetBitmap. Full SetDays + geometry + raster median {3:F2} ms, p95 {4:F2} ms. Selection + cached scene raster median {5:F2} ms, p95 {6:F2} ms.",count,runs,RenderCapability.Tier>>16,(full[15]+full[16])/2,full[30],(cursor[15]+cursor[16])/2,cursor[30]);

        plot.SetDays(new[]{start},new[]{-123L},new[]{-123L},0,start,"NZD");render();
        if(plot.LowIndex!=0)throw new Exception("Single negative day lost its low.");
        plot.Clear();render();return text;
    }
 }
}
