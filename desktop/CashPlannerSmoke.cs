using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    public static void ExerciseCashPlanner(string folder){
        if(!App.Smoke)throw new InvalidOperationException();
        var old=Core.Db;string file=Path.Combine(Path.GetTempPath(),"Moneywork-Cash-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow main=null;
        try{
            main=App.OpenFixtureThroughWelcome(file,true);
            Core.Call(Core.Req("new_account","name","Everyday","kind","Everyday","date","2027-03-01","amount","3220"));
            Core.Call(Core.Req("new_account","name","Rainy day","kind","Savings","date","2027-03-01","amount","1250"));
            var terms=new[]{120000,136000}.Select((n,i)=>new {name=i==0?"ACCIONA base":"ACCIONA uplift",terms=new {base_dollars=n,first_month=4,uplift_bps=i*500,uplift_start=4,uplift_end=12}}).ToArray();
            var review=AccountAction(0,"preview_salary_versions","source",new {year=2027,source_year=2027,text="Income / Salary=5200\nHousehold / Groceries=780"},"category","Income / Salary","options",terms);
            AccountAction(0,"save_salary_versions","review",review["review"],"approve",true);
            Core.Call(Core.Req("finish_statement","id",1,"start","2027-03-01","end","2027-03-31","opening","3220","closing","3220","cleared",new long[0]));
            Action<string,string,string,string,string> bill=(day,name,amount,category,freq)=>Core.Call(Core.Req("save_bill","id",1,"bill_id",0,"source","once","name",name,"amount",amount,"category",category,"start","2027-04-"+day,"frequency",freq));
            bill("20","Monthly pay","5200","Income / Salary","monthly");
            bill("05","Home loan repayment","-1740","Housing / Mortgage","monthly");
            bill("07","Electricity","-172.55","Utilities / Power","monthly");
            bill("12","Vehicle insurance","-94.18","Transport / Insurance","monthly");
            bill("16","Fibre broadband","-85","Utilities / Internet","monthly");
            bill("25","Music lessons","-72","Education / Music","weekly");
            bill("22","Car service","-450","Transport / Repairs","once");
            foreach(var line in new[]{new[]{"Household / Groceries","780"},new[]{"Transport / Fuel","260"},new[]{"Dining out","180"},new[]{"Housing / Mortgage","1740"}})
                AccountAction(0,"edit_budget_plan","month","2027-04-01","approve",true,"edit",new {
                    operation="baseline",period="monthly_default",kind="category",flow="Expense",category=line[0],expected_cents=(int?)null,amount=line[1]});
            main.LoadAccounts();main.ChooseFixtureAccount("Everyday");
            main.PaydayPeriod("2027-03-31","350");main.RememberBudget();InvokeMenu(main,"Cash _flow forecast...");
            main.cashPlanner.Review(folder);
            main.cashPlanner.Close();
            main.Close();main=App.OpenFixtureThroughWelcome(file,false);main.ChooseFixtureAccount("Everyday");
            var hash=Digest();InvokeMenu(main,"Cash _flow forecast...");
            main.cashPlanner.Reopen();Check(hash.SequenceEqual(Digest()),"Reading a forecast modified the file.");
            main.cashPlanner.Close();
        }finally{if(main!=null)main.Close();Core.Db=old;File.Delete(file);}
    }
    sealed partial class CashPlanner{
        void Shot(string folder,string name){
            var view=(FrameworkElement)Content;
            view.Measure(new Size(1180,760));view.Arrange(new Rect(0,0,1180,760));view.UpdateLayout();
            for(int n=0;n<3;n++){view.UpdateLayout();Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));}
            RenderElement(view,Path.Combine(folder,name+".png"),1180,760,96);
            if(tabs.SelectedIndex==0)Check(register.Columns[3].ActualWidth>=180&&register.Columns[4].ActualWidth>=190,"Ledger columns clipped.");
            Check(plot.ActualHeight>=150&&data!=null,"Cash plot missing. "+status.Text);
        }
        internal void Review(string folder){
            Check(data!=null&&series.Count==90,"Initial forecast failed. "+status.Text);
            buffer.Text="150";policy.SelectedIndex=1;
            Check(Core.Num(Core.Dict(Core.Dict(data["active"])["room"])["safe"])==12427,"Unexpected baseline payday estimate.");
            Shot(folder,"Baseline");buffer.Text="350";Reload();
            Click(this,"_New…");
            Field(Editor,"CashName").Text="ACCIONA + savings";
            Field(Editor,"CashPercent").Text="90";
            Controls<ComboBox>(Editor).Single(b=>b.Name=="CashSalary").SelectedIndex=2;
            Controls<ComboBox>(Editor).Single(b=>b.Name=="CashPeer").SelectedIndex=1;
            Field(Editor,"CashTransfer").Text="500";Field(Editor,"CashDay").Text="10";
            RenderElement((FrameworkElement)Editor.Content,Path.Combine(folder,"Assumptions.png"),490,570);
            Click(Editor,"_Save scenario");
            Check(Id(right)>0&&data!=null,"Scenario save failed. "+status.Text);
            Check(movements.Any(x=>x.Kind=="ACCIONA")&&movements.Any(x=>x.Kind=="Transfer"),"Salary or transfer missing.");
            Check(Core.Dict(Core.Dict(data["active"])["room"])["safe"]!=null,"Spending room unavailable. "+status.Text);
            Shot(folder,"Forecast");
            Press(plot,Key.End,Keyboard.KeyDownEvent);Check(daily.SelectedIndex==89,"End did not select last day.");
            Press(plot,Key.Home,Keyboard.KeyDownEvent);
            plot.ChooseAt(plot.Center(4));Check(((Movement)register.SelectedItem).Index==4,"Chart and ledger disagree.");
            Press(plot,Key.Enter,Keyboard.KeyDownEvent);Check(FocusManager.GetFocusedElement(this)==register,"Register lost focus.");
            Click(this,"B _low");Check(figures[1].Text==Core.Money(series[plot.SelectedIndex].PostedCents),"Low cursor mismatch.");
            Shot(folder,"Shortfall");
            Check(register.ItemContainerGenerator.ContainerFromItem(register.SelectedItem)!=null,"Low movement not visible in ledger.");
            Click(this,"_Save forecast");Check(history.Items.Count==1,"Missing saved forecast.");
            var sample=Path.Combine(folder,"Fictional household.sqlite");
            if(!File.Exists(sample))File.Copy(Core.Db,sample);
            Click(this,"_Accounts…");Controls<CheckBox>(Editor).Single(x=>x.IsEnabled).IsChecked=true;Click(Editor,"_Apply");
            tabs.SelectedIndex=1;Choose(8,true);Shot(folder,"Accounts");
            Check(daily.Columns.Count==7,"Per-account closes missing.");
            period.SelectedIndex=8;Check(series.Count==1827,"Five-year view failed. "+status.Text);
            Shot(folder,"FiveYears");
            period.SelectedIndex=0;Check(series.Count==30,"30 day view failed.");
            Click(this,"_Accounts +1…");Controls<CheckBox>(Editor).Single(x=>x.IsEnabled).IsChecked=false;Click(Editor,"_Apply");
            foreach(var x in new[]{new[]{"02","Grocer","-257.90","Household / Groceries"},new[]{"05","Home loan repayment","-1740","Housing / Mortgage"},
                new[]{"07","Electricity","-190.55","Utilities / Power"},new[]{"08","Petrol","-126","Transport / Fuel"},new[]{"10","Cafe","-39.50","Dining out"}})
                Core.Call(Core.Req("add_entry","id",1,"date","2027-04-"+x[0],"payee",x[1],"amount",x[2],"category",x[3]));
            cut.Text="2027-04-10";Press(cut,Key.Enter,Keyboard.PreviewKeyDownEvent);
            tabs.SelectedIndex=2;Shot(folder,"Actuals");Check(variance.Items.Count==5,"Missing comparison. "+comparison.Text);
        }
        internal void Reopen(){
            Check(history.Items.Count==1&&right.Items.Count==2,"Saved scenario or spending forecast lost.");
            right.SelectedIndex=1;Check(movements.Any(x=>x.Kind=="ACCIONA"),"Salary link lost.");
            Click(this,"_Edit B…");Field(Editor,"CashPercent").Text="65";Click(Editor,"Cancel");
            Check(Core.Num(Core.Dict(((Option)right.SelectedItem).Row["settings"])["percent"])==90,"Cancel altered scenario.");
        }
    }
 }
}
