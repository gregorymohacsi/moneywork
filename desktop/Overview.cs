using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    static readonly string[] cardKeys={"mix","payday","low","budget","accounts","mix2","flow"};
    static readonly string[] cardTitles={"Income & Spending","Before payday","Lowest projected balance","Monthly spending","Account balances","Income & Spending (second view)","Money flow"};
    static readonly string preferenceTestId=Guid.NewGuid().ToString("N");
    internal static string PreferenceFile(string name){
        string id=name=="appearance-v1"&&App.AppearanceProbeId!=null?App.AppearanceProbeId:preferenceTestId;
        return App.Smoke ? Path.Combine(Path.GetTempPath(),"Moneywork-"+id+"-"+name+".json") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Moneywork Community",name+".json");
    }
    internal static void WritePreference(string path,object value){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(value));
            if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public class CardOption{
        public string Id{get;set;} public bool Visible{get;set;}
        public CardOption Copy(){return new CardOption{Id=Id,Visible=Visible};}
    }
    public class LayoutFile {public int Version{get;set;}public CardOption[] Cards{get;set;}}
    static List<CardOption> DefaultLayout(){return new[]{"payday","low","budget","accounts","mix","mix2","flow"}.Select(id=>new CardOption{Id=id,Visible=id!="mix2"&&id!="flow"}).ToList();}
    static List<CardOption> ReadLayout(){
        string path=PreferenceFile("overview-v1");if(!File.Exists(path))return DefaultLayout();
        try{var layout=new JavaScriptSerializer().Deserialize<LayoutFile>(File.ReadAllText(path));
            if(layout!=null&&layout.Version==1&&layout.Cards!=null&&
                layout.Cards.All(c=>c!=null&&cardKeys.Contains(c.Id))&&layout.Cards.Select(c=>c.Id).Distinct().Count()==layout.Cards.Length){
                var saved=layout.Cards.ToList();
                // Keep every user choice from earlier layouts. New slots start hidden there.
                foreach(var key in cardKeys.Where(k=>!saved.Any(c=>c.Id==k)))saved.Add(new CardOption{Id=key});
                return saved;
            }
        }catch(ArgumentException){}catch(InvalidOperationException){}catch(IOException){}
        return DefaultLayout();
    }
    List<CardOption> overviewLayout=ReadLayout(); Window layoutWindow;
    static string CardTitle(string id){return cardTitles[Array.IndexOf(cardKeys,id)];}
    void CustomizeOverview(){
        var draft=overviewLayout.Select(c=>c.Copy()).ToList();
        var w=new Window{Title="Customize Overview",Width=435,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome")};
        if(IsLoaded)w.Owner=this;
        var root=new StackPanel();w.Content=new Border{Padding=new Thickness(14),Background=w.Background,Child=root};root.Children.Add(Label("Choose the cards to show and their reading order."));
        var items=new ListBox{Name="CardOrder",Height=220};root.Children.Add(items);
        Action<int> draw=selected=>{items.Items.Clear();foreach(var option in draft){var box=new CheckBox{Content=CardTitle(option.Id),IsChecked=option.Visible,Margin=new Thickness(4)};
            box.SetBinding(Control.ForegroundProperty,new System.Windows.Data.Binding("Foreground"){
                RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(ListBoxItem),1)});
            box.Checked+=(s,e)=>option.Visible=true;box.Unchecked+=(s,e)=>option.Visible=false;
            box.GotKeyboardFocus+=(s,e)=>items.SelectedItem=box;items.Items.Add(box);}
            items.SelectedIndex=selected;};
        draw(0);
        var order=new WrapPanel();root.Children.Add(order);
        Action<int> move=delta=>{int i=items.SelectedIndex,j=i+delta;if(i<0||j<0||j>=draft.Count)return;var option=draft[i];draft.RemoveAt(i);draft.Insert(j,option);draw(j);((CheckBox)items.SelectedItem).Focus();};
        order.Children.Add(Btn("Move _up",()=>move(-1)));order.Children.Add(Btn("Move _down",()=>move(1)));
        order.Children.Add(Btn("_Reset defaults",()=>{draft=DefaultLayout();draw(0);}));
        w.PreviewKeyDown+=(s,e)=>{if(Keyboard.Modifiers==ModifierKeys.Alt&&(e.SystemKey==Key.Up||e.SystemKey==Key.Down)){move(e.SystemKey==Key.Up?-1:1);e.Handled=true;}};
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};root.Children.Add(actions);
        var save=Btn("_Save",()=>{WritePreference(PreferenceFile("overview-v1"),new LayoutFile{Version=1,Cards=draft.ToArray()});overviewLayout=draft;BuildHome();w.Close();});
        save.IsDefault=true;actions.Children.Add(save);var cancel=Btn("Cancel",()=>w.Close());cancel.IsCancel=true;actions.Children.Add(cancel);
        FocusManager.SetFocusedElement(w,items);layoutWindow=w;w.Closed+=(s,e)=>layoutWindow=null;if(!App.Smoke)w.ShowDialog();
    }
    static bool CashKind(string kind){return kind=="Cash"||kind=="Everyday"||kind=="Savings";}
    Dictionary<string,Button> overviewLinks=new Dictionary<string,Button>();
    Dictionary<string,string> overviewValues=new Dictionary<string,string>();
    static string OverviewDate(string day,string format){
        return DateTime.ParseExact(day,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture).ToString(format,System.Globalization.CultureInfo.GetCultureInfo("en-NZ"));
    }
    bool OverviewHead(string cutoff,string model,Dictionary<string,object> data){
        var bar=new DockPanel{Margin=new Thickness(7,0,4,2)};
        home.Children.Add(bar);
        long due=accounts.Sum(a=>a.ToReview);
        var inbox=Btn("",OpenInbox);inbox.Name="OverviewInbox";
        DesktopChrome.Icon(inbox,DesktopChrome.Inbox,"Statement review inbox · "+due+" to review across all accounts",due);
        DockPanel.SetDock(inbox,Dock.Right);bar.Children.Add(inbox);
        var details=new StackPanel();
        var sheet=new Border{Child=details,Background=Appearance.Get("Stripe"),Padding=new Thickness(10,7,10,7),
            Margin=new Thickness(4),Visibility=Visibility.Collapsed,Name="OverviewDetails"};
        home.Children.Add(sheet);
        Action<string,string> line=(heading,value)=>{
            var text=MixText(value);text.Margin=new Thickness(0,2,0,6);
            details.Children.Add(DesktopType.Text("MWPaneTitle",heading));details.Children.Add(text);
        };
        Action toggle=()=>{
            if(sheet.Visibility==Visibility.Visible){sheet.Visibility=Visibility.Collapsed;return;}
            details.Children.Clear();
            line("Household · "+Core.Unit,"Posted through "+cutoff+"   ·   Budget plan "+(activePlan==null?"Baseline":activePlan.Name)+
                "\nForecast account "+Selected.Name+"   ·   "+model+". For import timestamps and bank dates, open the statement inbox.");
            var fresh=Core.Dict(data["freshness"]);
            if(CashKind(Selected.Type)){
                var income=IncomeOutlook(cutoff);
                var note=IncomeNote(income);
                if(Equals(income["status"],"estimated"))note+="\nBased on the last of three regular net deposits. Scheduled and posted pay take precedence.";
                if(note!="")line("Forecast pay",note);
            }
            if(fresh["last_import"]!=null){
                var last=Core.Dict(fresh["last_import"]);
                line("Forecast account evidence","Latest posting "+(data["latest_posting"]??"unknown")+"   ·   Reconciled through "+(data["statement_end"]??"unknown")+
                    "\nLatest import · "+last["count"]+" entries dated "+last["first_date"]+" to "+last["last_date"]);
            }
            foreach(var option in overviewLayout.Where(c=>c.Visible)){
                string key=option.Id;
                MixCard mix;
                if(mixCards.TryGetValue(key,out mix)&&mix.Data!=null)line(CardTitle(key),MixDefinition(mix.Data,key=="flow"));
                else if(overviewValues.ContainsKey(key))line(CardTitle(key),overviewValues[key]);
            }
            sheet.Visibility=Visibility.Visible;
        };
        var info=Btn("",toggle);info.Name="OverviewInfo";
        DesktopChrome.Icon(info,DesktopChrome.Info,"Overview details · Dates, accounts and definitions (F4)");
        DockPanel.SetDock(info,Dock.Right);bar.Children.Add(info);
        var caption=new WrapPanel();
        caption.Children.Add(DesktopType.Text("MWTitle",Selected.Name));
        var currency=MixText("Through "+OverviewDate(cutoff,"d MMM yyyy")+(CurrentVariant==null||CurrentVariant.Id==0?"":"    ·    "+model),"Muted");
        currency.Margin=new Thickness(12,2,0,0);caption.Children.Add(currency);
        bar.Children.Add(caption);
        var bank=Core.Dict(data["freshness"])["bank"] as Dictionary<string,object>;
        bool mismatch=bank!=null&&bank["difference_cents"]!=null&&Core.Num(bank["difference_cents"])!=0;
        if(mismatch){
            var bankDate=Equals(bank["date"],cutoff)?"":"  ·  "+OverviewDate((string)bank["date"],"d MMM yyyy");
            bool explained=bank.ContainsKey("after_export");
            var warning=MixText((explained?"Since export ":"Bank mismatch ")+Core.Money(bank["difference_cents"])+bankDate,explained?"Muted":"Danger");
            if(explained){
                var rows=Core.Arr(Core.Dict(bank["after_export"])["entries"]).Select(Core.Dict);
                warning.ToolTip="Export "+Core.Money(bank["cents"])+" on "+bank["date"]+"\n"+
                    String.Join("\n",rows.Select(r=>r["payee"]+"    "+Core.Money(r["cents"])))+
                    "\nRegister "+Core.Money(bank["register_cents"])+"   ·   Awaiting statement confirmation";
                mismatch=false;
            }
            warning.Margin=new Thickness(14,2,0,0);caption.Children.Add(warning);
        }
        home.PreviewKeyDown-=OverviewKeys;home.PreviewKeyDown+=OverviewKeys;
        return mismatch;
    }
    void OverviewKeys(object sender,KeyEventArgs e){
        if(e.Key!=Key.F4||Keyboard.Modifiers!=ModifierKeys.None)return;
        var info=home.Children.OfType<DockPanel>().SelectMany(p=>p.Children.OfType<Button>()).FirstOrDefault(b=>b.Name=="OverviewInfo");
        if(info==null)return;
        e.Handled=true;info.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));info.BringIntoView();info.Focus();
    }
    void BuildHome(){
        if(tabs.SelectedIndex!=4)return;
        home.Children.Clear();overviewLinks.Clear();overviewValues.Clear();mixCards.Clear();
        home.Margin=new Thickness(6,4,6,5);
        if(Selected==null){home.Children.Add(Label("Create an account to see household figures."));return;}
        var data=BudgetData(null,true);string cutoff=(string)data["as_of"];bool cash=CashKind(Selected.Type);
        string model=CurrentVariant==null||CurrentVariant.Id==0?"Baseline":CurrentVariant.Name;
        bool bankWarning=OverviewHead(cutoff,model,data);
        homeBillCheck=null;
        if(cash){
            NextPay(cutoff);
            if(!detailedHome)AddBillCheck(cutoff,bankWarning);
        }
        int firstCard=home.Children.Count;
        UniformGrid cards=null;
        foreach(var setting in overviewLayout.Where(c=>c.Visible)){
            object proof=null;
            string key=setting.Id,value="",note="",summary=null,caption="",where="",tone=null;Action open=null;UIElement chart=null;
            if(detailedHome&&cash&&key=="payday"){cards=null;AddBillCheck(cutoff,bankWarning);}
            if(key=="mix"||key=="mix2"||key=="flow"){
                cards=null;
                home.Children.Add(BuildMix(key,cutoff));
                continue;
            }
            if(cards==null||cards.Children.Count==2){cards=new UniformGrid{Columns=2};home.Children.Add(cards);}
            if(key=="payday"){
                caption=cash?Selected.Name:"";
                where="Budget payday detail";open=()=>{tabs.SelectedIndex=0;if(cash)ShowInspector("Payday");};
                string end;
                if(!cash)value="Choose a cash account in Budget";
                else if(!paydays.TryGetValue(Selected.Id,out end)||String.CompareOrdinal(end,cutoff)<=0)value="Set the next payday in Budget";
                else{
                    try{
                        var view=ReadPayday(cutoff,end,cashBuffer.Text);
                        value=view.Title;note=view.Note;summary=view.OverviewNote;
                        if(IncompletePlan()&&automaticCutoffs.ContainsKey(Selected.Id)){
                            value="Payday unconfirmed  ·  "+value;
                            summary="Planning dates only. No income scheduled. "+summary;
                        }
                        caption+="   ·   "+OverviewDate(end,"d MMM");
                        tone=view.Negative?"Danger":view.Warning?"Warning":null;
                    }catch(Exception ex){value="Estimate unavailable";note=ex.Message;tone="Warning";}
                }
                if(note==""){
                    var evidence=Core.Dict(data["freshness"]);
                    note=!cash?"Requires an everyday, savings or cash account.":
                        (evidence["evidence_date"]==null?"Opening balance only":
                        (Equals(evidence["status"],"stale")?"Stale balance evidence · ":"Latest evidence · ")+evidence["evidence_date"])+
                        "\nOpen payday detail to include bills, the buffer and saved holds.";
                    summary=note.Split('\n')[0];
                }
            }else if(key=="low"){
                caption=cash?Selected.Name:"";where="Cash-flow calendar";
                if(!cash){value="Choose a cash account in Budget";open=()=>tabs.SelectedIndex=0;}
                else{
                    var card=LowCard(data,model,ParseCents(cashBuffer.Text));
                    proof=data["scenario_summary"];
                    value=card.Value;summary=card.Summary;note=card.Details;chart=card.Plot;tone=card.Tone;
                    open=()=>{
                        BudgetCalendarOpen();
                        int day=Array.FindIndex(scenarioDays,x=>Equals(Core.Dict(x)["date"],card.Day));
                        if(day>=0&&card.Plot!=null)SelectCalendarDay(day);
                    };
                }
            }else if(key=="budget"){
                caption=(FixedBudget?"Calendar "+budgetMonth.Text+"  ":"")+(activePlan==null?"":activePlan.Name);
                where="Budget";open=()=>tabs.SelectedIndex=0;
                var allocation=Core.Dict(data["allocation"]);
                long plan=Core.Num(allocation["expense_plan"]),actual=Core.Num(allocation["expense_actual"]);
                string coverage=(string)data["actual_status"];
                summary="Remaining "+Core.Money(plan-actual)+(coverage=="partial"?"   \u00b7   Partial coverage":"");
                value=Core.Money(actual)+" of "+Core.Money(plan)+" planned";note="Household expenses   ·   Remaining "+Core.Money(plan-actual);
                if(coverage=="missing"||coverage=="future"){
                    value=coverage=="missing"?"No spending data":"Future month";
                    note=summary=Core.Money(plan)+" planned";
                }
            }else{
                where="Banking register";open=()=>tabs.SelectedIndex=1;
                proof=AccountAction(0,"accounts","through",cutoff)["position"];
                var display=PositionCard(Core.Dict(proof));
                value=display.Value;summary=display.Summary;note=display.Details;tone=display.Tone;
            }
            if(!cash&&(key=="low"||key=="payday"))where="Budget";
            var body=new StackPanel();var bar=new DockPanel{Background=Appearance.Get("Header")};
            var arrow=DesktopChrome.Symbol(DesktopChrome.Forward,12);
            arrow.Margin=new Thickness(8,0,9,0);arrow.Foreground=Appearance.Get("Accent");
            DockPanel.SetDock(arrow,Dock.Right);bar.Children.Add(arrow);
            var title=DesktopChrome.Section(CardTitle(key));
            bar.Children.Add(title);
            var context=MixText(caption,"Muted");context.Margin=new Thickness(4,2,0,2);bar.Children.Add(context);
            body.Children.Add(bar);
            var number=DesktopType.Text("MWFigure",value);if(tone!=null)number.Foreground=Appearance.Get(tone);
            number.Margin=new Thickness(9,4,9,1);body.Children.Add(number);
            if(chart!=null)body.Children.Add(chart);
            var sub=MixText(summary??note,"Muted");sub.Margin=new Thickness(9,1,9,6);body.Children.Add(sub);
            var bttn=new Button{Content=body,Tag=proof,Padding=new Thickness(0),Margin=new Thickness(4),Background=Appearance.Get("Paper"),BorderBrush=Appearance.Get("Line"),
                Cursor=Cursors.Hand,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Top,
                ToolTip="Open "+where+"\n"+note};
            AutomationProperties.SetName(bttn,CardTitle(key)+". "+caption+". "+value+". "+note+". Open "+where);bttn.Click+=(s,e)=>Safe(open);
            cards.Children.Add(bttn);overviewLinks[key]=bttn;overviewValues[key]=value+" "+note;
        }
        if(overviewLinks.Count==0&&mixCards.Count==0)home.Children.Add(Label("Choose View → Customize Overview to show cards."));
        ArrangeDashboard(firstCard,cutoff,data,bankWarning);
    }
 }
}
