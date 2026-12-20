using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Moneywork {
 partial class MainWindow {
    BudgetCompareWindow smokeCompare;
    void OpenBudgetComparison(){
        var w=new BudgetCompareWindow(this);
        if(IsLoaded)w.Owner=this;
        if(App.Smoke)smokeCompare=w;else w.ShowDialog();
    }
    sealed class VersionRow {
        public BudgetTrace Trace;
        public bool Shown{get{return Trace.Points!=null;}}
        public Brush Ink{get{return Trace.Ink;}}
        public DoubleCollection Pattern{get{return Trace.Pattern;}}
        public string Title{get{return Trace.Key+"   "+Trace.Name;}}
        public string Caption{get{return "Plot "+Trace.Name;}}
        public string Net{get;set;}
        public string Total{get;set;}
    }
    sealed class DifferenceRow {
        public string Category{get;set;}
        public string Before{get;set;}
        public string After{get;set;}
        public string Impact{get;set;}
        public bool Different;
    }
    sealed class BudgetCompareWindow : Window {
        readonly MainWindow main;
        readonly ComboBox years=new ComboBox{MinWidth=75,Name="CompareYear"};
        readonly ComboBox months=new ComboBox{MinWidth=178,Name="CompareMonth"};
        readonly BudgetCurves chart=new BudgetCurves{Name="BudgetCurves"};
        readonly DataGrid legend,detail;
        readonly TextBlock message,summary,heading,empty;
        readonly Button isolate,reference;
        readonly CheckBox changesOnly;
        BudgetTrace[] all=new BudgetTrace[0],visible=new BudgetTrace[0];
        long[] previous;
        string[] ends;
        bool updating;
        int month;
        BudgetTrace Active{get{var v=legend.SelectedItem as VersionRow;return v!=null&&v.Shown?v.Trace:visible.LastOrDefault();}}
        public BudgetCompareWindow(MainWindow owner){
            main=owner;
            Title="Compare budgets";Width=1110;Height=684;MinWidth=830;MinHeight=538;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;DesktopType.WindowText(this);
            Background=Appearance.Get("Chrome");Foreground=Appearance.Get("Ink");
            var body=new DockPanel();Content=new Border{Child=body,Background=Appearance.Get("Chrome"),Padding=new Thickness(10)};
            var controls=new DockPanel();DockAt(body,controls,Dock.Top);
            var close=main.Btn("Close",Close);close.IsCancel=true;DockAt(controls,close,Dock.Right);
            controls.Children.Add(ForSelector("_Year",years));controls.Children.Add(years);
            controls.Children.Add(ForSelector("    _Month",months));controls.Children.Add(months);
            controls.Children.Add(main.Label("  Household  ·  Calendar months  ·  "+Core.Unit));
            var header=DesktopChrome.Bar();DockAt(body,header,Dock.Top);
            var title=DesktopChrome.Section("Cumulative planned surplus / shortfall");
            title.Margin=new Thickness(6,0,15,0);header.Children.Add(title);
            header.Children.Add(main.Label("Planned income less expenses   ·   Excludes opening balances"));
            message=main.Label("");message.Name="CompareNotice";message.TextWrapping=TextWrapping.Wrap;
            message.Foreground=Appearance.Get("Muted");DockAt(body,message,Dock.Bottom);
            var area=new Grid();
            area.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1.15,GridUnitType.Star)});
            area.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            area.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            area.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.04,GridUnitType.Star)});
            area.Children.Add(chart);Grid.SetColumnSpan(chart,2);body.Children.Add(area);
            var left=Pane(area,0);var right=Pane(area,1);
            var actions=DesktopChrome.Bar();DockAt(left,actions,Dock.Top);
            isolate=DesktopChrome.Tool(main.Btn("_Isolate",Isolate),DesktopChrome.Filter,"Isolate or restore the selected budget (I)");
            reference=DesktopChrome.Tool(main.Btn("Use as _reference",SetReference),"\uE718");
            DockAt(actions,reference,Dock.Right);DockAt(actions,isolate,Dock.Right);
            var caption=DesktopChrome.Section("Budgets");caption.Margin=new Thickness(5,0,0,0);actions.Children.Add(caption);
            legend=main.ComparisonGrid("VersionTable","Budget lines and exact planned values. Space toggles. I isolates or restores. Enter opens category detail.");
            legend.Columns.Add(KeyColumn());
            main.AddColumn(legend,"Budget","Title",new DataGridLength(1,DataGridLengthUnitType.Star),false);
            ExpandName(legend,1,120);
            Money(legend,"Month","Net");Money(legend,"Cumulative","Total");
            summary=main.Label("");summary.TextWrapping=TextWrapping.Wrap;
            DockAt(left,summary,Dock.Bottom);left.Children.Add(legend);
            var row=DesktopChrome.Bar();DockAt(right,row,Dock.Top);
            changesOnly=new CheckBox{Content="_Changes only",Name="OnlyChanges",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,6,0),IsChecked=true};
            DockAt(row,changesOnly,Dock.Right);
            heading=DesktopChrome.Section("");heading.Name="CompareHeading";heading.TextWrapping=TextWrapping.Wrap;
            heading.Margin=new Thickness(5,2,0,2);row.Children.Add(heading);
            detail=main.ComparisonGrid("CompareLines","Monthly category targets. Impact is the change in monthly surplus.");
            main.AddColumn(detail,"Category","Category",new DataGridLength(1,DataGridLengthUnitType.Star),false);ExpandName(detail,0,134);
            Money(detail,"First","Before");Money(detail,"Other","After");Money(detail,"Impact","Impact");
            var host=new Grid();right.Children.Add(host);host.Children.Add(detail);
            empty=main.Label("");empty.Margin=new Thickness(12,32,12,0);empty.VerticalAlignment=VerticalAlignment.Top;
            empty.TextWrapping=TextWrapping.Wrap;empty.IsHitTestVisible=false;host.Children.Add(empty);
            AutomationProperties.SetName(years,"Calendar year of saved plans");
            AutomationProperties.SetName(months,"Select month for comparison");
            legend.SelectionChanged+=(s,e)=>{if(!updating)RefreshDetail();};
            legend.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Space){e.Handled=true;Toggle(legend.SelectedItem as VersionRow);}
                else if(e.Key==Key.I){e.Handled=true;Isolate();}
                else if(e.Key==Key.Enter){e.Handled=true;Inspect();}
            };
            legend.MouseDoubleClick+=(s,e)=>{if(ItemsControl.ContainerFromElement(legend,e.OriginalSource as DependencyObject) is DataGridRow)Inspect();};
            changesOnly.Click+=(s,e)=>RefreshDetail();
            chart.Choose+=i=>months.SelectedIndex=i;
            chart.Inspect+=Inspect;
            months.SelectionChanged+=(s,e)=>{
                if(updating||months.SelectedIndex<0)return;
                month=months.SelectedIndex;
                Populate(Active==null?0:Active.Id);
            };
            years.SelectionChanged+=(s,e)=>{
                if(updating||years.SelectedItem==null)return;
                previous=null;Load(Convert.ToInt32(years.SelectedItem),new long[0],0);
            };
            Load(null,new long[0],0);
            FocusManager.SetFocusedElement(this,chart);
        }
        DockPanel Pane(Grid g,int col){
            var p=new DockPanel{Margin=new Thickness(col==0?0:4,7,col==0?4:0,0)};
            Grid.SetRow(p,1);Grid.SetColumn(p,col);g.Children.Add(p);return p;
        }
        void ExpandName(DataGrid grid,int index,double min){
            var col=(DataGridTextColumn)grid.Columns[index];
            col.MinWidth=min;
            var style=new Style(typeof(TextBlock),DesktopType.Role("MWCellText"));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(ToolTipService.ToolTipProperty,new Binding(index==0?"Category":"Title")));
            col.ElementStyle=style;
            grid.SizeChanged+=(s,e)=>col.Width=Math.Max(min,e.NewSize.Width-grid.Columns.Where(c=>c!=col).Sum(c=>Math.Max(c.MinWidth,c.ActualWidth))-22);
        }
        void Money(DataGrid g,string label,string field){
            main.AddColumn(g,label,field,DataGridLength.Auto,false);
            var col=(DataGridTextColumn)g.Columns.Last();
            col.MinWidth=label=="Cumulative"?103:86;col.ElementStyle=DesktopType.Role("MWCellMoney");col.HeaderStyle=DesktopType.Role("MWNumberHeader");
        }
        DataGridColumn KeyColumn(){
            var box=new FrameworkElementFactory(typeof(StackPanel));
            box.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);box.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            var check=new FrameworkElementFactory(typeof(CheckBox));
            check.SetValue(FrameworkElement.MarginProperty,new Thickness(5,0,5,0));
            check.SetBinding(ToggleButton.IsCheckedProperty,new Binding("Shown"){Mode=BindingMode.OneWay});
            check.SetBinding(AutomationProperties.NameProperty,new Binding("Caption"));
            check.SetBinding(FrameworkElement.ToolTipProperty,new Binding("Caption"));
            check.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((s,e)=>{e.Handled=true;Toggle(((FrameworkElement)s).DataContext as VersionRow);}));
            box.AppendChild(check);
            var swatch=new FrameworkElementFactory(typeof(Line));
            swatch.SetValue(Line.X2Property,29d);swatch.SetValue(Line.Y1Property,6d);swatch.SetValue(Line.Y2Property,6d);
            swatch.SetValue(Shape.StrokeThicknessProperty,2d);swatch.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            swatch.SetBinding(Shape.StrokeProperty,new Binding("Ink"));swatch.SetBinding(Shape.StrokeDashArrayProperty,new Binding("Pattern"));
            var paper=new FrameworkElementFactory(typeof(Border));paper.SetValue(Border.BackgroundProperty,Appearance.Get("Paper"));paper.AppendChild(swatch);box.AppendChild(paper);
            return new DataGridTemplateColumn{Header="Show",Width=59,CellTemplate=new DataTemplate{VisualTree=box}};
        }
        void Load(int? year,long[] ids,long chosen){
            updating=true;
            try{
                var data=Core.Dict(AccountAction(0,"compare_budgets","year",year,"anchor_day",1,"plans",ids)["comparison"]);
                years.ItemsSource=Core.Arr(data["years"]).Select(x=>(int)Core.Num(x)).ToArray();
                years.SelectedItem=data["year"]==null?null:(object)(int)Core.Num(data["year"]);
                var periods=Core.Arr(data["periods"]).Select(Core.Dict).ToArray();
                ends=periods.Select(p=>BudgetDate(p["end"]).ToString("d MMM yyyy")).ToArray();
                months.ItemsSource=periods.Select(p=>BudgetSpan(p)).ToArray();months.SelectedIndex=periods.Length==0?-1:month;
                var choices=Core.Arr(data["available"]).Select(Core.Dict).ToArray();
                var order=choices.Select(o=>Core.Num(o["id"])).OrderBy(id=>id);
                var styles=all.ToDictionary(t=>t.Id,t=>t.Style);
                var plotted=new HashSet<long>(visible.Select(t=>t.Id));
                int slot=0;
                foreach(var id in order){if(!styles.ContainsKey(id))styles[id]=slot%8;slot++;}
                all=choices.Select((o,i)=>new BudgetTrace{Id=Core.Num(o["id"]),Key=i<26?((char)('A'+i)).ToString():(i+1).ToString(),
                    Name=(string)o["name"]+((bool)o["archived"]?" (archived)":""),Style=styles[Core.Num(o["id"])]}).ToArray();
                visible=Core.Arr(data["series"]).Select(Core.Dict).Select(d=>{
                    var item=all.Single(t=>t.Id==Core.Num(d["id"]));
                    item.Points=Core.Arr(d["points"]).Select(Core.Dict).ToArray();item.Notes=(int)Core.Num(d["excluded_notes"]);return item;
                }).ToArray();
                // More than eight plans may be saved. Retain colours for the
                // current lines before giving new overlays unused styles.
                var slots=new HashSet<int>();
                foreach(var item in visible.OrderByDescending(t=>plotted.Contains(t.Id))){
                    if(!slots.Add(item.Style)){
                        item.Style=Enumerable.Range(0,8).First(n=>!slots.Contains(n));slots.Add(item.Style);
                    }
                }
                Populate(chosen);
            }catch(Exception ex){
                if(App.Smoke)throw;
                visible=all=new BudgetTrace[0];previous=null;legend.ItemsSource=null;detail.ItemsSource=null;
                months.ItemsSource=null;summary.Text=heading.Text=empty.Text="";isolate.IsEnabled=reference.IsEnabled=false;
                chart.Show(visible,null,0,new string[0]);message.Text=ex.Message;message.Foreground=Appearance.Get("Danger");
            }finally{updating=false;}
        }
        void Populate(long chosen){
            bool focus=legend.IsKeyboardFocusWithin;
            updating=true;
            var rows=all.Select(t=>new VersionRow{Trace=t,Net=t.Points==null?"":Core.SignedMoney(t.Points[month]["net"]),
                Total=t.Points==null?"":Core.SignedMoney(t.Points[month]["cumulative"])}).ToList();
            legend.ItemsSource=rows;
            var pick=rows.Find(r=>r.Trace.Id==chosen)??rows.LastOrDefault(r=>r.Shown);
            legend.SelectedItem=pick;
            if(pick!=null){legend.CurrentCell=new DataGridCellInfo(pick,legend.Columns[1]);legend.ScrollIntoView(pick);}
            if(focus)legend.Focus();
            updating=false;RefreshDetail();
        }
        void Toggle(VersionRow r){
            if(r==null)return;
            if((r.Shown&&visible.Length==1)||(!r.Shown&&visible.Length>=8)){
                Populate(r.Trace.Id);message.Text=r.Shown?"Keep at least one line visible.":"Show up to eight budgets. Hide a line to add another.";return;
            }
            var ids=visible.Select(t=>t.Id).ToList();
            if(r.Shown)ids.Remove(r.Trace.Id);else ids.Add(r.Trace.Id);
            previous=null;Load((int)years.SelectedItem,ids.ToArray(),r.Trace.Id);
        }
        void SetReference(){
            var t=Active;if(t==null||visible.Length<2)return;
            Load((int)years.SelectedItem,new[]{t.Id}.Concat(visible.Where(x=>x!=t).Select(x=>x.Id)).ToArray(),t.Id);
        }
        void Isolate(){
            var r=legend.SelectedItem as VersionRow;if(r==null)return;
            var ids=previous;
            if(ids==null){if(visible.Length<2)return;previous=visible.Select(t=>t.Id).ToArray();ids=new[]{r.Trace.Id};}
            else previous=null;
            Load((int)years.SelectedItem,ids,r.Trace.Id);
        }
        void Inspect(){
            if(detail.Items.Count==0&&changesOnly.IsChecked==true){changesOnly.IsChecked=false;RefreshDetail();}
            if(detail.Items.Count>0){detail.SelectedIndex=0;detail.Focus();}
        }
        static string Amount(object v){return v==null?"Unset":Core.Money(v);}
        void RefreshDetail(){
            var focus=Active;
            chart.Show(visible,focus,month,ends);
            var chosen=legend.SelectedItem as VersionRow;
            reference.IsEnabled=visible.Length>1&&chosen!=null&&chosen.Shown&&focus!=visible[0];
            isolate.IsEnabled=visible.Length>1||previous!=null;
            isolate.Content=previous==null?"_Isolate":"_Restore lines";
            message.Foreground=Appearance.Get("Muted");
            message.Text="";
            DesktopChrome.Help(legend,"Space toggles a line. I isolates the selected budget.");
            System.Windows.Automation.AutomationProperties.SetHelpText(chart,"Arrow keys select a month. Enter inspects categories.");
            if(focus==null){
                message.Text="Create a named calendar year using Budget → Year review → Save as.";
                summary.Text=heading.Text=empty.Text="";detail.ItemsSource=null;return;
            }
            var current=focus.Points[month];
            summary.Text=focus.Key+"   Income "+Amount(current["income"])+"     Expenses "+Amount(current["expenses"]);
            var first=visible[0];var other=focus==first&&visible.Length>1?visible[1]:focus;
            var point=other.Points[month];
            bool single=other==first;
            bool missing=visible.Any(t=>!t.Value(month).HasValue);
            var gap=visible.SelectMany(t=>t.Points.Select((p,i)=>new{t.Key,Index=i,State=(string)p["status"]})).Where(g=>g.State!="planned").OrderBy(g=>g.Index).FirstOrDefault();
            if(gap!=null){
                message.Foreground=Appearance.Get("Danger");
                message.Text=gap.Key+"   "+ends[gap.Index]+"   "+gap.State.Replace('_',' ')+". Cumulative line stops at the first incomplete month.";
            }else if(all.Length==1)message.Text="Add another named budget for this year using Budget → Year review → Save as.";
            if(visible.Any(t=>t.Notes>0))message.Text+=(message.Text==""?"":"   ·   ")+"Review and provision notes excluded";
            var diff=Core.Arr(point["lines"]).Select(Core.Dict).Select(l=>new DifferenceRow{
                Category=Equals(l["flow"],"Cap remainder")?"Cap remainder / "+l["category"]:
                    Equals(l["flow"],"Income")&& !l["category"].ToString().StartsWith("Income / ",StringComparison.OrdinalIgnoreCase)?"Income / "+l["category"]:l["category"].ToString(),
                Different=!Equals(l["reference"],l["amount"]),Before=Amount(l["reference"]),After=Amount(l["amount"]),Impact=Core.SignedMoney(l["impact"])}).ToList();
            heading.Text=single?"Targets   "+ends[month]:"Month   "+other.Key+" − "+first.Key+"    "+ends[month]+"    "+(point["net_change"]==null?"Incomplete":Core.SignedMoney(point["net_change"]));
            heading.ToolTip=single?first.Name:other.Name+" less "+first.Name+". Impact on monthly planned surplus.";
            detail.Columns[1].Header=first.Key;detail.Columns[2].Header=other.Key;
            changesOnly.Visibility=detail.Columns[2].Visibility=detail.Columns[3].Visibility=single?Visibility.Collapsed:Visibility.Visible;
            detail.ItemsSource=diff.Where(d=>single||changesOnly.IsChecked!=true||d.Different).ToList();
            empty.Text=detail.Items.Count>0?"":(missing&&point["net"]==null?"Missing targets in this month.":"Same targets for this month. Clear Changes only to inspect all lines.");
        }
    }
 }
}
