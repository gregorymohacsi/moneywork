using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;

namespace Moneywork {
 partial class MainWindow {
    const string FictionalRemote="acc_fictionaleveryday";
    sealed class FakeAsb{
        public int Accounts,Pages;
        public string Error="";
        readonly JavaScriptSerializer json=new JavaScriptSerializer();
        object Line(string id,string when,decimal amount,string description){
            return new{_id="trans_"+id,_account=Error=="scope"?"acc_unrelated":FictionalRemote,_connection="conn_fixture",
                date=when,description=description,amount=amount,type=amount>=0?"CREDIT":"DEBIT"};
        }
        public string Read(string url){
            string root=AkahuReader.Root+FictionalRemote;
            if(url==root){
                Accounts++;
                if(Error=="denied")throw new AkahuReader.RemoteFailure(403);
                return json.Serialize(new{success=true,item=new{_id=FictionalRemote,status=Error=="inactive"?"INACTIVE":"ACTIVE",
                    connection=new{_id="conn_fixture",name="ASB"},balance=new{current=Error=="changed"&&Accounts>1?0m:1472.27m,currency=Error=="currency"?"USD":"NZD"},
                    refreshed=new{balance="2026-01-31T10:59:59.999Z",transactions="2026-01-31T10:58:00.000Z"}}});
            }
            string query=root+"/transactions?start=2025-12-31T10%3A59%3A59.999Z&end=2026-01-31T10%3A59%3A59.999Z";
            Check(url==query||url==query+"&cursor=p%2B2%2F%3D","Unexpected account, date boundary or cursor.");
            Pages++;
            if(Error=="empty")return "{\"success\":true,\"items\":[],\"cursor\":{\"next\":null}}";
            if(url==query)return json.Serialize(new{success=true,items=new[]{
                Line("fee","2026-01-19T18:30:00.000Z",Error=="precision"?-3.051m:-3.05m,"Sample account fee"),
                Line("pay","2026-01-17T11:00:00.000Z",500,"Sample employer")},cursor=new{next="p+2/="}});
            if(Error=="page")throw new AkahuReader.RemoteFailure(429);
            if(Error=="missing")return "{\"success\":true,\"items\":[]}";
            return json.Serialize(new{success=true,items=new[]{
                Line(Error=="repeat"?"fee":"transit","2026-01-17T10:59:59.999Z",-12.34m,"Sample Transit"),
                Line("same","2026-01-16T11:00:00.000Z",-12.34m,"Sample Coffee")},cursor=new{next=Error=="loop"?"p+2/=":null}});
        }
    }
    static void AsbDates(){
        Func<int,int,string> boundary=(month,day)=>AkahuReader.Bound(new DateTime(2026,month,day));
        Check(boundary(4,5)=="2026-04-04T10:59:59.999Z"&&boundary(4,6)=="2026-04-05T11:59:59.999Z","NZ 25-hour day.");
        Check(boundary(9,27)=="2026-09-26T11:59:59.999Z"&&boundary(9,28)=="2026-09-27T10:59:59.999Z","NZ 23-hour day.");
        Check(AkahuReader.Local("2026-04-05T11:59:59.999Z")=="05 Apr 2026 23:59 NZ"&&
            AkahuReader.Local("2026-04-05T12:00:00.000Z")=="06 Apr 2026 00:00 NZ","Midnight after NZ daylight saving ends.");
        Check(AkahuReader.Local("2026-09-27T10:59:59.999Z")=="27 Sep 2026 23:59 NZ"&&
            AkahuReader.Local("2026-09-27T11:00:00.000Z")=="28 Sep 2026 00:00 NZ","Midnight after NZ daylight saving starts.");
        Check(AkahuReader.Local("2026-06-10T11:59:59.999Z")=="10 Jun 2026 23:59 NZ"&&AkahuReader.Local("2026-06-10T12:00:00.000Z")=="11 Jun 2026 00:00 NZ","Winter midnight.");
    }
    void StartAsb(FakeAsb fixture,bool linked){
        fictionalAsb=fixture.Read;
        InvokeMenu(this,"Refresh _ASB…");
        var input=Field(asbWindow,"AkahuAccount");
        Check(input.IsReadOnly==linked&&input.Text==(linked?FictionalRemote:""),"Mapping changed.");
        Field(asbWindow,"AsbStart").Text="01/01/2026";Field(asbWindow,"AsbEnd").Text="31/01/2026";
        if(!linked){
            input.Text=FictionalRemote;Click(asbWindow,"_Preview settled entries");
            Check(fixture.Accounts==0,"Mapping guessed without confirmation.");
            Controls<CheckBox>(asbWindow).Single(b=>b.Name=="ConfirmAsb").IsChecked=true;
            Check(Controls<TextBlock>(asbWindow).Single(t=>t.Name=="RefreshStatus").Text=="","Stale mapping error.");
        }
    }
    static void AsbShot(Window window,string folder,string name,int width,int height,int dpi){
        RenderElement((FrameworkElement)window.Content,Path.Combine(folder,"asb-"+name+".png"),width,height,dpi);
    }
    void ImportAsb(string folder){
        MakeCashAccount("2026-01-01","1000");
        string ofx=FictionalOfx(FictionalOfxRow("20260117","trans_same","Sample espresso","-12.34")+
            FictionalOfxRow("20260117","pay","Fictional payroll","500"),"20260118","1487.66");
        Click(PreviewWindow("Fictional.ofx","ofx",ofx,"auto"),"Import selected");
        Check(Selected.Balance==148766,"Seed OFX failed.");
        var before=Digest();
        var source=new FakeAsb{Error="page"};
        StartAsb(source,false);AsbShot(asbWindow,folder,"setup",565,350,120);
        Click(asbWindow,"_Preview settled entries");
        Check(source.Pages==2&&bankPreview==null&&before.SequenceEqual(Digest()),"Second-page failure imported data.");
        Check(Controls<TextBlock>(asbWindow).Any(t=>t.Name=="RefreshStatus"&&t.Text.Contains("No data updated")),"Failed refresh implied success.");
        source.Error="";Click(asbWindow,"_Preview settled entries");
        Check(bankPreview!=null&&source.Pages==4&&source.Accounts==3,"Retry did not restart all pages.");
        Click(bankPreview,"Cancel");Check(before.SequenceEqual(Digest()),"Cancel changed the file.");
        for(int i=0;i<2;i++){
            StartAsb(new FakeAsb(),false);Click(asbWindow,"_Preview settled entries");
            var grid=Controls<DataGrid>(bankPreview).Single();
            var rows=grid.Items.Cast<ImportRow>().ToArray();
            var list=Controls<ListBox>(bankPreview).Single(x=>x.Name=="ExistingPostings");
            Check(rows.Length==4&&rows.Count(r=>r.Include)==1&&rows.Count(r=>r.Status=="possible_duplicate")==3,"Ambiguous matches not held.");
            Check(rows[1].Date=="2026-01-18"&&rows.Skip(2).All(r=>r.Date=="2026-01-17"),"NZ midnight lost.");
            foreach(int n in new[]{1,3}){
                grid.SelectedItem=rows[n];list.SelectedIndex=0;
                Check(list.Items.Count==1&&((BankOption)list.SelectedItem).Available,"Missing scoped evidence.");
                if(i==0&&n==3)AsbShot(bankPreview,folder,"overlap",1030,605,120);
                Click(bankPreview,"_Link selected posting");
            }
            grid.SelectedItem=rows[2];
            Check(rows[2].Decision=="Hold"&&!((BankOption)list.Items[0]).Available&&
                !Controls<Button>(bankPreview).Single(b=>Equals(b.Content,"_Link selected posting")).IsEnabled,"Posting was reusable.");
            Click(bankPreview,"Post as _separate");
            Check(rows.Count(r=>r.LinkedId!=0)==2&&rows.Count(r=>r.Include)==2,"Incorrect reviewed selection.");
            if(i==0){Click(bankPreview,"Cancel");Check(before.SequenceEqual(Digest()),"Cancelled review saved links.");continue;}
            AsbShot(bankPreview,folder,"approved-selection",913,550,144);
            Click(bankPreview,"Import selected");
        }
        Check(Selected.Balance==147227,"Reviewed import failed.");
        ReviewPendingFixture(Selected.Id);
        var statement=StatementWindow("2026-01-31",147227);
        Click(statement,"Mark all shown");AsbShot(statement,folder,"statement",842,448,120);
        Check(Controls<DataGrid>(statement).Single().Columns[2].ActualWidth>=220,"Statement payee collapsed.");
        Click(statement,"_Finish statement");
        Check(Core.Arr(Assistant("statement_history")["statements"]).Length==1,"Statement was not closed.");
    }
    void ReopenAsb(string folder){
        ChooseFixtureAccount("Fictional everyday");
        var original=Digest();
        foreach(var error in new[]{"denied","scope","currency","inactive","changed","precision","repeat","missing","loop"}){
            StartAsb(new FakeAsb{Error=error},true);Click(asbWindow,"_Preview settled entries");
            Check(asbWindow!=null&&bankPreview==null&&Controls<TextBlock>(asbWindow).Any(t=>t.Name=="RefreshStatus"&&t.Text.Length>0),"Unsafe refresh "+error);
            if(error=="denied")AsbShot(asbWindow,folder,"failed",563,407,96);
            Click(asbWindow,"Cancel");
        }
        StartAsb(new FakeAsb{Error="empty"},true);Click(asbWindow,"_Preview settled entries");
        Check(bankPreview!=null && !Controls<Button>(bankPreview).Single(b=>Equals(b.Content,"Import selected")).IsEnabled &&
            Controls<TextBlock>(bankPreview).Any(t=>t.Name=="ImportOutcome"&&t.Text.StartsWith("No settled")),"Empty coverage implied an import.");
        Click(bankPreview,"Cancel");
        StartAsb(new FakeAsb(),true);Click(asbWindow,"_Preview settled entries");
        Check(Controls<DataGrid>(bankPreview).Single().Items.Cast<ImportRow>().All(r=>r.Status=="duplicate"&&!r.Include),"Repeat posted twice.");
        Click(bankPreview,"Cancel");
        var ofx=FictionalOfx(FictionalOfxRow("20260120","alternate_fee","Fictional fee","-3.05"),"20260131","1472.27");
        var check=PreviewWindow("Review.ofx","ofx",ofx,"auto");
        Check(Controls<DataGrid>(check).Single().Items.Cast<ImportRow>().Single().Status=="possible_duplicate","OFX fallback bypassed links.");
        Click(check,"Cancel");
        Check(Selected.Balance==147227&&original.SequenceEqual(Digest()),"Failures or preview mutated the file.");
        var payload=new AkahuReader(new FakeAsb().Read).Fetch(FictionalRemote,new DateTime(2026,1,1),new DateTime(2026,1,31));
        File.WriteAllText(Path.Combine(folder,"asb-native.json"),new JavaScriptSerializer().Serialize(new{account=Selected.Id,balance=Selected.Balance,statement=payload}));
    }
    public static void ExerciseAsb(string folder){
        AsbDates();
        bool blocked=false;
        try{AkahuReader.LocalConnection(System.Threading.CancellationToken.None);}
        catch(InvalidOperationException){blocked=true;}
        Check(blocked,"Smoke must never read local keys or use live transport.");
        string previous=Core.Db,path=Path.Combine(Path.GetTempPath(),"Moneywork-ASB-"+Guid.NewGuid().ToString("N")+".sqlite");
        string copy=Directory.CreateDirectory(Path.Combine(folder,"walkthrough")).FullName;
        MainWindow w=null;
        try{
            w=App.OpenFixtureThroughWelcome(path,true,"NZD",new FileFormats{dates="dmy",numbers="dot",week="mon"});w.ImportAsb(folder);w.Close();w=null;
            var bytes=Digest();w=App.OpenFixtureThroughWelcome(path,false);w.ReopenAsb(folder);w.Close();w=null;
            Check(bytes.SequenceEqual(Digest()),"Reopening changed the ledger.");
            File.Copy(path,Path.Combine(copy,"Fictional-asb.sqlite"),true);
        }finally{if(w!=null)w.Close();Core.Db=previous;File.Delete(path);}
    }
 }
}
