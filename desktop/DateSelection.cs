using System;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    // Only an explicit date choice links the two views. Drilling into a payee
    // or a report must not silently set a new Calendar period.
    bool SharedDates {get{return registerScope.SharedDates&&budgetCalendar.IsChecked==true;}}
    void ChooseDates(string label){
        if(label=="Custom dates…"){
            var form=new EntryForm("Choose dates","Show the same inclusive dates in Spending and Bills & Income. The ledger cutoff stays unchanged.");
            string a=registerScope.From,b=registerScope.Through;
            if(a==""||b==""){
                var month=MonthDate(budgetMonth.Text);
                a=Iso(month);b=Iso(month.AddMonths(1).AddDays(-1));
            }
            var first=new DateInput{Name="RangeStart",Text=a};
            var end=new DateInput{Name="RangeEnd",Text=b};
            form.Field("_From",first);form.Field("_Through",end);
            form.Finish("Apply dates",()=>{
                var from=InputDate(first);var to=InputDate(end);
                ValidateDates(from,to);
                return ()=>ApplyDates("",from,to);
            });
            Present(form);return;
        }
        string startDate="",endDate="";
        if(label=="Since payday"){
            if(Selected==null||!CashKind(Selected.Type))throw new Exception("Choose a cash account to filter by payday.");
            endDate=asOf.Text;
            var cycle=Core.Dict(AccountAction(Selected.Id,"bill_check","as_of",endDate)["check"]);
            startDate=(string)cycle["start"];
        }else if(label=="Budget period"){
            var bounds=ForStartMonth(BudgetFirst(),budgetDay);
            startDate=(string)bounds["start"];endDate=(string)bounds["end"];
        }else if(label!="All dates"){
            var dates=RegisterDatesFor(label,AkahuReader.Today);
            startDate=Iso(dates[0]);endDate=Iso(dates[1]);
        }
        ApplyDates(label,startDate,endDate);
    }
    static void ValidateDates(string from,string through){
        int days=(BudgetDate(through)-BudgetDate(from)).Days+1;
        if(days<1||days>3660)throw new Exception("Choose 1 to 3,660 days, with the start date first.");
    }
    void ApplyDates(string label,string from,string through){
        if(from!="")ValidateDates(from,through);
        registerScope.From=from;registerScope.Through=through;
        registerScope.Preset=from==""?"":label;
        registerScope.SharedDates=from!="";
        registerScope.UseBudget=false;
        ApplySearch();
        if(tabs.SelectedIndex==2)RefreshForecast();
    }
    void DateMenu(ContextMenu menu){
        menu.Items.Add(new Separator());
        foreach(string option in RegisterDates){
            string label=option;
            if(label=="Since payday"&&(Selected==null||!CashKind(Selected.Type)))continue;
            if(label=="Today")continue;
            if(label=="All dates"){
                Offer(menu,"Reset dates",()=>ChooseDates(label));continue;
            }
            if(label=="Next 7 days"||label=="Yesterday"||label=="Month to date"||label=="Custom dates…")
                menu.Items.Add(new Separator());
            Offer(menu,label,()=>ChooseDates(label),SharedDates&&registerScope.Preset==label);
        }
    }
    void StepDates(int direction){
        var a=BudgetDate(registerScope.From);var b=BudgetDate(registerScope.Through);
        var length=(b-a).Days+1;
        if(a.Day==1&&b==a.AddMonths(1).AddDays(-1)){
            a=a.AddMonths(direction);b=a.AddMonths(1).AddDays(-1);
        }else{a=a.AddDays(direction*length);b=b.AddDays(direction*length);}
        ApplyDates("",Iso(a),Iso(b));
    }
 }
}
