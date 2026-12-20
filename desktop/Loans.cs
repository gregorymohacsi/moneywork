using System;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow{
    class PrincipalCredit{public long Id;public string Account{get;set;}public string Date{get;set;}public string Description{get;set;}}
    EntryForm creditReview;
    Window allocationWindow;
    void OpenLoanAllocation(){
        var form=LoanWindow();
        if(App.Smoke)allocationWindow=form;else form.ShowDialog();
    }
    Window LoanWindow(){
        RequireAccount();var cash=register.SelectedItem as Row;
        if(register.SelectedItems.Count!=1||cash==null||cash.Id==0||cash.Payment==null||cash.Kind=="transfer")throw new Exception("Select the loan payment withdrawal in the cash register.");
        var account=Selected.Id;var w=new Window{Title="Allocate loan payment - "+Selected.Name,Width=780,Height=400,Background=Appearance.Get("Chrome"),WindowStartupLocation=WindowStartupLocation.CenterOwner};if(IsLoaded)w.Owner=this;
        var root=new DockPanel{Margin=new Thickness(8)};w.Content=new Border{Background=Appearance.Get("Chrome"),Child=root};
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        top.Children.Add(Label(cash.Date+"    "+cash.Payee+"    Cash payment "+cash.Payment.Value.ToString("C2",System.Globalization.CultureInfo.GetCultureInfo("en-NZ"))));
        var bar=new WrapPanel();DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);
        if(cash.Kind=="loan_payment"){
            var d=Core.Dict(Core.Call(Core.Req("loan_detail","id",account,"entry_id",cash.Id)));
            top.Children.Add(Label("Principal credited to "+cash.PeerName+"    "+Core.Money(d["principal"])+"    Interest expense "+Core.Money(d["interest"])));
            Func<string,string> evidence=key=>{
                var proof=Core.Dict(d[key]);
                return proof["date"]+"    ·    "+(proof["reviewed"]==null?"Register only":(bool)proof["reviewed"]?"Statement reviewed":"Statement awaiting review")+
                    ((bool)proof["closed"]?"    ·    Reconciled":"    ·    Open");
            };
            top.Children.Add(Label("Cash debit #"+cash.Id+"    ·    "+evidence("cash_evidence")));
            top.Children.Add(Label("Linked credit #"+d["principal_id"]+"    ·    "+evidence("credit_evidence")));
            top.Children.Add(Label("Liability balance on "+d["date"]+"    "+Core.Money(d["balance"])));
            if(d["interest_id"]!=null){
                top.Children.Add(Label("Separate interest #"+d["interest_id"]+"    ·    "+evidence("interest_evidence")));
                bar.Children.Add(Btn("Open interest",()=>{w.Close();RevealPosting(account,Core.Num(d["interest_id"]));}));
            }else top.Children.Add(Label("Interest included in this withdrawal."));
            bar.Children.Add(Btn("Open linked credit",()=>{w.Close();RevealPosting(Core.Num(d["account"]),Core.Num(d["principal_id"]));}));
            bar.Children.Add(Btn("Restore original postings",()=>{Core.Call(Core.Req("undo_loan","id",account,"entry_id",cash.Id,"principal_id",Core.Num(d["principal_id"])));w.Close();LoadAccounts();}));
        }else{
            top.Children.Add(Label("Enter statement amounts. Find a posted credit first, or record a missing credit against a closing balance."));
            var row=new WrapPanel();top.Children.Add(row);var principal=new TextBox{Name="Principal",Width=90};var interest=new TextBox{Name="Interest",Width=90};var category=new ComboBox{ItemsSource=Categories,Text="Housing / Mortgage interest",IsEditable=true,Width=231};
            row.Children.Add(Label("Principal"));row.Children.Add(principal);row.Children.Add(Label("Interest"));row.Children.Add(interest);row.Children.Add(Label("Interest category"));row.Children.Add(category);
            var separate=new ComboBox{Name="InterestSource",Width=426,Margin=new Thickness(4),HorizontalAlignment=HorizontalAlignment.Left};
            separate.Items.Add(new ComboBoxItem{Content="Interest included in the selected payment"});
            foreach(var other in register.ItemsSource.Cast<Row>().Where(r=>r.Id>0&&r.Id!=cash.Id&&r.Payment.HasValue&&r.Cleared==null&&r.Peer==0&&r.SplitCategories.Length==0&&
                Math.Abs((DateTime.Parse(r.Date)-DateTime.Parse(cash.Date)).TotalDays)<=7))
                separate.Items.Add(new ComboBoxItem{Content="Separate interest    "+other.Date+"    "+other.Payment.Value.ToString("C2",System.Globalization.CultureInfo.GetCultureInfo("en-NZ"))+"    "+other.Payee,Tag=other});
            separate.SelectedIndex=0;top.Children.Add(separate);
            Func<Row> extra=()=>((ComboBoxItem)separate.SelectedItem).Tag as Row;
            separate.SelectionChanged+=(s,e)=>{principal.Text=extra()==null?"":cash.Payment.Value.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture);
                interest.Text=extra()==null?"":extra().Payment.Value.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture);};
            var matches=GridBase();matches.AutoGenerateColumns=false;AddColumn(matches,"Liability account","Account",190,false);AddColumn(matches,"Credit date","Date",110,false);AddColumn(matches,"Register description","Description",280,false);root.Children.Add(matches);
            principal.TextChanged+=(s,e)=>matches.ItemsSource=null;interest.TextChanged+=(s,e)=>matches.ItemsSource=null;
            var hint=Label("Unlinked cash payment. No principal or debt reduction is assumed.");hint.TextWrapping=TextWrapping.Wrap;top.Children.Add(hint);
            row.Children.Add(Btn("Find credits",()=>{var rows=Core.Arr(Core.Call(Core.Req("loan_candidates","interest_id",extra()==null?0:extra().Id,"id",account,"entry_id",cash.Id,"principal",principal.Text,"interest",interest.Text))).Select(Core.Dict).Select(d=>new PrincipalCredit{Id=Core.Num(d["id"]),Account=(string)d["account"],Date=(string)d["date"],Description=(string)d["payee"]}).ToList();matches.ItemsSource=rows;matches.SelectedIndex=-1;hint.Text=rows.Count+" matching principal credit(s) within 31 days."; }));
            Func<Map,Map> payment=credit=>ChangeFields("repayment","account",account,"entry_id",cash.Id,"interest_id",extra()==null?(long?)null:extra().Id,
                "principal",principal.Text,"interest",interest.Text,"category",category.Text,"credit",credit);
            Map allocation=null;
            // Initializing the editable ComboBox template also fires TextChanged.
            // Compare the actual value on approval instead of clearing the visible selection.
            separate.SelectionChanged+=(s,e)=>{matches.ItemsSource=null;allocation=null;};
            matches.SelectionChanged+=(s,e)=>{
                allocation=null;var m=matches.SelectedItem as PrincipalCredit;
                if(m==null)return;
                Safe(()=>{
                    allocation=ReviewedAsset(payment(new Map{{"mode","posted"},{"principal_id",m.Id}}));
                    var a=Core.Dict(allocation["effect"]);hint.Text="Link "+Core.Money(a["principal"])+" to "+m.Account+"    ·    Interest expense "+Core.Money(a["interest"])+"    ·    Cash unchanged";
                });
            };
            bar.Children.Add(Btn("_Confirm allocation",()=>{
                if(allocation==null||matches.SelectedItem==null)throw new Exception("Find and select the principal credit.");
                if(!Equals(Core.Dict(allocation["change"])["category"],category.Text))throw new Exception("The interest category changed. Select the credit again.");
                SaveAsset(allocation);w.Close();LoadAccounts();
            }));
            bar.Children.Add(Btn("Record _lender credit…",()=>{
                creditReview=LenderCredit(w,payment,cash.Date);
                if(!App.Smoke)creditReview.ShowDialog();
            }));
        }
        var close=Btn("Close",()=>w.Close());close.IsCancel=true;bar.Children.Add(close);return w;
    }
    void ExerciseLoan(string folder){
        string prior=Core.Db;string file=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Moneywork-Loan-"+Guid.NewGuid().ToString("N")+".sqlite");
        try{
            Core.Db=file;Core.Call(Core.Req("new_account","name","Fictional current","kind","Everyday","date","2027-01-01","amount","2000.00"));Core.Call(Core.Req("new_account","name","Fictional mortgage","kind","Mortgage","date","2027-01-01","amount","-50000.00"));
            var win=new MainWindow(false);win.ImportFiction("Date,Unique Id,Payee,Amount\n2027-01-10,cash,Example lender payment,-1000.00");win.list.SelectedIndex=1;win.ImportFiction("Date,Unique Id,Payee,Amount\n2027-01-11,loan,Principal reduction,800.00");
            win.list.SelectedIndex=0;win.tabs.SelectedIndex=1;win.register.SelectedIndex=1;var form=win.LoanWindow();Field(form,"Principal").Text="800.00";Field(form,"Interest").Text="200.00";Click(form,"Find credits");Controls<DataGrid>(form).Single().SelectedIndex=0;
            RenderElement((FrameworkElement)form.Content,System.IO.Path.Combine(folder,"31-mortgage.png"),760,360);Click(form,"_Confirm allocation");
            win.budgetMonth.Text="2027-01";win.asOf.Text="2027-01-31";win.tabs.SelectedIndex=0;win.RefreshBudget();
            if(win.categoryRows.Sum(x=>x.Actual)!=200m||win.categoryRows.Single(x=>x.Name=="Housing / Mortgage interest").Actual!=200m||win.accounts[1].Balance!=-4920000||win.Selected.Balance!=100000)throw new Exception("Mortgage split overstated expense or changed account cash");
            win.tabs.SelectedIndex=1;win.register.SelectedIndex=1;var saved=win.LoanWindow();Click(saved,"Restore original postings");
            if(((Row)win.register.Items[1]).Kind!="unreviewed")throw new Exception("Undo did not restore lender import review status");win.Close();
        }finally{Core.Db=prior;if(System.IO.File.Exists(file))System.IO.File.Delete(file);}
    }
 }
}
