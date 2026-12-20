using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
partial class MainWindow {
    internal static void MerchantJourney(string folder){
        string prior=Core.Db,file=Path.Combine(folder,"Fictional-source.sqlite");
        MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(file,true);
            w.CategorySetup(folder);
            w.MerchantImport(folder);
            var before=Digest();w.Close();w=App.OpenFixtureThroughWelcome(file,false);
            var again=w.PreviewFixtureFile(Path.Combine(folder,"Fictional-next.csv"));
            var rows=Controls<DataGrid>(again).Single().Items.Cast<ImportRow>().ToArray();
            Check(rows[0].Source=="saved"&&rows[0].Suggestion=="Education / Supplies"&&
                rows[1].Suggestion==null&&rows[2].Source=="saved"&&rows[2].Suggestion=="Dining / Work lunches",
                "Reopened exact-payee corrections changed.");
            Click(again,"Cancel");
            Check(before.SequenceEqual(Digest()),"Reopening category preview changed the ledger.");
        }finally{if(w!=null)w.Close();Core.Db=prior;}
    }
    const string MerchantHeader="Date,Unique Id,Payee,Amount,Memo\n";
    void CategorySetup(string folder){
        var before=Digest();var w=SetupWindow();var file=Path.Combine(folder,"Fictional-start.csv");
        File.WriteAllText(file,MerchantHeader+
            "2027-01-03,m1,EFTPOS NEW WORLD HARBOUR,-32.10,Card\n"+
            "2027-01-04,m2,New World Village,-18.40,EFTPOS\n"+
            "2027-01-05,m3,New World Valley,-9.50,EFTPOS\n"+
            "2027-01-06,m4,STRIPE,-14.00,Example tickets\n"+
            "2027-01-07,m5,STRIPE,-62.75,Example tools\n"+
            "2027-01-08,m6,Transfer to savings,-200.00,Unmatched\n"+
            "2027-01-09,m7,BP Harbour,-64.00,EFTPOS\n"+
            "2027-01-10,m8,Fern Cafe,-7.25,EFTPOS\n");
        Field(w,"AccountName").Text="Sample everyday";Field(w,"OpeningDate").Text="2027-01-01";
        Field(w,"OpeningBalance").Text="2000";Click(w,"_Next >");Field(w,"StatementPath").Text=file;Click(w,"_Next >");
        var grid=Controls<DataGrid>(w).Single();var rows=grid.Items.Cast<ImportRow>().ToList();
        Check(rows.Count==8&&rows.All(r=>r.Include&&r.ReviewedCategory==null),"Initial category preview changed selection.");
        Check(rows[0].FamilyCount==3&&rows[3].Key==null&&rows[4].Key==null&&rows[5].Source=="transfer","Unsafe group.");
        rows[2].PostingCategory="Education / Supplies";
        grid.SelectedItem=rows[7];Click(w,"By _merchant...");
        Combo(smokeMerchant,"MerchantCategory").Text="Dining / Work lunches";
        Controls<CheckBox>(smokeMerchant).Single().IsChecked=true;
        Click(smokeMerchant,"Apply to preview");
        Click(w,"Use shown suggestions");
        Check(rows.Take(2).All(r=>r.PostingCategory=="Household / Groceries")&&rows[2].PostingCategory=="Education / Supplies"&&
            rows.Skip(3).Take(3).All(r=>r.ReviewedCategory==null)&&rows[7].Remember&&before.SequenceEqual(Digest()),"Setup category protection failed.");
        Field(w,"ExpectedClosing").Text="1592.00";
        RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"setup-review.png"),970,445,120);
        Click(w,"_Finish");Check(Selected!=null&&Selected.Balance==159200,"Setup closing changed.");
    }
    void MerchantImport(string folder){
        var file=Path.Combine(folder,"Fictional-large.csv");
        var next=Path.Combine(folder,"Fictional-next.csv");
        File.WriteAllText(next,MerchantHeader+"2027-02-10,next1,Sample Supplies,-10.00,EFTPOS\n2027-02-11,next2,Sample Supplies Annex,-25.00,EFTPOS\n2027-02-12,next3,Fern Cafe,-6.35,EFTPOS\n");
        var text=new StringBuilder(MerchantHeader);
        text.Append("2027-01-11,x1,Sample Supplies,-103.12,EFTPOS\n2027-01-12,x2,Sample Supplies,-42.88,EFTPOS\n"+
          "2027-01-13,x3,Fern Cafe,-8.50,EFTPOS\n2027-01-14,x4,New World Valley,-55.00,EFTPOS\n"+
          "2027-01-15,x5,New World Village,-6.00,EFTPOS\n2027-01-16,x6,NEW WORLD HARBOUR,-34.00,EFTPOS\n"+
          "2027-01-17,x7,Stripe,-41.00,Example books\n2027-01-17,x8,Stripe,-28.00,Example courier\n"+
          "2027-01-18,x9,Transfer to savings,-200.00,Unmatched\n2027-01-19,x10,BP Harbour,-32.00,EFTPOS\n"+
          "2027-01-09,m7,BP Harbour,-64.00,EFTPOS\n2027-01-10,x12,New World East,-7.25,EFTPOS\n");
        for(int i=12;i<1500;i++)text.Append("2027-01-20,test-"+i+",Fictional kiosk,-0.01,EFTPOS\n");
        File.WriteAllText(file,text.ToString());
        var before=Digest();var w=PreviewFixtureFile(file);var grid=Controls<DataGrid>(w).Single();
        var rows=grid.Items.Cast<ImportRow>().ToList();
        Check(rows.Count==1500&&rows.Count(r=>r.Include)==1498&&rows[10].Status=="duplicate"&&
            rows[11].Decision=="Undecided"&&rows[11].Suggestion==null,"Overlap changed on preview.");
        var decisions=rows.Select(r=>r.Decision).ToList();
        Check(rows[2].Source=="saved"&&rows[2].Suggestion=="Dining / Work lunches","Missing setup correction.");
        grid.SelectedItem=rows[6];Click(w,"By _merchant...");
        var single=(MerchantGroup)Combo(smokeMerchant,"MerchantGroups").SelectedItem;
        Check(single.Members.Count==1&&single.Members[0]==rows[6]&&!Controls<CheckBox>(smokeMerchant).Single().IsEnabled&&
            Controls<ListBox>(smokeMerchant).Single(b=>b.Name=="MerchantNames").Items[0].ToString().Contains("Example books"),
            "Processor lost its individual evidence.");
        Click(smokeMerchant,"Cancel");
        grid.SelectedItem=rows[0];
        Click(w,"By _merchant...");
        Check(((MerchantGroup)Combo(smokeMerchant,"MerchantGroups").SelectedItem).Cents==-14600,"Merchant subtotal mismatch.");
        Combo(smokeMerchant,"MerchantCategory").Text="Education / Supplies";
        Check(Controls<CheckBox>(smokeMerchant).Single().IsChecked!=true,"Remember defaulted on.");
        Controls<CheckBox>(smokeMerchant).Single().IsChecked=true;
        CaptureEntry(smokeMerchant,Path.Combine(folder,"merchant.png"));
        Click(smokeMerchant,"Cancel");
        Check(rows[0].ReviewedCategory==null&&before.SequenceEqual(Digest()),"Cancel edited the register.");
        Click(w,"By _merchant...");
        Combo(smokeMerchant,"MerchantCategory").Text="Education / Supplies";
        Controls<CheckBox>(smokeMerchant).Single().IsChecked=true;
        Click(smokeMerchant,"Apply to preview");
        var summary=Controls<TextBlock>(w).Single(t=>t.Name=="CategorySummary").Text;
        Check(summary.Contains("3 decisions (1490 rows)")&&summary.Contains("83.88")&&summary.Contains("1 possible transfer"),"Unknown amount or decision count drifted.");
        grid.ScrollIntoView(rows[0]);
        RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"proposals.png"),1060,670,96);
        Click(w,"Use shown suggestions");
        Check(rows[0].Remember&&rows[1].Remember&&rows[2].ReviewedCategory=="Dining / Work lunches"&&
            rows.Skip(6).Take(3).All(r=>r.ReviewedCategory==null)&&decisions.SequenceEqual(rows.Select(r=>r.Decision))&&
            before.SequenceEqual(Digest()),"Approval scope or decisions changed.");
        Click(w,"Import selected");
        Check(Selected.Balance==159200-55050-1488,"Large import amount or inclusion mismatch.");
    }
}
}
