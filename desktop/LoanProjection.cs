using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    sealed class ProjectedPayment {
        public string Date{get;set;}
        public decimal Opening{get;set;} public decimal Payment{get;set;} public decimal Principal{get;set;}
        public decimal Interest{get;set;} public decimal Closing{get;set;}
    }
    Window openProjection;
    void LoanAssumptions(){
        var f=new EntryForm("Fixed-rate loan estimate","Equal monthly periods with payments in arrears. Each month applies one twelfth of the nominal annual rate to the opening balance and rounds interest to cents. Excludes fees.");
        var principal=new TextBox{Name="LoanOpening"};var rate=new TextBox{Name="AnnualRate"};
        var term=new TextBox{Name="TermMonths"};var first=new DateInput{Name="FirstDue",Text=(demo?"2027-01-31":AkahuReader.Today.AddMonths(1).ToString("yyyy-MM-dd"))};
        var amount=new TextBox{Name="RegularPayment",ToolTip="Leave blank to calculate the smallest cent payment that pays off the loan within the term."};
        f.Field("_Principal (NZD)",principal);f.Field("_Annual rate (%)",rate);f.Field("_Term (months)",term);f.Field("_First due (YYYY-MM-DD)",first);f.Field("Monthly _payment (optional)",amount);
        f.Detail(new TextBlock{Text="Leave the payment blank to calculate it. The last payment can be smaller.",TextWrapping=TextWrapping.Wrap});
        f.Finish("Calculate",()=>{
            decimal balance=InputAmount(principal,false),nominal;
            if(!decimal.TryParse(rate.Text.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out nominal)||nominal<0||nominal>UInt32.MaxValue/100m||Decimal.Round(nominal,2)!=nominal)
                throw new Exception("Enter the annual percentage rate to at most two decimal places.");
            int months;if(!Int32.TryParse(term.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out months)||months<1||months>1200)throw new Exception("Enter a term between 1 and 1200 whole months.");
            string due=InputDate(first);
            var terms=new Dictionary<string,object>{{"principal_cents",(long)(balance*100)},{"annual_rate_bps",(long)(nominal*100)},{"term_months",months},{"first_due",due}};
            if(!String.IsNullOrWhiteSpace(amount.Text))terms["monthly_payment_cents"]=(long)(InputAmount(amount,false)*100);
            var result=Core.Dict(Core.LoanProjection(terms));
            return ()=>ShowLoanProjection(result,balance,nominal,months);
        });Present(f);
    }
    void ShowLoanProjection(Dictionary<string,object> result,decimal balance,decimal nominal,int months){
        var w=new Window{Title="Estimated loan payments",Width=785,Height=460,MinWidth=530,MinHeight=310,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome")};
        if(IsLoaded)w.Owner=this;
        var root=new DockPanel{Background=Appearance.Get("Paper")};w.Content=new Border{Padding=new Thickness(8),Background=Appearance.Get("Paper"),Child=root};
        var info=new StackPanel{Margin=new Thickness(5)};DockPanel.SetDock(info,Dock.Top);root.Children.Add(info);
        info.Children.Add(DesktopType.Text("MWTitle","Estimated loan payments"));
        info.Children.Add(Label("NZD "+balance.ToString("N2",CultureInfo.InvariantCulture)+"    |    Fixed nominal rate "+nominal.ToString("0.##",CultureInfo.InvariantCulture)+"%    |    Term "+months+" months"));
        var stats=Label("Regular payment "+Core.Money(result["regular_payment_cents"])+"    |    Total interest "+Core.Money(result["total_interest_cents"])+"    |    Total payments "+Core.Money(result["total_paid_cents"]));stats.TextWrapping=TextWrapping.Wrap;info.Children.Add(stats);
        var grid=GridBase();grid.AutoGenerateColumns=false;AddColumn(grid,"Due date","Date",108,false);
        foreach(string col in new[]{"Opening","Payment","Principal","Interest","Closing"})AddColumn(grid,col,col,110,true);
        grid.ItemsSource=Core.Arr(result["payments"]).Select(Core.Dict).Select(p=>new ProjectedPayment{Date=(string)p["date"],Opening=Core.Num(p["opening_cents"])/100m,
            Payment=Core.Num(p["payment_cents"])/100m,Principal=Core.Num(p["principal_cents"])/100m,Interest=Core.Num(p["interest_cents"])/100m,Closing=Core.Num(p["closing_cents"])/100m}).ToList();
        var bar=new DockPanel{Margin=new Thickness(4)};var close=Btn("Close",()=>w.Close());close.IsCancel=true;DockPanel.SetDock(close,Dock.Right);bar.Children.Add(close);
        bar.Children.Add(Label("Projected payments in NZD under the stated monthly assumptions."));DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);root.Children.Add(grid);
        openProjection=w;w.Closed+=(s,e)=>openProjection=null;if(!App.Smoke)w.ShowDialog();
    }
    void ExerciseLoanProjection(string folder){
        var before=Digest();InvokeMenu(this,"Fixed-rate loan estimate...");
        Field(openEntry,"LoanOpening").Text="1000.00";Field(openEntry,"AnnualRate").Text="12.00";Field(openEntry,"TermMonths").Text="2";
        Field(openEntry,"FirstDue").Text="2028-01-31";Field(openEntry,"RegularPayment").Text="10.00";Click(openEntry,"Calculate");
        Check(openEntry!=null&&openEntry.HasProblem&&openProjection==null,"Interest-only payment passed validation.");
        Field(openEntry,"RegularPayment").Text="510.00";Click(openEntry,"Calculate");
        var rows=Controls<DataGrid>(openProjection).Single().Items.Cast<ProjectedPayment>().ToList();
        Check(rows.Count==2&&rows[0].Principal==500m&&rows[0].Interest==10m&&rows[1].Payment==505m&&rows[1].Date=="2028-02-29"&&rows[1].Closing==0m,"Loan report disagrees with hand calculation.");
        RenderElement((FrameworkElement)openProjection.Content,System.IO.Path.Combine(folder,"41-loan-estimate.png"),760,315,120);Click(openProjection,"Close");
        Check(Digest().SequenceEqual(before),"Loan estimate altered the ledger.");
    }
 }
}
