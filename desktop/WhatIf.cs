using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    Workbench workbench;
    void OpenWorkbench(){
        RequireAccount();
        if(!new[]{"Everyday","Savings","Cash"}.Contains(Selected.Type))
            throw new Exception("Select a cash account in Banking to compare daily balances.");
        workbench=new Workbench(this,Selected,asOf.Text);
        if(!App.Smoke)workbench.ShowDialog();
    }

    // Join evidence on immutable occurrence identities. Names, amounts and
    // dates may coincide for unrelated items, including two different rules.
    sealed class TimingRow {
        public Map Source,Choice;
        public string A{get;set;} public string B{get;set;}
        public string Item{get;set;} public decimal Amount{get;set;}
        public string Original{get;set;}
        public static List<TimingRow> Read(Map result){
            var choices=Core.Arr(result["choices"]).Select(Core.Dict).ToDictionary(
                r=>Tuple.Create(r["source"],Core.Num(r["bill_id"]),r["due"]));
            var rows=new Dictionary<string,TimingRow>();
            foreach(var key in new[]{"left","right"}){
                var snapshot=Core.Dict(Core.Dict(result[key])["snapshot"]);
                foreach(var day in Core.Arr(snapshot["days"]).Select(Core.Dict))
                foreach(var item in Core.Arr(day["occurrences"]).Select(Core.Dict)){
                    string id=(string)item["occurrence_id"];
                    TimingRow row;
                    if(!rows.TryGetValue(id,out row)){
                        row=new TimingRow{Source=item,Item=(string)item["name"],Amount=Core.Num(item["cents"])/100m,
                            Original=(string)(item.ContainsKey("original_date")?item["original_date"]:item["date"])};
                        rows.Add(id,row);
                    }
                    if(key=="left")row.A=(string)item["date"];
                    else{
                        row.B=(string)item["date"];
                        choices.TryGetValue(Tuple.Create(item["source"],Core.Num(item["source_id"]),(object)row.Original),out row.Choice);
                    }
                }
            }
            return rows.Values.OrderBy(r=>r.B??r.A).ThenBy(r=>r.Item).ToList();
        }
    }

    sealed partial class Workbench:Window {
        readonly MainWindow host;
        readonly long account;
        readonly ComboBox left=new ComboBox{Name="FirstScenario",DisplayMemberPath="Name",MinHeight=25};
        readonly ComboBox right=new ComboBox{Name="SecondScenario",DisplayMemberPath="Name",MinHeight=25};
        readonly DateInput cut=new DateInput{Name="CompareCutoff",Width=120};
        readonly DateInput through=new DateInput{Name="CompareThrough",Width=120};
        readonly TextBlock overview=new TextBlock{FontSize=DesktopType.Pane,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(5,0,5,0)};
        readonly TextBlock notice=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(5,6,4,5)};
        readonly TextBlock summaryA=new TextBlock{FontSize=DesktopType.Pane,Margin=new Thickness(6,3,6,2)};
        readonly TextBlock summaryB=new TextBlock{FontSize=DesktopType.Pane,FontWeight=FontWeights.SemiBold,Margin=new Thickness(6,2,6,4)};
        readonly DockPanel body=new DockPanel();
        readonly TextBlock empty=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=DesktopType.Pane,MaxWidth=490,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        readonly ComparisonPlot plot=new ComparisonPlot(true);
        readonly DataGrid days,events;
        readonly Button inspect;
        readonly TextBlock sourceTitle=new TextBlock{FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4)};
        List<ComparisonDay> series;
        List<TimingRow> rows;
        Map data;
        bool syncing;
        internal Window Editor;
        long Id(ComboBox box){return box.SelectedItem==null?0:((Variant)box.SelectedItem).Id;}
        static string Iso(DateTime day){return day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}
        public Workbench(MainWindow main,Account selected,string cutoff){
            DesktopType.WindowText(this);
            host=main;account=selected.Id;Title="What-if workbench — "+selected.Name;
            Width=1060;Height=720;MinWidth=908;MinHeight=580;
            Background=Appearance.Get("Chrome");WindowStartupLocation=WindowStartupLocation.CenterOwner;
            if(main.IsLoaded)Owner=main;
            var earliest=(string)AccountAction(account,"forecast_snapshots")["earliest_as_of"];
            cut.Text=String.CompareOrdinal(cutoff,earliest)<0?earliest:cutoff;
            through.Text=Iso(ComparisonDay.Parse(cut.Text).AddDays(30));
            var root=new DockPanel();Content=new Border{Background=Background,Padding=new Thickness(10),Child=root};
            var top=new DockPanel{Margin=new Thickness(0,0,0,6)};
            var dates=new StackPanel{Orientation=Orientation.Horizontal};
            foreach(var control in new UIElement[]{ForSelector("_As of",cut),cut,ForSelector("  _Through",through),through,host.Btn("_Compare",Reload)})
                dates.Children.Add(control);
            DockAt(top,dates,Dock.Right);overview.Text=selected.Name+"    ·    "+Core.Unit;
            overview.ToolTip=selected.Name;top.Children.Add(overview);DockAt(root,top,Dock.Top);
            var picks=new Grid{Background=Appearance.Get("Header")};
            for(int i=0;i<5;i++)picks.ColumnDefinitions.Add(new ColumnDefinition{Width=i==1||i==3?new GridLength(1,GridUnitType.Star):GridLength.Auto});
            int col=0;
            foreach(var element in new UIElement[]{ForSelector("   A   _Reference",left),left,ForSelector("    B   _What if",right),right,host.Btn("_New scenario...",NewScenario)}){
                Grid.SetColumn(element,col++);picks.Children.Add(element);
            }
            DockAt(root,picks,Dock.Top);
            var bottom=new DockPanel{Margin=new Thickness(0,5,0,0)};
            var close=host.Btn("Close",Close);close.IsCancel=true;DockAt(bottom,close,Dock.Right);
            bottom.Children.Add(notice);DockAt(root,bottom,Dock.Bottom);
            var content=new Grid{Background=Appearance.Get("Paper")};content.Children.Add(empty);content.Children.Add(body);root.Children.Add(content);
            var summary=new DockPanel{Margin=new Thickness(3,5,3,4)};
            var jump=host.Btn("Go to B _low",()=>GoToLow("right"));
            jump.VerticalAlignment=VerticalAlignment.Center;DockAt(summary,jump,Dock.Right);
            var titles=new StackPanel();titles.Children.Add(summaryA);titles.Children.Add(summaryB);summary.Children.Add(titles);DockAt(body,summary,Dock.Top);

            var panes=new Grid();body.Children.Add(panes);
            panes.RowDefinitions.Add(new RowDefinition{Height=new GridLength(53,GridUnitType.Star),MinHeight=160});
            panes.RowDefinitions.Add(new RowDefinition{Height=new GridLength(6)});
            panes.RowDefinitions.Add(new RowDefinition{Height=new GridLength(47,GridUnitType.Star),MinHeight=142});
            panes.Children.Add(new Border{Child=plot,BorderThickness=new Thickness(1),BorderBrush=Appearance.Get("Line")});
            var split=new GridSplitter{Height=3,HorizontalAlignment=HorizontalAlignment.Stretch,ResizeDirection=GridResizeDirection.Rows,
                ResizeBehavior=GridResizeBehavior.PreviousAndNext};Grid.SetRow(split,1);panes.Children.Add(split);
            var grids=new Grid();grids.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(405)});
            grids.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            Grid.SetRow(grids,2);panes.Children.Add(grids);
            days=host.ComparisonGrid("ScenarioDays","Projected daily closes in "+Core.Unit+". Enter for movements through this day.");
            events=host.ComparisonGrid("ScenarioEvidence","Forecast movements. Enter to inspect the selected source and its dates.");
            host.AddColumn(days,"Date","Caption",96,false);host.AddColumn(days,"A","Saved",95,true);
            host.AddColumn(days,"B","Posted",95,true);host.AddColumn(days,"B − A","Gap",92,true);
            host.AddColumn(events,"Movement","Item",176,false);host.AddColumn(events,"Amount","Amount",90,true);
            host.AddColumn(events,"Date A","A",92,false);host.AddColumn(events,"Date B","B",92,false);
            events.SizeChanged+=(s,e)=>{
                if(e.WidthChanged)events.Columns[0].Width=Math.Max(154,e.NewSize.Width-90-92-92-SystemParameters.VerticalScrollBarWidth-4);
            };
            days.Columns[3].MinWidth=90;events.Columns[0].MinWidth=154;
            var dayPane=new DockPanel{Margin=new Thickness(0,0,6,0)};
            DockAt(dayPane,new TextBlock{Text="Daily close    ·    "+Core.Unit,Background=Appearance.Get("LedgerBand"),
                Foreground=Appearance.Get("LedgerBandInk"),FontWeight=FontWeights.SemiBold,Padding=new Thickness(8,6,0,6),Height=30},Dock.Top);
            dayPane.Children.Add(days);grids.Children.Add(dayPane);
            var evidence=new DockPanel();Grid.SetColumn(evidence,1);grids.Children.Add(evidence);
            var heading=new DockPanel{Background=Appearance.Get("Header"),Height=30};
            inspect=host.Btn("_Inspect / move...",Inspect);DockAt(heading,inspect,Dock.Right);
            heading.Children.Add(sourceTitle);DockAt(evidence,heading,Dock.Top);
            evidence.Children.Add(events);
            plot.DayChosen+=SelectDay;plot.Inspect+=FocusEvidence;
            days.SelectionChanged+=(s,e)=>{if(!syncing&&days.SelectedIndex>=0)SelectDay(days.SelectedIndex);};
            events.SelectionChanged+=(s,e)=>inspect.IsEnabled=events.SelectedItem!=null;
            host.OpenRowOnActivate(days,FocusEvidence);host.OpenRowOnActivate(events,Inspect);
            foreach(var box in new[]{cut,through}){
                box.TextChanged+=(s,e)=>Clear("Press Enter or Compare to load the new dates.");
                box.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Reload();}};
            }
            foreach(var box in new[]{left,right})box.SelectionChanged+=(s,e)=>{if(!syncing)Reload();};
            Choices(0,host.CurrentVariant==null?0:host.CurrentVariant.Id);
            FocusManager.SetFocusedElement(this,data==null?(IInputElement)right:plot);
        }
        void Choices(long a,long b,bool allowAutomaticReference=true){
            var variants=Core.Arr(AccountAction(account,"scenario_options")["variants"]).Select(Core.Dict)
                .Select(x=>new Variant{Id=Core.Num(x["id"]),Name=(string)x["name"]}).OrderBy(x=>x.Id).ToList();
            if(b==0&&variants.Count>0)b=variants.Last().Id;
            if(allowAutomaticReference&&a==0&&variants.Count>1)a=variants.First(v=>v.Id!=b).Id;
            variants.Insert(0,new Variant{Name="Baseline"});
            syncing=true;
            try{
                left.ItemsSource=variants;right.ItemsSource=variants.ToList();
                left.SelectedItem=variants.FirstOrDefault(v=>v.Id==a)??variants[0];
                right.SelectedItem=variants.FirstOrDefault(v=>v.Id==b)??variants[0];
            }finally{syncing=false;}
            Reload();
        }
        void Clear(string message){
            data=null;body.Visibility=Visibility.Collapsed;empty.Visibility=Visibility.Visible;empty.Text=message;
            notice.Foreground=Appearance.Get("Ink");
            notice.Text="A and B use the same account, opening balance and dates.";
            overview.Text=(string)overview.ToolTip+"    ·    "+Core.Unit;
        }
        Map Read(Map proposal){
            return Core.Dict(AccountAction(account,"compare_scenarios","as_of",cut.Text,"through",through.Text,
                "left_id",Id(left),"right_id",Id(right),"proposal",proposal)["comparison"]);
        }
        static string Summary(string key,Map side){
            string amount=Core.Num(side["shortfall_cents"])>0?"     Shortfall "+Core.Money(side["shortfall_cents"]):"";
            return key+"     Low "+Core.Money(side["low_cents"])+" on "+ComparisonDay.Full(side["low_date"])+
                "     ·     Close "+Core.Money(side["closing_cents"])+amount;
        }
        void Reload(){
            Clear("Choose two different scenarios. New scenario starts from the account’s scheduled bills and deposits.");
            if(Id(left)==Id(right))return;
            try{
                data=Read(null);
                var a=Core.Dict(data["left"]);var b=Core.Dict(data["right"]);
                var first=Core.Dict(a["snapshot"]);var second=Core.Dict(b["snapshot"]);
                var context=Core.Dict(first["context"]);
                overview.Text=context["account_name"]+"    ·    Opening "+Core.Money(context["opening_cents"])+" "+Core.Unit;
                var coverage=Core.Dict(context["coverage"]);
                summaryA.Text=Summary("A",a);summaryB.Text=Summary("B",b);
                summaryB.Foreground=Appearance.Get(Core.Num(b["low_cents"])<0?"Danger":"Ink");
                var aDays=Core.Arr(first["days"]);var bDays=Core.Arr(second["days"]);var gaps=Core.Arr(data["differences"]);
                series=aDays.Select((d,i)=>new ComparisonDay((string)Core.Dict(d)["date"],Core.Num(Core.Dict(d)["close_cents"]),
                    Core.Num(Core.Dict(bDays[i])["close_cents"]),Core.Num(gaps[i]))).ToList();
                rows=TimingRow.Read(data);
                notice.Text=(coverage["last_posting"]==null?"Opening balance only":"Last posting "+coverage["last_posting"])+
                    "    ·    "+(rows.Count==0?"No forecast movements in range.":"Projected daily closes");
                DesktopChrome.Help(days,"Use the arrow keys to change days and Enter to view movements.");
                bool inactive=Core.Num(a["inactive_moves"])+Core.Num(b["inactive_moves"])>0;
                notice.Foreground=Appearance.Get(inactive?"Danger":"Ink");
                if(inactive)notice.Text="Inactive moves in range    A: "+a["inactive_moves"]+"    B: "+b["inactive_moves"]+"    ·    Check changed or reviewed bills and the cutoff date.";
                syncing=true;
                try{days.ItemsSource=series;plot.SetDays(series);}finally{syncing=false;}
                empty.Visibility=Visibility.Collapsed;body.Visibility=Visibility.Visible;
                GoToLow("right");
            }catch(Exception e){Clear(e.Message);}
        }
        void GoToLow(string key){if(data!=null)SelectDay(series.FindIndex(d=>d.Date==(string)Core.Dict(data[key])["low_date"]));}
        void SelectDay(int index){
            if(data==null||index<0||index>=series.Count)return;
            syncing=true;
            try{
                var day=series[index];days.SelectedIndex=index;days.ScrollIntoView(day);plot.Select(index);
                // Include a future B item when its A date already explains a gap.
                var due=rows.Where(r=>(r.A!=null&&String.CompareOrdinal(r.A,day.Date)<=0)||(r.B!=null&&String.CompareOrdinal(r.B,day.Date)<=0)).ToList();
                sourceTitle.Text="Through "+ComparisonDay.Short(day.Date)+"   ("+due.Count+")";
                if(due.Count==0&&rows.Count>0){due=rows;sourceTitle.Text="No movement yet    ·    Upcoming ("+rows.Count+")";}
                events.ItemsSource=due;
                var relevant=due.LastOrDefault(r=>r.B==day.Date||r.A==day.Date)??due.LastOrDefault();
                if(relevant!=null){events.SelectedItem=relevant;events.ScrollIntoView(relevant);}
                inspect.IsEnabled=relevant!=null;
            }finally{syncing=false;}
        }
        void FocusEvidence(){
            if(data==null)return;
            if(events.Items.Count==0)return;
            FocusManager.SetFocusedElement(this,events);
            if(IsVisible)events.Focus();
        }
    }
 }
}
