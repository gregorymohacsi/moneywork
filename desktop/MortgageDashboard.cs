using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Globalization;
namespace Moneywork {
 partial class MainWindow {
    public class MortgageTerms {
        public decimal Rate,Payment;
        public string FixedUntil,Source;
    }
    class DebtPlan {
        public HoldingLine Loan;public MortgageTerms Terms;
        public string Name{get{return Loan.Name;}}
        public string Security{get{return Loan.Security;}}
        public decimal Owing{get{return Math.Max(0,-(Loan.Value??0));}}
        public string Rate{get{return Terms==null?"Unknown":Terms.Rate.ToString("0.###")+"%";}}
        public string Expiry{get{return Terms==null||String.IsNullOrEmpty(Terms.FixedUntil)?"Unconfirmed":Terms.FixedUntil;}}
        public string Payment{get{return Terms==null?"Not set":WorthMoney(Terms.Payment);}}
        public string Evidence{get{return Loan.Source;}}
    }
    class Payoff {
        public decimal FirstInterest,FirstPrincipal,Interest;
        public int Months;
        public List<decimal?> Curve=new List<decimal?>();
    }
    static Payoff EstimateLoan(decimal opening,MortgageTerms terms,decimal extra){
        if(terms==null||opening<=0||terms.Rate<0||terms.Payment<=0)return null;
        decimal balance=opening;
        var plan=new Payoff();plan.Curve.Add(balance);
        for(int i=1;i<=1200;i++){
            var interest=Math.Round(balance*terms.Rate/1200m,2,MidpointRounding.AwayFromZero);
            decimal principal=Math.Min(balance,terms.Payment+extra-interest);
            if(principal<=0)return null;
            if(i==1){plan.FirstPrincipal=principal;plan.FirstInterest=interest;}
            plan.Interest+=interest;balance-=principal;
            if(i%12==0||balance==0)plan.Curve.Add(balance);
            if(balance==0){plan.Months=i;return plan;}
        }
        return null;
    }
    void OpenMortgage(string date=null){
        var day=date??asOf.Text;
        ShowAnalysis("Mortgage and equity",()=>MortgageScreen(day));
    }
    void EditMortgageTerms(DebtPlan line,Dictionary<string,MortgageTerms> saved,string day){
        var f=new EntryForm("Projection assumptions",line.Name+"   ·   For estimates only. No payment or schedule is created.");
        var terms=line.Terms;var rate=new TextBox{Name="Rate",Text=terms==null?"":terms.Rate.ToString(CultureInfo.InvariantCulture)};
        var payment=new TextBox{Name="Repayment",Text=terms==null?"":terms.Payment.ToString(CultureInfo.InvariantCulture)};
        var expiry=new DateInput{Name="Expiry",Text=terms==null?"":terms.FixedUntil??""};
        f.Field("Annual rate (%)",rate);f.Field("Monthly payment",payment);f.Field("Fixed until (optional)",expiry);
        f.Finish("Save assumptions",()=>{
            var a=new MortgageTerms{Rate=InputAmount(rate,true),Payment=InputAmount(payment,false),FixedUntil=String.IsNullOrWhiteSpace(expiry.Text)?null:InputDate(expiry),Source="Manually entered projection assumptions"};
            if(a.Rate>100)throw new Exception("Check the percentage rate.");
            saved[line.Loan.Id.ToString()]=a;string path=FavouritePath("mortgage");WritePreference(path,saved);if(App.Smoke)testSelections.Add(path);
            return ()=>OpenMortgage(day);
        });Present(f);
    }
    UIElement MortgageScreen(string day){
        var book=Core.Dict(AccountAction(0,"asset_book","through",day)["book"]);
        var properties=Core.Arr(book["assets"]).Select(Core.Dict).Select(HoldingLine.Read).ToList();
        var saved=ReadFavourites<MortgageTerms>(FavouritePath("mortgage"));
        var loans=Core.Arr(book["liabilities"]).Select(Core.Dict).Select(HoldingLine.Read)
            .Where(l=>l.Kind=="Mortgage"||l.Kind=="Loan"||l.Security!="—").Select(l=>{
                MortgageTerms term;saved.TryGetValue(l.Id.ToString(),out term);return new DebtPlan{Loan=l,Terms=term};}).ToList();
        var root=new DockPanel{Margin=new Thickness(12,5,12,12)};
        var bar=Toolbar(root);
        bar.Children.Add(CaptionText("   "+OverviewDate(day,"d MMM yyyy")+"   ·   "+Core.Unit+"     ","Ink",13,true));
        bar.Children.Add(DesktopChrome.Tool(Btn("Property and loan records",()=>{assetFile=Core.Db;assetDay=day;tabs.SelectedIndex=6;}),DesktopChrome.Open));
        var picker=new ComboBox{ItemsSource=properties,DisplayMemberPath="Name",MinWidth=130,Margin=new Thickness(6,3,4,3)};
        if(properties.Count>0)bar.Children.Add(picker);
        var cards=new UniformGrid{Columns=4};DockAt(root,cards,Dock.Top);
        var note=CaptionText("","Muted",12);DockAt(root,note,Dock.Top);
        Action overview=()=>{
            var p=picker.SelectedItem as HoldingLine;
            decimal? value=p==null?null:p.Value,owing=p==null?null:p.Secured;
            cards.Children.Clear();
            Action<string,string> figure=(name,n)=>{var panel=new StackPanel();panel.Children.Add(CaptionText(name));panel.Children.Add(CaptionText(n,"Ink",19,true));cards.Children.Add(Surface(panel));};
            figure("Property value",WorthMoney(value));figure("Secured loans",WorthMoney(owing));figure("Equity",WorthMoney(value-owing));
            figure("Loan-to-value ratio",value>0?(100m*owing/value).Value.ToString("0.00")+"%":"—");
            note.Text=(p==null?"No property recorded":p.Source)+"    ·    All loans "+WorthMoney(loans.Sum(l=>l.Owing))+"    ·    Equity excludes unlinked debt";
        };
        picker.SelectionChanged+=(s,e)=>overview();picker.SelectedIndex=0;overview();
        var grid=WorthGrid("MortgageLoans");grid.Height=128;grid.Margin=new Thickness(3,8,3,5);
        AddColumn(grid,"Loan","Name",203,false);AddColumn(grid,"Owing","Owing",124,true);AddColumn(grid,"Rate","Rate",70,false);
        AddColumn(grid,"Monthly","Payment",100,false);AddColumn(grid,"Fixed until","Expiry",116,false);
        AddColumn(grid,"Security","Security",200,false);AddColumn(grid,"Balance source","Evidence",153,false);FillLedgerColumn(grid,0,155);
        grid.ItemsSource=loans;DockAt(root,grid,Dock.Top);
        var tools=Toolbar(root);var extra=new Slider{Name="ExtraFortnight",Minimum=0,Maximum=1000,TickFrequency=10,IsSnapToTickEnabled=true,SmallChange=10,LargeChange=100,Width=212,VerticalAlignment=VerticalAlignment.Center};
        var amount=CaptionText("","Accent",15,true);amount.Width=90;
        tools.Children.Add(CaptionText("   Extra per fortnight   ","Ink"));tools.Children.Add(amount);tools.Children.Add(extra);
        tools.Children.Add(DesktopChrome.Tool(Btn("Reset",()=>extra.Value=0),DesktopChrome.Reset));
        var edit=DesktopChrome.Tool(Btn("Edit assumptions",()=>EditMortgageTerms((DebtPlan)grid.SelectedItem,saved,day)),DesktopChrome.Edit);tools.Children.Add(edit);
        var detail=new StackPanel();root.Children.Add(detail);
        Action draw=()=>{
            detail.Children.Clear();amount.Text=WorthMoney((decimal)extra.Value);
            var line=grid.SelectedItem as DebtPlan;edit.IsEnabled=line!=null;
            if(line==null){detail.Children.Add(CaptionText("Add or link a loan in Property & Debt."));return;}
            var terms=line.Terms;
            if(terms==null){detail.Children.Add(CaptionText("Enter a rate and regular monthly payment to see this loan’s projected payoff.","Warning"));return;}
            decimal increase=Math.Round((decimal)extra.Value*26m/12m,2,MidpointRounding.AwayFromZero);
            var original=EstimateLoan(line.Owing,terms,0);var changed=EstimateLoan(line.Owing,terms,increase);
            if(original==null||changed==null){detail.Children.Add(CaptionText("Check the balance and payment. No payoff within 100 years at the entered terms.","Warning"));return;}
            var end=BudgetDate(day);var chart=new StackPanel();
            chart.Children.Add(CaptionText(line.Name+"   ·   "+WorthMoney(terms.Payment+increase)+" per month","Ink",16,true));
            chart.Children.Add(CaptionText("Next modelled payment     Principal "+WorthMoney(changed.FirstPrincipal)+"     Interest "+WorthMoney(changed.FirstInterest)));
            chart.Children.Add(Trend(changed.Curve.ToArray(),WorthMoney(line.Owing),"Paid off by "+end.AddMonths(changed.Months).ToString("MMM yyyy"),"SliceTeal",
                Enumerable.Range(0,changed.Curve.Count).Select(i=>end.AddMonths(Math.Min(i*12,changed.Months)).ToString("MMM yyyy")).ToArray()));
            var totals=new StackPanel();
            totals.Children.Add(CaptionText("Estimated interest saved","Muted"));
            totals.Children.Add(CaptionText(WorthMoney(original.Interest-changed.Interest),"ResultGain",24,true));
            totals.Children.Add(CaptionText((original.Months-changed.Months)+" months earlier   ·   "+end.AddMonths(original.Months).ToString("MMM yyyy")+" → "+end.AddMonths(changed.Months).ToString("MMM yyyy"),"Ink",15,true));
            totals.Children.Add(CaptionText("Remaining interest    "+WorthMoney(original.Interest)+" → "+WorthMoney(changed.Interest)));
            var all=loans.Where(l=>l.Owing>0).Select(l=>l==line?changed:EstimateLoan(l.Owing,l.Terms,0)).ToArray();
            totals.Children.Add(CaptionText("All listed loans paid off   "+(all.All(p=>p!=null)?end.AddMonths(all.Max(p=>p.Months)).ToString("MMM yyyy"):"Missing terms"),"Ink",14,true));
            totals.Children.Add(CaptionText(terms.Source,"Muted",12));
            var pair=new UniformGrid{Columns=2};pair.Children.Add(Surface(chart));pair.Children.Add(Surface(totals));detail.Children.Add(pair);
            detail.Children.Add(CaptionText("Illustration only. Assumes the same rate beyond fixed expiry, equal monthly periods and 26 extra payments spread over 12 months. Excludes fees and early repayment limits. No schedule or transfer is created.","Muted",12));
        };
        extra.ValueChanged+=(s,e)=>draw();grid.SelectionChanged+=(s,e)=>{extra.Value=0;draw();};
        grid.SelectedIndex=0;draw();
        return new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    }
 }
}
