using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Moneywork {
 partial class MainWindow {
    internal static void ExerciseInvesting(string folder){
        string prior=Core.Db,path=Path.Combine(Path.GetTempPath(),"Moneywork-Investing-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(path,true);
            w.InvestingJourney(folder);
        }finally{if(w!=null)w.Close();Core.Db=prior;File.Delete(path);}
    }
    void InvestingJourney(string folder){
        Appearance.Apply("Classic",true);
        FixtureAccount("Example Checking","Everyday","3000");
        tabs.SelectedIndex=5;
        Click(this,"Add investment…");
        Check(Combo(openEntry,"AccountType").Text=="Investment","Add investment defaulted to the wrong kind.");
        Click(openEntry,"Cancel");
        var bank=accounts.Single();
        Action<string,string,string> entry=(date,payee,amount)=>Core.Call(Core.Req("add_entry","id",bank.Id,"date",date,
            "payee",payee,"amount",amount,"category","Other","memo","Koru"));
        entry("2027-05-05","Payment to Koru","-120");
        entry("2027-06-07","PAYMENT TO KORU","-95.05");
        entry("2027-08-12","Koru Limited","-50");
        entry("2027-10-11","Payment to Koru","-75.67");
        entry("2027-08-12","Other supplier","-333");
        entry("2027-08-12","Koru refund","22");
        entry("2027-12-25","Koru","-30");
        FixtureAccount("Koru Investments","Investment","0");
        ChooseFixtureAccount("Koru Investments");
        asOf.Text="2027-12-19";tabs.SelectedIndex=5;
        Check(Controls<TextBlock>(holdings).Single(t=>t.Name=="InvestmentWorth").Text=="No valuation","Missing valuation became zero.");
        Click(this,"Record value…");
        Field(valueEntry,"ValueSource").Text="Koru investment estimate excluding wallet";
        Field(valueEntry,"ValueTotal").Text="347.89";Field(valueEntry,"ValueWallet").Text="0";
        Click(valueEntry,"_Preview");Click(valueEntry,"_Save value");
        var before=Digest();
        Check(Selected.DisplayBalance=="$347.89"&&Selected.Balance==0,"Recording a valuation edited the register or missed the sidebar.");
        RefreshWorkspace();
        Check(Controls<TextBlock>(holdings).Single(t=>t.Name=="InvestmentWorth").Text=="$347.89"&&
            Controls<TextBlock>(holdings).Single(t=>t.Name=="InvestmentPaymentsTotal").Text.StartsWith("$340.72")&&
            !Controls<TrendLine>(holdings).Any(),"Wrong summary, payee matches or invented trend.");
        Action<string,int,int> shot=(file,width,height)=>RenderElement((FrameworkElement)Content,Path.Combine(folder,file+".png"),width,height);
        shot("investing",1390,820);
        var chart=Controls<UniformGrid>(holdings).Single();
        SearchClick((Button)chart.Children[7]);
        Check(Controls<Button>(holdings).Count(b=>b.Name=="InvestmentPayment")==1,"Month filter failed.");
        SearchClick(Controls<Button>(holdings).Single(b=>b.Name=="InvestmentPayment"));
        Check(Selected.Id==bank.Id&&tabs.SelectedIndex==1&&((Row)register.SelectedItem).Payment==50m,"Wrong bank payment selected.");
        BackPage();
        Check(tabs.SelectedIndex==5,"Payment lost its return path.");
        Appearance.Apply("Dark",false);shot("investing-dark",1110,706);
        Appearance.Apply("Light",false);shot("investing-small",803,615);
        Field(this,"InvestmentPayee").Text="other supplier";Click(this,"Search");
        Check(Controls<TextBlock>(holdings).Single(t=>t.Name=="InvestmentPaymentsTotal").Text.StartsWith("$333.00"),"Payee search failed.");
        Click(this,"Open register");
        Check(Selected.Name=="Koru Investments"&&tabs.SelectedIndex==1&&before.SequenceEqual(Digest()),"Reading payments changed the file or opened the wrong register.");
    }
 }
}
