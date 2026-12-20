using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    public static void ExerciseProgramme(string folder){
        if(!App.Smoke)throw new InvalidOperationException();
        var old=Core.Db;var path=Path.Combine(Path.GetTempPath(),"Programme-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow main=null;
        try{
            Appearance.Apply("Classic",false);
            main=App.OpenFixtureThroughWelcome(path,true);
            Core.Call(Core.Req("new_account","name","Everyday","kind","Everyday","date","2027-03-01","amount","7800"));
            Core.Call(Core.Req("new_account","name","Reserve fund","kind","Savings","date","2027-03-01","amount","2450"));
            var versions=new[]{120000,136000}.Select((n,i)=>new{name=i==0?"ACCIONA base":"ACCIONA uplift",terms=new{base_dollars=n,first_month=4,uplift_bps=i*500,uplift_start=5,uplift_end=12}}).ToArray();
            var review=AccountAction(0,"preview_salary_versions","source",new{year=2027,source_year=2027,text="Income / Salary=5500\nGroceries=620"},"category","Income / Salary","options",versions);
            AccountAction(0,"save_salary_versions","review",review["review"],"approve",true);
            Core.Call(Core.Req("finish_statement","id",1,"start","2027-03-01","end","2027-03-31","opening","7800","closing","7800","cleared",new long[0]));
            Action<string,string,string,string,string> bill=(day,label,n,cat,freq)=>Core.Call(Core.Req("save_bill","id",1,"bill_id",0,"source","once","name",label,"amount",n,"category",cat,"start","2027-04-"+day,"frequency",freq));
            bill("20","Monthly salary","5500","Income / Salary","monthly");
            bill("05","Home loan","-1930","Housing / Mortgage","monthly");
            bill("09","Electricity","-190.55","Utilities / Power","monthly");
            bill("12","Vehicle insurance","-105","Transport / Insurance","monthly");
            bill("16","Fibre broadband","-85","Utilities / Internet","monthly");
            bill("18","Piano lessons","-60","Education","weekly");
            bill("24","Council rates","-890","Rates","once");
            foreach(var line in new[]{new[]{"Groceries","620"},new[]{"Transport / Fuel","180"}})
                AccountAction(0,"edit_budget_plan","month","2027-04-01","approve",true,"edit",new {
                    operation="baseline",period="monthly_default",kind="category",flow="Expense",category=line[0],expected_cents=(int?)null,amount=line[1]});
            main.LoadAccounts();main.ChooseFixtureAccount("Everyday");main.PaydayPeriod("2027-03-31","1250");main.RememberBudget();
            InvokeMenu(main,"Cash Flow _Programme help");
            Check(main.lastGuide.Topic==GuideTopic.Start,"Help menu did not open the first project guide.");
            main.lastGuide.Close();
            InvokeMenu(main,"Cash Flow _Programme...");var window=main.programme;
            window.Review(folder);window.Close();
            main.Close();main=App.OpenFixtureThroughWelcome(path,false);main.ChooseFixtureAccount("Everyday");
            var before=Digest();
            InvokeMenu(main,"Cash Flow _Programme...");
            main.programme.ReviewReopen();
            Check(before.SequenceEqual(Digest()),"Opening the programme changed the file.");
            main.programme.Close();
            File.Copy(path,Path.Combine(folder,"Fictional actuals.sqlite"),true);
            InvokeMenu(main,"Cash _flow forecast...");
            Click(main.cashPlanner,"_Programme…");
            main.programme.ReviewReopen();
            main.programme.Close();main.cashPlanner.Close();
            Check(before.SequenceEqual(Digest()),"Forecast link changed the file.");
        }finally{if(main!=null)main.Close();Core.Db=old;File.Delete(path);}
    }
    sealed partial class Programme{
        void Shot(string folder,string file,int w=1420,int h=940,int dpi=96){
            var view=(FrameworkElement)Content;view.Measure(new Size(w,h));view.Arrange(new Rect(0,0,w,h));
            for(int i=0;i<3;i++){view.UpdateLayout();Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));}
            RenderElement(view,System.IO.Path.Combine(folder,file+".png"),w,h,dpi);
        }
        void Picture(string folder,string file){
            var page=(FrameworkElement)editor.Content;
            page.InvalidateMeasure();
            page.Measure(new Size(editor.Width,Double.PositiveInfinity));
            RenderElement(page,System.IO.Path.Combine(folder,file+".png"),(int)editor.Width,(int)Math.Ceiling(page.DesiredSize.Height),120);
        }
        void MenuPicture(string folder,string file){
            PopulateMenu();
            var menu=plot.ContextMenu;
            menu.Measure(new Size(480,620));
            Check(menu.DesiredSize.Height>100,"Missing context menu entries.");
            RenderElement(menu,System.IO.Path.Combine(folder,file+".png"),(int)Math.Ceiling(menu.DesiredSize.Width),(int)Math.Ceiling(menu.DesiredSize.Height),144);
        }
        void Submit(string button){
            Click(editor,button);
            Check(!editor.HasProblem,"Form: "+Controls<TextBlock>(editor).Single(t=>t.Name=="Validation").Text);
        }
        void Fill(string control,string value){MainWindow.Field(editor,control).Text=value;}
        void Stage(string label,string offset,string share){
            Click(editor,"+ Payment");
            Controls<TextBox>(editor).Last(t=>t.Name=="StageLabel").Text=label;
            Controls<ComboBox>(editor).Last(t=>t.Name=="StageOffset").Text=offset;
            Controls<TextBox>(editor).Last(t=>t.Name=="StageShare").Text=share;
        }
        void Create(string label,string kind,string start,string cost,int duration,long parent,bool staged){
            Click(this,"_Add activity…");
            Fill("ActivityName",label);Combo(editor,"ActivityKind").SelectedItem=kind;
            Fill("Cost",cost);Fill("ActivityStart",start);Fill("Duration",duration.ToString());
            if(parent>0){Click(editor,"+ Link");Combo(editor,"Predecessor").SelectedIndex=(int)parent-1;}
            if(staged){
                Controls<CheckBox>(editor).Single(b=>Equals(b.Content,"Move linked costs")).IsChecked=true;
                Stage("Deposit","0","30%");Stage("Materials","8","45%");Stage("Completion","Finish","25%");
            }
            Submit("_Apply");
        }
        static void MenuAction(ContextMenu menu,string caption){
            var command=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,caption));
            Check(command.IsEnabled,"Context command disabled: "+caption);
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        void GuideShot(string folder,string file){
            var view=(FrameworkElement)host.lastGuide.Content;
            view.Measure(new Size(850,630));view.Arrange(new Rect(0,0,850,630));
            view.UpdateLayout();Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            RenderElement(view,System.IO.Path.Combine(folder,file+".png"),850,630,120);
        }
        void ReviewGuide(string folder){
            var before=Digest();
            Press(this,Key.F1,Keyboard.PreviewKeyDownEvent);
            var guide=host.lastGuide;
            Check(guide.Topic==GuideTopic.Start,"F1 did not offer the first project.");
            GuideShot(folder,"13-Help");
            var input=MainWindow.Field(guide,"FindTopic");
            var list=Controls<ListBox>(guide).Single(t=>t.Name=="HelpContents");
            int all=list.Items.Count;
            Check(all==Enum.GetValues(typeof(GuideTopic)).Length,"Missing help topic.");
            for(int i=0;i<all;i++)list.SelectedIndex=i;
            input.Text="salary replace";
            Check(list.Items.Count==1&&guide.Topic==GuideTopic.Pay,"Full-text search did not find salary.");
            input.Text="nothingshouldmatchthis";
            Check(list.Items.Count==0,"Stale search results.");
            Press(guide,Key.Escape,Keyboard.PreviewKeyDownEvent);
            Check(list.Items.Count==all,"Escape failed to clear help search.");
            guide.Go(GuideTopic.Links);guide.Go(GuideTopic.Scope);
            Click(guide,"_Back");Check(guide.Topic==GuideTopic.Links,"Help Back failed.");
            Click(guide,"_Forward");Check(guide.Topic==GuideTopic.Scope,"Help Forward failed.");
            Click(guide,"Close");
            InvokeMenu(this,"_Mouse and keyboard shortcuts");
            Check(host.lastGuide.Topic==GuideTopic.Keys,"Shortcuts menu failed.");host.lastGuide.Close();
            tabs.SelectedIndex=2;Press(this,Key.F1,Keyboard.PreviewKeyDownEvent);
            Check(host.lastGuide.Topic==GuideTopic.Daily,"Daily balances help failed.");host.lastGuide.Close();
            tabs.SelectedIndex=0;
            plot.Choose(2);tabs.SelectedIndex=1;
            Check(status.Text.StartsWith("No movements on 3 Apr"),"A different day's movement was shown without an explanation.");
            tabs.SelectedIndex=0;plot.Choose(0);
            reserve.Text="invalid";
            bool rejected=false;
            try{ApplySettings();}catch(Exception){rejected=true;}
            Check(rejected&&pending&&reserve.Text=="invalid","Invalid reserve was applied or lost.");
            Press(reserve,Key.Escape,Keyboard.PreviewKeyDownEvent);
            Check(!pending&&reserve.Text==(string)Scope(draft)["buffer"],"Escape did not restore the last valid reserve.");
            Click(this,"Project _wizard…");Fill("ActivityName","First project");Fill("Cost","25");
            Submit("_Next");Check(!Controls<Button>(editor).Any(b=>Equals(b.Content,"+ Link")),"Offered a link without a predecessor.");
            Submit("_Next");Submit("_Add project");Check(Core.Num(Maps(data["spans"]).Single()["total"])==-2500,"Single payment wizard failed.");
            Click(this,"Undo");
            Check(before.SequenceEqual(Digest())&&!Dirty,"Help changed the file or draft.");
        }
        void ReviewWizard(string folder){
            string before=json.Serialize(draft);
            Click(this,"Project _wizard…");
            Click(editor,"_Next");Check(editor.HasProblem,"Missing name was accepted.");
            Fill("ActivityName","Kitchen refit");Fill("Cost","6800");Fill("ActivityStart","2027-04-10");
            Fill("Duration","20");Fill("ProjectReserve","1250");
            Submit("_Next");Submit("_Back");
            Picture(folder,"14-Wizard");Submit("_Next");
            Stage("Deposit","0","30%");Stage("Materials","8","45%");Stage("Completion","Finish","20%");
            Click(editor,"+ Link");Click(editor,"_Next");
            Check(editor.HasProblem,"Incomplete payment allocation was accepted.");
            Click(editor,"_Help (F1)");Check(host.lastGuide.Topic==GuideTopic.Payments&&editor.HasProblem,"Help cleared payment validation.");
            host.lastGuide.Close();
            Controls<TextBox>(editor).Last(t=>t.Name=="StageShare").Text="25%";
            Submit("_Back");Submit("_Next");
            Check(Controls<ComboBox>(editor).Last(t=>t.Name=="StageOffset").Text=="Finish","Back discarded a payment.");
            Picture(folder,"15-Wizard-payments");Submit("_Next");
            Picture(folder,"16-Wizard-review");
            Check(json.Serialize(draft)==before,"Review added unapproved changes.");
            Press(editor,Key.F1,Keyboard.PreviewKeyDownEvent);
            Check(host.lastGuide.Topic==GuideTopic.Solve,"Wrong review help.");host.lastGuide.Close();
            Click(editor,"Cancel");Check(json.Serialize(draft)==before,"Cancel changed the draft.");
            Click(this,"Project _wizard…");Fill("ActivityName","Staged project");Fill("Cost","6800");Fill("ActivityStart","2027-04-10");
            Fill("Duration","20");Fill("ProjectReserve","40000");Submit("_Next");Stage("Deposit","0","30%");Stage("Completion","Finish","70%");
            Submit("_Next");
            var add=Controls<Button>(editor).Single(b=>Equals(b.Content,"_Add project"));
            Check(!add.IsEnabled&&Controls<CheckBox>(editor).Single(b=>b.Name=="AcceptShortfall").Visibility==Visibility.Visible,"Infeasible date offered as safe.");
            Submit("_Back");Submit("_Back");Fill("ProjectReserve","1500");Submit("_Next");Submit("_Next");
            Check(add.IsEnabled,"Feasible project could not be added.");Submit("_Add project");
            Check(Item(draft,2)["scheduled"]!=null&&Core.Num(data["reserve"])==150000&&Core.Num(Core.Dict(data["summary"])["below"])==0,"Wizard did not apply date and reserve together.");
            Click(this,"Undo");Check(json.Serialize(draft)==before,"Wizard changes were not a single undo.");
            Click(this,"_Add activity…");Combo(editor,"ActivityKind").SelectedItem="Expense";Combo(editor,"Frequency").SelectedItem="Weekly";
            Fill("ActivityName","Extra lessons");Fill("Cost","50");Fill("Duration","15");Fill("ActivityStart","2027-04-03");
            Submit("_Apply");Check(Core.Num(Maps(data["spans"]).Last()["total"])==-15000,"Weekly expense did not apply per occurrence.");
            Click(this,"Undo");Check(json.Serialize(draft)==before,"Undo after recurring expense failed.");
        }
        internal void Review(string folder){
            Check(Core.Arr(data["days"]).Length==90,"Expected a 90-day programme.");
            ReviewGuide(folder);
            Click(this,"_Pin baseline");Fill("ProgrammeName","Original cash");Submit("_Pin");
            var before=Digest();
            Create("Design & consent","Project","2027-04-05","430",5,0,false);
            ReviewWizard(folder);
            Create("Kitchen refit","Project","2027-04-10","6800",20,1,true);
            Create("Inspection","Milestone","2027-04-10","0",1,2,false);
            Create("Painting","Project","2027-04-10","950",8,3,false);
            plot.SelectItem(2);Check(schedule.IsEnabled,"Scheduler disabled.");
            Click(this,"_Edit…");Picture(folder,"04-Payments");Click(editor,"Cancel");
            plot.Scroll(0);Click(this,"First breach");Shot(folder,"01-Shortfall");
            Check(plot.ActualHeight>350&&Core.Num(Core.Dict(data["summary"])["below"])>0,"Missing reserve breach.");
            Action<string> context=caption=>{
                PopulateMenu();
                var action=plot.ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,caption));
                Check(action.IsEnabled,"Menu command disabled: "+caption);
                action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            };
            plot.SelectContext(new Point(plot.Centre(17),plot.Y(plot.Find(2))));
            MenuPicture(folder,"18-Project-menu");
            context("Add _linked activity…");
            Check(Combo(editor,"Predecessor").SelectedIndex==1&&Combo(editor,"Link").SelectedIndex==0,"Wrong linked successor.");
            Click(editor,"Cancel");plot.SelectItem(2);
            context("Daily _balance for "+ComparisonDay.Full(plot.Date));
            Check(tabs.SelectedIndex==2&&days.SelectedIndex==9,"Context menu jumped to the wrong date.");
            days.SelectedIndex=4;MenuAction(days.ContextMenu,"See cash _movements");
            Check(tabs.SelectedIndex==1&&plot.Date=="2027-04-05","Daily to movements failed.");
            MenuAction(entries.ContextMenu,"See _daily balance");Check(days.SelectedIndex==4,"Movements to daily failed.");
            MenuAction(days.ContextMenu,"Show on _programme");Check(tabs.SelectedIndex==0,"Did not return to chart.");
            plot.SelectItem(2);
            context("_Lock start");Check(!schedule.IsEnabled&&schedule.ToolTip.ToString().Contains("Unlock"),"No guidance for a locked start.");Click(this,"Undo");
            context("Move row _up");Check(plot.Find(2)==1,"Did not reorder.");Click(this,"Undo");
            plot.SelectItem(4);context("E_xclude from programme");
            Check(Core.Num(Maps(data["spans"])[3]["total"])==0,"Excluded painting still charged.");
            Click(this,"Undo");plot.SelectItem(2);
            int row=plot.Find(2);
            plot.Down(new Point(plot.Centre(14),plot.Y(row)),1);
            plot.MoveTo(new Point(plot.Centre(20),plot.Y(row)));
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
            int tries=0;
            timer.Tick+=(s,e)=>{if(status.Text.StartsWith("Preview")||++tries>=165){timer.Stop();frame.Continue=false;}};
            timer.Start();Dispatcher.PushFrame(frame);
            Check(status.Text.StartsWith("Preview"),"No live preview. "+status.Text);
            plot.EndMove(false);
            Check((string)Item(draft,2)["start"]=="2027-04-10","Cancelled drag changed draft.");
            Action<int,int> drag=(x,dx)=>{
                var p=new Point(plot.Centre(x),plot.Y(row));plot.Down(p,1);plot.MoveTo(new Point(plot.Centre(x+dx),p.Y));plot.EndMove(true);
            };
            drag(15,5);
            Check((string)Item(draft,2)["start"]=="2027-04-15"&&(string)Maps(data["spans"])[2]["start"]=="2027-05-05","Dependency did not move.");
            Click(this,"Undo");Check((string)Item(draft,2)["start"]=="2027-04-10","Undo failed.");
            Click(this,"Redo");Click(this,"Undo");
            drag(17,2);
            Check(Core.Num(Maps(Item(draft,2)["payments"])[1]["offset"])==10,"Payment drag failed.");
            Click(this,"Undo");
            plot.SelectItem(2);
            var end=new Point(plot.X(29)-1,plot.Y(row));
            plot.Down(end,1);plot.MoveTo(new Point(plot.X(31)-1,end.Y));plot.EndMove(true);
            Check(Core.Num(Item(draft,2)["duration"])==22,"End grip failed.");Click(this,"Undo");
            plot.SelectItem(2);Click(this,"Find earliest start…");Picture(folder,"02-Earliest-start");
            Check(editor.Title=="Earliest feasible start","Did not find a feasible project start.");
            Submit("_Apply date");
            Check(Core.Num(Core.Dict(data["summary"])["below"])==0,"Applied start breaches reserve.");
            Check(before.SequenceEqual(Digest()),"Draft edited the underlying file.");
            Click(this,"_Save");Fill("ProgrammeName","Kitchen renewal");Submit("_Save");
            plot.SelectItem(2);Shot(folder,"03-Programme");
            var bill=Maps(data["lines"]).First(m=>(string)m["name"]=="Home loan");
            int billRow=plot.FindLane("Home loan");
            var position=new Point(plot.Centre(4),plot.Y(billRow));plot.Down(position,1);plot.MoveTo(new Point(plot.Centre(6),position.Y));plot.EndMove(true);
            Check(Core.Arr(draft["shifts"]).Length==1&&Maps(data["lines"]).Any(m=>Equals(m["key"],bill["key"])&&Equals(m["day"],"2027-04-07")),"One bill drag failed.");
            plot.SelectContext(new Point(plot.Centre(6),plot.Y(plot.FindLane("Home loan"))));MenuPicture(folder,"19-Payment-menu");context("_Restore date");
            Check(Core.Arr(draft["shifts"]).Length==0,"Restore did not clear the occurrence move.");
            plot.SelectContext(new Point(plot.Centre(12),plot.Y(plot.FindLane("Home loan"))));PopulateMenu();
            Check(plot.Occurrence==null&&!plot.ContextMenu.Items.OfType<MenuItem>().Any(x=>Equals(x.Header,"_Move this payment…")),"Blank space would edit the first bill.");
            Click(this,"Employment…");Combo(editor,"PayVersion").SelectedIndex=2;Fill("Raise","7.5");
            Click(editor,"_Help (F1)");Check(host.lastGuide.Topic==GuideTopic.Pay&&MainWindow.Field(editor,"Raise").Text=="7.5","Employment help lost the proposed raise.");host.lastGuide.Close();
            Picture(folder,"05-Employment");Submit("_Apply");
            Check(Maps(data["lines"]).Any(m=>Equals(m["kind"],"ACCIONA")),"Salary projection missing.");
            plot.SelectItem(2);Click(this,"Find earliest start…");Submit("_Apply date");
            Check(String.CompareOrdinal((string)Item(draft,2)["scheduled"],"2027-06-01")<0,"Uplift could not bring a scheduled project forward.");
            Click(this,"Save as…");Fill("ProgrammeName","With pay increase");Submit("_Save");
            reference.SelectedItem=reference.Items.Cast<Pick>().Single(p=>p.Kind=="compare"&&p.Id==1);
            Click(this,"_Save");
            File.Copy(Core.Db,System.IO.Path.Combine(folder,"Fictional programme.sqlite"),true);
            plot.SelectItem(2);Shot(folder,"06-Alternative");
            reserve.Text="40000";Press(reserve,Key.Enter,Keyboard.PreviewKeyDownEvent);
            Click(this,"Find earliest start…");Check(editor.Title=="No feasible start","Expected no solution.");Picture(folder,"07-Infeasible");editor.Close();
            Click(this,"Undo");
            Core.Call(Core.Req("add_entry","id",1,"date","2027-04-02","payee","Supermarket","amount","-212.60","category","Groceries"));
            Core.Call(Core.Req("add_entry","id",1,"date","2027-04-05","payee","Home loan","amount","-1930","category","Housing / Mortgage"));
            through.Text="2027-04-06";Press(through,Key.Enter,Keyboard.PreviewKeyDownEvent);
            reference.SelectedItem=reference.Items.Cast<Pick>().Single(p=>p.Kind=="pin");
            zoom.SelectedIndex=2;plot.Choose(4);plot.Scroll(0);
            Check(Core.Num(Core.Arr(Core.Arr(data["days"])[4])[3])==565740,"Actual cash wrong.");
            Check(Maps(data["lines"]).Where(m=>(bool)m["posted"]).All(m=>m["key"]==null),"Posted row became draggable.");
            Shot(folder,"08-Actuals");
            tabs.SelectedIndex=2;Shot(folder,"09-Daily");
            tabs.SelectedIndex=1;Shot(folder,"10-Movements");
            tabs.SelectedIndex=0;zoom.SelectedIndex=0;plot.SelectItem(2);
            Press(plot,Key.End,Keyboard.KeyDownEvent);Check(plot.Index==89,"End failed.");
            Press(plot,Key.Home,Keyboard.KeyDownEvent);Check(plot.Index==0,"Home failed.");
            plot.Scroll(0);
            Appearance.Apply("Dark",false);Shot(folder,"11-Dark",1180,760,120);
            InvokeMenu(this,"_Compare two plans");GuideShot(folder,"17-Compare-help");host.lastGuide.Close();
            Appearance.Apply("Light",false);Shot(folder,"12-Compact",970,650,144);
            Shot(folder,"20-Laptop",900,470,144);
            var area=(ScrollViewer)Content;
            Check(area.ScrollableWidth>0&&area.ScrollableHeight>0,"Programme tools are inaccessible at high scaling.");
            area.ScrollToRightEnd();area.ScrollToBottom();Shot(folder,"21-Laptop-bottom",900,470,144);
            Check(area.HorizontalOffset>0&&area.VerticalOffset>0,"Programme viewport did not reach the final controls.");
        }
        internal void ReviewReopen(){
            Check(saved.Count==2&&pins.Count==1,"Programmes not restored.");
            Click(this,"_Open…");Combo(editor,"OpenPlan").SelectedIndex=2;Submit("_Open");
            Check(Core.Arr(draft["items"]).Length==4&&key==1,"Saved activities missing.");
            reference.SelectedIndex=0;
            period.SelectedIndex=8;
            Check(Core.Arr(data["days"]).Length==1827,"Five-year programme failed.");
            Click(this,"Accounts…");
            Controls<CheckBox>(editor).Single(x=>x.IsEnabled).IsChecked=true;Submit("_Apply");
            Check(Core.Arr(data["coverage"]).Length==2,"Account scope failed.");
        }
    }
 }
}
