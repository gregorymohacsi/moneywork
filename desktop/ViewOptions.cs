using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    readonly TextBlock calendarContext=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,0,0)};
    bool updatingView;
    void ViewOptions(bool calendarOptions){
        RequireAccount();bool manual=calendarOptions && budgetCalendar.IsChecked!=true;
        var f=new EntryForm(calendarOptions?"Forecast settings":"Budget period and reserve","Applies to the current view. Use Budget → Save view to remember budget settings.");
        var mode=Choice("ForecastMode",new[]{"Budget actuals","Manual opening"},manual?"Manual opening":"Budget actuals");
        var month=new TextBox{Name="ViewMonth",Text=budgetMonth.Text};var cut=new DateInput{Name="ViewCutoff",Text=asOf.Text};
        var from=new DateInput{Name="ManualStart",Text=start.Text};var cash=new TextBox{Name="ManualCash",Text=opening.Text};
        var reserve=new TextBox{Name="ViewReserve",Text=manual?buffer.Text:cashBuffer.Text};
        var compare=new ComboBox{Name="ViewScenario",DisplayMemberPath="Name",ItemsSource=variants.ItemsSource,SelectedItem=CurrentVariant};
        if(calendarOptions)f.Field("_Balance source",mode);
        f.Field(FixedBudget&&!calendarOptions?"_Start month (YYYY-MM)":"_Budget month (YYYY-MM)",month);f.Field("_Actuals through (YYYY-MM-DD)",cut);
        if(calendarOptions){f.Field("Manual _start (YYYY-MM-DD)",from);f.Field("_Opening cash (NZD)",cash);}
        f.Field("Cash _reserve (NZD)",reserve);if(calendarOptions)f.Field("_Compare with",compare);
        Action sync=()=>{
            bool assumed=Equals(mode.SelectedItem,"Manual opening");
            f.ShowField(month,!assumed);f.ShowField(cut,!assumed);
            if(calendarOptions){f.ShowField(from,assumed);f.ShowField(cash,assumed);}
            reserve.Text=assumed?buffer.Text:cashBuffer.Text;
        };
        mode.SelectionChanged+=(s,e)=>sync();sync();
        f.Finish("Apply view",()=>{
            bool assumed=calendarOptions && Equals(mode.SelectedItem,"Manual opening");
            long reserveCents=(long)(InputAmount(reserve,true)*100);
            var selected=calendarOptions?compare.SelectedItem as Variant:CurrentVariant;
            long variant=selected==null?0:selected.Id;
            string first=null,asAt=null;long openingCents=0;
            if(assumed){
                first=InputDate(from);if(!first.EndsWith("-01"))throw new Exception("Choose the first day of a month.");
                decimal signed;if(!decimal.TryParse(cash.Text.Trim(),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out signed)||
                    decimal.Round(signed,2)!=signed||Math.Abs(signed)>long.MaxValue/100m)throw new Exception("Enter the opening balance in dollars and cents.");
                openingCents=(long)(signed*100);
                Core.Call(Core.Req("forecast","id",Selected.Id,"opening",openingCents,"start",first,"end",first,"scenario_id",variant));
            }else{
                DateTime d;if(!DateTime.TryParseExact(month.Text.Trim(),"yyyy-MM",CultureInfo.InvariantCulture,DateTimeStyles.None,out d))throw new Exception("Enter the month as YYYY-MM.");
                first=d.ToString("yyyy-MM-01");asAt=InputDate(cut);
                Core.Call(Core.Req("budget_workspace","id",Selected.Id,"month",first,"as_of",asAt,"buffer",reserveCents,"scenario_id",variant));
            }
            return ()=>Safe(()=>{
                updatingView=true;
                try{
                    if(calendarOptions)budgetCalendar.IsChecked=!assumed;
                    if(assumed){start.Text=first;opening.Text=AmountText(openingCents);buffer.Text=AmountText(reserveCents);}
                    else{budgetMonth.Text=first.Substring(0,7);asOf.Text=asAt;cashBuffer.Text=AmountText(reserveCents);}
                    if(calendarOptions)variants.SelectedItem=selected;
                }finally{updatingView=false;}
                if(!assumed&&selection!=null&&selection.Month!=null){ReadMonthPlans();SaveBudgetSelection();}
                if(calendarOptions){calendarVisited=true;tabs.SelectedIndex=2;RefreshForecast();}else{tabs.SelectedIndex=0;RefreshBudget();}
            });
        });Present(f);
    }
 }
}
