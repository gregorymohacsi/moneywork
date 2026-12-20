using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    sealed partial class Programme {
        void ShowForm(EntryForm form,GuideTopic topic){ShowForm(form,()=>topic);}
        void ShowForm(EntryForm form,Func<GuideTopic> topic,double minHeight=0){
            editor=form;
            host.BindGuide(form,topic);
            form.HelpButton(()=>host.ShowGuide(form,topic()));
            if(IsLoaded)form.Owner=this;
            // Keep long payment lists and validation messages reachable when
            // a large Windows text scale leaves a short work area.
            form.ScrollFields(App.Smoke?900:Math.Max(250,SystemParameters.WorkArea.Height-70),minHeight);
            if(!App.Smoke)form.ShowDialog();
        }
        static TextBlock Hint(string value){
            return new TextBlock{Text=value,Foreground=Appearance.Get("Muted"),TextWrapping=TextWrapping.Wrap};
        }
        void Open(){
            Options();
            var form=new EntryForm("Open programme","Saved alternatives for "+cash.Single(a=>a.Id==account).Name+". Choose New programme to start from the current cash forecast.");
            var choices=new ComboBox{Name="OpenPlan"};
            var all=new List<Pick>{new Pick{Name="New programme"}};all.AddRange(saved);
            Select(choices,all,key,"compare");
            form.Field("_Programme",choices);
            form.Finish("_Open",()=>{
                var item=Selected(choices);
                if(!ConfirmDiscard())return null;
                if(item.Id==0){
                    var s=Copy(Scope(draft));s["left"]=0;
                    Begin(Blank(s),0,0,"New programme");
                }else{
                    var result=Call("load","key",item.Id);
                    Begin(Core.Dict(result["plan"]),item.Id,Core.Num(result["revision"]),(string)result["name"]);
                }
                return null;
            });
            ShowForm(form,GuideTopic.Compare);
        }
        void Save(bool copy,bool pin){
            EnsureApplied();
            if(key!=0&&!copy){Write(name,key,false);return;}
            var form=new EntryForm(pin?"Pin baseline":"Save programme",pin?
                "Freeze the current balances and activity dates. Later transactions and edits leave this reference intact.":
                "Keep this version with the account. Actual transactions, bill rules and budget targets stay unchanged.");
            var text=new TextBox{Name="ProgrammeName",Text=pin?name+" · baseline":key!=0?name+" · copy":""};
            form.Field("_Name",text);form.Finish(pin?"_Pin":"_Save",()=>{Write(text.Text.Trim(),0,pin);return null;});
            ShowForm(form,GuideTopic.Compare);
        }
        void Write(string titleText,long target,bool pin){
            var result=Call(pin?"pin":"save","plan",draft,"stamp",data["stamp"],"name",titleText,"key",target,"revision",revision);
            Options();
            if(pin){
                var next=Copy(draft);next["pin"]=result["key"];next["compare"]=0;Scope(next)["left"]=0;
                Change(next);Message("Pinned "+titleText+". Reference A stays fixed while you edit.");
            }else{
                name=titleText;key=Core.Num(result["key"]);revision=Core.Num(result["revision"]);savedText=json.Serialize(draft);
                Bind(draft,data);Message("Saved "+name+".  •  Version "+revision+"  •  Actuals and budgets unchanged.");
            }
        }
        void Accounts(){
            EnsureApplied();
            var form=new EntryForm("Programme accounts","Each selected account must also meet its own floor during Find earliest start. Programme payments use the funding account.");
            var ids=Core.Arr(Scope(draft)["accounts"]).Select(Core.Num).ToList();
            var panel=new StackPanel();
            var floors=draft.ContainsKey("floors")?Core.Dict(draft["floors"]):new Map();
            var inputs=new Dictionary<long,TextBox>();
            var selectedAccounts=new List<CheckBox>();
            foreach(var a in cash){
                var line=new DockPanel();panel.Children.Add(line);
                string key=a.Id.ToString();
                var number=new TextBox{Width=104,Text=floors.ContainsKey(key)?(string)floors[key]:"0.00",Margin=new Thickness(4),ToolTip="Minimum balance ("+Core.Unit+")"};
                inputs[a.Id]=number;DockAt(line,number,Dock.Right);
                var check=new CheckBox{Content=a.Name+(a.Id==account?"   (funding)":""),Tag=a.Id,Margin=new Thickness(4),
                    IsChecked=ids.Contains(a.Id),IsEnabled=a.Id!=account};
                line.Children.Add(check);selectedAccounts.Add(check);
            }
            form.Detail(new ScrollViewer{Content=panel,MaxHeight=275,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            var policy=new ComboBox{ItemsSource=Core.WorkdayOptions,
                SelectedIndex=Array.IndexOf(new long[]{0,-1,1},Core.Num(Scope(draft)["work"]))};
            form.Field("Bill _dates",policy);
            form.Detail(Hint("Project payments use exact calendar days. Changing the account set returns reference A to the cash baseline."));
            form.Finish("_Apply",()=>{
                var next=Copy(draft);var scope=Scope(next);
                scope["work"]=new[]{0,-1,1}[policy.SelectedIndex];
                var list=new[]{account}.Concat(selectedAccounts.Where(b=>b.IsEnabled&&b.IsChecked==true).Select(b=>(long)b.Tag)).ToArray();
                var limits=new Map();foreach(var id in list){InputAmount(inputs[id],true);limits[id.ToString()]=Core.ExactAmount(inputs[id].Text);}
                next["floors"]=limits;
                if(!ids.SequenceEqual(list)){scope["accounts"]=list;next["pin"]=next["compare"]=scope["left"]=0;}
                Change(Copy(next));return null;
            });ShowForm(form,GuideTopic.Scope);
        }
        static int Whole(Control input,string text,string message,int min=0,int max=Int32.MaxValue){
            int n;
            if(Int32.TryParse(text.Trim(),NumberStyles.Integer,CultureInfo.InvariantCulture,out n)&&n>=min&&n<=max)return n;
            input.Focus();throw new Exception(message);
        }
        void Employment(){
            if(!Core.IsNZ)return;
            EnsureApplied();
            var form=new EntryForm("Employment & salary","Model 2027 monthly take-home pay. Changes here apply only to this programme.");
            var version=new ComboBox{Name="PayVersion"};var rule=new ComboBox{Name="PayRule"};
            var existing=draft["employment"] as Map;
            var versions=new List<Pick>{new Pick{Name="Use cash source as saved"}};versions.AddRange(salaries);
            versions.Add(new Pick{Name="New employment estimate…",Id=-1});
            var rules=new List<Pick>{new Pick{Name="Add a monthly deposit"}};rules.AddRange(pay);
            Select(version,versions,existing==null?0:Core.Num(existing["version"])==0?-1:Core.Num(existing["version"]));
            Select(rule,rules,existing!=null?(existing["replace"]==null?0:Core.Num(Core.Dict(existing["replace"])["id"])):pay.Count==1?pay[0].Id:0);
            var day=new TextBox{Name="PayDay",Text=existing==null?"1":existing["day"].ToString()};
            form.Field("_Salary version",version);form.Field("_Replace income",rule);form.Field("Day of month",day);
            var salary=new TextBox{Name="GrossPay"};var rate=new TextBox{Name="Raise"};
            string[] months=Enumerable.Range(4,9).Select(m=>new DateTime(2027,m,1).ToString("MMMM",CultureInfo.InvariantCulture)).ToArray();
            var start=new ComboBox{Name="EmploymentStart",ItemsSource=months};
            var from=new ComboBox{Name="RaiseFrom",ItemsSource=months};
            var until=new ComboBox{Name="RaiseUntil",ItemsSource=months};
            form.Field("Annual _gross ("+Core.Symbol+")",salary);form.Field("_First full month",start);
            form.Field("Increase (%)",rate);form.Field("Increase from",from);form.Field("Increase through",until);
            Action update=()=>{
                bool enabled=Selected(version).Id!=0;
                foreach(var input in new Control[]{rule,salary,start,rate,from,until})form.ShowField(input,enabled);
                form.ShowField(day,enabled&&Selected(rule).Id==0);
                if(!enabled)return;
                var terms=existing!=null&&Math.Max(0,Selected(version).Id)==Core.Num(existing["version"])?Core.Dict(existing["terms"]):
                    Selected(version).Id<0?new Map{{"base_dollars",""},{"uplift_bps",0},{"first_month",4},{"uplift_start",4},{"uplift_end",12}}:
                    Core.Dict(Core.Dict(Selected(version).Row["model"])["terms"]);
                salary.Text=terms["base_dollars"].ToString();rate.Text=(Core.Num(terms["uplift_bps"])/100m).ToString(CultureInfo.InvariantCulture);
                start.SelectedIndex=(int)Core.Num(terms["first_month"])-4;
                from.SelectedIndex=(int)Core.Num(terms["uplift_start"])-4;
                until.SelectedIndex=(int)Core.Num(terms["uplift_end"])-4;
            };
            version.SelectionChanged+=(s,e)=>update();
            rule.SelectionChanged+=(s,e)=>form.ShowField(day,Selected(rule).Id==0&&Selected(version).Id!=0);
            start.SelectionChanged+=(s,e)=>{if(from.SelectedIndex<start.SelectedIndex)from.SelectedIndex=start.SelectedIndex;};
            update();
            var payHint=Hint("");
            Action explain=()=>payHint.Text=Selected(version).Id==0?
                "Select a salary version or New employment estimate to try different pay. Use cash source as saved removes any override.":
                (Selected(rule).Id==0?"Add a monthly deposit only for separate income. Choose an existing salary above to replace it. ":
                "This replaces the selected pay instead of adding a second salary. ")+
                "The estimate covers April to December 2027. Enter 7.5 for a 7.5% increase or 0 for none.";
            rule.SelectionChanged+=(s,e)=>explain();version.SelectionChanged+=(s,e)=>explain();explain();form.Detail(payHint);
            form.Finish("_Apply",()=>{
                var next=Copy(draft);
                next["employment"]=Selected(version).Id==0?null:new Map{{"version",Math.Max(0,Selected(version).Id)},{"replace",Selected(rule).Row},
                    {"day",Selected(rule).Id==0?Whole(day,day.Text,"Enter a deposit day from 1 to 31.",1,31):1},{"terms",new Map{
                    {"base_dollars",Whole(salary,salary.Text,"Enter annual gross in whole units from 1 to 2000000.",1,2000000)},{"first_month",start.SelectedIndex+4},
                    {"uplift_bps",checked((int)(InputAmount(rate,true)*100))},{"uplift_start",from.SelectedIndex+4},{"uplift_end",until.SelectedIndex+4}}}};
                Change(next);return null;
            });ShowForm(form,GuideTopic.Pay);
        }
        static Map Item(Map plan,long id){return Maps(plan["items"]).Single(a=>Core.Num(a["id"])==id);}
        void Edit(){
            EnsureApplied();
            if(plot.Activity!=null)Activity(plot.Activity);
            else if(plot.Occurrence!=null){
                var m=plot.Occurrence;
                var form=new EntryForm("Move one payment",m["name"]+"    "+Core.SignedMoney(m["amount"])+"    ·    Due "+ComparisonDay.Full(m["due"]));
                var date=new DateInput{Name="MoveDate",Text=(string)m["day"]};
                form.Field("New _date",date);form.Detail(Hint("Enter "+m["original"]+" to restore this payment. Other occurrences stay in place."));
                form.Finish("_Apply",()=>{
                    var to=InputDate(date);
                    if(String.CompareOrdinal(to,(string)draft["through"])<=0)throw new Exception("Choose a date after Actuals to.");
                    Change(Shift(m,to));plot.Go(to);return null;
                });ShowForm(form,GuideTopic.Bills);
            }
        }
        Map Shift(Map occurrence,string to){
            var next=Copy(draft);
            var moves=Maps(next["shifts"]).Where(m=>!Equals(m["key"],occurrence["key"])).ToList();
            if((string)occurrence["original"]!=to)moves.Add(new Map{{"key",occurrence["key"]},{"to",to}});
            next["shifts"]=moves.ToArray();return next;
        }
        void ClearMoves(){EnsureApplied();var next=Copy(draft);next["shifts"]=new object[0];Change(next);}
        void Remove(){
            EnsureApplied();if(plot.Activity==null)return;
            long id=Core.Num(plot.Activity["id"]);var next=Copy(draft);
            var child=Maps(draft["items"]).FirstOrDefault(a=>Maps(a["depends"]).Any(link=>Core.Num(link["from"])==id));
            if(child!=null)throw new Exception("Edit "+child["name"]+" and remove its link to "+plot.Activity["name"]+" before removing this activity.");
            next["items"]=Maps(next["items"]).Where(a=>Core.Num(a["id"])!=id).ToArray();Change(next);
        }

        // Repeating field rows keep both the payment schedule and the dependency
        // graph editable without parsing a formula or a free-form text command.
        sealed class RowEditor {
            readonly StackPanel list=new StackPanel();
            readonly List<Func<Map>> rows=new List<Func<Map>>();
            public Map[] Read(){return rows.Select(f=>f()).ToArray();}
            public FrameworkElement Body(string columns,string add,Action insert){
                var panel=new DockPanel();
                var top=new DockPanel();
                var append=new Button{Content=add,MinHeight=25,Padding=new Thickness(7,1,7,1)};
                append.Click+=(s,e)=>insert();DockAt(top,append,Dock.Right);top.Children.Add(DesktopChrome.Section(columns));
                DockAt(panel,top,Dock.Top);
                panel.Children.Add(new ScrollViewer{Content=list,MaxHeight=106,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
                return panel;
            }
            public void Add(Control first,Control second,Control third,Func<Map> read){
                var row=new DockPanel{Margin=new Thickness(0,3,0,0),MinHeight=25};
                var delete=new Button{Content="×",Width=26,ToolTip="Remove this row"};
                delete.Click+=(s,e)=>{list.Children.Remove(row);rows.Remove(read);};
                DockAt(row,delete,Dock.Right);DockAt(row,third,Dock.Right);DockAt(row,second,Dock.Right);
                row.Children.Add(first);list.Children.Add(row);rows.Add(read);
                foreach(var f in new[]{first,second,third})f.Margin=new Thickness(0,0,4,0);
                if(list.IsLoaded){first.Focus();first.BringIntoView();}
            }
        }
        void Activity(Map original,bool wizard=false,long after=0){
            EnsureApplied();
            long id=original==null?Maps(draft["items"]).Select(x=>Core.Num(x["id"])).DefaultIfEmpty(0).Max()+1:Core.Num(original["id"]);
            var first=Day(draft["through"]).AddDays(1);
            var start=Day(plot.Date)<first?Iso(first):plot.Date;
            var a=original??new Map{{"name",""},{"kind","Project"},{"amount",""},{"category","Projects"},{"start",start},
                {"duration",1},{"frequency",""},{"payments",new object[0]},{"depends",new object[0]},{"deadline",null},{"fixed",false},{"excluded",false}};
            var f=new EntryForm(wizard?"Project wizard":original==null?"Add activity":"Edit activity",wizard?
                "Funding   "+cash.Single(x=>x.Id==account).Name+"     •     Forecast   "+ComparisonDay.Full(Iso(first))+" – "+ComparisonDay.Full(Core.Arr(Core.Arr(data["days"]).Last())[0]):
                "Add only costs or income beyond existing bills and budget allowances. Duration includes both the start and finish."){Width=595};
            var step=DesktopChrome.Section("");if(wizard)f.Detail(step);
            var text=new TextBox{Name="ActivityName",Text=(string)a["name"]};
            var kind=Choice("ActivityKind",new[]{"Project","Expense","Income","Milestone"},(string)a["kind"]);
            var amount=new TextBox{Name="Cost",Text=(string)a["amount"]};
            var category=new ComboBox{Name="Category",IsEditable=true,ItemsSource=host.Categories.Concat(new[]{"Projects"}).Distinct().ToArray(),Text=(string)a["category"]};
            var date=new DateInput{Name="ActivityStart",Text=(string)a["start"]};
            var weekday=new ComboBox{Name="StartWeekday",ItemsSource=new[]{"Any day","Monday","Tuesday","Wednesday","Thursday","Friday","Saturday","Sunday"},
                SelectedIndex=a.ContainsKey("weekday")?(int)Core.Num(a["weekday"]):0};
            var scheduled=new DateInput{Name="SolvedDate",Text=a.ContainsKey("scheduled")?a["scheduled"] as string??"":""};
            var duration=new TextBox{Name="Duration",Text=a["duration"].ToString()};
            var deadline=new DateInput{Name="Deadline",Text=(string)a["deadline"]??"",ToolTip="Leave blank for the forecast end"};
            var repeat=new ComboBox{Name="Frequency",ItemsSource=new[]{"Once","Weekly","Fortnightly","Monthly","Annual"}};
            repeat.SelectedIndex=Array.IndexOf(new[]{"","weekly","fortnightly","monthly","annual"},(string)a["frequency"]);
            f.Field(wizard?"_Project name":"_Activity",text);f.Field("_Type",kind);f.Field(wizard?"Total cost ("+Core.Symbol+")":"Cost / receipt ("+Core.Symbol+")",amount);f.Field("_Category",category);
            f.Field("Earliest _start",date);f.Field("Search starts on",weekday);
            f.Field("Scheduled start",scheduled);f.ShowField(scheduled,scheduled.Text!="");
            scheduled.ToolTip="Clear to return to the earliest start. Scheduling again uses the original constraint.";
            f.Field("_Duration (days)",duration);f.Field("Finish by (optional)",deadline);f.Field("_Repeat",repeat);
            var floor=new TextBox{Name="ProjectReserve",Text=(string)Scope(draft)["buffer"]};
            if(wizard)f.Field("Minimum reserve ("+Core.Symbol+")",floor);
            var repeatHint=Hint("Enter the amount for one occurrence. The duration sets how many days the repeat runs, starting on the first day.");
            f.Detail(repeatHint);
            var payments=new RowEditor();var links=new RowEditor();
            Action<string,string,string> stage=(title,offset,value)=>{
                var label=new TextBox{Text=title,Name="StageLabel"};
                var when=new ComboBox{Width=106,IsEditable=true,IsTextSearchEnabled=false,ItemsSource=new[]{"0","Finish"},
                    Text=offset,Name="StageOffset",ToolTip="Choose 0 or Finish, or type the number of days after the start."};
                var share=new TextBox{Width=108,Text=value,Name="StageShare",ToolTip="Amount or percentage"};
                payments.Add(label,when,share,()=>{
                    if(String.IsNullOrWhiteSpace(label.Text)){label.Focus();throw new Exception("Name each payment, for example Deposit.");}
                    var offsetDays=when.Text.Trim().Equals("Finish",StringComparison.OrdinalIgnoreCase)?-1:
                        Whole(when,when.Text,"Enter a day number from 0 or choose Finish.");
                    if(String.IsNullOrWhiteSpace(share.Text)){share.Focus();throw new Exception("Enter a share for "+label.Text+", for example 30% or 2040.");}
                    return new Map{{"label",label.Text.Trim()},{"offset",offsetDays},{"share",share.Text.Trim()}};
                });
            };
            foreach(var m in Maps(a["payments"]))stage((string)m["label"],Core.Num(m["offset"])==-1?"Finish":m["offset"].ToString(),(string)m["share"]);
            var stages=payments.Body("Payments    /    Day offset    /    Share","+ Payment",()=>stage("","0",""));
            var explanation=Hint("Leave empty to pay in full at the start. Use 0 for the first day, type a day offset or choose Finish. Shares must add to 100% or the exact cost.");
            f.Detail(stages);f.Detail(explanation);
            var others=Choices(draft["items"]).Where(p=>p.Id!=id).ToList();
            Action<long,string,string> link=(from,relation,lag)=>{
                var pred=new ComboBox{Name="Predecessor"};Select(pred,others,from);
                var codes=new[]{"FS","SS","FF","SF"};
                var rel=new ComboBox{Name="Link",Width=177,ItemsSource=new[]{"FS  ·  Finish to start","SS  ·  Start to start","FF  ·  Finish to finish","SF  ·  Start to finish"},SelectedIndex=Array.IndexOf(codes,relation)};
                rel.ToolTip="FS starts the next day after the predecessor finishes at zero lag. F1 explains each link.";
                var gap=new TextBox{Name="Lag",Width=66,Text=lag,ToolTip="Lag in calendar days. A negative value allows overlap."};
                links.Add(pred,rel,gap,()=>new Map{{"from",Selected(pred).Id},{"relation",codes[rel.SelectedIndex]},
                    {"lag",Whole(gap,gap.Text,"Enter the lag in whole calendar days from −3660 to 3660.",-3660,3660)}});
            };
            foreach(var m in Maps(a["depends"]))link(Core.Num(m["from"]),(string)m["relation"],m["lag"].ToString());
            if(after!=0)link(after,"FS","0");
            var predecessors=links.Body("Predecessor    /    Link    /    Lag (days)","+ Link",()=>link(others[0].Id,"FS","0"));
            if(others.Count>0)f.Detail(predecessors);
            var flags=new StackPanel{Orientation=Orientation.Horizontal};
            var locked=new CheckBox{Content="Lock start date",IsChecked=(bool)a["fixed"],Margin=new Thickness(0,0,18,0)};
            var excluded=new CheckBox{Content="Exclude from this alternative",IsChecked=(bool)a["excluded"]};
            var cascade=new CheckBox{Content="Move linked costs",IsChecked=a.ContainsKey("cascade")&&Equals(a["cascade"],true),Margin=new Thickness(0,0,8,0)};
            flags.Children.Add(cascade);flags.Children.Add(locked);flags.Children.Add(excluded);f.Detail(flags);
            Action fields=()=>{
                bool project=kind.SelectedIndex==0,milestone=kind.SelectedIndex==3;
                f.ShowField(weekday,project);stages.Visibility=explanation.Visibility=project?Visibility.Visible:Visibility.Collapsed;
                repeatHint.Visibility=milestone||project?Visibility.Collapsed:Visibility.Visible;
                f.ShowField(amount,!milestone);f.ShowField(category,!milestone);f.ShowField(duration,!milestone);f.ShowField(repeat,!milestone&&!project);
            };
            kind.SelectionChanged+=(s,e)=>fields();fields();
            Func<bool,Map> proposed=withDetails=>{
                bool milestone=kind.SelectedIndex==3;
                var next=Copy(draft);
                if(String.IsNullOrWhiteSpace(text.Text)){text.Focus();throw new Exception("Enter a name for this activity.");}
                if(!milestone)InputAmount(amount,false);
                if(wizard){
                    InputAmount(floor,true);Scope(next)["buffer"]=Core.ExactAmount(floor.Text);
                    if(Day(InputDate(date))<first)throw new Exception("Choose a start after Actuals to, from "+ComparisonDay.Full(Iso(first))+" onwards.");
                }
                var row=new Map{{"id",id},{"name",text.Text.Trim()},{"kind",kind.SelectedItem},{"amount",milestone?"0":Core.ExactAmount(amount.Text)},
                    {"category",category.Text.Trim()},{"start",InputDate(date)},{"duration",milestone?1:Whole(duration,duration.Text,"Enter a duration of at least one whole day.",1)},
                    {"deadline",String.IsNullOrWhiteSpace(deadline.Text)?null:InputDate(deadline)},
                    {"cascade",cascade.IsChecked==true},{"weekday",kind.SelectedIndex==0?weekday.SelectedIndex:0},{"scheduled",String.IsNullOrWhiteSpace(scheduled.Text)?null:InputDate(scheduled)},
                    {"frequency",kind.SelectedIndex==0||milestone?"":new[]{"","weekly","fortnightly","monthly","annual"}[repeat.SelectedIndex]},
                    {"payments",withDetails&&kind.SelectedIndex==0?payments.Read():new Map[0]},{"depends",withDetails?links.Read():new Map[0]},{"fixed",locked.IsChecked==true},{"excluded",excluded.IsChecked==true}};
                var all=Maps(next["items"]);
                if(original==null)all.Add(row);else all[all.FindIndex(x=>Core.Num(x["id"])==id)]=row;
                next["items"]=all.ToArray();return next;
            };
            Func<GuideTopic> rowHelp=()=>predecessors.IsKeyboardFocusWithin?GuideTopic.Links:
                stages.IsKeyboardFocusWithin?GuideTopic.Payments:GuideTopic.Activity;
            if(wizard){
                flags.Visibility=Visibility.Collapsed;f.ShowField(kind,false);
                ProjectWizard(f,id,step,new Control[]{text,amount,category,date,weekday,duration,deadline,floor},
                    new FrameworkElement[]{stages,explanation,predecessors},proposed,rowHelp);
                return;
            }
            f.Finish("_Apply",()=>{Change(proposed(true));plot.SelectItem(id);return null;});
            ShowForm(f,rowHelp);
        }
        string Constraint(Map solution){
            var line=solution["limiting_account"]==null?"Combined reserve":cash.Single(x=>x.Id==Core.Num(solution["limiting_account"])).Name+" floor";
            string reason=line+" limits cash on "+ComparisonDay.Full(solution["limit_day"])+".";
            if(solution.ContainsKey("prior")&&solution["prior"]!=null){
                var before=Core.Dict(solution["prior"]);
                reason+=" Previous start "+ComparisonDay.Full(before["closest"])+" missed "+
                    (before["limiting_account"]==null?"the reserve":cash.Single(x=>x.Id==Core.Num(before["limiting_account"])).Name+" floor")+
                    " by "+Core.Money(before["shortfall"])+" on "+ComparisonDay.Full(before["limit_day"])+".";
            }
            return reason;
        }
        void Solve(){
            EnsureApplied();if(plot.Activity==null)return;
            var item=plot.Activity;long id=Core.Num(item["id"]);
            var response=Call("solve","plan",draft,"item",id);
            if(!Equals(response["stamp"],data["stamp"]))throw new Exception("The forecast changed. Refresh before scheduling.");
            var solution=Core.Dict(response["solution"]);bool ok=solution["start"]!=null;
            var f=new EntryForm(ok?"Earliest feasible start":"No feasible start",item["name"]+"    ·    "+item["duration"]+
                (Core.Num(item["duration"])==1?" day":" days")+"    ·    "+solution["tested"]+(Core.Num(solution["tested"])==1?" start date checked":" start dates checked"));
            var result=DesktopType.Text("MWFigure",ok?ComparisonDay.Full(solution["start"])+"  –  "+ComparisonDay.Full(solution["finish"]):
                Core.Money(solution["shortfall"])+" below reserve at best");
            result.Foreground=Appearance.Get(ok?"ResultGain":"Danger");f.Detail(result);
            f.Detail(Hint("Lowest close   "+Core.Money(solution["low"])+" on "+ComparisonDay.Full(solution["when"])+
                "\nRequired reserve   "+Core.Money(data["reserve"])+(ok?"\nMinimum headroom   "+Core.Money(solution["headroom"]):
                "\nClosest start   "+ComparisonDay.Full(solution["closest"]))));
            f.Detail(Hint("Checks each forecast close after "+ComparisonDay.Full(draft["through"])+" through "+ComparisonDay.Full(Core.Arr(Core.Arr(data["days"]).Last())[0])+
                ", including later commitments. "+Constraint(solution)));
            if(ok)f.Finish("_Apply date",()=>{
                var next=Copy(draft);Item(next,id)["scheduled"]=solution["start"];
                var again=Call("solve","plan",draft,"item",id);
                if(!Equals(again["stamp"],response["stamp"])||!Equals(Core.Dict(again["solution"])["start"],solution["start"]))throw new Exception("The forecast changed. Refresh and schedule again.");
                Change(next);plot.SelectItem(id);return null;
            });
            else {if(solution["limit"]!=null)f.Detail(Hint((string)solution["limit"]));f.CloseOnly();}
            ShowForm(f,GuideTopic.Solve);
        }
    }
 }
}
