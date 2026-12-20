using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    const string PaydownTitle="Credit card payoff";
    CardWizard activeCardWizard;
    void OpenCardPaydown(){
        var dialog=new CardWizard(this,this);
        if(App.Smoke)activeCardWizard=dialog;
        else dialog.Window.ShowDialog();
    }
    internal static void OpenStandaloneCard(Window owner){
        new CardWizard(owner,null).Window.ShowDialog();
    }
    // Deliberately omit the balance, dates and account names from local settings.
    public sealed class CardTerms {
        public long Rate,Payment,Extra,Percent,Floor;
        public bool Minimum;
    }
    sealed partial class CardWizard {
        sealed class Source {
            internal long Id,Balance;
            internal string Opening;
            public string Name{get;set;}
        }
        internal readonly Window Window;
        readonly MainWindow host;
        readonly ComboBox source=new ComboBox{Name="CardSource",DisplayMemberPath="Name"};
        readonly ComboBox unit=new ComboBox{Name="CardUnit",ItemsSource=new[]{"NZD","AUD","CAD","EUR","GBP","USD"}};
        readonly ComboBox mode=new ComboBox{Name="CardMode",ItemsSource=new[]{"Fixed monthly amount","Percentage with a minimum"}};
        readonly TextBox balance=Box("CardBalance"),rate=Box("CardRate"),payment=Box("CardPayment"),
            percent=Box("CardPercent"),floor=Box("CardFloor"),extra=Box("CardExtra"),upfront=Box("CardUpfront");
        readonly DateInput first=new DateInput("Next monthly payment"){Name="CardFirst"};
        readonly CheckBox remember=new CheckBox{Name="RememberCard",Content="Remember settings on this PC"};
        readonly StackPanel stage=new StackPanel(),actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        readonly UniformGrid steps=new UniformGrid{Columns=3};
        readonly TextBlock error=CaptionText("","Danger",13,true);
        readonly ScrollViewer scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
        readonly List<Map> history=new List<Map>();
        readonly string day;
        readonly Dictionary<string,CardTerms> settings;
        readonly StackPanel info=new StackPanel();
        int page;
        bool loading;
        Source Card {get{return (Source)source.SelectedItem;}}
        bool Existing {get{return Card.Id>0;}}
        bool CanSave {get{return Existing&&host!=null&&!host.demo;}}
        string Code {get{return (string)unit.SelectedItem;}}
        CultureInfo Culture {get{return Core.Formats.Culture(Code);}}
        string Money(long cents){return (cents/100m).ToString("C2",Culture);}
        string Amount(object cents){return cents==null?"—":Money(Core.Num(cents));}
        static Border PayoffPanel(UIElement child){
            var panel=Surface(child);panel.Background=Appearance.Get("Paper");panel.CornerRadius=new CornerRadius(3);
            panel.BorderBrush=Appearance.Get("SoftEdge");
            return panel;
        }
        static TextBox Box(string name){return new TextBox{Name=name,MinWidth=76,Padding=new Thickness(5,4,5,4),MaxLength=16,
            BorderBrush=Appearance.Get("SoftEdge")};}
        static string Input(long n){return (n/100m).ToString("0.##",Core.MoneyCulture);}
        static long Read(TextBox box,string title,bool positive=false){
            decimal n;
            if(!Core.TryNumber(box.Text,false,out n)||n>999999999.99m||(positive&&n<=0)){
                box.Focus();box.SelectAll();throw new Exception("Check "+title+". Enter "+(positive?"a positive number":"zero or more")+" with up to two decimal places, without grouping.");
            }
            return (long)(n*100m);
        }
        static FrameworkElement Field(string title,FrameworkElement input,string help=null){
            var col=new StackPanel{Margin=new Thickness(5,4,5,5)};
            var label=CaptionText(title,"Ink",13,true);label.Margin=new Thickness(0,0,0,5);col.Children.Add(label);
            AutomationProperties.SetName(input,title);input.MinHeight=30;col.Children.Add(input);
            if(help!=null){DesktopChrome.Help(input,help);label.ToolTip=help;}
            return col;
        }
        static UniformGrid Pair(params UIElement[] children){
            var row=new UniformGrid{Columns=children.Length};foreach(var child in children)row.Children.Add(child);return row;
        }
        static TextBlock Heading(string title){
            var t=CaptionText(title,"Ink",23,true);t.Margin=new Thickness(4,5,0,5);return t;
        }
        Button Button(string label,Action click,bool primary=false){
            var b=new Button{Content=label,Margin=new Thickness(4,2,0,2),MinHeight=30,Padding=new Thickness(13,4,13,4)};
            if(primary){b.Background=Appearance.Get("Highlight");b.BorderBrush=Appearance.Get("Highlight");b.Foreground=Appearance.Get("HighlightInk");b.FontWeight=FontWeights.SemiBold;}
            b.Click+=(s,e)=>Guard(click);return b;
        }
        void Guard(Action f){
            error.Text="";error.Foreground=Appearance.Get("Danger");
            try{f();}catch(Exception ex){error.Text=ex.Message;}
        }
        internal CardWizard(Window owner,MainWindow main,string asOf=null){
            host=main;
            day=asOf??(main!=null&&main.demo?main.asOf.Text:AkahuReader.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
            var available=SystemParameters.WorkArea;
            Window=new Window{Title=PaydownTitle,Width=Math.Min(825,available.Width),Height=Math.Min(528,available.Height),
                MinWidth=620,MinHeight=455,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome"),
                Foreground=Appearance.Get("Ink"),UseLayoutRounding=true};
            DesktopType.WindowText(Window);if(owner!=null&&owner.IsLoaded)Window.Owner=owner;
            var root=new DockPanel{Background=Window.Background};Window.Content=root;
            DockAt(root,steps,Dock.Top);
            var foot=new DockPanel{Margin=new Thickness(14,7,14,8)};
            InstallHelp(foot);DesktopChrome.Help(remember,"Save the rate and monthly payments for this card. Balance, date and one-off payments stay temporary.");
            DockAt(foot,actions,Dock.Right);foot.Children.Add(error);DockAt(root,foot,Dock.Bottom);
            stage.Margin=new Thickness(14,7,14,2);scroll.Content=stage;root.Children.Add(scroll);
            timer.Tick+=(s,e)=>{timer.Stop();Guard(UpdateResults);};
            Window.Closed+=(s,e)=>timer.Stop();
            var sources=new List<Source>();
            if(host!=null){
                var position=Core.Dict(AccountAction(0,"accounts","through",day)["position"]);
                foreach(var a in Core.Arr(position["balances"]).Select(Core.Dict).Where(a=>(string)a["kind"]=="Credit card"))
                    sources.Add(new Source{Id=Core.Num(a["id"]),Name=(string)a["name"],Balance=Math.Max(0,-Core.Num(a["balance"])),Opening=(string)a["opening_date"]});
            }
            sources.Add(new Source{Name="Enter my own details"});
            sources.Add(new Source{Id=-1,Name="Try a worked example"});
            source.ItemsSource=sources;
            unit.SelectedItem=Core.Unit;
            settings=host==null||host.demo?new Dictionary<string,CardTerms>():ReadFavourites<CardTerms>(host.FavouritePath("card-paydown"));
            source.SelectedItem=sources.FirstOrDefault(a=>host!=null&&host.Selected!=null&&a.Id==host.Selected.Id)??sources.First();
            source.SelectionChanged+=(s,e)=>Guard(LoadSource);
            mode.SelectionChanged+=(s,e)=>PaymentMode();
            unit.SelectionChanged+=(s,e)=>{if(!loading&&page==0)DescribeSource();};
            extra.TextChanged+=PendingComparison;upfront.TextChanged+=PendingComparison;
            LoadSource();Intro();
        }
        void LoadSource(){
            loading=true;
            try{
                history.Clear();info.Children.Clear();unit.IsEnabled=!Existing;unit.SelectedItem=Core.Unit;
                balance.Text=Existing?Input(Card.Balance):Card.Id<0?"3200":"";
                first.Text=BudgetDate(day).AddMonths(1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                CardTerms t;bool known=settings.TryGetValue(Card.Id.ToString(),out t);
                bool sample=Card.Id<0;
                rate.Text=known?Input(t.Rate):sample?Input(1590):"";
                payment.Text=known?Input(t.Payment):sample?"150":"";
                mode.SelectedIndex=known&&t.Minimum?1:0;
                percent.Text=known&&t.Percent>0?Input(t.Percent):"3";
                floor.Text=known&&t.Floor>0?Input(t.Floor):"10";
                extra.Text=known?Input(t.Extra):"50";upfront.Text="0";
                remember.IsChecked=known;
                if(Existing){
                    string from=day.Substring(0,4)+"-01-01";
                    if(String.CompareOrdinal(Card.Opening,from)>0)from=Card.Opening;
                    long after=0;
                    do {
                        var p=AccountAction(Card.Id,"query","start",from,"end",day,"after_id",after);
                        foreach(var r in Core.Arr(p["rows"]).Select(Core.Dict)){
                            string category=(string)r["category"]??"",payee=((string)r["payee"]??"").Trim();
                            if(Core.Num(r["cents"])<0&&(category.Split('/').Last().Trim().Equals("Credit card interest",StringComparison.OrdinalIgnoreCase)||
                                category.Split('/').Last().Trim().Equals("Interest",StringComparison.OrdinalIgnoreCase)||
                                payee.Equals("Interest charged",StringComparison.OrdinalIgnoreCase)))history.Add(r);
                        }
                        after=Core.Num(p["next_after_id"]);
                    }while(after>0);
                    history.Sort((a,b)=>String.CompareOrdinal((string)b["date"],(string)a["date"]));
                }
            }finally{loading=false;}
            DescribeSource();
        }
        void DescribeSource(){
            info.Children.Clear();
            if(Existing){
                var note=CaptionText("Register   "+Money(Card.Balance)+"    ·    "+Code+"    ·    "+Core.DateText(day),"Ink",15,true);
                info.Children.Add(note);
                info.Children.Add(CaptionText(history.Count==0?"No interest charges found this year.":
                    "Interest this year   "+Money(history.Sum(r=>-Core.Num(r["cents"])))+"    ·    Latest   "+Money(-Core.Num(history[0]["cents"]))+" on "+Core.DateText((string)history[0]["date"]),"Accent",14,true));
                if(history.Count>0)info.Children.Add(InterestBars());
                if(Card.Balance==0)info.Children.Add(CaptionText("No balance owing. Enter an amount to test.","Warning"));
            }else{
                var note=CaptionText(Card.Id<0?"Example • Change any figure.":"Use your latest statement. No card number needed.","Muted",13);
                note.Margin=new Thickness(5,0,0,0);info.Children.Add(note);
            }
        }
        FrameworkElement InterestBars(){
            var bars=new UniformGrid{Columns=12,Height=85,Margin=new Thickness(0,9,0,6)};
            var totals=Enumerable.Range(1,12).Select(m=>history.Where(r=>BudgetDate(r["date"]).Month==m).Sum(r=>-Core.Num(r["cents"]))).ToArray();
            for(int i=0;i<totals.Length;i++){
                var month=new DateTime(BudgetDate(day).Year,i+1,1).ToString("MMM",CultureInfo.InvariantCulture);
                string detail=month+"   ·   "+(totals[i]==0?"No identified charge":Money(totals[i]));
                var column=new DockPanel{ToolTip=detail,Background=Brushes.Transparent,Margin=new Thickness(2,0,2,0)};
                AutomationProperties.SetName(column,detail);
                var label=CaptionText(month,"Muted",12);label.HorizontalAlignment=HorizontalAlignment.Center;
                DockAt(column,label,Dock.Bottom);
                var bar=new Border{Height=totals[i]==0?1:Math.Max(2,58d*totals[i]/totals.Max()),MaxWidth=36,
                    CornerRadius=new CornerRadius(3,3,0,0),Background=Appearance.Get(totals[i]==0?"SoftEdge":"SliceOrange"),VerticalAlignment=VerticalAlignment.Bottom};
                column.Children.Add(bar);bars.Children.Add(column);
            }
            return bars;
        }
        void Begin(int index){
            if(index==2&&Window.IsLoaded&&Window.WindowState==WindowState.Normal){
                var work=SystemParameters.WorkArea;
                double x=Window.Left+Window.ActualWidth/2,y=Window.Top+Window.ActualHeight/2;
                double width=Math.Min(work.Width,Math.Max(Window.ActualWidth,1010));
                double height=Math.Min(work.Height,Math.Max(Window.ActualHeight,850));
                if(work.Contains(new Point(x,y))){
                    Window.Left=Math.Max(work.Left,Math.Min(work.Right-width,x-width/2));
                    Window.Top=Math.Max(work.Top,Math.Min(work.Bottom-height,y-height/2));
                    Window.Width=width;Window.Height=height;
                }
            }
            timer.Stop();page=index;steps.Children.Clear();stage.Children.Clear();actions.Children.Clear();
            error.Text="";scroll.ScrollToTop();
            if(index==0){tableIndex=0;regularSchedule=false;costs=false;}
            string[] titles={"1    Card details","2    Repayments","3    Compare plans"};
            for(int i=0;i<titles.Length;i++){
                var text=CaptionText(titles[i],i==page?"Accent":"Muted",14,true);text.HorizontalAlignment=HorizontalAlignment.Center;
                steps.Children.Add(new Border{Background=Appearance.Get("Paper"),BorderBrush=Appearance.Get(i==page?"Accent":"SoftEdge"),BorderThickness=new Thickness(0,0,0,i==page?3:1),Padding=new Thickness(4,9,4,9),Child=text});
            }
            var close=Button("Close",Window.Close);close.IsCancel=true;actions.Children.Add(close);
            if(page>0)actions.Children.Add(Button("_Back",page==2?(Action)Payments:Intro));
        }
        static void Detach(FrameworkElement element){
            var panel=element.Parent as Panel;if(panel!=null)panel.Children.Remove(element);
        }
        void Intro(){
            Begin(0);
            foreach(var c in new FrameworkElement[]{source,unit,balance,first,info})Detach(c);
            var box=new StackPanel();
            info.Margin=new Thickness(5,10,5,10);
            box.Children.Add(Heading("Choose a card"));
            box.Children.Add(Pair(Field("Card",source,"Choose a card from the file, enter your own balance or try the example."),Field("Currency",unit,"All figures use this currency. No conversion.")));
            box.Children.Add(info);
            box.Children.Add(Pair(Field("Balance owing",balance,"Enter the debt as a positive amount."),Field("First payment  ·  "+Core.Formats.Hint,first,"Then monthly on this day, or the last day of shorter months.")));
            stage.Children.Add(PayoffPanel(box));
            stage.Children.Add(CaptionText("   Balance date   "+Core.DateText(day)+"    ·    Estimate only. No payments are created.","Muted",13));
            actions.Children.Add(Button("_Next",()=>{
                Read(balance,"balance owing",true);DateTime d;
                if(!Core.TryDate(first.Text,out d)||(d-BudgetDate(day)).Days<1||(d-BudgetDate(day)).Days>62)
                    throw new Exception("Choose a first payment 1 to 62 days after "+Core.DateText(day)+".");
                Payments();
            },true));
        }
        FrameworkElement fixedField,minimumFields;
        void PaymentMode(){
            if(fixedField==null)return;
            fixedField.Visibility=mode.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;
            minimumFields.Visibility=mode.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
        }
        void Payments(){
            Begin(1);
            foreach(var c in new FrameworkElement[]{rate,mode,payment,percent,floor,extra,upfront,remember})Detach(c);
            var panel=new StackPanel();
            panel.Children.Add(Heading("Usual payments"));
            panel.Children.Add(CaptionText("  "+Card.Name+"    ·    "+Code+" "+Money(Read(balance,"balance"))+" owing    ·    First payment "+Core.DateText(first.Text),"Accent",14,true));
            panel.Children.Add(Pair(Field("Annual purchase rate (%)",rate,"Check your card statement. Use 0 for an interest-free estimate."),Field("Payment type",mode,"Select your monthly amount or enter your card’s minimum payment formula.")));
            fixedField=Field("Monthly payment",payment,"Use your regular payment, including any interest. Check the minimum on each statement.");
            minimumFields=Pair(Field("Minimum (%)",percent,"Applied to each opening balance. Check your issuer’s formula."),Field("Minimum amount",floor,"Pay the greater amount, capped at the debt."));
            panel.Children.Add(fixedField);panel.Children.Add(minimumFields);PaymentMode();
            stage.Children.Add(PayoffPanel(panel));
            var alt=new StackPanel();alt.Children.Add(Heading("Extra payments"));
            alt.Children.Add(Pair(Field("Extra each month",extra,"On top of the usual payment."),Field("One-off payment today",upfront,"Subtract this before estimating interest.")));
            if(CanSave){remember.Margin=new Thickness(6,9,0,6);alt.Children.Add(remember);}
            stage.Children.Add(PayoffPanel(alt));stage.Children.Add(Assumptions());
            actions.Children.Add(Button("_Compare plans",()=>{var comparison=Calculate();SaveTerms();Results(comparison);},true));
        }
        static TextBlock Assumptions(){
            var note=CaptionText("Estimate • Fixed rate, no new spending or fees. F1 for assumptions.","Muted",12);
            note.Margin=new Thickness(6,5,6,2);return note;
        }
        void SaveTerms(){
            if(!CanSave)return;
            string key=Card.Id.ToString();
            if(remember.IsChecked==true){
                settings[key]=new CardTerms{Rate=Read(rate,"annual rate"),Minimum=mode.SelectedIndex==1,Extra=Read(extra,"extra"),
                    Payment=mode.SelectedIndex==0?Read(payment,"payment"):0,
                    Percent=mode.SelectedIndex==1?Read(percent,"percentage"):0,Floor=mode.SelectedIndex==1?Read(floor,"minimum"):0};
            }else if(!settings.Remove(key))return;
            string file=host.FavouritePath("card-paydown");WritePreference(file,settings);if(App.Smoke)testSelections.Add(file);
        }
        Map Calculate(){
            var apr=Read(rate,"annual rate");if(apr>10000)throw new Exception("Enter an annual rate between 0% and 100%.");
            object terms=mode.SelectedIndex==0?(object)new{mode="fixed",monthly_cents=Read(payment,"payment",true)}:
                new{mode="minimum",percent_bps=Read(percent,"percentage",true),floor_cents=Read(floor,"minimum",true)};
            return Core.CardPaydown(new Map{{"as_of",day},{"first_due",first.Text},{"balance_cents",Read(balance,"balance owing",true)},
                {"annual_rate_bps",apr},{"payment",terms},{"extra_cents",Read(extra,"monthly extra")},{"upfront_cents",Read(upfront,"one-off payment")}});
        }
    }
 }
}
