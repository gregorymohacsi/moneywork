using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    const int CentreIndex=5;
    const int AnalysisIndex=6;
    readonly ContentControl analysisHost=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    Func<UIElement> analysisPage;
    void ShowAnalysis(string title,Func<UIElement> make){
        InitialiseReportFile();
        ((TabItem)reportSections.Items[AnalysisIndex]).Header=title;
        analysisPage=make;OpenReportSection(AnalysisIndex);
    }
    readonly StackPanel reportLibrary=new StackPanel{Margin=new Thickness(28,19,28,24),MaxWidth=1140};
    readonly DockPanel reportHeading=new DockPanel{Margin=new Thickness(12,8,12,0)};
    readonly StackPanel worthActions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    readonly StackPanel activityActions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock reportTitle=new TextBlock{FontSize=19,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
    MenuItem favouritesMenu;

    sealed class ReportLink {
        public readonly string Section,Title,Description,Icon;
        public readonly Action Open;
        public ReportLink(string section,string title,string description,string icon,Action open){
            Section=section;Title=title;Description=description;Icon=icon;Open=open;
        }
    }
    IEnumerable<ReportLink> StandardReports(){
        const string money="Income and spending",position="Balances and net worth",plans="Planning and review";
        yield return new ReportLink(position,"Net worth over time","Compare assets and liabilities across months.",DesktopChrome.Chart,()=>OpenWorthHistory());
        yield return new ReportLink(position,"What changed?","See how each balance affected your net worth.","\uE8FD",()=>OpenMovements());
        yield return new ReportLink(position,"Account balances","See each balance and its source on a date.","\uE8C7",OpenBalanceReport);
        yield return new ReportLink(position,"Assets and liabilities","Review property values, loans and equity.","\uE80F",()=>tabs.SelectedIndex=6);
        yield return new ReportLink(position,PaydownTitle,"Compare card payments, payoff dates and interest saved.","\uE8C7",OpenCardPaydown);
        yield return new ReportLink(position,"Mortgage and equity","Explore repayments, interest and payoff dates.","\uE825",()=>OpenMortgage());
        yield return new ReportLink(money,"Financial statement","Compare monthly income, expenses and budget.","\uE9F9",()=>OpenStatement());
        yield return new ReportLink(money,"Spending by category","Compare spending with your budget.","\uEB05",OpenSpendingReport);
        yield return new ReportLink(money,"Spending by payee","See who you paid and which purchases are included.","\uE77B",()=>OpenActivity("Payee","Expenses"));
        yield return new ReportLink(money,"Income and spending","Break down income, expenses and net income.","\uE8AB",()=>OpenActivity("Category","All"));
        yield return new ReportLink(money,"Monthly income and expenses","Compare the months of your budget year.",DesktopChrome.Calendar,()=>OpenActivity("Month","All"));
        yield return new ReportLink(money,"Compare periods","Compare this budget period with the previous one.","\uE8FD",()=>OpenActivity("Category","All",true));
        yield return new ReportLink(plans,"Monthly review","Check statements, transactions and targets, then save a snapshot.","\uE9D5",()=>OpenMonthReview());
        yield return new ReportLink(plans,"Forecast vs Actual","Compare a saved forecast with posted transactions.","\uE9D9",OpenForecastReport);
        yield return new ReportLink(plans,"Annual budget","See your budget across twelve months.","\uE80A",OpenAnnual);
        yield return new ReportLink(plans,"Year review","Review the year and plan the next one.",DesktopChrome.History,OpenYearReview);
    }
    void OpenReportSection(int index){
        bool active=tabs.SelectedIndex==3;
        if(active&&reportSections.SelectedIndex==index)RefreshReport();
        else{
            reportSections.SelectedIndex=index;
            if(!active)tabs.SelectedIndex=3;
        }
    }
    void OpenReportCentre(){
        OpenReportSection(CentreIndex);
        var search=Controls<TextBox>(reportLibrary).FirstOrDefault(t=>t.Name=="FindReport");
        if(search!=null)search.Focus();
    }
    void OpenBalanceReport(){OpenReportSection(1);}
    string FavouritePath(string type){
        var file=SelectionPath();
        return Path.Combine(Path.GetDirectoryName(file),type+"-"+Path.GetFileName(file));
    }
    static Dictionary<string,T> ReadFavourites<T>(string path){
        if(!File.Exists(path))return new Dictionary<string,T>();
        var values=new JavaScriptSerializer().Deserialize<Dictionary<string,T>>(File.ReadAllText(path));
        if(values==null||values.Any(pair=>Object.ReferenceEquals(pair.Value,null)))throw new InvalidOperationException("The favourites file could not be read.");
        return values;
    }
    // A broken local preference must not block opening other reports, or be overwritten.
    IEnumerable<ReportLink> SavedReports(){
        var links=new List<ReportLink>();
        foreach(string kind in new[]{"worth","reports"}){
            bool worth=kind=="worth";
            string label=worth?"Net worth":"Income and spending";
            try{
                var path=FavouritePath(kind);
                if(worth){
                    foreach(var saved in ReadFavourites<WorthSettings>(path)){
                        var value=saved.Value;
                        links.Add(new ReportLink("Favourites",saved.Key,label+"   ·   "+value.From+" – "+value.Through,"\uE735",
                            ()=>{OpenReportSection(4);ApplyWorth(value.Copy());}));
                    }
                }else{
                    foreach(var saved in ReadFavourites<ActivityFilter>(path)){
                        var value=saved.Value;
                        links.Add(new ReportLink("Favourites",saved.Key,label+"   ·   "+value.From+" – "+value.Through,"\uE735",
                            ()=>{OpenReportSection(3);ApplySavedActivity(value);}));
                    }
                }
            }catch(Exception ex){
                if(!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException))throw;
                links.Add(new ReportLink("Favourites",label+" favourites unavailable","Check the local preferences file.",DesktopChrome.Info,null));
            }
        }
        return links.OrderBy(l=>l.Title);
    }
    void AddReportItem(ItemsControl list,ReportLink link,bool saved){
        var item=new MenuItem{Header=link.Title.Replace("_","__")+(saved?"     ·     "+link.Description.Split('·')[0].Trim():""),IsEnabled=link.Open!=null};
        item.Click+=(s,e)=>Safe(link.Open);list.Items.Add(item);
    }
    void InstallReportLibrary(MenuItem menu){
        AddMenu(menu,"Report _centre",OpenReportCentre,"Ctrl+R");
        favouritesMenu=new MenuItem{Header="_Favourites"};
        menu.Items.Add(favouritesMenu);
        AddMenu(menu,"Financial statement",()=>OpenStatement());
        AddMenu(menu,"Monthly review",()=>OpenMonthReview());
        AddMenu(menu,PaydownTitle,OpenCardPaydown);
        AddMenu(menu,"Mortgage and equity",()=>OpenMortgage());
        AddMenu(menu,"What changed?",()=>OpenMovements());
        menu.SubmenuOpened+=(s,e)=>{if(e.OriginalSource==menu)RefreshFavouritesMenu();};
        menu.Items.Add(new Separator());
    }
    void RefreshFavouritesMenu(){
        favouritesMenu.Items.Clear();
        foreach(var link in SavedReports())AddReportItem(favouritesMenu,link,true);
        if(favouritesMenu.Items.Count==0)favouritesMenu.Items.Add(new MenuItem{Header="Save a favourite from a report",IsEnabled=false});
    }
    UIElement ReportWorkspace(){
        var root=new DockPanel();
        var browse=DesktopChrome.Tool(Btn("All reports",OpenReportCentre),"\uE80A");
        browse.Background=Appearance.Get("Stripe");browse.Foreground=Appearance.Get("Accent");browse.FontWeight=FontWeights.SemiBold;
        DockAt(reportHeading,browse,Dock.Right);
        DockAt(reportHeading,worthActions,Dock.Right);
        DockAt(reportHeading,activityActions,Dock.Right);
        var caption=new StackPanel{Orientation=Orientation.Horizontal};
        caption.Children.Add(reportTitle);
        var down=DesktopChrome.Symbol("\uE70D",12);down.Margin=new Thickness(10,3,0,0);caption.Children.Add(down);
        Button picker=null;
        picker=Btn("",()=>{
            var menu=new ContextMenu{PlacementTarget=picker,Placement=PlacementMode.Bottom};
            foreach(var group in StandardReports().GroupBy(l=>l.Section)){
                if(menu.Items.Count>0)menu.Items.Add(new Separator());
                foreach(var link in group)AddReportItem(menu,link,false);
            }
            menu.IsOpen=true;
        });
        picker.Content=caption;picker.Background=Brushes.Transparent;picker.BorderThickness=new Thickness(0);
        picker.HorizontalAlignment=HorizontalAlignment.Left;picker.Padding=new Thickness(6,2,7,3);
        picker.ToolTip="Switch report";AutomationProperties.SetName(picker,"Switch report");
        reportHeading.Children.Add(picker);
        DockAt(root,reportHeading,Dock.Top);
        reportSections.Items.Add(new TabItem{Header="Report centre",Content=new ScrollViewer{
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=reportLibrary}});
        reportSections.Items.Add(new TabItem{Header="Report",Content=analysisHost});
        reportSections.SelectedIndex=CentreIndex;
        root.Children.Add(reportSections);
        return root;
    }
    void UpdateReportTitle(){
        reportHeading.Visibility=reportSections.SelectedIndex==CentreIndex?Visibility.Collapsed:Visibility.Visible;
        worthActions.Visibility=reportSections.SelectedIndex==4?Visibility.Visible:Visibility.Collapsed;
        activityActions.Visibility=reportSections.SelectedIndex==3?Visibility.Visible:Visibility.Collapsed;
        var current=reportSections.SelectedItem as TabItem;
        if(current==null)return;
        reportTitle.Text=(string)current.Header;
        if(reportSections.SelectedIndex==3&&activity!=null){
            if(activity.Compare!="None")reportTitle.Text="Compare periods";
            else if(activity.Rows=="Payee"&&activity.Flow=="Expenses")reportTitle.Text="Spending by payee";
            else if(activity.Rows=="Month"&&activity.Flow=="All")reportTitle.Text="Monthly income and expenses";
        }
    }
    void BuildReportCentre(){
        reportLibrary.Children.Clear();
        var header=new DockPanel{Margin=new Thickness(0,0,0,14)};
        var search=new TextBox{Name="FindReport",ToolTip="Search titles and descriptions. Enter opens the first result. Escape clears."};
        DockAt(header,DesktopChrome.FindBox(search,"Find a report",220),Dock.Right);
        header.Children.Add(new TextBlock{Text="Reports",FontSize=22,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        reportLibrary.Children.Add(header);
        var results=new StackPanel();
        reportLibrary.Children.Add(results);
        // Read local favourites on entry only. Searching never opens or loads a report.
        var links=SavedReports().Concat(StandardReports()).ToArray();
        ReportLink first=null;
        int count=0;
        Action show=()=>{
            results.Children.Clear();
            var terms=search.Text.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
            var matches=links.Where(link=>{
                var text=link.Title+" "+link.Description+" "+link.Section;
                return terms.All(t=>text.IndexOf(t,StringComparison.CurrentCultureIgnoreCase)>=0);
            }).OrderByDescending(l=>l.Title.StartsWith(search.Text.Trim(),StringComparison.CurrentCultureIgnoreCase))
                .ThenByDescending(l=>terms.Count(t=>l.Title.IndexOf(t,StringComparison.CurrentCultureIgnoreCase)>=0)).ToArray();
            first=matches.FirstOrDefault(l=>l.Open!=null);
            if(matches.Length==0){results.Children.Add(CaptionText("No matching reports."));return;}
            if(terms.Length>0){
                // While searching, show the keyboard order exactly as Enter will use it.
                foreach(var match in matches)results.Children.Add(ReportButton(match,"Accent",match.Section=="Favourites"));
                return;
            }
            var saved=matches.Where(l=>l.Section=="Favourites").ToArray();
            if(saved.Length>0){
                results.Children.Add(DesktopChrome.Section("Favourites"));
                var favourites=new WrapPanel{Margin=new Thickness(0,6,0,12)};
                foreach(var fav in saved)favourites.Children.Add(ReportButton(fav,"Accent",true));
                results.Children.Add(favourites);
            }
            var groups=matches.Where(l=>l.Section!="Favourites").GroupBy(l=>l.Section).ToArray();
            if(groups.Length==0)return;
            var grid=new UniformGrid{Columns=Math.Min(groups.Length,Math.Max(1,count))};
            foreach(var group in groups){
                var tone=group.Key=="Income and spending"?"SliceBlue":group.Key=="Planning and review"?"SliceViolet":"SliceTeal";
                var panel=new StackPanel{Margin=new Thickness(0,0,12,12)};
                var heading=CaptionText(group.Key,tone,15,true);heading.Margin=new Thickness(7,4,0,8);
                panel.Children.Add(heading);
                foreach(var link in group)panel.Children.Add(ReportButton(link,tone,false));
                grid.Children.Add(panel);
            }
            results.Children.Add(grid);
        };
        count=reportLibrary.ActualWidth>=810?3:reportLibrary.ActualWidth>=540?2:1;
        results.SizeChanged+=(s,e)=>{
            int columns=e.NewSize.Width>=810?3:e.NewSize.Width>=540?2:1;
            if(count!=columns){count=columns;show();}
        };
        search.TextChanged+=(s,e)=>show();
        search.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape){search.Clear();e.Handled=true;}
            if(e.Key==Key.Enter&&first!=null){e.Handled=true;Safe(first.Open);}
        };
        show();
    }
    Button ReportButton(ReportLink link,string tone,bool favourite){
        var b=Btn("",link.Open);b.IsEnabled=link.Open!=null;
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        b.Margin=favourite?new Thickness(0,0,8,4):new Thickness(0,0,0,1);
        b.Padding=new Thickness(8,7,9,7);
        b.BorderThickness=new Thickness(0);
        b.Background=favourite?Appearance.Get("Stripe"):Brushes.Transparent;
        b.ToolTip=link.Description;AutomationProperties.SetName(b,link.Title);
        AutomationProperties.SetHelpText(b,link.Description);
        ToolTipService.SetShowOnDisabled(b,true);
        var body=new DockPanel();b.Content=body;
        var symbol=DesktopChrome.Symbol(link.Icon,16);
        symbol.Margin=new Thickness(0,0,10,0);symbol.Foreground=Appearance.Get(tone);
        DockAt(body,symbol,Dock.Left);
        body.Children.Add(CaptionText(link.Title,"Ink",14));
        return b;
    }
 }
}
