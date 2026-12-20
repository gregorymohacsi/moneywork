using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    // Reuse the reopened rate fixture, with its under-spend, future rate,
    // explicit zero and missing January. No budgets are written by this probe.
    public static void ExerciseAnnualView(string folder){
        var old=Core.Db;
        string file=Path.Combine(folder,"walkthrough","Fictional-rates.sqlite");
        Check(File.Exists(file),"Run --smoke rates to create the fictional insurance fixture first.");
        MainWindow w=null;
        try{
            Core.Db=file;var original=Digest();
            w=App.OpenFixtureThroughWelcome(file,false);
            InvokeMenu(w,"_Annual budget");
            w.SelectMonthCell(w.AnnualRow(Cover),2);w.FocusAnnual();
            w.CheckRate(true);
            Check(w.fullResult.Text=="+$10,683.00"&&w.postedResult.Text=="+$8,399.15","Incorrect planned or posted result.");
            foreach(int dpi in new[]{96,144}){
                w.AnnualViewShot(folder,"annual-view",dpi,1440,765);
                w.AnnualViewShot(folder,"annual-short",dpi,912,554);
            }
            w.VerifyAnnualDetails(folder);
            w.Close();w=null;
            Check(original.SequenceEqual(Digest()),"Inspecting the annual view changed the file.");
            File.WriteAllText(Path.Combine(folder,"annual-view.sha256"),BitConverter.ToString(original).Replace("-",""));
        }finally{if(w!=null)w.Close();Core.Db=old;}
    }

    void AnnualViewShot(string folder,string name,int dpi,int width,int height){
        var surface=(FrameworkElement)Content;
        surface.Measure(new Size(width,height));surface.Arrange(new Rect(0,0,width,height));surface.UpdateLayout();
        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        RenderElement(surface,Path.Combine(folder,name+"-"+dpi+".png"),width,height,dpi);
        Check(SelectedLine.Category==Cover&&SelectedMonth.Code=="2027-03-01","A resize changed the selected cell.");
        foreach(var figure in new[]{fullResult,postedCutoff,postedResult}){
            var point=figure.TranslatePoint(new Point(),surface);
            Check(point.Y>=0&&point.Y+figure.ActualHeight<=height&&point.X>=0&&point.X+figure.ActualWidth<=width&&figure.ActualHeight>=15,
                "Pinned result clipped in "+name);
        }
        var cell=YearCell.Column.GetCellContent(SelectedLine);
        var origin=cell.TranslatePoint(new Point(),annualGrid);
        Check(origin.X>=annualGrid.Columns[0].ActualWidth+annualGrid.Columns[1].ActualWidth-1&&origin.X+cell.ActualWidth<=annualGrid.ActualWidth+1,
            "Resizing hid the month behind a frozen column.");
        var bottom=annualGrid.ItemContainerGenerator.ContainerFromItem(AnnualRow("Surplus")) as DataGridRow;
        Check(bottom!=null&&bottom.TranslatePoint(new Point(0,bottom.ActualHeight),annualViewport).Y<=annualViewport.ActualHeight+.5,
            "Budget result clipped in "+name);
        if(annualDetails.Visibility!=Visibility.Visible)return;
        var edge=annualDetails.TranslatePoint(new Point(),surface);
        Check(edge.X>=annualGrid.TranslatePoint(new Point(annualGrid.ActualWidth,0),surface).X&&edge.X+annualDetails.ActualWidth<=width&&
            annualDetailsScroll.ComputedHorizontalScrollBarVisibility!=Visibility.Visible,"Details occluded the grid.");
        Check(annualDetailsScroll.ScrollableHeight<1,"Details did not fit the short window.");
    }

    void VerifyAnnualDetails(string folder){
        Check(annualDetails.Visibility==Visibility.Collapsed&&postedCutoff.Text=="Posted through 2027-11-15","Default pane or cutoff.");
        var gridCommands=annualGrid.ContextMenu.Items.OfType<MenuItem>().ToList();
        foreach(string key in new[]{"F4","F2","Ctrl+M","Enter","Shift+Enter","Ctrl+G","Space","Delete"})
            Check(gridCommands.Any(m=>m.InputGestureText==key),"Missing context gesture "+key);
        var menu=Controls<Menu>(this).Single().Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"B_udget"));
        foreach(string key in new[]{"F4","Ctrl+G","F2","Ctrl+M","Enter"})
            Check(menu.Items.OfType<MenuItem>().Any(m=>m.InputGestureText==key),"Missing Budget menu gesture "+key);
        Func<int,string> coverage=i=>((TextBlock)((StackPanel)annualGrid.Columns[i+2].Header).Children[1]).Text;
        Check(coverage(0)=="No data"&&coverage(1)==""&&coverage(10)=="Partial"&&coverage(11)=="Future","Coverage labels changed.");
        Check(AutomationProperties.GetHelpText((FrameworkElement)annualGrid.Columns[3].Header).Contains("reconciled"),"Missing accessible coverage.");
        Check(annualTree.Where(r=>r.IsGroup).All(r=>r.Caption.Bottom!="Subtotal"),"Repeated group description.");
        long posting=SelectedLine.Cells[2].PostingIds.Single();
        AnnualShortcut(Key.F4,ModifierKeys.None);
        Check(annualDetails.Visibility==Visibility.Visible&&detailPeriod.Text=="March 2027"&&detailPath.Text==Cover&&detailScope.Text=="Baseline"&&
            detailPlan.Text=="$102.00"&&detailActual.Text=="$90.00"&&detailOrigin.Text=="Recurring from March 2027"&&
            detailCoverage.Text.Contains("reconciled")&&annualPostings.Visibility==Visibility.Visible,"March evidence lost.");
        foreach(int dpi in new[]{96,144}){
            AnnualViewShot(folder,"annual-details",dpi,1560,765);
            AnnualViewShot(folder,"annual-details-short",dpi,912,554);
        }
        Activate(annualDetailsClose);
        Check(annualDetails.Visibility==Visibility.Collapsed&&FocusManager.GetFocusedElement(this) is DataGridCell&&annualIndex==2,"Close lost the cell.");
        InvokeMenu(this,"Annual cell deta_ils");
        Check(annualDetails.Visibility==Visibility.Visible,"Budget menu did not open Details.");
        Press(annualGrid,Key.Escape,Keyboard.PreviewKeyDownEvent);
        Check(inAnnual&&annualDetails.Visibility==Visibility.Collapsed,"Escape left the sheet.");
        AnnualContext("Cell details");
        Check(annualDetails.Visibility==Visibility.Visible,"Context menu did not open Details.");
        SelectMonthCell(AnnualRow(Cover),7);annualGrid.UpdateLayout();
        var zero=YearCell.Column.GetCellContent(SelectedLine);
        var mark=VisualControls<System.Windows.Shapes.Path>(zero).Single(p=>p.Name=="OverrideMark");
        Check(detailPlan.Text=="$0.00"&&detailOrigin.Text.Contains("override")&&mark.Visibility==Visibility.Visible,"Zero override lost its source or marker.");
        SelectMonthCell(AnnualRow(Cover),0);
        Check(detailActual.Text=="Unavailable"&&annualPostings.Visibility==Visibility.Collapsed,"January missing activity was inferred.");
        SelectMonthCell(AnnualRow(Cover),10);
        Check(detailActual.Text=="$0.00"&&detailCoverage.Text.Contains("Incomplete"),"Partial zero lost.");
        SelectMonthCell(AnnualRow(Cover),11);
        Check(detailActual.Text=="Unavailable"&&detailCoverage.Text.Contains("cutoff"),"December future status lost.");
        SelectMonthCell(AnnualRow(Cover),2);
        Activate(annualDetailsToggle);
        Check(annualDetails.Visibility==Visibility.Collapsed&&annualIndex==2,"Toolbar lost context.");
        InvokeMenu(this,"Annual chart");
        AnnualShortcut(Key.F4,ModifierKeys.None);
        Check(FocusManager.GetFocusedElement(this)==annualPlot&&annualDetails.Visibility==Visibility.Visible,"Details lost chart focus.");
        Press(annualPlot,Key.Right,Keyboard.KeyDownEvent);
        Check(detailPeriod.Text=="April 2027"&&annualIndex==3&&annualPlot.Index==3,"Chart selection lost sync.");
        Press(annualPlot,Key.Left,Keyboard.KeyDownEvent);
        AnnualViewShot(folder,"annual-details-chart",144,912,554);
        Press(annualPlot,Key.Escape,Keyboard.KeyDownEvent);
        AnnualShortcut(Key.F4,ModifierKeys.None);
        Check(annualDetails.Visibility==Visibility.Collapsed&&FocusManager.GetFocusedElement(this) is DataGridCell,"F4 lost grid focus.");
        Activate(annualDetailsToggle);Activate(annualPostings);
        var grid=Controls<DataGrid>(inspectorHost).Single(d=>d.Name=="BudgetPostingRows");
        var source=grid.Items.Cast<BudgetPosting>().Single();
        Check(!inAnnual&&source.Id==posting&&source.Amount==-90&&budgetMonth.Text=="2027-03","Details did not drill to the exact posting.");
        InvokeMenu(this,"_Annual budget");
        Check(annualDetails.Visibility==Visibility.Collapsed,"Details unexpectedly persisted.");
    }
 }
}
