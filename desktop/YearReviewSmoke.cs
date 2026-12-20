using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
partial class MainWindow {
    internal static void YearReviewJourney(string folder,string stage){
        string prior=Core.Db,file=Path.Combine(folder,"Fictional-year.sqlite");
        MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(file,stage=="year-create"||stage=="year-compare-create");
            if(stage.StartsWith("year-compare",StringComparison.Ordinal)){
                if(stage=="year-compare-create")w.MakeCashAccount("2026-01-01","720");
                w.CompareJourney(folder,stage);
                return;
            }
            if(stage=="year-create")w.SeedYear(folder);
            w.ChooseFixtureAccount("Fictional everyday");
            if(stage=="year-pay"||stage=="year-pay-read")w.YearPayJourney(folder,stage=="year-pay");
            else if(stage=="year-versions"||stage=="year-read")w.YearVersions(folder,stage=="year-versions");
            else w.YearJourney(folder,stage);
        }finally{if(w!=null)w.Close();Core.Db=prior;}
    }
    void YearPayJourney(string folder,bool write){
        var original=Digest();
        InvokeMenu(this,"_Year review...");
        var w=smokeYear;
        Combo(w,"ReviewYear").Text="2027";Field(w,"ReviewCut").Text="2026-12-12";Click(w,"_Show");
        var selector=Combo(w,"SavedYears");var periods=Combo(w,"ReviewPeriods");
        var grid=Controls<DataGrid>(w).Single(g=>g.Name=="YearCategories");
        Func<YearExpense> pay=()=>grid.Items.Cast<YearExpense>().Single(r=>r.Category=="Income / Salary");
        Action<string> pick=s=>selector.SelectedItem=selector.Items.Cast<YearChoice>().Single(p=>p.Caption.StartsWith(s));
        pick("Illustration A");periods.SelectedIndex=3;
        Check(pay().Plan==3000m&&pay().Posted==null&&periods.Items.Count==13,"Starter pay or future coverage.");
        periods.SelectedIndex=4;grid.SelectedItem=pay();
        Check(pay().Plan==(write?11082.50m:12567.92m)&&pay().Posted==null&&budgetDay==18,"April pay target.");
        if(write){
            RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"year-pay.png"),1030,630,120);
            Click(w,"_Pay assumptions...");Click(smokeSalary,"_Preview");Click(smokeSalary,"Cancel");
            Check(original.SequenceEqual(Digest()),"Preview wrote salary.");
            Click(w,"_Pay assumptions...");Field(smokeSalary,"AnnualBase").Text="210000";Field(smokeSalary,"ProjectUplift").Text="10";
            Combo(smokeSalary,"UpliftThrough").SelectedIndex=1;
            Click(smokeSalary,"Save estimate");Check(smokeSalary.HasProblem&&original.SequenceEqual(Digest()),"Unreviewed salary saved.");
            Click(smokeSalary,"_Preview");Click(smokeSalary,"Save estimate");
            Check(!smokeSalary.HasProblem,"Valid estimate refused.");
            periods.SelectedIndex=4;Check(pay().Plan==12567.92m,"Uplifted pay.");
        }
        periods.SelectedIndex=6;Check(pay().Plan==11561.67m,"Temporary uplift leaked.");
        pick("Illustration B");Check(periods.SelectedIndex==6&&pay().Plan==12520m,"June lost during switch.");periods.SelectedIndex=4;grid.SelectedItem=pay();
        Check(pay().Plan==12520m&&grid.Items.Cast<YearExpense>().Single(r=>r.Category=="Food").Plan==350m,"Second scenario changed.");
        if(!write){
            RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"year-pay-reopen.png"),932,568,144);
            Click(w,"_Pay assumptions...");Click(smokeSalary,"_Preview");
            RenderElement((FrameworkElement)smokeSalary.Content,Path.Combine(folder,"year-pay-editor.png"),490,565,120);
            Click(smokeSalary,"Cancel");
            Check(original.SequenceEqual(Digest()),"Reopening changed ledger.");
        }
        pick("Baseline");Check(budgetDay==18&&Selected.Balance==523600,"Switch changed money file.");
        w.Close();
    }
    void YearVersions(string folder,bool create){
        var original=Digest();
        InvokeMenu(this,"_Year review...");
        var w=smokeYear;
        var year=Combo(w,"ReviewYear");year.Text="2026";
        Field(w,"ReviewCut").Text="2026-12-12";
        Click(w,"_Show");
        var selector=Combo(w,"SavedYears");var periods=Combo(w,"ReviewPeriods");var basis=Combo(w,"ReviewBasis");
        var grid=Controls<DataGrid>(w).Single(g=>g.Name=="YearCategories");
        Func<YearExpense> food=()=>grid.Items.Cast<YearExpense>().Single(r=>r.Category=="Household / Groceries");
        Action<string> pick=s=>selector.SelectedItem=selector.Items.Cast<YearChoice>().Single(p=>p.Caption.StartsWith(s));
        Check(basis.SelectedIndex==17&&food().Plan==null,"Default period changed.");
        pick("2026");
        Check(basis.SelectedIndex==0&&food().Plan==960m&&food().Posted==302m&&periods.Items[12].ToString().Contains("Partial dates"),"Backfill not visible.");
        Check(grid.Items.Cast<YearExpense>().Any(x=>x.Flow=="Provision"&&x.Plan==240m&&x.Posted==null),"Allocation entered spending.");
        periods.SelectedIndex=1;
        Check(food().Plan==80m&&food().Posted==52m&&food().Evidence.Count==3,"January exact cents or posting evidence.");
        grid.SelectedItem=food();
        if(create){
            RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"year-backfill.png"),1030,630,120);
            Click(w,"Save _as...");Click(smokeVersion,"Cancel");Check(original.SequenceEqual(Digest()),"Cancelled copy wrote.");
            Click(w,"Save _as...");Field(smokeVersion,"YearName").Text="Example second";
            Click(smokeVersion,"Save budget");Check(!smokeVersion.HasProblem&&selector.Items.Count==3,"Year copy failed.");
            periods.SelectedIndex=1;grid.SelectedItem=food();
            Click(w,"_Monthly target...");Field(smokeVersion,"YearAmount").Text="83.15";Click(smokeVersion,"Save target");
            Check(!smokeVersion.HasProblem&&food().Plan==83.15m,"Copy target edit failed.");
            Click(w,"Re_name...");Field(smokeVersion,"YearName").Text="Example revised";Click(smokeVersion,"Rename");
            Check(!smokeVersion.HasProblem&&periods.SelectedIndex==1&&food().Plan==83.15m,"Year rename failed.");
            Click(w,"Arc_hive...");Click(smokeVersion,"Archive");
            Check(!smokeVersion.HasProblem,"Archive failed.");
        }
        pick("Example revised");
        Check(((YearChoice)selector.SelectedItem).Archived&&periods.SelectedIndex==1&&food().Plan==83.15m,"Archived plan lost changes.");
        periods.SelectedIndex=1;grid.SelectedItem=food();
        Check(!Controls<Button>(w).Single(b=>Equals(b.Content,"_Monthly target...")).IsEnabled&&food().Plan==83.15m,"Archived edit enabled.");
        if(!create)RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"year-archive.png"),956,580,144);
        pick("2026");Check(periods.SelectedIndex==1&&food().Plan==80m,"Save As edited original.");
        pick("Baseline");Check(periods.SelectedIndex==0&&basis.SelectedIndex==17&&budgetDay==18&&food().Plan==null&&Selected.Balance==523600,"Selecting a year changed the household.");
        if(!create)Check(original.SequenceEqual(Digest()),"View changed file.");
        w.Close();
    }
    void SeedYear(string folder){
        MakeCashAccount("2026-01-01","2000");
        var setup=SetupWindow();Field(setup,"AccountName").Text="Fictional savings";
        Field(setup,"OpeningDate").Text="2026-01-01";Field(setup,"OpeningBalance").Text="300";
        Click(setup,"_Next >");Click(setup,"_Next >");Click(setup,"_Finish");
        ChooseFixtureAccount("Fictional everyday");
        var rows=FictionalOfxRow("20260117","pre","New World Village","-12");
        for(int i=1;i<=4;i++){
            rows+=FictionalOfxRow("20260"+i+"18","g"+i,"New World Village",(-20-i*10).ToString())+
                FictionalOfxRow("20260"+i+"19","w"+i,"Fictional wages","1000")+
                FictionalOfxRow("20260"+i+"20","u"+i,"Fictional pantry","-10");
        }
        rows+=FictionalOfxRow("20260518","tail","New World Village","-70")+
            FictionalOfxRow("20260305","repair","Fictional repairs","-300")+
            FictionalOfxRow("20260404","cinema","Fictional cinema","-12")+
            FictionalOfxRow("20260202","move","Transfer to savings","-150");
        var day=Path.Combine(folder,"Example-day.ofx");
        File.WriteAllText(day,ExportDays("20260101","20260601",rows,"20260531","5236"));
        var p=PreviewFixtureFile(day);var g=Controls<DataGrid>(p).Single();
        foreach(var rule in new[]{new[]{"Fictional wages","Income / Salary"},new[]{"Fictional repairs","Vehicle / Repairs"},new[]{"Fictional cinema","Cinema"}}){
            foreach(var item in g.Items.Cast<ImportRow>().Where(r=>r.Payee==rule[0]).ToList()){
                if(item.ReviewedCategory!=null)continue;
                g.SelectedItem=item;Click(p,"By _merchant...");
                Combo(smokeMerchant,"MerchantCategory").Text=rule[1];Click(smokeMerchant,"Apply to preview");
            }
        }
        Click(p,"Use shown suggestions");Click(p,"Import selected");
        Check(Selected.Balance==523600,"Everyday fixture failed.");
        ChooseFixtureAccount("Fictional savings");
        var saving=Path.Combine(folder,"Example-saving.ofx");
        File.WriteAllText(saving,ExportDays("20260101","20260601",FictionalOfxRow("20260203","other","Transfer received","150")+
            FictionalOfxRow("20260530","interest","Sample interest","1"),"20260531","451"));
        var second=PreviewFixtureFile(saving);
        var incoming=Controls<DataGrid>(second).Single();
        incoming.SelectedItem=incoming.Items.Cast<ImportRow>().Single(x=>x.Payee=="Transfer received");
        Click(second,"_Keep as new");Click(second,"Import selected");
        ChooseFixtureAccount("Fictional everyday");register.SelectedItem=FixturePosting("Transfer to savings");
        var link=TransferReviewWindow();Controls<DataGrid>(link).Single().SelectedIndex=0;Click(link,"_Link selected postings");
        tabs.SelectedIndex=0;budgetMonth.Text="2026-03";asOf.Text="2026-05-31";RefreshBudget();
        InvokeMenu(this,"_Import targets...");var f=smokeStarter;Combo(f,"StartOn").SelectedIndex=17;
        Field(f,"PlanLines").Text="Cinema=0\nVehicle / Repairs=90";Click(f,"_Review");Click(f,"_Save targets");
    }
    void YearJourney(string folder,string stage){
        var before=Digest();InvokeMenu(this,"_Year review...");
        var w=smokeYear;
        var year=Combo(w,"ReviewYear");var anchor=Combo(w,"ReviewBasis");var period=Combo(w,"ReviewPeriods");
        year.Text="2026";Field(w,"ReviewCut").Text="2026-05-31";anchor.SelectedIndex=17;
        smokeProof=Directory.GetFiles(folder,"Example-*.ofx");
        Click(w,"_Verify exports...");
        var grid=Controls<DataGrid>(w).Single(g=>g.Name=="YearCategories");
        var evidence=Controls<DataGrid>(w).Single(g=>g.Name=="YearEvidence");
        Func<string,YearExpense> line=name=>grid.Items.Cast<YearExpense>().Single(r=>r.Category==name&&r.Flow=="Expense");
        Func<string,string> caption=name=>Controls<TextBlock>(w).Single(t=>t.Name==name).Text;
        Action<bool> assertResult=changed=>{
            var food=line("Household / Groceries");
            Check(food.Typical==(changed?55m:45m)&&food.Posted==(changed?302m:262m)&&food.History=="4 / 4"&&food.Plan==null&&
                food.Evidence.Count==(changed?10:6)&&line("Cinema").Plan==0&&line("Vehicle / Repairs").Plan==90m&&
                line("Vehicle / Repairs").State=="One period"&&caption("YearTypical").Contains(changed?"55.00":"45.00")&&
                caption("YearFigures").Contains("4,000.00")&&caption("YearFigures").Contains(changed?"614.00":"574.00")&&
                caption("YearFigures").Contains(changed?"Unresolved (1)":"Unresolved (5)")&&caption("YearStatus").Contains("4 complete")&&period.Items.Count==8&&period.Items[1].ToString().Contains("Partial dates")&&
                period.Items[6].ToString().Contains("Partial dates")&&Selected.Balance==523600,"Native year totals, period basis or evidence changed.");
        };
        bool done=stage=="year-reopen";
        assertResult(done);Click(w,"_Show");assertResult(done);
        anchor.SelectedIndex=0;Click(w,"_Show");
        Check(caption("YearStatus").Contains("5 complete")&&line("Cinema").Plan==null&&period.Items.Count==7,"Calendar billing dates or target bleed.");
        anchor.SelectedIndex=17;Click(w,"_Show");assertResult(done);
        period.SelectedIndex=7;
        Check(line("Household / Groceries").Posted==(done?220m:180m)&&line("Household / Groceries").Evidence.Count==(done?8:4)&&
            caption("YearFigures").Contains(done?"532.00":"492.00"),"Complete cycles included an edge.");
        Field(w,"ReviewCut").Text="2026-07-31";Click(w,"_Show");
        Check(caption("YearTypical").Contains("Incomplete statement coverage"),"Missing statement warning.");
        period.SelectedIndex=7;
        Check(caption("YearFigures").Contains("No verified activity")&&line("Household / Groceries").Posted==null,"Missing period presented as zero.");
        Field(w,"ReviewCut").Text="2026-05-31";Click(w,"_Show");assertResult(done);
        period.SelectedIndex=1;Check(line("Household / Groceries").Posted==12m,"17th boundary.");
        period.SelectedIndex=2;Check(line("Household / Groceries").Posted==(done?40m:30m),"18th boundary.");
        period.SelectedIndex=0;grid.SelectedItem=line("Household / Groceries");
        Check(before.SequenceEqual(Digest()),"Year report modified source.");
        if(stage=="year-create"){
            RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"year-review.png"),1020,611,120);
            assertResult(false);
            Check(Controls<Button>(w).Single(x=>Equals(x.Content,"Review _target...")).IsEnabled,"Review disabled after layout.");
            smokeStarter=null;
            Click(w,"Review _target...");
            var t=Controls<DataGrid>(smokeStarter).Single().Items.Cast<StartTarget>().Single();
            Check(t.Proposed==45m&&t.Category=="Household / Groceries"&&t.Missing,"Target handoff lost evidence.");
            RenderElement((FrameworkElement)smokeStarter.Content,Path.Combine(folder,"year-suggestion.png"),680,405,120);
            Click(smokeStarter,"Cancel");Check(before.SequenceEqual(Digest()),"Target preview saved.");
        }else if(stage=="year-correct"){
            grid.SelectedItem=line("Uncategorised");var group=Combo(w,"ReviewPayees");group.SelectedIndex=1;
            Check(evidence.Items.Count==4,"Merchant grouping crossed scopes.");
            RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"year-group.png"),924,543,144);
            Click(w,"_Categorise group...");smokeCorrection.Close();
            Check(before.SequenceEqual(Digest()),"Review wrote a category.");
            Click(w,"_Categorise group...");
            ((ComboBox)smokeCorrection.FieldControl("Category")).Text="Household / Groceries";
            Click(smokeCorrection,"_Apply");assertResult(true);Click(w,"_Show");assertResult(true);w.Close();
        }else{
            RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"year-after.png"),980,576,96);
            Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
            var r=evidence.Items.Cast<BudgetPosting>().Single(x=>x.Date=="2026-01-17");
            evidence.SelectedItem=r;Press(evidence,Key.Enter,Keyboard.PreviewKeyDownEvent);
            Check(Selected.Id==r.AccountId&&((Row)register.SelectedItem).Id==r.Id&&before.SequenceEqual(Digest()),"Wrong drilldown or writes.");
            BackPage();
            var returned=Controls<DataGrid>(smokeYear).Single(g=>g.Name=="YearEvidence");
            Check(((BudgetPosting)returned.SelectedItem).Id==r.Id&&Field(smokeYear,"ReviewCut").Text=="2026-05-31","Back lost year period or posting.");
            smokeYear.Close();
        }
    }
}
}