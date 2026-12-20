using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Web.Script.Serialization;

namespace Moneywork {
 partial class MainWindow {
    void ReviewRate(string amount){
        if(inAnnual)Press(annualGrid,Key.F2,Keyboard.PreviewKeyDownEvent);
        else Press(categoriesGrid,Key.F2,Keyboard.PreviewKeyDownEvent);
        var value=Field(openEntry,"TargetAmount");
        Check(FocusManager.GetFocusedElement(openEntry)==value,"Target entry lost initial focus.");
        value.Text=amount;
        Combo(openEntry,"TargetPeriod").SelectedItem="From this month onward";
        Check(value.Text==amount,"Changing scope discarded the typed amount.");
        Click(openEntry,"Preview change...");
        Check(openEntry!=null&&openEntry.Title=="Review recurring target","Target preview did not open.");
        CheckReviewFocus();
    }
    void CaptureRate(string folder){
        var content=(FrameworkElement)openEntry.Content;
        content.Measure(new Size(510,Double.PositiveInfinity));
        int height=(int)Math.Ceiling(content.DesiredSize.Height);
        Check(height<420,"Review too tall on a short display.");
        foreach(int dpi in new[]{96,120,144}){
            RenderElement(content,Path.Combine(folder,"rate-preview-"+dpi+".png"),510,height,dpi);
            foreach(var b in Controls<TextBlock>(openEntry).Where(t=>t.Visibility==Visibility.Visible&&t.ActualHeight>0)){
                var p=b.TranslatePoint(new Point(),content);
                Check(p.Y>=-1&&p.Y+b.ActualHeight<=height+1&&p.X>=-1&&p.X+b.ActualWidth<=511,"Clipped preview text "+b.Text);
            }
        }
        string text=String.Join(" ",Controls<TextBlock>(openEntry).Select(t=>t.Text));
        foreach(var proof in new[]{"March 2027","October 2027","November 2027","$120.00","$45.00","$0.00","$1,005.00","$1,077.00",RateScopeNote})
            Check(text.Contains(proof),"Missing target preview evidence "+proof);
    }
    void CheckRate(bool applied){
        var row=AnnualRow(Cover);
        var values=new long[]{9000,9000,10200,10200,10200,4500,10200,0,10200,10200,12000,12000};
        if(!applied)for(int i=2;i<10;i++)if(values[i]==10200)values[i]=9000;
        Check(row.Cells.Select(v=>Core.Num(v.Planned)).SequenceEqual(values)&&Core.Num(row.Total.Planned)==values.Sum(),"Dated target columns or sum disagree.");
        Check(row.Cells[2].Source==(applied?"recurring":"monthly_default")&&row.Cells[7].Source=="this_month"&&row.Cells[10].Source=="recurring","Inheritance lost.");
        Check(Core.Num(AnnualRow("Surplus").Total.Actual)==839915,"Posted annual result changed.");
        AssertBillUntouched();
    }
    void SetRates(string folder,string copy){
        PrepareAnnual();
        categoriesGrid.SelectedItem=MonthlyRow(Cover);
        ReviewRate("120");Click(openEntry,"Apply target");
        Check(openEntry==null&&MonthlyRow(Cover).Planned==120&&MonthlyRow(Cover).TargetBasis=="Recurring","Monthly recurring target failed.");
        InvokeMenu(this,"_Annual budget");
        foreach(int m in new[]{5,7}){
            SelectMonthCell(AnnualRow(Cover),m);Press(annualGrid,Key.F2,Keyboard.PreviewKeyDownEvent);
            Field(openEntry,"TargetAmount").Text=m==5?"45":"0";Click(openEntry,"Save target");
        }
        CheckRate(false);
        SelectMonthCell(AnnualRow(Cover),2);
        var before=Digest();ReviewRate("102");CaptureRate(folder);
        Click(openEntry,"Cancel");
        Check(before.SequenceEqual(Digest())&&SelectedMonth.Code=="2027-03-01"&&SelectedLine.Category==Cover,"Cancel wrote or changed the current month.");
        File.Copy(Core.Db,Path.Combine(copy,"Fictional-rates-before.sqlite"),true);
        ReviewRate("102");Click(openEntry,"Apply target");
        Check(openEntry==null&&SelectedMonth.Code=="2027-03-01","Annual review did not return to March.");
        CheckRate(true);
        foreach(int dpi in new[]{96,144}){
            RenderElement((FrameworkElement)Content,Path.Combine(folder,dpi==96?"rate-annual.png":"rate-annual-144.png"),1580,830,dpi);
            var bottom=annualGrid.ItemContainerGenerator.ContainerFromItem(AnnualRow("Surplus")) as DataGridRow;
            Check(bottom!=null&&bottom.TranslatePoint(new Point(0,bottom.ActualHeight),annualViewport).Y<=annualViewport.ActualHeight+.5,"Annual result clipped.");
        }
        var row=AnnualRow(Cover);
        var years=row.Cells.Select(c=>Core.Num(c.Planned)).ToArray();var total=Core.Num(row.Total.Planned);
        Press(annualGrid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        var march=MonthlyRow(Cover);
        Check(!inAnnual&&budgetMonth.Text=="2027-03"&&march.TargetBasis=="Recurring"&&march.Planned==102&&march.Actual==90,"March drill lost target or actual.");
        AnnualShot(folder,"rate-march",120,1250);
        File.WriteAllText(Path.Combine(folder,"rate-native.json"),new JavaScriptSerializer().Serialize(new{
            months=years,annual=total,march_plan=march.Planned*100,march_actual=march.Actual*100}));
    }
    public static void ExerciseBudgetRates(string folder){
        var old=Core.Db;var copy=Directory.CreateDirectory(Path.Combine(folder,"walkthrough")).FullName;
        string file=Path.Combine(Path.GetTempPath(),"Moneywork-Rates-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(file,true);w.SetRates(folder,copy);w.Close();
            var bytes=Digest();w=App.OpenFixtureThroughWelcome(file,false);
            InvokeMenu(w,"_Annual budget");w.CheckRate(true);Activate(w.yearNext);
            Check(Core.Num(w.AnnualRow(Cover).Total.Planned)==144000,"Later rate lost across year boundary.");
            Activate(w.yearPrevious);
            w.SelectMonthCell(w.AnnualRow(Cover),7);
            Press(w.annualGrid,Key.Delete,Keyboard.PreviewKeyDownEvent);
            Check(Controls<TextBlock>(w.openEntry).Any(t=>t.Text.Contains("$0.00")&&t.Text.Contains("$102.00")),"Reset did not show the dated rate.");
            Click(w.openEntry,"Cancel");
            Check(bytes.SequenceEqual(Digest()),"Reopen or preview wrote to the file.");
            File.Copy(file,Path.Combine(copy,"Fictional-rates.sqlite"),true);
            w.AnnualContext("Target history and undo...");Click(w.openEntry,"Review undo...");Click(w.openEntry,"Undo edit");
            w.CheckRate(false);
            File.Copy(file,Path.Combine(copy,"Fictional-rates-undo.sqlite"),true);
        }finally{if(w!=null)w.Close();Core.Db=old;File.Delete(file);}
        ExerciseAnnualView(folder);
    }
 }
}
