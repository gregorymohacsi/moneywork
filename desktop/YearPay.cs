using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
partial class MainWindow {
    EntryForm smokeSalary;
    static string MonthLabel(object n){return new DateTime(2027,(int)Core.Num(n),1).ToString("MMM");}
    static string PayCaption(Dictionary<string,object> m){
        var t=Core.Dict(m["terms"]);long rate=Core.Num(t["uplift_bps"]);
        string extra=rate==0?"No uplift assumed":(rate/100m).ToString("0.##")+"% illustrative "+MonthLabel(t["uplift_start"])+"-"+MonthLabel(t["uplift_end"]);
        return "Estimate from "+MonthLabel(t["first_month"])+" 2027   /   NZ$"+Core.Num(t["base_dollars"]).ToString("N0")+" base   /   "+extra+"   /   "+Core.Money(Core.Dict(m["base"])["monthly"])+" net per month before uplift";
    }
    void PayDialog(Window owner,YearChoice selected,Action refresh){
        var p=selected.Plan;
        var m=Core.Dict(p["salary"]);var terms=Core.Dict(m["terms"]);
        var form=new EntryForm("Pay assumptions",selected.Caption+"   /   Illustrative NZ salary estimate for 2027. Enter take-home pay directly for other years.");
        if(owner.IsLoaded)form.Owner=owner;
        var gross=new TextBox{Name="AnnualBase",Text=terms["base_dollars"].ToString()};
        var pct=new TextBox{Name="ProjectUplift",Text=(Core.Num(terms["uplift_bps"])/100m).ToString("0.##",CultureInfo.InvariantCulture)};
        Func<string,string,ComboBox> month=(name,key)=>new ComboBox{Name=name,
            ItemsSource=Enumerable.Range(4,9).Select(n=>new DateTime(2027,n,1).ToString("MMMM")).ToList(),
            SelectedIndex=(int)Core.Num(terms[key])-4};
        var start=month("FirstFull","first_month");var from=month("UpliftFrom","uplift_start");var end=month("UpliftThrough","uplift_end");
        form.Field("_Annual base (NZD)",gross);form.Field("_First full month",start);
        form.Field("_Uplift % (unconfirmed)",pct);
        form.Field("Fr_om",from);form.Field("_Through",end);
        var estimate=Label("");estimate.TextWrapping=TextWrapping.Wrap;
        var preview=Btn("_Preview",()=>{});form.Detail(preview);form.Detail(estimate);
        form.Detail(new TextBlock{Text="IRD 2027/28 estimate. Main income M, no student loan, KiwiSaver 3.5%, ACC 1.83% up to $160,244. Averages annual deductions. No payslip guarantee.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)});
        Dictionary<string,object> approved=null;
        Action invalidate=()=>{approved=null;estimate.Text="";};
        gross.TextChanged+=(s,e)=>invalidate();pct.TextChanged+=(s,e)=>invalidate();
        foreach(var c in new[]{start,from,end})c.SelectionChanged+=(s,e)=>invalidate();
        preview.Click+=(s,e)=>{
            invalidate();form.ClearProblem();
            try{
                int dollars;decimal percent;
                if(!Int32.TryParse(gross.Text,out dollars)||!Decimal.TryParse(pct.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out percent)||percent>100m||percent*100m!=Decimal.Truncate(percent*100m))
                    throw new Exception("Enter whole base dollars and up to two decimal places for uplift.");
                var request=new Dictionary<string,object>{{"base_dollars",dollars},{"first_month",start.SelectedIndex+4},{"uplift_bps",(int)(percent*100)},
                    {"uplift_start",percent==0?start.SelectedIndex+4:from.SelectedIndex+4},{"uplift_end",percent==0?12:end.SelectedIndex+4}};
                approved=Core.Dict(AccountAction(0,"preview_salary_edit","plan",selected.Id,"terms",request)["review"]);
                var a=Core.Dict(approved["estimate"]);var b=Core.Dict(a["base"]);
                estimate.Text="Earlier months "+Core.Money(a["original"])+". "+PayCaption(a)+
                    (percent==0?".":". During uplift "+Core.Money(Core.Dict(a["uplifted"])["monthly"])+".")+
                    "\nBase annual deductions: tax "+Core.Money(b["tax"])+", ACC "+Core.Money(b["acc"])+", KiwiSaver "+Core.Money(b["kiwisaver"])+".";
            }catch(Exception ex){approved=null;estimate.Text=ex.Message;}
        };
        form.Finish("Save estimate",()=>{
            if(approved==null)throw new Exception("Preview the revised estimate before saving.");
            AccountAction(0,"save_salary_edit","review",approved,"approve",true);
            return refresh;
        });
        if(App.Smoke)smokeSalary=form;else form.ShowDialog();
    }
}
}