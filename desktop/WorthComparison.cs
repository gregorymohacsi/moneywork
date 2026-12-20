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

namespace Moneywork {
 partial class MainWindow {
    DataGrid worthComparison;
    bool expandAssets=true,expandDebts=true;
    int highlightedWorth=-1;
    sealed class WorthRow {
        public string Title{get;set;}
        public string[] Cells{get;set;}
        public string Group{get;set;}
        public string Arrow{get;set;}
        public bool Summary{get{return Group!=null;}}
        public bool Expandable{get{return Arrow!=null;}}
        public WorthRow(string name,int count,string group=null){
            Title=name;Cells=Enumerable.Repeat("—",count).ToArray();Group=group;
        }
    }
    DataGrid WorthComparisonGrid(){
        var grid=worthComparison=WorthGrid("WorthComparison");
        AutomationProperties.SetName(grid,"Closing balances by period. Choose a column to inspect a period.");
        grid.CanUserReorderColumns=false;grid.CanUserSortColumns=false;
        grid.SelectionUnit=DataGridSelectionUnit.Cell;
        grid.RowHeight=DesktopType.Row;grid.BorderThickness=new Thickness(0);
        grid.ClearValue(DataGrid.AlternatingRowBackgroundProperty);
        grid.RowStyle=DesktopType.Role("MWWorthRow");
        grid.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
            var header=e.OriginalSource as DataGridColumnHeader;
            if(header!=null&&header.Column!=null){ChooseWorth(header.Column.DisplayIndex-1);return;}
            var button=e.OriginalSource as Button;
            if(button==null)return;
            var row=button.DataContext as WorthRow;
            if(row==null||!row.Expandable)return;
            if(row.Group=="Assets")expandAssets=!expandAssets;else expandDebts=!expandDebts;
            FillWorthRows();
        }));
        grid.CurrentCellChanged+=(s,e)=>{
            var col=grid.CurrentCell.Column;
            if(col!=null&&col.DisplayIndex>0&&col.DisplayIndex<=worthPoints.Count&&
               grid.IsKeyboardFocusWithin&&worthSelected!=worthPoints[col.DisplayIndex-1])ChooseWorth(col.DisplayIndex-1);
        };
        grid.SizeChanged+=(s,e)=>{
            if(e.WidthChanged)SizeWorthColumns();
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(ScrollWorthIntoView));
        };
        grid.Loaded+=(s,e)=>{SizeWorthColumns();ScrollWorthIntoView();};
        return grid;
    }
    void ClearWorthComparison(){
        highlightedWorth=-1;
        worthComparison.ItemsSource=null;worthComparison.FrozenColumnCount=0;
        worthComparison.Columns.Clear();
    }
    void BuildWorthComparison(){
        ClearWorthComparison();
        var grid=worthComparison;
        grid.Columns.Add(new DataGridTemplateColumn{Header="Account",Width=190,MinWidth=110,CellTemplate=(DataTemplate)FindResource("MWWorthLabel")});
        grid.FrozenColumnCount=1;
        string fmt=worthOptions.Interval=="Weekly"?"d MMM yy":worthOptions.Interval=="Yearly"?"yyyy":"MMM yyyy";
        for(int i=0;i<worthPoints.Count;i++){
            var point=worthPoints[i];var date=BudgetDate(point.Date);
            string caption=date.ToString(fmt);
            if(worthOptions.Interval=="Quarterly")caption="Q"+((date.Month-1)/3+1)+" "+date.Year;
            var label=new TextBlock{Text=caption,ToolTip=date.ToString("d MMM yyyy")+"   ·   "+point.Status};
            var col=new DataGridTextColumn{Header=label,Binding=new Binding("Cells["+i+"]"){Mode=BindingMode.OneWay},
                ElementStyle=DesktopType.Role("MWCellMoney"),HeaderStyle=DesktopType.Role("MWPeriodHeader"),
                Width=108,MinWidth=84};
            grid.Columns.Add(col);
        }
        SizeWorthColumns();
        FillWorthRows();
    }
    void SizeWorthColumns(){
        var cols=worthComparison.Columns;
        if(cols.Count<=1)return;
        double available=worthComparison.ActualWidth-cols[0].Width.Value-SystemParameters.VerticalScrollBarWidth-3;
        double width=Math.Max(Math.Ceiling(8*DesktopType.Body),Math.Floor(available/(cols.Count-1)));
        foreach(var col in cols.Skip(1))col.Width=new DataGridLength(width);
    }
    void FillWorthRows(){
        int count=worthPoints.Count;
        var rows=new List<WorthRow>();
        foreach(bool positive in new[]{true,false}){
            string group=positive?"Assets":"Liabilities";
            bool expanded=positive?expandAssets:expandDebts;
            var total=new WorthRow(group,count,group);
            var children=new Dictionary<long,WorthRow>();
            for(int i=0;i<count;i++){
                var p=worthPoints[i];
                total.Cells[i]=WorthMoney(positive?p.Assets:-p.Debts);
                foreach(var item in p.Items){
                    // Partition each close by signed contribution, exactly as the chart does.
                    // Missing values and accounts outside their lifetime stay blank.
                    if(!item.Value.HasValue)continue;
                    bool asset=item.Value>0||item.Value==0&&!new[]{"Mortgage","Loan","Credit card","Revolving credit"}.Contains(item.Type);
                    if(asset!=positive)continue;
                    WorthRow row;
                    if(!children.TryGetValue(item.Id,out row))children.Add(item.Id,row=new WorthRow(item.Name,count));
                    row.Cells[i]=WorthMoney(item.Value);
                }
            }
            if(children.Count>0)total.Arrow=expanded?"\uE70D":"\uE76C";
            rows.Add(total);
            if(expanded)rows.AddRange(children.Values.OrderBy(r=>r.Title));
        }
        if(worthPoints.Any(p=>p.Items.Any(i=>!i.Value.HasValue))){
            foreach(var missing in worthPoints.SelectMany(p=>p.Items).Where(i=>!i.Value.HasValue).GroupBy(i=>i.Id)){
                var row=new WorthRow(missing.First().Name+" (unvalued)",count);
                for(int i=0;i<count;i++)
                    if(worthPoints[i].Items.Any(a=>a.Id==missing.Key&&!a.Value.HasValue))row.Cells[i]="Missing";
                rows.Add(row);
            }
        }
        rows.Add(new WorthRow("Net worth",count,"Net"){Cells=worthPoints.Select(p=>WorthMoney(p.Net)).ToArray()});
        worthComparison.ItemsSource=rows;
    }
    void HighlightWorthPeriod(int index){
        var cols=worthComparison.Columns;
        if(index<0||index+1>=cols.Count)return;
        if(highlightedWorth>=0&&highlightedWorth!=index){
            var previous=cols[highlightedWorth+1];previous.HeaderStyle=DesktopType.Role("MWPeriodHeader");
            previous.ClearValue(DataGridColumn.CellStyleProperty);
        }
        var current=cols[index+1];
        current.HeaderStyle=DesktopType.Role("MWSelectedPeriod");
        current.CellStyle=DesktopType.Role("MWPeriodCell");
        highlightedWorth=index;
        ScrollWorthIntoView();
    }
    void ScrollWorthIntoView(){
        if(periodDetails||highlightedWorth<0||highlightedWorth+1>=worthComparison.Columns.Count||worthComparison.ActualWidth<=0)return;
        var grid=worthComparison;
        var scroll=VisualControls<ScrollViewer>(grid).FirstOrDefault();
        if(scroll==null)return;
        if(highlightedWorth==0){scroll.ScrollToLeftEnd();return;}
        if(highlightedWorth==grid.Columns.Count-2){scroll.ScrollToRightEnd();return;}
        double x=grid.Columns.Skip(1).Take(highlightedWorth).Sum(c=>c.Width.Value);
        double end=x+grid.Columns[highlightedWorth+1].Width.Value;
        double viewport=grid.ActualWidth-grid.Columns[0].Width.Value-SystemParameters.VerticalScrollBarWidth;
        if(x<scroll.HorizontalOffset)scroll.ScrollToHorizontalOffset(x);
        else if(end>scroll.HorizontalOffset+viewport)scroll.ScrollToHorizontalOffset(Math.Max(0,end-viewport));
    }
 }
}
