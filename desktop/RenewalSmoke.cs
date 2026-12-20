using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    static void ExerciseRenewalWatch(string folder){
        var old=Core.Db;
        string file=Path.Combine(Path.GetTempPath(),"Moneywork-Watch-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;
        try {
            w=App.OpenFixtureThroughWelcome(file,true);
            w.CreatePriceHistory();w.Close();
            var before=Digest();
            w=App.OpenFixtureThroughWelcome(file,false);
            w.ChooseFixtureAccount("Fictional everyday");w.PaydayPeriod("2027-03-17","100");
            w.InspectPriceWatch(folder);
            Check(before.SequenceEqual(Digest()),"Weekly price review or navigation wrote to the ledger.");
            File.Copy(file,Path.Combine(folder,"walkthrough","Fictional-renewal.sqlite"),true);
        }finally{if(w!=null)w.Close();Core.Db=old;File.Delete(file);}
    }

    void CreatePriceHistory(){
        MakeCashAccount("2027-01-01","1000");
        Core.Call(Core.Req("new_account","name","Fictional reserve","kind","Savings","date","2027-01-01","amount","800"));
        LoadAccounts();ChooseFixtureAccount("Fictional everyday");PaydayPeriod("2027-03-17","100");
        var f=BillEditor(this,null);
        ((TextBox)f.FieldControl("Description")).Text="Fictional car cover";
        ((TextBox)f.FieldControl("First date")).Text="2027-01-15";
        ((TextBox)f.FieldControl("Amount (negative for bill)")).Text="-90";
        ((ComboBox)f.FieldControl("Budget category")).Text="Transport / Insurance";
        ((ComboBox)f.FieldControl("Frequency")).SelectedItem="monthly";Click(f,"_Save");
        CalendarBill("2027-03-12","Fictional lessons","-40","Education");
        var ids=new List<long>();
        Action<string,string,string,string> post=(day,payee,amount,cat)=>{
            ids.Add(Core.Num(Core.Dict(Core.Call(Core.Req("add_entry","id",Selected.Id,"date",day,
                "payee",payee,"category",cat,"amount",amount)))["id"]));
        };
        for(int i=1;i<=3;i++){
            string month="2027-0"+i+"-";
            post(month+"15","Sample insurer",i==3?"-102":"-90","Transport / Insurance");
            post(month+"14","Sample power",new[]{"-55","-73","-81"}[i-1],"Utilities / Power");
            post(month+"13","Sample music",i==3?"-21.49":"-19.99","Subscriptions");
        }
        post("2027-03-12","Fictional lessons","-40","Education");
        Core.Call(Core.Req("add_entry","id",2,"date","2027-03-15","payee","Sample insurer","category","Transport / Insurance","amount","-222"));
        Core.Call(Core.Req("finish_statement","id",1,"start","2027-01-01","end","2027-03-17",
            "opening","1000","closing","407.53","cleared",ids.ToArray()));
        LoadAccounts();ChooseFixtureAccount("Fictional everyday");
        var bills=OccurrenceWindow();
        Field(bills,"DueFrom").Text="2027-01-01";Field(bills,"DueEnd").Text="2027-03-17";Click(bills,"_Load dates");
        var due=Controls<DataGrid>(bills).Single(g=>g.Name=="DueList");
        var offers=Controls<DataGrid>(bills).Single(g=>g.Name=="PossiblePostings");
        foreach(var day in new[]{"2027-01-15","2027-02-15","2027-03-12"}){
            due.SelectedItem=due.Items.Cast<Occurrence>().Single(x=>x.Date==day);
            offers.SelectedItem=offers.Items.Cast<BillMatch>().Single(x=>x.Date==day);
            Click(bills,"_Match selected posting");
        }
        bills.Close();
    }

    void InspectPriceWatch(string folder){
        Check(Selected.Balance==40753,"Unexpected price fixture balance.");
        tabs.SelectedIndex=1;SetRegisterScope(new RegisterScope{Status="All"},"hidden");
        InvokeMenu(this,"_Weekly review…");
        var grid=WeeklyGrid();
        var items=grid.Items.Cast<WeeklyItem>().ToArray();
        Check(items.Length==2&&items[0].Status=="Overdue"&&items[0].Amount==-90m&&items[0].Kind=="bill"&&
            items[1].Kind=="price_change"&&items[1].Amount==1.50m,"Watch duplicated, auto-matched or exposed variable utilities.");
        Func<string,string> text=name=>Controls<TextBlock>(weeklyWindow).Single(t=>t.Name==name).Text;
        Check(text("PriceChange").Contains("$90.00  →  $102.00")&&text("PriceChange").Contains("+$12.00")&&
            text("PriceEstimate").Contains("$120.00 extra in 2027")&&text("PriceEstimate").Contains("$144.00 over the next 12 payments"),"Wrong annual estimate.");
        var root=(FrameworkElement)weeklyWindow.Content;
        foreach(int dpi in new[]{96,120,144}){
            int width=dpi==96?828:690,height=dpi==96?438:364;
            RenderElement(root,Path.Combine(folder,"118-renewal-"+dpi+".png"),width,height,dpi);
            var last=Controls<Button>(weeklyWindow).Single(b=>b.Name=="WatchPayment2");
            Check(grid.ActualHeight>55&&last.TranslatePoint(new Point(last.ActualWidth,last.ActualHeight),root).Y<height-30&&
                last.TranslatePoint(new Point(last.ActualWidth,0),root).X<width,"Watch evidence crowded out at "+dpi);
        }
        var pages=Controls<TabControl>(weeklyWindow).Single(t=>t.Name=="WeeklyPages");
        Press((TabItem)pages.Items[0],Key.Right,Keyboard.PreviewKeyDownEvent);
        Check(WeeklyGrid().Items.Count==1&&((WeeklyItem)WeeklyGrid().Items[0]).Status=="Matched"&&
            !Controls<Button>(weeklyWindow).Any(b=>b.Name.StartsWith("WatchPayment")),"Resolved status or stale payment links.");
        Press((TabItem)pages.Items[1],Key.Left,Keyboard.PreviewKeyDownEvent);
        Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        var due=Controls<DataGrid>(weeklyBillWindow).Single(g=>g.Name=="DueList");
        var bill=(Occurrence)due.SelectedItem;
        Check(due.Items.Count==1&&bill.Name=="Fictional car cover"&&bill.Date=="2027-03-15"&&bill.Status=="Unreviewed"&&
            bill.Amount==-90m&&!bill.Entry.HasValue,"Possible rise changed bill or navigated to another occurrence.");
        weeklyBillWindow.Close();
        for(int i=2;i>=0;i--){
            InvokeMenu(this,"_Weekly review…");
            var link=Controls<Button>(weeklyWindow).Single(b=>b.Name=="WatchPayment"+i);
            Activate(link);
            Check(weeklyWindow==null&&tabs.SelectedIndex==1&&Selected.Id==1&&((Row)register.SelectedItem).Id==1+i*3&&
                ((Row)register.SelectedItem).Payment==(i==2?102m:90m),"Wrong payment evidence.");
            if(i==2)RenderElement((FrameworkElement)Content,Path.Combine(folder,"119-renewal-source.png"),1110,640,96);
        }
        InvokeMenu(this,"_Weekly review…");grid=WeeklyGrid();grid.SelectedIndex=1;
        Check(text("PriceChange").Contains("+$1.50")&&text("PriceEstimate").Contains("$15.00 extra"),"Standalone watch does not use the selected price.");
        RenderElement((FrameworkElement)weeklyWindow.Content,Path.Combine(folder,"120-renewal-standalone.png"),828,438,120);
        Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(weeklyWindow==null&&((Row)register.SelectedItem).Id==9,"Standalone watch missed original payment.");
        InvokeMenu(this,"_Weekly review…");
        var end=Field(weeklyWindow,"WeekEnding");end.Text="2027-03-24";
        Check(!Controls<Button>(weeklyWindow).Any(b=>b.Name.StartsWith("WatchPayment")),"Stale links during period edit.");
        Press(end,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(WeeklyGrid().Items.Count==1&&((WeeklyItem)WeeklyGrid().Items[0]).PriceWatch==null,"Alert repeated in another week or overdue disappeared.");
        weeklyWindow.Close();
    }
 }
}
