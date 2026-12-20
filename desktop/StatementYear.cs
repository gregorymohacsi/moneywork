using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.IO;
using System.IO.Packaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Xml;
using Microsoft.Win32;
namespace Moneywork {
 partial class MainWindow {
    sealed class StatementYear {
        public List<AnnualLine> Lines;
        public AnnualMonth[] Months;
        public DateTime Cut;
        public int Year;
        public string[] Modes={"Actual","Budget","Actual less budget"};
        public long? Number(AnnualLine row,int i,int mode){
            if(i==12){
                var amounts=Enumerable.Range(0,12).Where(j=>Months[j].Start<=Cut).Select(j=>Number(row,j,mode)).ToArray();
                return amounts.Any(amount=>amount.HasValue)?amounts.Sum():null;
            }
            var c=row.Cells[i];
            if(mode!=0&&row.IsSummary&&row.Category=="Surplus"&&
                Lines.Any(l=>l.IsSummary&&l.Category!="Surplus"&&l.Cells[i].Planned==null))return null;
            object n=mode==0?c.Actual:mode==1?c.Planned:c.Difference;
            return n==null?(long?)null:Core.Num(n);
        }
        public string Heading(int i){return i==12?"YTD":Months[i].Axis;}
    }
    StatementYear ReadStatement(int year,DateTime cut){
        LoadBudgetSelection();
        var plans=selection.Plans.Where(p=>!FixedBudget&&p.Key.StartsWith(year+"-")).Select(p=>new{month=p.Key+"-01",plan_id=p.Value}).ToArray();
        var sheet=Core.Dict(AccountAction(0,"budget_year","anchor_day",1,"year",year,"as_of",Iso(cut),"plans",plans)["sheet"]);
        var months=Core.Arr(sheet["months"]).Select(AnnualMonth.Read).ToArray();
        var roots=new List<AnnualLine>();
        foreach(var key in new[]{"income","expenses","surplus"}){
            string label=key=="income"?"Income":key=="expenses"?"Expenses":"Surplus";
            roots.Add(new AnnualLine{Category=label,Caption=new AnnualValue{Top=label,Summary=true,Label=true,Hint=label},
                Cells=months.Select(m=>AnnualValue.Amount(m.Totals[key],true,false,label)).ToArray()});
        }
        return new StatementYear{Year=year,Cut=cut,Months=months,Lines=HouseholdTree(sheet,months,roots)};
    }
    static WrapPanel Toolbar(DockPanel parent){
        var bar=new WrapPanel{Margin=new Thickness(4,2,4,2)};
        DockAt(parent,new Border{Background=Appearance.Get("Stripe"),Child=bar,CornerRadius=new CornerRadius(6),Margin=new Thickness(0,0,0,6)},Dock.Top);
        return bar;
    }
    void OpenStatement(int? year=null){
        int selected=year??BudgetDate(asOf.Text).Year;
        ShowAnalysis("Financial statement",()=>StatementPage(ReadStatement(selected,BudgetDate(asOf.Text))));
    }
    UIElement StatementPage(StatementYear report){
        var root=new DockPanel{Margin=new Thickness(14,6,14,10)};
        var bar=Toolbar(root);
        bar.Children.Add(DesktopChrome.Tool(Btn("Previous",()=>OpenStatement(report.Year-1)),DesktopChrome.Back));
        bar.Children.Add(CaptionText("   "+report.Year+"   ","Ink",15,true));
        bar.Children.Add(DesktopChrome.Tool(Btn("Next",()=>OpenStatement(report.Year+1)),DesktopChrome.Forward));
        var mode=Choice("StatementMode",report.Modes,report.Modes[0]);mode.Width=156;mode.Margin=new Thickness(8,2,10,2);bar.Children.Add(mode);
        var grid=WorthGrid("StatementYear");grid.CanUserSortColumns=false;grid.CanUserReorderColumns=false;
        grid.SelectionUnit=DataGridSelectionUnit.Cell;grid.RowHeight=27;
        var closed=new HashSet<AnnualLine>(report.Lines.Where(l=>l.IsGroup));
        Action repaint=()=>{
            grid.ItemsSource=null;
            foreach(var line in report.Lines){
                line.Caption.Expanded=!closed.Contains(line);
                line.Total=new AnnualValue();
                for(int i=0;i<=12;i++){
                    var value=i==12?line.Total:line.Cells[i];var n=report.Number(line,i,mode.SelectedIndex);
                    value.Top=n.HasValue?(n.Value/100m).ToString("N2",Core.MoneyCulture):"—";
                    value.Bottom=null;value.Result=line.Category=="Surplus"&&line.IsSummary;value.Displayed=n;
                    value.Total=i==12;value.Summary=line.IsSummary;
                    value.Hint=line.Title+"   ·   "+report.Heading(i)+"   ·   "+report.Modes[mode.SelectedIndex]+"\n"+(i==12?"Available months through the cutoff":report.Months[i].Explain);
                }
            }
            grid.ItemsSource=report.Lines.Where(l=>{for(var p=l.Parent;p!=null;p=p.Parent)if(closed.Contains(p))return false;return true;}).ToList();
        };
        bar.Children.Add(DesktopChrome.Tool(Btn("Collapse",()=>{foreach(var r in report.Lines.Where(r=>r.Children.Any()))closed.Add(r);repaint();}),"\uE70E"));
        bar.Children.Add(DesktopChrome.Tool(Btn("Expand",()=>{closed.Clear();repaint();}),"\uE70D"));
        bar.Children.Add(DesktopChrome.Tool(Btn("Export Excel",()=>SaveStatement(report)), "\uE896"));
        var partialMonths=report.Months.Where(m=>m.Status=="partial").Select(m=>m.Axis).ToArray();
        var scope=CaptionText("Household "+Core.Unit+"  ·  Through "+report.Cut.ToString("d MMM yyyy")+"  ·  Transfers excluded"+
            (FixedBudget?"  ·  Calendar months only":"")+(partialMonths.Length==0?"":"  ·  Partial coverage in "+String.Join(", ",partialMonths)),partialMonths.Length==0?"Muted":"Warning",13);
        DesktopChrome.Help(scope,"YTD includes available values and full target months. Select an amount for transactions. A dash means no recorded value or target. Pay-cycle targets stay in Planning.");
        DockAt(root,scope,Dock.Top);
        grid.Columns.Add(new AnnualColumn{Binding=new Binding("Caption"),Header="Category",Width=200});
        foreach(var i in new[]{12}.Concat(Enumerable.Range(0,12)))grid.Columns.Add(new AnnualColumn{
            Binding=new Binding(i==12?"Total":"Cells["+i+"]"),Header=report.Heading(i),HeaderStyle=DesktopType.Role("MWNumberHeader"),
            MinWidth=i==12?87:64,Width=DataGridLength.SizeToCells});
        grid.FrozenColumnCount=2;
        var postings=PostingGrid("StatementEntries",true,()=>{var g=Controls<DataGrid>(root).First(x=>x.Name=="StatementEntries");var p=g.SelectedItem as BudgetPosting;if(p!=null)RevealPosting(p.AccountId,p.Id);});
        ApplyLedgerSurface(postings);postings.Height=116;FillLedgerColumn(postings,2,140);
        var evidence=CaptionText("","Accent",13,true);var detail=new StackPanel{Visibility=Visibility.Collapsed};
        detail.Children.Add(evidence);detail.Children.Add(postings);DockAt(root,detail,Dock.Bottom);root.Children.Add(grid);
        grid.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((s,e)=>{
            var t=e.OriginalSource as ToggleButton;if(t==null||t.Name!="AnnualExpander")return;
            var row=report.Lines.First(l=>l.Caption==t.DataContext);if(!closed.Add(row))closed.Remove(row);repaint();
        }));
        grid.CurrentCellChanged+=(s,e)=>{
            detail.Visibility=Visibility.Collapsed;
            var row=grid.CurrentCell.Item as AnnualLine;var col=grid.CurrentCell.Column;if(row==null||col==null||col.DisplayIndex==0)return;
            int index=col.DisplayIndex==1?12:col.DisplayIndex-2;
            var start=report.Months[index==12?0:index].Start;var end=report.Months[index==12?11:index].End;
            if(end>report.Cut)end=report.Cut;
            var amount=report.Number(row,index,0);var plan=report.Number(row,index,1);
            evidence.Text=row.Title+"   ·   "+report.Heading(index)+"    Actual "+WorthMoney(amount/100m)+"    Budget "+WorthMoney(plan/100m);
            detail.Visibility=Visibility.Visible;postings.ItemsSource=null;
            if(start>end||!amount.HasValue)return;
            Safe(()=>{
                var entries=BudgetPosting.Read(Core.Call(Core.Req("activity_report","from",Iso(start),"through",Iso(end),"id",0)));
                string flow=row.IsSummary?(row.Category=="Expenses"?"Expense":row.Category):row.Flow;
                postings.ItemsSource=entries.Where(p=>(flow=="Surplus"||(flow=="Expense"?p.Amount<0:p.Amount>0))&&
                    (row.IsSummary||(row.IsGroup?InBranch(p.Category,row.Category):SamePath(p.Category,row.Category)))).ToList();
            });
        };
        mode.SelectionChanged+=(s,e)=>repaint();repaint();return root;
    }
    void SaveStatement(StatementYear report){
        var picker=new SaveFileDialog{FileName="Household-"+report.Year+".xlsx",Filter="Excel workbook|*.xlsx"};
        if(picker.ShowDialog(this)==true)WriteStatement(report,picker.FileName);
    }
    static void WriteStatement(StatementYear report,string path){
        const string ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main",rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
        const string mime="application/vnd.openxmlformats-officedocument.spreadsheetml.";
        var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var package=Package.Open(tmp,FileMode.CreateNew,FileAccess.ReadWrite)){
                var book=package.CreatePart(new Uri("/xl/workbook.xml",UriKind.Relative),mime+"sheet.main+xml");
                package.CreateRelationship(book.Uri,TargetMode.Internal,rel+"officeDocument");
                var style=package.CreatePart(new Uri("/xl/styles.xml",UriKind.Relative),mime+"styles+xml");
                book.CreateRelationship(new Uri("styles.xml",UriKind.Relative),TargetMode.Internal,rel+"styles");
                using(var output=new StreamWriter(style.GetStream()))output.Write("<styleSheet xmlns=\""+ns+"\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"4\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/><xf numFmtId=\"4\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/><xf numFmtId=\"4\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\"/></cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");
                var xml=new XmlWriterSettings{CloseOutput=true};
                using(var wb=XmlWriter.Create(book.GetStream(),xml)){
                    wb.WriteStartElement("workbook",ns);wb.WriteStartElement("sheets",ns);
                    for(int mode=0;mode<3;mode++){
                        string target="worksheets/sheet"+(mode+1)+".xml";
                        var sheet=package.CreatePart(new Uri("/xl/"+target,UriKind.Relative),mime+"worksheet+xml");
                        var link=book.CreateRelationship(new Uri(target,UriKind.Relative),TargetMode.Internal,rel+"worksheet");
                        wb.WriteStartElement("sheet",ns);wb.WriteAttributeString("name",report.Modes[mode]);wb.WriteAttributeString("sheetId",(mode+1).ToString());wb.WriteAttributeString("r","id",rel,link.Id);wb.WriteEndElement();
                        using(var x=XmlWriter.Create(sheet.GetStream(),xml)){
                            x.WriteStartElement("worksheet",ns);
                            x.WriteRaw("<sheetViews><sheetView workbookViewId=\"0\"><pane xSplit=\"1\" ySplit=\"3\" topLeftCell=\"B4\" state=\"frozen\"/></sheetView></sheetViews><cols><col min=\"1\" max=\"1\" width=\"45\" customWidth=\"1\"/><col min=\"2\" max=\"14\" width=\"16\" customWidth=\"1\"/></cols>");
                            x.WriteStartElement("sheetData",ns);
                            Action<string,bool> label=(s,b)=>{x.WriteStartElement("c",ns);x.WriteAttributeString("t","inlineStr");x.WriteAttributeString("s",b?"1":"0");x.WriteStartElement("is",ns);x.WriteElementString("t",ns,s);x.WriteEndElement();x.WriteEndElement();};
                            x.WriteStartElement("row",ns);label(report.Year+"   "+report.Modes[mode]+"   ·   "+Core.Unit+"   ·   As of "+Iso(report.Cut),true);x.WriteEndElement();
                            x.WriteStartElement("row",ns);label("Coverage",false);foreach(var month in report.Months)label(month.Coverage,false);x.WriteEndElement();
                            x.WriteStartElement("row",ns);label("Category",true);for(int i=0;i<=12;i++)label(report.Heading(i),true);x.WriteEndElement();
                            foreach(var row in report.Lines){
                                x.WriteStartElement("row",ns);bool bold=row.IsGroup||row.IsSummary;label(row.Title+(row.IsGroup?" (subtotal)":""),bold);
                                for(int i=0;i<=12;i++){
                                    var n=report.Number(row,i,mode);x.WriteStartElement("c",ns);x.WriteAttributeString("s",bold?"3":"2");
                                    if(n.HasValue)x.WriteElementString("v",ns,(n.Value/100m).ToString(CultureInfo.InvariantCulture));x.WriteEndElement();
                                }
                                x.WriteEndElement();
                            }
                            x.WriteEndElement();x.WriteEndElement();
                        }
                    }
                    wb.WriteEndElement();wb.WriteEndElement();
                }
            }
            if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
 }
}
