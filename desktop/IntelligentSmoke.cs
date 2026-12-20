using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
namespace Moneywork {
 partial class MainWindow {
    static void ReviewShots(Window w,string folder,string name,int width,int height){
        foreach(int dpi in new[]{96,120})RenderElement((FrameworkElement)w.Content,Path.Combine(folder,name+"-"+dpi+".png"),width,height,dpi);
    }
    static void ReviewPendingFixture(long account){
        foreach(var batch in Core.Arr(Core.Dict(AccountAction(account,"statement_inbox")["inbox"])["batches"]).Select(Core.Dict)){
            if(Core.Num(batch["pending"])==0)continue;
            var data=Core.Dict(AccountAction(account,"statement_batch","batch_id",batch["id"])["batch"]);
            var keys=Core.Arr(data["rows"]).Select(Core.Dict).Where(r=>r["entry_id"]!=null&&!(bool)r["reviewed"]).Select(r=>r["entry_id"]).ToArray();
            AccountAction(account,"review_statement_rows","batch_id",batch["id"],"revision",data["revision"],"entry_ids",keys,"approve",true);
        }
    }
    internal static void ExerciseIntelligent(string folder){
        string prior=Core.Db;
        string path=Path.Combine(Path.GetTempPath(),"MW-intelligent-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;
        try{
            Core.Db=path;
            foreach(var a in new[]{new[]{"Fictional everyday","Everyday","1000"},new[]{"Rainy day","Savings","0"},new[]{"Visa","Credit card","-250"}})
                Core.Call(Core.Req("new_account","name",a[0],"kind",a[1],"date","2027-01-01","amount",a[2]));
            Core.Call(Core.Req("remember_budget","id",1,"month","2027-01-01","as_of","2027-01-10","buffer",30000,"scenario_id",0));
            Core.Call(Core.Req("add_entry","id",1,"date","2027-01-05","payee","Kauri Dental","amount","-28.90","category","Health","memo","Keep handwritten note"));
            Core.Call(Core.Req("save_split","id",1,"entry_id",1,"revision",0,"parts",new[]{new{category="Health",amount="25"},new{category="Other",amount="3.90"}}));
            Core.Call(Core.Req("add_entry","id",2,"date","2027-01-07","payee","Transfer","amount","125","category","Other"));
            Core.Call(Core.Req("add_entry","id",3,"date","2027-01-08","payee","Payment received","amount","250","category","Other"));
            foreach(var item in new[]{new[]{"Koru Payroll","06","2200","Salary"},new[]{"Waikato Power","11","-120","Power"},new[]{"Insurance","14","-100","Insurance"}})
                Core.Call(Core.Req("save_bill","id",1,"source","once","bill_id",0,"name",item[0],"start","2027-01-"+item[1],"end","","amount",item[2],"category",item[3],"frequency","monthly"));
            string text=FictionalOfx(FictionalOfxRow("20270105","n1","Koru Payroll","2200")+
                FictionalOfxRow("20270106","n2","Kauri Dental","-28.90")+FictionalOfxRow("20270106","n3","Transfer to rainy day","-125")+
                FictionalOfxRow("20270107","n4","Visa repayment","-250")+FictionalOfxRow("20270108","n5","EFTPOS NEW WORLD 15","-100.01")+
                FictionalOfxRow("20270109","n6","Waikato Power","-125.35")+FictionalOfxRow("20270110","n7","Tui Cafe","-6.40")+
                FictionalOfxRow("20270110","n8","Tui Cafe","-6.40"),"20270110","2557.94");
            var policy=new{name="Food and supplies",priority=10,enabled=true,
                conditions=new[]{new{group=1,field="Payee",op="Starts with",value="EFTPOS NEW WORLD"},new{group=1,field="Type",op="Exact",value="Payment"}},
                actions=new{payee="New World",tags=new[]{"family"},split=new[]{new{category="Supplies",value="10.00"},new{category="Food",value="75%"},new{category="Other",value="25%"}}}};
            var state=RuleRequest(1,"save_rule","rule",policy,"revision",RuleRequest(1,"transaction_rules")["revision"],"approve",true);
            var work=Directory.CreateDirectory(Path.Combine(folder,"walkthrough")).FullName;
            string file=Path.Combine(work,"January.ofx");File.WriteAllText(file,text);
            File.Copy(path,Path.Combine(work,"Fictional-week.sqlite"),true);
            w=App.OpenFixtureThroughWelcome(path,false);
            var preview=w.PreviewFixtureFile(file);
            var grid=Controls<DataGrid>(preview).Single();
            var rows=grid.Items.Cast<ImportRow>().ToArray();
            Check(rows.Length==8&&rows.SelectMany(r=>r.Matches).Count()==5,"Five matches expected.");
            grid.SelectedItem=rows[5];ReviewShots(preview,folder,"statement",1110,665);
            Click(preview,"Matched  3");Check(grid.Items.Count==3,"Matching drilldown");
            Click(preview,"All  8");grid.SelectedIndex=1;Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
            Check(rows[1].Accepted,"Keyboard acceptance was lost.");
            grid.SelectedItem=rows[5];Click(preview,"_Keep as new");
            Click(preview,"Accept confident");
            Check(!rows[5].Accepted&&rows[5].Include,"Bulk acceptance changed a deliberate keep.");
            grid.UnselectAll();grid.SelectedItem=rows[5];Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
            Check(rows.All(r=>r.Accepted),"Unaccepted: "+String.Join(", ",rows.Where(r=>!r.Accepted).Select(r=>r.Payee)));
            ReviewShots(preview,folder,"accepted",1110,665);Click(preview,"Import selected");
            Check(w.Selected.Balance==255794&&w.Selected.ToReview==0,"Import failed. "+Controls<TextBlock>(preview).Single(t=>t.Name=="ImportOutcome").Text);
            w.OpenInbox();ReviewShots(w.inboxWindow,folder,"inbox",1090,640);
            Click(w.inboxWindow,"Reconcile statement…");var statement=w.inboxHandoff;Click(statement,"Mark all shown");Click(statement,"_Save clearance");
            Check(Core.Arr(w.Assistant("statement_history")["statements"]).Length==0,"Clearance closed the statement.");
            statement.Close();w.Close();
            w=App.OpenFixtureThroughWelcome(path,false);w.OpenInbox();
            Click(w.inboxWindow,"Reconcile statement…");statement=w.inboxHandoff;
            Check(Controls<DataGrid>(statement).Single().Items.Cast<StatementItem>().Count(r=>r.Clear)==8,"Cleared marks not retained.");
            ReviewShots(statement,folder,"balance",885,475);Click(statement,"_Finish statement");w.Close();
            w=App.OpenFixtureThroughWelcome(path,false);
            var history=w.HistoryWindow();Check(Controls<DataGrid>(history).Single().Items.Cast<PastStatement>().Single().Closing==2557.94m,"Reopen lost statement.");
            history.Close();var repeat=w.PreviewFixtureFile(file);
            Check(Controls<DataGrid>(repeat).Single().Items.Cast<ImportRow>().All(r=>r.Status=="duplicate"&&!r.Include),"Provider replay not blocked.");
            ReviewShots(repeat,folder,"overlap",1110,665);repeat.Close();
            w.tabs.SelectedIndex=1;ReviewShots(w,folder,"register",1190,704);
            var editor=w.RuleEditor(w,1,state,Core.Dict(Core.Arr(state["rules"])[0]),false,null,null);
            Click(editor,"_Preview history");ReviewShots(editor,folder,"rule",1070,697);editor.Close();
            foreach(int i in new[]{0,1,2}){
                var rules=w.RulesWindow(1,i);ReviewShots(rules,folder,new[]{"rules","audit","variance"}[i],1020,525);rules.Close();
            }
            Check(Core.Num(Core.Dict(w.Assistant("payday","as_of","2027-01-10","payday","2027-01-25","buffer","300","scenario_id",0)["estimate"])["available"])==215794,"Incorrect spending room.");
            File.Copy(path,Path.Combine(work,"Fictional-closed.sqlite"),true);
            var food=w.register.Items.Cast<Row>().Single(r=>r.Payee=="New World");
            Check(food.BankPayee=="EFTPOS NEW WORLD 15","Original name lost in rule creation.");
            var fromRow=w.RuleEditor(w,1,state,null,false,food,"Food");
            Click(fromRow,"_Preview history");Click(fromRow,"Save rule");
            var created=Core.Arr(RuleRequest(1,"transaction_rules")["rules"]).Select(Core.Dict).Single(r=>Equals(r["name"],"EFTPOS NEW WORLD 15"));
            Check(Core.Arr(created["conditions"]).Length==3,"Account and payment direction missing.");
        }finally{if(w!=null)w.Close();Core.Db=prior;if(File.Exists(path))File.Delete(path);}
    }
 }
}
