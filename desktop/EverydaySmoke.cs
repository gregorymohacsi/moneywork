using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Collections.ObjectModel;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Path=System.IO.Path;

namespace Moneywork {
 partial class MainWindow {
    internal static void ExerciseEveryday(string folder){
        var prior=Core.Db;
        MainWindow w=null;
        try{
            var file=Path.Combine(folder,"Fictional-everyday.sqlite");
            w=App.OpenFixtureThroughWelcome(file,true);
            w.EverydayJourney(folder);
            w.Close();
            w=App.OpenFixtureThroughWelcome(file,false);
            var v=Core.Dict(AccountAction(w.Selected.Id,"spending_outlook","as_of","2026-12-18","buffer","500")["outlook"]);
            Check(Core.Num(Core.Dict(v["margin"])["room_cents"])==103001,"Reopened amount differs.");
            Check(Core.Num(Core.Dict(v["check"])["paid_total"])==30000,"Confirmed insurance not retained.");
            w.CalendarPeriod("2026-12","2026-12-18");
            string[] bills={"Internet","Mobile","Swimming","Subscriptions","School","Home loan","Rates","Gym","Water"};
            for(int i=0;i<bills.Length;i++)w.CalendarBill("2026-12-"+(20+i),bills[i],"-10","Household / Power");
            w.tabs.SelectedIndex=4;w.BuildHome();
            Check(Controls<CheckBox>(w.home).Count(b=>b.Name=="BillSeen")==11,"Missing bill ticks.");
            Check(Controls<TextBlock>(w.home).Count(t=>t.Text=="Seen in bank")==1,"Repeated bill headings.");
            RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"long-list.png"),1120,810);
            Func<ScrollViewer> list=()=>Controls<ScrollViewer>(w.home).Single(s=>s.Name=="OpenBills");
            list().ScrollToBottom();list().UpdateLayout();
            var last=Controls<CheckBox>(w.home).Last(b=>b.Name=="BillSeen");
            last.IsChecked=true;last.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"last-bill.png"),1120,810);
            Check(list().VerticalOffset>0&&Controls<CheckBox>(w.home).Last(b=>b.Name=="BillSeen").IsChecked==true,
                "Lost the last bill when updating a long list.");
        }finally{if(w!=null)w.Close();Core.Db=prior;}
    }
    void EverydayJourney(string folder){
        const string day="2026-12-18";
        MakeCashAccount("2026-09-01","3000");
        long id=Selected.Id;
        for(int i=0;i<8;i++){
            string date=BudgetDate(day).AddDays(-7*i).ToString("yyyy-MM-dd");
            Core.Call(Core.Req("add_entry","id",id,"date",date,"payee","Town market","category","Household / Groceries","amount","-70"));
            Core.Call(Core.Req("add_entry","id",id,"date",date,"payee","Fuel station","category","Transport / Fuel","amount","-35"));
        }
        LoadAccounts();CalendarPeriod("2026-12",day);
        CalendarBill("2026-12-19","Insurance","-300","Insurance");
        CalendarBill("2026-12-23","Power","-100","Household / Power");
        CalendarBill("2026-12-22","Food box","-25","Household / Groceries");
        var view=Core.Dict(AccountAction(id,"bill_check","as_of",day)["check"]);
        AccountAction(id,"update_bill_check","as_of",day,"stamp",view["stamp"],"approve",true,"decision",new {kind="dates",start="2026-12-17",next="2027-01-02"});
        var fallback=BankReview(new[]{"Unfamiliar.png"},new[]{"Order receipt\nTotal $17.20\nReference 020238\nCharged to card"});
        var other=(ObservableCollection<BankLine>)Controls<DataGrid>(fallback).Single().ItemsSource;
        Check(other.Count==1&&other[0].State=="Review"&&Field(fallback,"ScreenBalance").Text==""&&!Controls<Button>(fallback).Single(b=>b.Name=="ScreenSave").IsEnabled,"Unknown layout trusted.");
        RenderElement((FrameworkElement)fallback.Content,Path.Combine(folder,"unfamiliar.png"),1030,550);
        fallback.Close();
        var screen=BankReview(new[]{"Fictional.png"},new[]{"Summary\nToday $1,860.00\nCARD 1234 Insurance $300.00\nCARD 1234 City Pharmacy $19.99\nPending\nYesterday $2,160.00"});
        var grid=Controls<DataGrid>(screen).Single();
        var rows=(ObservableCollection<BankLine>)grid.ItemsSource;
        Check(rows.Count==2&&rows[0].State=="Review"&&rows[1].State=="Pending"&&Field(screen,"ScreenBalance").Text=="$1,860.00","Missing sign or status.");
        rows[0].State="Posted";rows[0].Category="Insurance";grid.Items.Refresh();
        Click(screen,"Check against register");
        var save=Controls<Button>(screen).Single(b=>b.Name=="ScreenSave");
        var link=Controls<CheckBox>(screen).Single(b=>b.Name=="ScreenLinks");
        Check(!save.IsEnabled&&link.Visibility==Visibility.Visible&&grid.IsReadOnly,"Missing confirmation.");
        link.IsChecked=true;
        Controls<CheckBox>(screen).Single(b=>b.Name=="ScreenApproval").IsChecked=true;
        Check(save.IsEnabled,"Save is still blocked.");
        RenderElement((FrameworkElement)screen.Content,Path.Combine(folder,"bank.png"),1030,550);
        Click(screen,"Save update");
        LoadAccounts();CalendarPeriod("2026-12",day);tabs.SelectedIndex=4;BuildHome();
        Check(Core.Num(homeBillCheck["balance"])==186000&&Core.Num(homeBillCheck["reserved"])==12500,"Posted balance or reserve changed.");
        var checks=Controls<Expander>(this).Single(x=>x.Name=="CashChecks");
        Check(!checks.IsExpanded&&((TextBlock)checks.Header).Text.Contains("Pending $19.99"),"Pending charge missing from summary.");
        Check(Controls<TextBlock>(this).Any(t=>t.Text==Core.Money(103001L)),"No provisional amount on Overview.");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"overview.png"),1270,840);
        checks.IsExpanded=true;
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"checks.png"),1270,920);
        Func<CheckBox> food=()=>Controls<CheckBox>(home).Single(b=>b.Name=="BillSeen"&&System.Windows.Automation.AutomationProperties.GetName(b).Contains("Food box"));
        for(int i=0;i<2;i++){
            var tick=food();tick.IsChecked=!tick.IsChecked;tick.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            bool seen=i==0;
            Check(food().IsChecked==seen&&Controls<TextBlock>(home).Any(t=>t.Text=="Still reserved")==seen,"Bill tick and status disagree.");
            Check(Core.Num(homeBillCheck["balance"])==186000&&Core.Num(homeBillCheck["reserved"])==12500&&
                Core.Num(homeBillCheck["cash_after_bills"])==173500&&Core.Num(homeBillCheck["paid_total"])==30000,"Seen changed a posted balance or bill reserve.");
            if(seen)RenderElement((FrameworkElement)Content,Path.Combine(folder,"seen.png"),1270,840);
        }
    }
 }
}
