using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    readonly ComboBox comparisonAccount=new ComboBox{Name="ComparisonAccount",DisplayMemberPath="Name",MinHeight=25};
    readonly ComboBox savedChoices=new ComboBox{Name="SavedForecast",DisplayMemberPath="Caption",MinHeight=25};
    readonly ComparisonPlot comparisonPlot=new ComparisonPlot();
    readonly TextBlock comparisonHeadline=DesktopType.Text("MWTitle");
    readonly TextBlock comparisonLows=new TextBlock{Margin=new Thickness(0,2,0,0)};
    readonly TextBlock comparisonCoverage=new TextBlock{Foreground=Appearance.Get("Muted")};
    readonly TextBlock comparisonEmpty=new TextBlock{TextWrapping=TextWrapping.Wrap,MaxWidth=480,Margin=new Thickness(24),FontSize=DesktopType.Pane,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock dateRangeLabel=new TextBlock{FontWeight=FontWeights.SemiBold};
    readonly TextBlock sourceLabel=new TextBlock{FontWeight=FontWeights.SemiBold};
    readonly TextBlock breakdownLabel=new TextBlock{Foreground=Appearance.Get("Muted"),TextWrapping=TextWrapping.Wrap};
    readonly TextBlock noSources=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(14,24,12,0),TextWrapping=TextWrapping.Wrap,Foreground=Appearance.Get("Muted"),IsHitTestVisible=false};
    DockPanel comparisonBody;
    DataGrid comparisonTable,sourceTable;
    Button saveForecast,openSource,resetWindow;
    readonly CheckBox explainGap=new CheckBox{Content="Explain _gap",Margin=new Thickness(5,5,6,0),
        VerticalAlignment=VerticalAlignment.Top,ToolTip="Show the items still affecting this date, including movements from earlier days."};
    ComparisonReport comparison;
    bool syncingComparison;
    string earliestCutoff;
    long comparisonAccountId,comparisonSnapshotId;

    static void DockAt(DockPanel parent,UIElement child,Dock edge){
        DockPanel.SetDock(child,edge);parent.Children.Add(child);
    }
    static Label ForSelector(string text,Control control){
        return new Label{Content=text,Target=control,VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(2,1,6,1)};
    }
    DataGrid ComparisonGrid(string name,string help){
        var grid=GridBase();ApplyLedgerSurface(grid);grid.Name=name;grid.AutoGenerateColumns=false;
        grid.HeadersVisibility=DataGridHeadersVisibility.Column;grid.EnableColumnVirtualization=false;
        grid.CanUserSortColumns=false;grid.CanUserReorderColumns=false;
        AutomationProperties.SetName(grid,help);
        return grid;
    }
    void ComparisonColumn(DataGrid grid,string header,string property,double width){
        AddColumn(grid,header,property,new DataGridLength(width,DataGridLengthUnitType.Star),true);
        var column=(DataGridTextColumn)grid.Columns.Last();
        ((System.Windows.Data.Binding)column.Binding).TargetNullValue="—";
        column.MinWidth=86;
    }
    UIElement ForecastReportSection(){
        var root=new DockPanel{Margin=new Thickness(10,6,10,7)};
        var selectors=new DockPanel{Margin=new Thickness(0,0,0,6)};
        saveForecast=DesktopChrome.Tool(Btn("_Save forecast...",NewForecast),"\uE74E","Keep the schedule and opening balance for comparison with later postings.");
        saveForecast.Margin=new Thickness(10,0,0,0);
        DockAt(selectors,saveForecast,Dock.Right);
        DockAt(selectors,ForSelector("_Account",comparisonAccount),Dock.Left);
        comparisonAccount.Width=195;comparisonAccount.Margin=new Thickness(0,0,15,0);
        DockAt(selectors,comparisonAccount,Dock.Left);
        DockAt(selectors,ForSelector("_Forecast",savedChoices),Dock.Left);
        selectors.Children.Add(savedChoices);DockAt(root,selectors,Dock.Top);
        var content=new Grid();root.Children.Add(content);
        content.Children.Add(comparisonEmpty);
        comparisonBody=new DockPanel{Visibility=Visibility.Collapsed};content.Children.Add(comparisonBody);
        var heading=new DockPanel{Margin=new Thickness(2,4,0,9)};
        var zoom=DesktopChrome.Tool(Btn("_Dates...",ZoomForecast),DesktopChrome.Calendar);
        resetWindow=DesktopChrome.Tool(Btn("_Reset",ResetForecastZoom),DesktopChrome.Reset);
        var details=DesktopChrome.Tool(Btn("D_etails...",ForecastDetails),DesktopChrome.Info);
        foreach(var b in new[]{details,resetWindow,zoom}){
            b.VerticalAlignment=VerticalAlignment.Center;DockAt(heading,b,Dock.Right);
        }
        var titles=new StackPanel();titles.Children.Add(comparisonHeadline);titles.Children.Add(comparisonLows);
        heading.Children.Add(titles);DockAt(comparisonBody,heading,Dock.Top);
        var foot=new DockPanel{Margin=new Thickness(1,6,1,0)};
        comparisonCoverage.TextWrapping=TextWrapping.Wrap;
        foot.Children.Add(comparisonCoverage);DockAt(comparisonBody,foot,Dock.Bottom);

        var panes=new Grid();comparisonBody.Children.Add(panes);
        panes.RowDefinitions.Add(new RowDefinition{Height=new GridLength(51,GridUnitType.Star),MinHeight=155});
        panes.RowDefinitions.Add(new RowDefinition{Height=new GridLength(7)});
        panes.RowDefinitions.Add(new RowDefinition{Height=new GridLength(49,GridUnitType.Star),MinHeight=158});
        var frame=new Border{BorderBrush=Appearance.Get("Line"),BorderThickness=new Thickness(1),Child=comparisonPlot};
        panes.Children.Add(frame);
        var divider=new GridSplitter{Height=3,HorizontalAlignment=HorizontalAlignment.Stretch,ResizeDirection=GridResizeDirection.Rows,ResizeBehavior=GridResizeBehavior.PreviousAndNext};
        Grid.SetRow(divider,1);panes.Children.Add(divider);
        var grids=new Grid();Grid.SetRow(grids,2);panes.Children.Add(grids);
        grids.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(44,GridUnitType.Star),MinWidth=367});
        grids.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(9)});
        grids.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(56,GridUnitType.Star),MinWidth=418});
        var split=new GridSplitter{Width=3,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Stretch,
            ResizeDirection=GridResizeDirection.Columns,ResizeBehavior=GridResizeBehavior.PreviousAndNext};
        Grid.SetColumn(split,1);grids.Children.Add(split);
        var dates=new DockPanel();grids.Children.Add(dates);
        var caption=new StackPanel{MinHeight=48,Margin=new Thickness(1,2,0,0)};
        caption.Children.Add(dateRangeLabel);
        DesktopChrome.Help(dateRangeLabel,"Difference is posted less saved. Use the arrow keys to change days and Enter to view sources.");
        DockAt(dates,caption,Dock.Top);
        comparisonTable=ComparisonGrid("ComparisonDays","Daily balances in "+Core.Unit+". Enter moves to the day's sources.");
        VirtualizingPanel.SetScrollUnit(comparisonTable,ScrollUnit.Item);
        AddColumn(comparisonTable,"Date","Caption",98,false);
        ComparisonColumn(comparisonTable,"Saved","Saved",1);
        ComparisonColumn(comparisonTable,"Posted","Posted",1);
        ComparisonColumn(comparisonTable,"Difference","Gap",1.08);
        DesktopChrome.Help(comparisonTable,"Difference is posted less saved. Use the arrow keys to change days and Enter to view sources.");
        dates.Children.Add(comparisonTable);
        var sources=new DockPanel();Grid.SetColumn(sources,2);grids.Children.Add(sources);
        var labelRow=new DockPanel{MinHeight=48,Margin=new Thickness(1,2,0,0)};
        openSource=DesktopChrome.Tool(Btn("Open in _register",OpenForecastPosting),DesktopChrome.Open);openSource.VerticalAlignment=VerticalAlignment.Top;
        openSource.Margin=new Thickness(5,0,0,0);DockAt(labelRow,openSource,Dock.Right);
        DockAt(labelRow,explainGap,Dock.Right);
        explainGap.Checked+=(s,e)=>ShowDaySources();explainGap.Unchecked+=(s,e)=>ShowDaySources();
        var labels=new StackPanel();labels.Children.Add(sourceLabel);breakdownLabel.Margin=new Thickness(0,2,0,0);labels.Children.Add(breakdownLabel);
        labelRow.Children.Add(labels);DockAt(sources,labelRow,Dock.Top);
        var sourceContent=new Grid();sources.Children.Add(sourceContent);
        sourceTable=ComparisonGrid("ComparisonSources","Selected date. Due and posted dates, amount and change in the gap. Enter opens the posting or saved item.");
        AddColumn(sourceTable,"Item","Item",new DataGridLength(1,DataGridLengthUnitType.Star),false);
        sourceTable.Columns[0].MinWidth=88;
        AddColumn(sourceTable,"Due","Due",66,false);AddColumn(sourceTable,"Posted","Posted",66,false);
        AddColumn(sourceTable,"Amount","Amount",95,true);AddColumn(sourceTable,"Gap change","Effect",97,true);
        var style=new Style(typeof(DataGridRow));
        style.Setters.Add(new Setter(ToolTipProperty,new System.Windows.Data.Binding("Description")));sourceTable.RowStyle=style;
        sourceContent.Children.Add(sourceTable);sourceContent.Children.Add(noSources);
        comparisonAccount.SelectionChanged+=(s,e)=>{if(!syncingComparison)Safe(()=>LoadForecastHistory(0));};
        savedChoices.SelectionChanged+=(s,e)=>{if(!syncingComparison)Safe(()=>ShowForecast(null,null));};
        comparisonPlot.DayChosen+=index=>SelectComparisonDay(index);
        comparisonPlot.Inspect+=FocusComparisonSources;
        comparisonTable.SelectionChanged+=(s,e)=>{if(!syncingComparison)ShowDaySources();};
        comparisonTable.SizeChanged+=(s,e)=>{
            comparisonTable.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(KeepComparisonVisible));
        };
        sourceTable.SelectionChanged+=(s,e)=>openSource.IsEnabled=ChosenSource!=null&&ChosenSource.EntryId!=0;
        OpenRowOnActivate(comparisonTable,FocusComparisonSources);
        OpenRowOnActivate(sourceTable,()=>{if(ChosenSource!=null&&ChosenSource.EntryId!=0)OpenForecastPosting();else ForecastSourceDetails();});
        sourceTable.ContextMenu=new ContextMenu();
        ContextItem(sourceTable.ContextMenu,"View source details...",ForecastSourceDetails);
        ContextItem(sourceTable.ContextMenu,"Open in register",OpenForecastPosting);
        sourceTable.ContextMenu.Opened+=(s,e)=>{
            ((MenuItem)sourceTable.ContextMenu.Items[0]).IsEnabled=ChosenSource!=null;
            ((MenuItem)sourceTable.ContextMenu.Items[1]).IsEnabled=openSource.IsEnabled;
        };
        SelectContextRow(sourceTable);
        return root;
    }
    ComparisonSource ChosenSource {get{return sourceTable.SelectedItem as ComparisonSource;}}
    ComparisonDay ChosenDay {get{return comparisonTable.SelectedItem as ComparisonDay;}}
    void OpenForecastReport(){
        if(tabs.SelectedIndex!=3){reportSections.SelectedIndex=2;tabs.SelectedIndex=3;}
        else if(reportSections.SelectedIndex!=2)reportSections.SelectedIndex=2;
        else RefreshReport();
        if(comparison!=null)comparisonPlot.Focus();else comparisonAccount.Focus();
    }
    void RefreshForecastReport(){
        var eligible=accounts.Where(a=>a.Type!="Property"&&a.Type!="Investment").ToList();
        syncingComparison=true;
        try{
            comparisonAccount.ItemsSource=eligible;
            comparisonAccount.SelectedItem=eligible.FirstOrDefault(a=>a.Id==comparisonAccountId)
                ??eligible.FirstOrDefault(a=>a==Selected)??eligible.FirstOrDefault();
        }finally{syncingComparison=false;}
        LoadForecastHistory(comparisonSnapshotId);
    }
    void LoadForecastHistory(long wanted){
        var a=comparisonAccount.SelectedItem as Account;
        bool keep=a!=null&&a.Id==comparisonAccountId&&wanted!=0&&wanted==comparisonSnapshotId;
        comparisonAccountId=a==null?0:a.Id;
        savedChoices.IsEnabled=false;
        if(!keep)ClearComparison();
        saveForecast.IsEnabled=a!=null;
        syncingComparison=true;
        try{
            savedChoices.ItemsSource=null;
            if(a==null){comparisonEmpty.Text="Open a cash or debt account to compare its daily balances.";return;}
            var history=AccountAction(a.Id,"forecast_snapshots");
            earliestCutoff=(string)history["earliest_as_of"];
            var items=Core.Arr(history["snapshots"])
                .Select(Core.Dict).Select(row=>new SavedForecast(row)).ToList();
            savedChoices.ItemsSource=items;
            savedChoices.SelectedItem=items.FirstOrDefault(x=>x.Id==wanted)??items.FirstOrDefault();
            savedChoices.IsEnabled=items.Count!=0;
        }catch{ClearComparison();saveForecast.IsEnabled=false;throw;}finally{syncingComparison=false;}
        if(savedChoices.SelectedItem==null){
            ClearComparison();
            comparisonEmpty.Text="No saved forecasts for "+a.Name+".\nSave a forecast to compare it with future postings.";
            return;
        }
        ShowForecast(keep&&comparison!=null?comparison.WindowFrom:null,keep&&comparison!=null?comparison.WindowThrough:null);
    }
    void ClearComparison(){
        comparison=null;comparisonSnapshotId=0;comparisonEmpty.Text="Select a saved forecast.";savedChoices.ToolTip=null;
        comparisonEmpty.Visibility=Visibility.Visible;comparisonBody.Visibility=Visibility.Collapsed;
        comparisonTable.ItemsSource=null;sourceTable.ItemsSource=null;
        comparisonPlot.SetDays(new ComparisonDay[0]);openSource.IsEnabled=false;explainGap.IsChecked=false;
    }
    ComparisonReport ReadForecast(string from,string through){
        var item=(SavedForecast)savedChoices.SelectedItem;
        var data=AccountAction(comparisonAccountId,"forecast_vs_actual","snapshot_id",item.Id,"from",from,"through",through);
        return new ComparisonReport(Core.Dict(data["report"]));
    }
    void ShowForecast(string from,string through){
        try{DisplayForecast(ReadForecast(from,through));}
        catch{ClearComparison();throw;}
    }
    void DisplayForecast(ComparisonReport report){
        var item=(SavedForecast)savedChoices.SelectedItem;
        string keep=item.Id==comparisonSnapshotId&&ChosenDay!=null?ChosenDay.Date:null;
        comparison=report;comparisonSnapshotId=item.Id;
        savedChoices.ToolTip=report.Provenance;
        comparisonHeadline.Text=report.Headline;comparisonLows.Text=report.Lows;
        comparisonCoverage.Text=report.Coverage;
        dateRangeLabel.Text="Daily balances   ·   "+ComparisonDay.Full(report.WindowFrom)+
            (report.WindowFrom==report.WindowThrough?"":" – "+ComparisonDay.Full(report.WindowThrough));
        comparisonEmpty.Visibility=Visibility.Collapsed;comparisonBody.Visibility=Visibility.Visible;
        resetWindow.IsEnabled=report.From!=report.WindowFrom||report.Through!=report.WindowThrough;
        comparisonPlot.SetDays(report.Days);
        syncingComparison=true;
        try{comparisonTable.ItemsSource=report.Days;}
        finally{syncingComparison=false;}
        var chosen=report.Days.FirstOrDefault(d=>d.Date==keep)??report.Days.FirstOrDefault(d=>d.Date==report.LowDate)??report.Days[0];
        SelectComparisonDay(report.Days.IndexOf(chosen));
    }
    void SelectComparisonDay(int index){
        comparisonTable.SelectedIndex=index;
        KeepComparisonVisible();
    }
    void KeepComparisonVisible(){
        // ScrollIntoView alone can leave one pixel of a row after a resize.
        // WPF reports the virtualized grid's viewport in whole items.
        int index=comparisonTable.SelectedIndex;
        if(index<0)return;
        var view=VisualControls<ScrollViewer>(comparisonTable).FirstOrDefault();
        if(view==null||view.ViewportHeight<1){comparisonTable.ScrollIntoView(ChosenDay);return;}
        int count=(int)Math.Floor(view.ViewportHeight);
        int top=(int)view.VerticalOffset;
        if(index<top||index>=top+count)view.ScrollToVerticalOffset(Math.Max(0,index-count/2));
    }
    void ShowDaySources(){
        var day=ChosenDay;if(day==null)return;
        comparisonPlot.Select(comparisonTable.SelectedIndex);
        var keep=ChosenSource;
        explainGap.IsEnabled=day.PostedCents.HasValue;
        bool explaining=explainGap.IsEnabled&&explainGap.IsChecked==true;
        var rows=explaining?comparison.Drivers.Where(driver=>driver.ActiveOn(day.Date)).ToList():day.Sources;
        sourceTable.Columns[4].Header=explaining?"Gap share":"Gap change";
        sourceTable.ItemsSource=rows;
        sourceTable.SelectedItem=rows.FirstOrDefault(x=>keep!=null&&x.EntryId==keep.EntryId&&x.OccurrenceId==keep.OccurrenceId)
            ??rows.FirstOrDefault(x=>x.EntryId!=0&&x.Effect!=0)??rows.FirstOrDefault();
        openSource.IsEnabled=ChosenSource!=null&&ChosenSource.EntryId!=0;
        if(ChosenSource!=null)sourceTable.ScrollIntoView(ChosenSource);
        sourceLabel.Text=day.Caption+"   ·   "+(day.Coverage=="statement_period"?"Covered by statement":day.Coverage=="posted_only"?"Posted only":"No actuals");
        breakdownLabel.Text=day.PostedCents.HasValue?day.Breakdown:"";
        DesktopChrome.Help(sourceLabel,day.Breakdown);
        breakdownLabel.ToolTip="Cumulative difference since the opening. Timing uses reviewed bill matches. Unlinked includes all other differences.";
        noSources.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
        noSources.Text=explaining?"No outstanding timing or unlinked items.":day.PostedCents.HasValue?"No cash movements.":"No events or postings.";
    }
    void FocusComparisonSources(){
        if(ChosenSource==null){comparisonTable.Focus();return;}
        sourceTable.Focus();sourceTable.CurrentCell=new DataGridCellInfo(ChosenSource,sourceTable.Columns[0]);
    }
    void OpenForecastPosting(){
        var source=ChosenSource;
        if(source!=null&&source.EntryId!=0)RevealPosting(comparisonAccountId,source.EntryId);
    }
    void ResetForecastZoom(){ShowForecast(null,null);comparisonPlot.Focus();}
 }
}
