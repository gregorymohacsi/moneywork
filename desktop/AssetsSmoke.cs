using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    static void SaveHoldingFixture(EntryForm form){
        Click(form,"_Preview");
        if(!form.HasProblem)Click(form,"_Save");
        Check(!form.HasProblem,"Asset review: "+Controls<TextBlock>(form).Single(t=>t.Name=="Validation").Text);
    }
    void AssetButton(string caption){
        Controls<Button>(debts).Single(b=>Equals(b.Content,caption)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    void AddHoldingFixture(string name,bool debt,int kind,string amount){
        AssetButton(debt?"Add _loan…":"Add _asset…");
        var f=openEntry;Field(f,"HoldingName").Text=name;
        if(debt)Combo(f,"HoldingKind").SelectedIndex=kind;
        Field(f,"EffectiveDate").Text="2027-01-01";
        Field(f,"HoldingSource").Text=debt?"Demo lender":"Fictional appraisal";
        Field(f,"HoldingAmount").Text=amount;SaveHoldingFixture(f);
    }
    void SecureFixture(string name,bool release,string day){
        liabilityGrid.SelectedItem=liabilityGrid.Items.Cast<HoldingLine>().Single(t=>t.Name==name);
        AssetButton("Link or _release…");var f=openEntry;
        Combo(f,"SecurityChoice").SelectedIndex=release?1:0;
        Field(f,"EffectiveDate").Text=day;SaveHoldingFixture(f);
    }
    void ObservationFixture(int kind,string source,string low,string high,string note){
        AssetButton("Add _source…");var f=openEntry;
        Combo(f,"EvidenceKind").SelectedIndex=kind;
        Field(f,"EffectiveDate").Text="2027-01-12";
        Field(f,"HoldingSource").Text=source;
        if(kind==0)Field(f,"EvidenceUrl").Text=source=="OneRoof"?"https://www.oneroof.co.nz/":source=="Trade Me"?"https://www.trademe.co.nz/":"https://homes.co.nz/";
        Field(f,"EvidenceLow").Text=low;Field(f,"EvidenceHigh").Text=high;
        Field(f,"EvidenceNote").Text=note;SaveHoldingFixture(f);
    }
    void ReadHoldingDay(string day){
        Controls<TextBox>(debts).Single(t=>t.Name=="EquityAsOf").Text=day;AssetButton("_Show");
    }
    static void RenderHoldingForm(Window f,string folder,string file){
        var el=(FrameworkElement)f.Content;
        el.Measure(new Size(480,650));RenderElement(el,Path.Combine(folder,file),480,(int)Math.Ceiling(el.DesiredSize.Height),120);
    }
    public static void ExerciseAssets(string folder,bool reopen){
        if(!App.Smoke)throw new InvalidOperationException();
        string prior=Core.Db;MainWindow w=null;
        var file=Path.Combine(folder,"Fictional-equity.sqlite");
        try{
            if(File.Exists(file)!=reopen)throw new Exception("Use a fresh dedicated evidence directory or the fictional reopen fixture.");
            Core.Db=file;
            if(!reopen)Core.Call(Core.Req("new_account","name","Demo checking","kind","Everyday","date","2027-01-01","amount","3000.00"));
            Appearance.Apply(reopen?"Dark":"Light",true);
            w=new MainWindow(false);
            w.asOf.Text="2027-01-20";
            InvokeMenu(w,"_Assets and liabilities");
            if(!reopen)w.CreateHoldingFixture(folder);
            w.VerifyHoldingFixture(folder,reopen);
        }finally{if(w!=null)w.Close();Core.Db=prior;}
    }
    void CreateHoldingFixture(string folder){
        var start=Digest();
        AssetButton("Add _asset…");var f=openEntry;Field(f,"HoldingName").Text="Cancelled";Field(f,"HoldingSource").Text="Local";
        Click(f,"_Preview");Click(f,"Cancel");Check(start.SequenceEqual(Digest()),"Cancelled asset write");
        AddHoldingFixture("Demo cottage",false,0,"");
        Check(currentBook["worth"]==null && SelectedAsset().Equity==null,"Missing valuation was treated as zero");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"asset-missing.png"),1150,710);
        OpenWorthHistory("2027-01-20");
        Check(worthSelected.Date=="2027-01-20","First report did not preserve the selected date");
        Check(worthSelected.Net==null&&worthComparison.Items.Cast<WorthRow>().Last().Cells.Last()=="—"&&
            worthComparison.Items.Cast<WorthRow>().Any(r=>r.Cells.Last()=="Missing"),"An unknown property valuation was converted to zero in the report");
        tabs.SelectedIndex=6;ReadHoldingDay("2027-01-20");
        AddHoldingFixture("Home loan",true,0,"410000");
        AddHoldingFixture("Renovation",true,1,"15000");
        SecureFixture("Home loan",false,"2027-01-01");
        SecureFixture("Renovation",false,"2027-01-02");
        SecureFixture("Renovation",true,"2027-01-03");
        SecureFixture("Renovation",false,"2027-01-04");
        ObservationFixture(0,"Trade Me","850000","","");
        ObservationFixture(0,"Homes.co.nz","850000","","");
        ObservationFixture(0,"OneRoof","910000","","");
        ObservationFixture(1,"Hamilton council CV","760000","","");
        ObservationFixture(2,"Sales register","760000","","Fictional nearby sale · similar floor area");
        ObservationFixture(3,"Regional HPI","","","Fictional Q4 · flat across the district");
        Check(currentBook["worth"]==null,"An unaccepted estimate entered net worth");
        AssetButton("Record _value…");f=openEntry;Click(f,"_Preview");
        Check(!f.HasProblem&&Controls<TextBlock>(f).Single(t=>t.Name=="HoldingPreview").Text.Contains("$880,000.00"),"Indicative median");
        RenderHoldingForm(f,folder,"asset-value.png");
        Click(f,"_Save");
        Check(SelectedAsset().Equity==455000m,"Double counted property or debt");
        ChooseFixtureAccount("Demo checking");
        ImportFiction(StatementHeader+"2027-01-14,p01,Principal debit,-105.60\n2027-01-14,i01,Interest debit,-44.40");
        register.SelectedItem=FixturePosting("Principal debit");
        InvokeMenu(this,"Allocate loan payment...");
        var loan=allocationWindow;Combo(loan,"InterestSource").SelectedIndex=1;Click(loan,"Record _lender credit…");
        var credit=creditReview;
        Combo(credit,"LenderChoice").SelectedItem=accounts.Single(a=>a.Name=="Renovation");
        Field(credit,"HoldingSource").Text="Fictional statement";
        Field(credit,"ClosingOwing").Text="14900.00";var initial=Digest();Click(credit,"_Preview");
        Check(credit.HasProblem&&initial.SequenceEqual(Digest()),"Unproven principal changed debt");
        Field(credit,"ClosingOwing").Text="14894.40";Click(credit,"_Preview");
        Check(!credit.HasProblem&&initial.SequenceEqual(Digest()),"Credit preview");
        RenderHoldingForm(credit,folder,"asset-credit.png");
        Click(credit,"_Save");Check(!credit.HasProblem,"Credit approval");
        tabs.SelectedIndex=6;
    }
    void VerifyHoldingFixture(string folder,bool reopen){
        var before=Digest();ReadHoldingDay("2027-01-03");
        Check(SelectedAsset().Secured==410000m && SelectedAsset().Equity==null,"Security leaked from future");
        ReadHoldingDay("2027-01-19");
        Check(propertyGrid.Items.Count==0,"Later observation leaked into an earlier date");
        ReadHoldingDay("2027-01-20");
        var a=SelectedAsset();var b=Core.Dict(AccountAction(0,"asset_book","through","2027-01-20")["book"]);
        Check(a.Value==880000m&&a.Secured==424894.40m&&a.Equity==455105.60m,"Equity or principal");
        Check(Core.Num(b["worth"])==45795560&&Core.Num(b["posted_cash"])==285000&&Core.Num(currentBook["worth"])==45795560,"Agent and native totals differ");
        var indicators=Core.Dict(a.Row["indicators"]);
        Check(Core.Num(indicators["sources"])==2 && Core.Num(indicators["spread"])==6000000&&Core.Num(indicators["min"])==85000000&&Core.Num(indicators["max"])==91000000,"Source count or spread");
        Check(accounts.Single(t=>t.Type=="Property").DisplayBalance=="$880,000.00","Wrong value in sidebar");
        Check(propertyGrid.Items.Count==7,"Property history or context missing");
        propertyGrid.SelectedItem=propertyGrid.Items.Cast<PropertyFact>().Single(f=>f.Source=="OneRoof");
        Check(sourceDetail.Text.Contains("2027-01-20")&&sourceDetail.Text.Contains("valocity"),"Model source or observation date missing");
        RenderElement((FrameworkElement)Content,Path.Combine(folder,reopen?"assets-dark-125.png":"assets.png"),reopen?1130:1320,reopen?714:825,reopen?120:96);
        ReadHoldingDay("2027-06-01");
        Check(indicatorLine.Text.Contains("2 stale") && SelectedAsset().Source.Contains("stale"),"Stale values not flagged");
        if(reopen)RenderElement((FrameworkElement)Content,Path.Combine(folder,"assets-stale-150.png"),1080,688,144);
        ChooseFixtureAccount("Demo checking");
        Check(Selected.Balance==285000&&FixturePosting("Principal debit").Kind=="loan_payment","Original checking was changed");
        budgetMonth.Text="2027-01";asOf.Text="2027-01-20";tabs.SelectedIndex=0;RefreshBudget();
        Check(categoryRows.Sum(r=>r.Actual)==44.40m,"Interest was counted incorrectly");
        Check(before.SequenceEqual(Digest()),"Read-only view changed the ledger");
    }
 }
}
