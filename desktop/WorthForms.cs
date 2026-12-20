using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;

namespace Moneywork {
 partial class MainWindow {
    void WorthCustomise(){EditWorthSettings(false);}
    void ChooseWorthAccounts(){EditWorthSettings(true);}
    void EditWorthSettings(bool accountsOnly){
        var a=(worthOptions??DefaultWorth()).Copy();
        var f=new EntryForm(accountsOnly?"Choose accounts":"Customise net worth",
            accountsOnly?"Include these accounts in both the chart and the table.":"Compare closing balances. The first change starts at the close of the day before From."){Width=532};
        var title=new TextBox{Name="WorthTitle",Text=a.Title,MaxLength=64};
        var from=new DateInput{Name="WorthFrom",Text=a.From};
        var end=new DateInput{Name="WorthThrough",Text=a.Through};
        var periods=Choice("WorthPeriod",WorthIntervals,a.Interval);
        var group=Choice("WorthGroup",WorthGroups,a.Group);
        var view=Choice("WorthDisplay",WorthViews,a.View);
        var grid=new CheckBox{Content="Show gridlines",IsChecked=a.Grid,VerticalContentAlignment=VerticalAlignment.Center};
        var ranges=new WrapPanel();
        var today=demo?BudgetDate(asOf.Text):AkahuReader.Today;
        Action<DateTime,string> range=(startDate,interval)=>{from.Text=Iso(startDate);end.Text=Iso(today);periods.SelectedItem=interval;};
        ranges.Children.Add(Btn("Last 12 months",()=>range(new DateTime(today.Year,today.Month,1).AddMonths(-11),"Monthly")));
        ranges.Children.Add(Btn("Year to date",()=>range(new DateTime(today.Year,1,1),"Monthly")));
        ranges.Children.Add(Btn("Last 5 years",()=>range(new DateTime(today.Year,today.Month,1).AddMonths(-59),"Quarterly")));
        if(!accountsOnly){
            f.Field("_Title",title);f.Detail(ranges);
            f.Field("_From",from);f.Field("_Through",end);f.Field("_Interval",periods);
            f.Field("_Display",view);f.Field("_Breakdown",group);f.Field("",grid);
        }
        var checks=new Dictionary<Account,CheckBox>();
        var items=new StackPanel();
        foreach(var acct in accounts.OrderBy(x=>x.Name)){
            var box=new CheckBox{Content=acct.Name+"   ·   "+acct.Type,Margin=new Thickness(5,3,5,3),IsChecked=a.Accounts==null||a.Accounts.Contains(acct.Id)};
            checks.Add(acct,box);items.Children.Add(box);
        }
        var choose=new WrapPanel();f.Detail(choose);
        Action<Func<Account,bool>> mark=test=>{foreach(var pair in checks)pair.Value.IsChecked=test(pair.Key);};
        Func<Account,bool> debt=acct=>new[]{"Mortgage","Loan","Revolving credit","Credit card"}.Contains(acct.Type);
        choose.Children.Add(Label("Accounts"));
        choose.Children.Add(Btn("Select all",()=>mark(x=>true)));
        choose.Children.Add(Btn("Clear all",()=>mark(x=>false)));
        choose.Children.Add(Btn("Asset types",()=>mark(x=>!debt(x))));
        choose.Children.Add(Btn("Debt types",()=>mark(debt)));
        f.Detail(new ScrollViewer{Content=items,MaxHeight=accountsOnly?292:112,MinHeight=45,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Appearance.Get("Chrome")});
        f.Detail(new TextBlock{Text="Only transfers between included accounts are adjusted for days in transit. Scheduled payments are excluded.",TextWrapping=TextWrapping.Wrap,Foreground=Appearance.Get("Muted")});
        f.Finish("Apply",()=>{
            a.Title=title.Text.Trim();
            if(a.Title.Length==0)a.Title="Net worth over time";
            a.From=InputDate(from);a.Through=InputDate(end);
            a.Interval=(string)periods.SelectedItem;a.View=(string)view.SelectedItem;
            a.Group=(string)group.SelectedItem;a.Grid=grid.IsChecked==true;
            var ids=checks.Where(pair=>pair.Value.IsChecked==true).Select(pair=>pair.Key.Id).ToArray();
            if(ids.Length==0)throw new Exception("Select at least one account.");
            a.Accounts=ids.Length==accounts.Count?null:ids;
            bool changedGroup=a.Group!=worthOptions.Group;
            ApplyWorth(a);if(changedGroup)ShowPeriodDetails(true);return null;
        });
        Present(f);
    }
    void WorthFavourites(){
        if(worthOptions==null)RefreshWorthHistory();
        var path=FavouritePath("worth");
        var saved=ReadFavourites<WorthSettings>(path);
        var f=new EntryForm("Favourite net worth reports","Save dates, accounts and display settings locally. Opening a report recalculates its balances.");
        var list=new ListBox{Name="WorthSaved",Height=135,ItemsSource=saved.Keys.OrderBy(k=>k).ToList()};
        var name=new TextBox{Name="WorthName",MaxLength=80};f.Detail(list);f.Field("New _name",name);
        Action persist=()=>{WritePreference(path,saved);if(App.Smoke)testSelections.Add(path);};
        var bar=new WrapPanel();f.Detail(bar);
        var open=Btn("Open selected",()=>{if(list.SelectedItem!=null){ApplyWorth(saved[(string)list.SelectedItem].Copy());f.Close();}});
        var remove=Btn("Remove favourite",()=>{if(list.SelectedItem!=null){saved.Remove((string)list.SelectedItem);persist();list.ItemsSource=saved.Keys.OrderBy(k=>k).ToList();}});
        bar.Children.Add(open);bar.Children.Add(remove);open.IsEnabled=remove.IsEnabled=false;
        list.SelectionChanged+=(s,e)=>open.IsEnabled=remove.IsEnabled=list.SelectedItem!=null;
        f.Finish("Save current",()=>{
            var key=name.Text.Trim();if(key==""||saved.ContainsKey(key))throw new Exception("Enter a new report name.");
            saved.Add(key,worthOptions.Copy());persist();return null;
        });
        Present(f);
    }
    FlowDocument WorthPages(){
        var doc=new FlowDocument{FontFamily=new FontFamily("Segoe UI"),FontSize=12,Foreground=Brushes.Black,
            Background=Brushes.White,PagePadding=new Thickness(36),ColumnWidth=Double.PositiveInfinity};
        doc.Blocks.Add(new Paragraph(new Run(worthOptions.Title)){FontSize=20,FontWeight=FontWeights.SemiBold});
        doc.Blocks.Add(new Paragraph(new Run(worthOptions.From+" to "+worthOptions.Through+"    ·    "+worthOptions.Interval+
            "    ·    "+Core.Unit+"    ·    "+(worthOptions.Accounts==null?"All accounts":String.Join(", ",accounts.Where(x=>worthOptions.Accounts.Contains(x.Id)).Select(x=>x.Name))))));
        Action<string[][]> section=rows=>{
            var table=new Table{CellSpacing=0};doc.Blocks.Add(table);
            for(int i=0;i<rows[0].Length;i++)table.Columns.Add(new TableColumn{Width=new GridLength(i==0||i==rows[0].Length-1?1.5:1,GridUnitType.Star)});
            var body=new TableRowGroup();table.RowGroups.Add(body);
            foreach(var fields in rows){
                var row=new TableRow();body.Rows.Add(row);
                if(fields==rows[0]){row.FontWeight=FontWeights.Bold;row.Background=Brushes.WhiteSmoke;}
                for(int i=0;i<fields.Length;i++)row.Cells.Add(new TableCell(new Paragraph(new Run(fields[i])){Margin=new Thickness(0)}){
                    Padding=new Thickness(4),TextAlignment=i==0||i==fields.Length-1?TextAlignment.Left:TextAlignment.Right});
            }
        };
        section(new[]{new[]{"Through","Assets","Debts","Net worth","Change","Evidence"}}.Concat(worthPoints.Select(p=>new[]{
            p.Date,WorthMoney(p.Assets),WorthMoney(p.Debts),WorthMoney(p.Net),WorthMoney(p.Change),p.Status})).ToArray());
        doc.Blocks.Add(new Paragraph(new Run(worthCaption.Text)){FontSize=16,KeepWithNext=true});
        section(new[]{new[]{worthOptions.Group,"Before","Close","Change","Value basis"}}.Concat(WorthBreakdown(worthSelected,worthOptions.Group).Select(r=>new[]{
            r.Name,WorthMoney(r.Before),WorthMoney(r.Close),WorthMoney(r.Change),r.Basis})).ToArray());
        doc.Blocks.Add(new Paragraph(new Run(worthNotice.Text)));
        return doc;
    }
    void PrintWorth(){
        if(worthSelected==null)return;
        var dialog=new PrintDialog();
        if(dialog.ShowDialog()!=true)return;
        var pages=((IDocumentPaginatorSource)WorthPages()).DocumentPaginator;
        pages.PageSize=new Size(dialog.PrintableAreaWidth,dialog.PrintableAreaHeight);
        dialog.PrintDocument(pages,worthOptions.Title);
    }
    string WorthCsv(){
        var output=new StringBuilder();
        output.AppendLine("From,Through,Row,Name,Type,Before "+Core.Unit+",Close "+Core.Unit+",Change "+Core.Unit+",Assets "+Core.Unit+",Debts "+Core.Unit+",Evidence");
        Func<decimal?,string> number=n=>n.HasValue?n.Value.ToString("0.00",CultureInfo.InvariantCulture):"";
        foreach(var p in worthPoints){
            var dates=Iso(BudgetDate(p.Prior.Date).AddDays(1))+","+p.Date+",";
            output.AppendLine(dates+String.Join(",","Total","Net worth","",number(p.Prior.Net),number(p.Net),number(p.Change),number(p.Assets),number(p.Debts),CsvLabel(p.Status)));
            foreach(var r in WorthBreakdown(p,worthOptions.Group))
                output.AppendLine(dates+String.Join(",",worthOptions.Group,CsvLabel(r.Name),CsvLabel(r.Kind),number(r.Before),number(r.Close),number(r.Change),"","",CsvLabel(r.Basis)));
        }
        return output.ToString();
    }
    void ExportWorth(){
        if(worthSelected==null)return;
        var f=new SaveFileDialog{Title="Export all net worth periods and breakdowns",Filter="CSV files|*.csv",FileName="Net-worth-"+worthOptions.From+"-"+worthOptions.Through+".csv"};
        if(f.ShowDialog(this)==true)File.WriteAllText(f.FileName,WorthCsv(),new UTF8Encoding(true));
    }
 }
}
