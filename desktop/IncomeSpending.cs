using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    sealed class MixCard {
        public MixPlot Plot;
        public Button Configure;
        public MenuItem Postings;
        public TextBlock Status;
        public ListBox Credits,Debits;
        public Dictionary<string,object> Data;
        public Border Frame;
    }
    readonly Dictionary<string,MixCard> mixCards=new Dictionary<string,MixCard>();
    readonly Dictionary<string,string> mixSelections=new Dictionary<string,string>();
    string mixReturn;
    Window mixEvidence;

    // Register navigation is temporary when reached through posted evidence.
    // A deliberate change in Banking supersedes this one-shot return.
    sealed class PostingVisit {
        public long Origin,Destination,Variant;
        public string Widget;
    }
    PostingVisit postingVisit;
    void VisitMixPosting(string key,BudgetPosting item){
        var visit=new PostingVisit{Widget=key,Origin=Selected.Id,Destination=item.AccountId,
            Variant=CurrentVariant==null?0:CurrentVariant.Id};
        tabs.SelectedIndex=1;
        RevealPosting(item.AccountId,item.Id);
        postingVisit=visit;
    }
    void LeavePostingVisit(){
        if(postingVisit==null||tabs.SelectedIndex==1||tabs.SelectedIndex==3)return;
        var visit=postingVisit;postingVisit=null;
        if(Selected==null||Selected.Id!=visit.Destination)return;
        var original=accounts.FirstOrDefault(a=>a.Id==visit.Origin);
        if(original==null)return;
        if(tabs.SelectedIndex==4)mixReturn=visit.Widget;
        if(Selected.Id==original.Id)return;
        list.SelectedItem=original;
        if(visit.Variant!=0){LoadVariants(visit.Variant);RefreshForecast();}
    }

    void FocusMix(string key){
        MixCard card;
        if(!mixCards.TryGetValue(key,out card))return;
        FrameworkElement target=card.Plot!=null&&card.Plot.Focusable?(FrameworkElement)card.Plot:card.Configure;
        FocusManager.SetFocusedElement(this,target);
        if(IsLoaded)Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=>{
            if(tabs.SelectedIndex==4&&target.IsVisible){target.BringIntoView();target.Focus();}
        }));
    }
    static TextBlock MixText(string text,string color="Ink"){
        return new TextBlock{Text=text,Foreground=Appearance.Get(color),TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    }
    static string MixPeriod(Dictionary<string,object> data){
        return mixTitles[Array.IndexOf(mixPeriods,(string)data["period"])]+"    ·    "+(data["account_name"]??"All accounts")+
            "    ·    "+data["from"]+" – "+data["through"];
    }
    static string MixDefinition(Dictionary<string,object> data,bool flow){
        return MixPeriod(data)+(data["schedule"]==null?"":"\nDates from "+Core.Dict(data["schedule"])["name"]+". Next scheduled payday "+data["next_payday"]+".")+
            (flow?"\nCredits include refunds. Spending is gross debits. Bands join a common pool and do not trace individual payments. Surplus and shortfall are differences, not transactions.":
                "\nInner ring · Posted credits including refunds. Outer ring · Gross debits. Each ring represents its own total.")+
            " Linked transfers are excluded."+
            "\nCoverage requires consecutive reconciled statements for the selected accounts through the cutoff.";
    }
    Border BuildMix(string key,string cutoff){
        var card=new MixCard();mixCards[key]=card;
        var frame=card.Frame=new Border{Background=Appearance.Get("Paper"),BorderBrush=Appearance.Get("Line"),BorderThickness=new Thickness(1),Margin=new Thickness(4)};
        var body=new StackPanel();frame.Child=body;
        var bar=new DockPanel{Background=Appearance.Get("Header")};body.Children.Add(bar);
        bool flow=key=="flow";var title=DesktopChrome.Section(flow?"Money flow":"Income & Spending");bar.Children.Add(title);
        Action configure=()=>ConfigureMix(key,cutoff);
        card.Configure=Btn("",configure);
        DesktopChrome.Icon(card.Configure,DesktopChrome.Settings,"Configure Widget · "+CardTitle(key));
        DockPanel.SetDock(card.Configure,Dock.Right);bar.Children.Add(card.Configure);
        var status=card.Status=MixText("","Warning");
        status.Margin=new Thickness(6,1,8,1);status.FontWeight=FontWeights.SemiBold;
        DockPanel.SetDock(status,Dock.Right);bar.Children.Add(status);
        var context=new ContextMenu();frame.ContextMenu=context;
        var edit=new MenuItem{Header="_Configure Widget…"};edit.Click+=(s,e)=>Safe(configure);context.Items.Add(edit);
        frame.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Apps||(e.Key==Key.F10&&Keyboard.Modifiers==ModifierKeys.Shift)){
                context.PlacementTarget=Keyboard.FocusedElement as UIElement??frame;
                context.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;context.IsOpen=true;e.Handled=true;
            }
        };
        var caption=MixText("","Muted");caption.Margin=new Thickness(0,3,4,3);bar.Children.Add(caption);
        try{
            var data=card.Data=MixRead(ReadMixChoice(key),cutoff);
            caption.Text=mixTitles[Array.IndexOf(mixPeriods,(string)data["period"])]+"   ·   "+(data["account_name"]??"All accounts");
            string definition=MixDefinition(data,flow);
            caption.ToolTip=status.ToolTip=definition;
            AutomationProperties.SetName(frame,CardTitle(key)+". "+MixPeriod(data));
            AutomationProperties.SetHelpText(frame,definition);
            string coverage=(string)data["coverage"];
            status.Text=coverage=="missing"?"No data":coverage=="partial"?"Partial coverage":"";
            if(status.Text=="")status.Visibility=Visibility.Collapsed;
            var chart=card.Plot=flow?(MixPlot)new MoneyFlowPlot(data):new MixRing(data);
            var view=card.Postings=new MenuItem{Header="View _postings…",InputGestureText="Enter",IsEnabled=chart.Slices.Count>0};
            view.Click+=(s,e)=>Safe(()=>OpenMix(key));context.Items.Add(view);
            chart.Inspect=()=>Safe(()=>OpenMix(key));
            if(flow)body.Children.Add(((MoneyFlowPlot)chart).Surface(data));
            else RingSurface(body,card);
            chart.Choose=item=>{
                if(item==null)return;
                mixSelections[key]=item.Key;chart.Select(item);
                if(flow)((MoneyFlowPlot)chart).Highlight(item);
                else SelectLegend(card,item);
            };
            if(view.IsEnabled){
                string keep;mixSelections.TryGetValue(key,out keep);
                chart.Choose(chart.Slices.FirstOrDefault(s=>s.Key==keep)??chart.Slices.FirstOrDefault(s=>!s.Income)??chart.Slices[0]);
            }
        }catch(Exception ex){
            if(App.Smoke)throw;
            var message=MixText("Figures unavailable. "+ex.Message,"Warning");message.Margin=new Thickness(10);
            body.Children.Add(message);
        }
        if(mixReturn==key){mixReturn=null;FocusMix(key);}
        return frame;
    }
    void RingSurface(StackPanel body,MixCard card){
        var columns=new Grid{Margin=new Thickness(6,0,6,0)};
        columns.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        columns.ColumnDefinitions.Add(new ColumnDefinition());columns.ColumnDefinitions.Add(new ColumnDefinition());
        body.Children.Add(columns);columns.Children.Add(card.Plot);
        card.Credits=MixLegend(card,true,columns);
        card.Debits=MixLegend(card,false,columns);
        foreach(var box in new[]{card.Credits,card.Debits}){
            box.SelectionChanged+=(s,e)=>{
                if(box.SelectedItem==null)return;
                var slice=(MixSlice)((ListBoxItem)box.SelectedItem).Tag;
                if(card.Plot.Selected!=slice)card.Plot.Choose(slice);
            };
        }
    }
    static void SelectLegend(MixCard card,MixSlice item){
        var active=item.Income?card.Credits:card.Debits;
        var other=item.Income?card.Debits:card.Credits;
        other.SelectedIndex=-1;active.SelectedIndex=item.Number-1;
        active.ScrollIntoView(active.SelectedItem);
    }

    ListBox MixLegend(MixCard card,bool income,Grid host){
        var ring=card.Plot;
        var pane=new DockPanel{Margin=new Thickness(11,9,6,3)};
        Grid.SetColumn(pane,income?1:2);host.Children.Add(pane);
        var total=card.Data[income?"received":"spent"];
        string heading=income?"Income":"Spending";
        var title=DesktopType.Text("MWPaneTitle",heading);
        var amount=DesktopType.Text("MWFigure",total==null?"—":Core.Money(total));
        var head=new DockPanel{Margin=new Thickness(2,0,3,5)};
        var mark=new Grid{Width=17,Height=17,Margin=new Thickness(0,0,5,0)};
        foreach(bool inner in new[]{false,true}){
            bool active=inner==income;
            mark.Children.Add(new System.Windows.Shapes.Ellipse{Width=inner?8:16,Height=inner?8:16,
                Stroke=Appearance.Get(active?"Ink":"Line"),StrokeThickness=active?3:1});
        }
        head.ToolTip=income?"Inner ring · Posted credits, including refunds":"Outer ring · Gross debits, excluding transfers";
        head.Children.Add(mark);head.Children.Add(title);amount.HorizontalAlignment=HorizontalAlignment.Right;
        amount.Margin=new Thickness(5,0,0,0);head.Children.Add(amount);
        DockPanel.SetDock(head,Dock.Top);pane.Children.Add(head);
        var box=new ListBox{BorderThickness=new Thickness(0),Background=Appearance.Get("Paper"),MaxHeight=145,
            VerticalAlignment=VerticalAlignment.Top,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        ScrollViewer.SetHorizontalScrollBarVisibility(box,ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(box,(income?"Inner ring. ":"Outer ring. ")+title.Text+"   "+amount.Text+". Choose a category, then press Enter.");
        pane.Children.Add(box);
        var style=new Style(typeof(ListBoxItem),(Style)Application.Current.FindResource(typeof(ListBoxItem)));
        var idle=new MultiTrigger();
        idle.Conditions.Add(new Condition(ListBoxItem.IsSelectedProperty,true));
        idle.Conditions.Add(new Condition(UIElement.IsKeyboardFocusWithinProperty,false));
        idle.Setters.Add(new Setter(Control.BackgroundProperty,Appearance.Get("Stripe")));
        idle.Setters.Add(new Setter(Control.ForegroundProperty,Appearance.Get("Ink")));
        style.Triggers.Add(idle);
        foreach(var s in ring.Slices.Where(x=>x.Income==income)){
            var item=new ListBoxItem{Padding=new Thickness(2,2,3,2),Tag=s,Cursor=Cursors.Hand,ToolTip=s.Description+"\nOpen postings (Enter)",HorizontalContentAlignment=HorizontalAlignment.Stretch};
            AutomationProperties.SetName(item,s.Description);
            var row=new DockPanel{Background=Brushes.Transparent};
            // Quiet selection until the list receives focus. The outline and
            // numbered segments keep the chart and row identifiable together.
            item.Style=style;
            row.Children.Add(new TextBlock{Text=s.Number.ToString(),Background=s.Colour,Foreground=Appearance.Get("SliceInk"),
                FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center,Padding=new Thickness(2,1,2,1),MinWidth=21,Margin=new Thickness(0,0,6,0)});
            var percent=new TextBlock{Text=s.Share,Margin=new Thickness(7,0,0,0),MinWidth=59,TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
            DockPanel.SetDock(percent,Dock.Right);row.Children.Add(percent);
            var value=new TextBlock{Text=Core.Money(s.Cents),Margin=new Thickness(5,0,0,0),FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
            DockPanel.SetDock(value,Dock.Right);row.Children.Add(value);
            row.Children.Add(new TextBlock{Text=s.Category,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
            item.Content=row;
            item.PreviewMouseRightButtonDown+=(o,e)=>ring.Choose(s);
            bool pressed=false;
            item.PreviewMouseLeftButtonDown+=(o,e)=>{item.Focus();ring.Choose(s);pressed=true;e.Handled=true;};
            item.MouseLeave+=(o,e)=>pressed=false;
            item.PreviewMouseLeftButtonUp+=(o,e)=>{
                if(pressed&&item.IsSelected){pressed=false;e.Handled=true;ring.Inspect();}
            };
            box.Items.Add(item);
        }
        box.PreviewKeyDown+=(o,e)=>{if((e.Key==Key.Enter||e.Key==Key.Space)&&box.SelectedItem!=null){ring.Inspect();e.Handled=true;}};
        if(box.Items.Count==0){
            box.Focusable=false;box.Visibility=Visibility.Collapsed;
            pane.Children.Add(MixText(total==null?"No data":income?"No credits posted":"No spending posted","Muted"));
        }
        return box;
    }
    void OpenMix(string key){
        var card=mixCards[key];var slice=card.Plot.Selected;
        if(slice==null)return;
        var w=new Window{Title=CardTitle(key)+" — posted shares",Width=806,Height=385,MinWidth=530,MinHeight=295,
            Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        if(IsLoaded)w.Owner=this;DesktopType.WindowText(w);
        var root=new DockPanel();w.Content=new Border{Background=w.Background,Padding=new Thickness(12),Child=root};
        var heading=DesktopType.Text("MWPaneTitle",slice.Description);heading.TextWrapping=TextWrapping.Wrap;
        DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
        var scope=MixText(MixPeriod(card.Data),"Muted");scope.Margin=new Thickness(0,4,0,8);DockPanel.SetDock(scope,Dock.Top);root.Children.Add(scope);
        var bar=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,7,0,0)};
        DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);
        bool opened=false;
        DataGrid grid=null;
        Action show=()=>{
            var p=grid.SelectedItem as BudgetPosting;if(p==null)return;
            opened=true;w.Close();VisitMixPosting(key,p);
        };
        grid=PostingGrid("MixPostings",false,show);ApplyLedgerSurface(grid);root.Children.Add(grid);
        grid.ItemsSource=slice.Postings;grid.SelectedIndex=0;
        bar.Children.Add(DesktopChrome.Tool(Btn("Open in _register",show),DesktopChrome.Open,"Open this posting in Banking (Enter)"));
        var close=Btn("Close",w.Close);close.IsCancel=true;bar.Children.Add(close);
        FocusManager.SetFocusedElement(w,grid);
        mixEvidence=w;w.Closed+=(s,e)=>{mixEvidence=null;if(!opened)FocusMix(key);};
        if(!App.Smoke)w.ShowDialog();
    }
 }
}
