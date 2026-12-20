using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;

namespace Moneywork {
 partial class MainWindow {
    static readonly string[] AccountTypes={"Everyday","Savings","Credit card","Mortgage","Loan","Cash","Investment","Property","Revolving credit"};
    static string AmountText(long cents){return (cents/100m).ToString("0.00",CultureInfo.InvariantCulture);}
    void OfferSetup(){if(accounts.Count==0)SetupWindow().ShowDialog();}
    Window SetupWindow(){
        var w=new Window{Title=accounts.Count==0?"New money file   ·   Set up your account":"Set up an account",Width=880,Height=490,Background=Appearance.Get("Chrome"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        if(IsLoaded)w.Owner=this;
        var root=new DockPanel{Background=Appearance.Get("Chrome")};
        w.Content=new Border{Padding=new Thickness(10),Background=Appearance.Get("Chrome"),Child=root};
        var heading=DesktopType.Text("MWPaneTitle");heading.Margin=new Thickness(4);DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
        var body=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};var nav=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        DockPanel.SetDock(nav,Dock.Bottom);root.Children.Add(nav);root.Children.Add(body);
        var details=new StackPanel();var name=new TextBox{Name="AccountName",Width=270};var kind=new ComboBox{Name="AccountType",ItemsSource=AccountTypes,SelectedIndex=0,Width=150};
        var bank=InstitutionPicker(null);bank.Width=270;
        Func<string> accountLabel=()=>name.Text+(String.IsNullOrWhiteSpace(bank.Text)?"":"   ·   "+bank.Text.Trim());
        var date=new DateInput("Opening date"){Name="OpeningDate",Text=AkahuReader.Today.ToString("yyyy-MM-dd"),Width=120};
        var openingBox=new TextBox{Name="OpeningBalance",Text=Core.LocalAmount("0.00"),Width=120};
        Action<Panel,string,Control> field=(p,label,input)=>{var line=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(2)};var caption=Label(label);caption.Width=185;line.Children.Add(caption);line.Children.Add(input);p.Children.Add(line);};
        field(details,"Account name",name);field(details,"Account type",kind);
        field(details,"Institution (optional)",bank);field(details,"Opening date ("+Core.Formats.Hint+")",date);field(details,"Opening balance ("+Core.Unit+")",openingBox);
        var source=new StackPanel();source.Children.Add(Label("Choose a statement, or leave the filename empty to start with the opening balance."));
        source.Children.Add(Label("Check that the amounts are in "+Core.Unit+". Statements without a currency code use "+Core.Unit+"."));
        source.Children.Add(Label("For CSV, choose Next to match your columns, date order and number format before review."));
        var filename=new TextBox{Name="StatementPath",Width=420};field(source,"OFX, QFX, QIF or CSV file",filename);
        source.Children.Add(Btn("_Browse...",()=>{var choose=new OpenFileDialog{Filter="Statements|*.ofx;*.qfx;*.qif;*.csv",CheckFileExists=true};if(choose.ShowDialog(w)==true)filename.Text=choose.FileName;}));
        var order=new ComboBox{ItemsSource=new[]{"Detect","Day / month / year","Month / day / year"},SelectedIndex=0,Width=180};field(source,"QIF date order",order);
        var review=new DockPanel();var info=Label("");info.TextWrapping=TextWrapping.Wrap;DockPanel.SetDock(info,Dock.Top);review.Children.Add(info);
        var balanceLine=new StackPanel();var closing=new TextBox{Name="ExpectedClosing",Width=120};field(balanceLine,"Statement closing (optional)",closing);DockPanel.SetDock(balanceLine,Dock.Bottom);review.Children.Add(balanceLine);
        var grid=GridBase();grid.AutoGenerateColumns=false;grid.IsReadOnly=false;grid.HeadersVisibility=DataGridHeadersVisibility.Column;
        grid.Columns.Add(new DataGridCheckBoxColumn{Header="Include",Width=65,Binding=new Binding("Include"){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged}});
        AddColumn(grid,"Date","Date",88,false);AddColumn(grid,"Payee","Payee",new DataGridLength(1,DataGridLengthUnitType.Star),false);AddColumn(grid,"Amount","Amount",93,true);AddColumn(grid,"Status","ReviewLabel",112,false);
        grid.Columns[2].MinWidth=125;
        var payeeStyle=new Style(typeof(TextBlock),DesktopType.Role("MWCellText"));
        payeeStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
        payeeStyle.Setters.Add(new Setter(ToolTipProperty,new Binding("Payee")));
        ((DataGridTextColumn)grid.Columns[2]).ElementStyle=payeeStyle;
        foreach(var col in grid.Columns.Skip(1))col.IsReadOnly=true;

        var rows=new List<ImportRow>();int page=0;string loadedFile=null,loadedOrder=null,reviewedText=null;object reviewedMapping=null;
        var refreshCategories=CategoryControls(w,review,grid,()=>rows,true,192,162);
        grid.SizeChanged+=(s,e)=>{
            double across=e.NewSize.Width-22-grid.Columns.Where((column,i)=>i!=2).Sum(column=>column.Width.Value);
            grid.Columns[2].Width=Math.Max(125,across);
        };
        review.Children.Add(grid);
        var back=Btn("< _Back",()=>{});var next=Btn("_Next >",()=>{});next.IsDefault=true;var cancel=Btn("Cancel",()=>w.Close());cancel.IsCancel=true;
        var validation=new TextBlock{Name="SetupValidation",TextWrapping=TextWrapping.Wrap,Foreground=Appearance.Get("Ink"),FontWeight=FontWeights.SemiBold,Margin=new Thickness(4,3,4,5),Visibility=Visibility.Collapsed};
        DockPanel.SetDock(validation,Dock.Bottom);root.Children.Insert(root.Children.IndexOf(body),validation);
        var figures=new TextBlock{Name="ClosingComparison",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4)};
        balanceLine.Children.Add(figures);var apply=Btn("Use implied _opening",()=>{});apply.HorizontalAlignment=HorizontalAlignment.Left;balanceLine.Children.Add(apply);
        Action clearError=()=>{validation.Text="";validation.Visibility=Visibility.Collapsed;};
        long? suggested=null;bool mismatch=false;
        Action compare=()=>{
            suggested=null;mismatch=false;apply.Visibility=Visibility.Collapsed;
            if(page!=2)return;
            try{
                var first=rows.Where(row=>row.Include).Select(row=>row.Date).OrderBy(day=>day,StringComparer.Ordinal).FirstOrDefault();
                next.IsEnabled=first==null||String.CompareOrdinal(first,date.Text)>=0;
                if(!next.IsEnabled){
                    validation.Text="First selected entry is "+Core.DateText(first)+". Go back and set the opening date to "+Core.DateText(first)+" or earlier, or untick earlier entries.";
                    validation.Visibility=Visibility.Visible;
                }
                long opening=ParseCents(openingBox.Text);
                long movement=rows.Where(x=>x.Include).Sum(x=>checked((long)(x.Amount*100m)));
                long calculated=checked(opening+movement);
                info.Text=accountLabel()+"    Opening "+Core.Money(opening)+"    "+rows.Count(x=>x.Include)+" of "+rows.Count+" entries selected";
                if(String.IsNullOrWhiteSpace(closing.Text)){figures.Text="Calculated closing "+Core.Money(calculated);return;}
                long expected=ParseCents(closing.Text),diff=checked(calculated-expected);
                figures.Text="Expected closing "+Core.Money(expected)+"    Calculated closing "+Core.Money(calculated)+"    Difference (calculated − expected) "+Core.Money(diff);
                if(diff!=0){mismatch=true;suggested=checked(expected-movement);
                    figures.Text+="\nImplied opening for the selected entries: "+Core.Money(suggested.Value);
                    if(next.IsEnabled)apply.Visibility=Visibility.Visible;}
            }catch(FormatException){figures.Text="Enter a valid amount with up to two decimal places.";}catch(OverflowException){figures.Text="Amount exceeds the supported range.";}catch(Exception ex){figures.Text=ex.Message;}
        };
        apply.Click+=(s,e)=>{if(suggested.HasValue){openingBox.Text=Core.LocalAmount(AmountText(suggested.Value));clearError();compare();}};
        closing.TextChanged+=(s,e)=>{clearError();compare();};openingBox.TextChanged+=(s,e)=>{clearError();compare();};w.Closed+=(s,e)=>clearError();
        nav.Children.Add(back);nav.Children.Add(next);nav.Children.Add(cancel);
        Action draw=()=>{w.Width=page==0?550:page==2?Math.Min(1000,SystemParameters.WorkArea.Width):880;w.Height=page==0?310:490;heading.Text=new[]{"Account details","Import a statement","Review entries and categories"}[page]+"   ·   "+Core.Unit;body.Content=new UIElement[]{details,source,review}[page];back.IsEnabled=page>0;next.Content=page==2?"_Finish":"_Next >";};
        back.Click+=(s,e)=>{if(page>0){clearError();page--;next.IsEnabled=true;draw();}};
        next.Click+=(s,e)=>{try{clearError();
            if(page==0){
                if(String.IsNullOrWhiteSpace(name.Text))throw new Exception("Enter an account name.");
                ParseCents(openingBox.Text);date.Text=InputDate(date);
            }else if(page==1){
                string file=filename.Text.Trim();string qifOrder=new[]{"auto","dmy","mdy"}[order.SelectedIndex];
                string format=System.IO.Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
                if(file!=loadedFile||qifOrder!=loadedOrder||format=="csv"){
                    var imported=new List<ImportRow>();string reported="",raw=null;object mapping=null;
                    if(file.Length>0){
                        if(new FileInfo(file).Length>3*1024*1024)throw new Exception("Import limit is 3 MiB.");
                        raw=ReadStatement(file);
                        if(format=="csv"){
                            mapping=ChooseCsv(w,file,raw,file==loadedFile&&raw==reviewedText?reviewedMapping:null);
                            if(mapping==null)return;
                        }
                        var data=Core.Dict(Core.Call(Core.Req("statement_preview","id",0,"format",format,"text",raw,"date_order",qifOrder,"csv_mapping",mapping)));
                        imported=ReviewRows(data);
                        if(data["closing"]!=null)reported=Core.LocalAmount(AmountText(Core.Num(data["closing"])));
                    }
                    rows=imported;foreach(var row in rows)row.InclusionChanged+=()=>{clearError();compare();};refreshCategories();grid.ItemsSource=rows;
                    closing.Text=reported;closing.IsReadOnly=reported.Length!=0;
                    loadedFile=file;loadedOrder=qifOrder;reviewedText=raw;reviewedMapping=mapping;
                }
                info.Text=accountLabel()+"    Opening "+Core.Money(ParseCents(openingBox.Text))+"    "+rows.Count+" entries. Review categories and tick the entries to import.";
            }else{
                grid.CommitEdit();grid.CommitEdit(DataGridEditingUnit.Row,true);
                compare();if(!next.IsEnabled)return;if(mismatch)throw new Exception("Closing balances differ. Review the selected entries, change the opening balance, or apply the implied opening.");
                var selected=rows.Where(x=>x.Include).ToList();
                if(selected.Any(x=>x.Status!="new"&&x.Status!="possible_duplicate"))throw new Exception("Uncheck repeated provider IDs.");
                bool ambiguous=selected.Any(x=>x.Status=="possible_duplicate");
                if(ambiguous&&MessageBox.Show(w,"Import the selected possible duplicates as separate postings?","Confirm duplicates",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                var made=Core.Dict(Core.Call(Core.Req("setup_account","institution",bank.Text,"source_text",String.IsNullOrEmpty(loadedFile)?null:reviewedText,"source_name",System.IO.Path.GetFileName(loadedFile),"source_format",String.IsNullOrEmpty(loadedFile)?null:System.IO.Path.GetExtension(loadedFile).TrimStart('.').ToLowerInvariant(),"date_order",loadedOrder,"csv_mapping",reviewedMapping,"selected_indices",selected.Select(r=>rows.IndexOf(r)).ToArray(),"name",name.Text,"kind",kind.Text,"date",InputDate(date),"amount",Core.ExactAmount(openingBox.Text),"closing",String.IsNullOrWhiteSpace(closing.Text)?"":Core.ExactAmount(closing.Text),"entries",selected.Select(x=>x.SetupPosting()).ToArray(),"remember_payees",RememberedRows(rows),"confirm_ambiguous",ambiguous)));
                SelectNewAccount(Core.Num(made["id"]));OfferBudgetSetup();w.Close();return;
            }
            page++;draw();compare();
        }catch(Exception ex){validation.Text=ex.Message;validation.Visibility=Visibility.Visible;}};draw();System.Windows.Input.FocusManager.SetFocusedElement(w,name);return w;
    }
    static List<ImportRow> ReviewRows(Dictionary<string,object> result) {
        var rows=Core.Arr(result["rows"]).Select((o,i)=>{
            var p=Core.Dict(o);var e=Core.Dict(p["entry"]);string status=(string)p["status"];
            var hint=p.ContainsKey("proposal")?Core.Dict(p["proposal"]):null;
            return new ImportRow{Index=i,Suggestion=(string)p["suggestion"],Include=status=="new",
                Key=hint==null?null:(string)hint["key"],Family=hint==null?null:(string)hint["merchant"],
                Source=hint==null?null:(string)hint["source"],Date=(string)e["date"],Payee=(string)e["payee"],
                Amount=Core.Num(e["cents"])/100m,Category=(string)e["category"],Status=status,Entry=e};
        }).ToList();
        foreach(var g in rows.Where(r=>r.Key!=null).GroupBy(r=>r.Key)){
            int count=g.Count();foreach(var row in g)row.FamilyCount=count;
        }
        return rows;
    }
    void ExerciseOpeningMismatch(string folder){
        var prior=Core.Db;string path=Path.Combine(Path.GetTempPath(),"Moneywork-Opening-"+Guid.NewGuid().ToString("N"));MainWindow blank=null;
        try{
            blank=App.OpenFixtureThroughWelcome(path+".sqlite",true);string ofx=path+".ofx";File.WriteAllText(ofx,"<OFX><CURDEF>NZD<STMTTRN><DTPOSTED>20270103<TRNAMT>-12.34<NAME>Fictional shop<FITID>fictional001</STMTTRN><LEDGERBAL><BALAMT>187.66</LEDGERBAL></OFX>");
            for(int attempt=0;attempt<3;attempt++){
                var w=blank.SetupWindow();Field(w,"AccountName").Text="Fixture "+attempt;Field(w,"OpeningDate").Text="2027-01-01";
                Click(w,"_Next >");Field(w,"StatementPath").Text=ofx;Click(w,"_Next >");var hash=Digest();
                int windows=Application.Current.Windows.Count;Click(w,"_Finish");
                var error=Controls<TextBlock>(w).Single(t=>t.Name=="SetupValidation");var comparison=Controls<TextBlock>(w).Single(t=>t.Name=="ClosingComparison");
                Check(error.Visibility==Visibility.Visible&&comparison.Text.Contains("187.66")&&comparison.Text.Contains("12.34")&&comparison.Text.Contains("200.00")&&
                    Application.Current.Windows.Count==windows&&hash.SequenceEqual(Digest()),"Opening mismatch wrote or created another window.");
                if(attempt==0){RenderElement((FrameworkElement)w.Content,Path.Combine(folder,"50-opening-mismatch.png"),850,460,120);Click(w,"Cancel");Check(error.Text==""&&hash.SequenceEqual(Digest()),"Cancelling mismatch left validation or an account.");continue;}
                if(attempt==1){Click(w,"< _Back");Click(w,"< _Back");Field(w,"OpeningBalance").Text="200.00";Click(w,"_Next >");Click(w,"_Next >");}
                else{Click(w,"Use implied _opening");}
                Check(error.Text==""&&!comparison.Text.Contains("Implied opening")&&comparison.Text.Contains("Difference (calculated − expected) $0.00"),"Corrected balance left stale validation.");
                Click(w,"_Finish");Check(blank.Selected.Balance==18766&&blank.register.Items.Cast<Row>().Count(r=>r.Id!=0)==1&&Application.Current.Windows.Count<windows,"Successful import left warning or duplicate postings.");
            }
        }finally{if(blank!=null)blank.Close();Core.Db=prior;File.Delete(path+".sqlite");File.Delete(path+".ofx");}
    }
    void ExerciseSetup(string folder){
        ExerciseOpeningMismatch(folder);
        string old=Core.Db;string path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Moneywork-Wizard-"+Guid.NewGuid().ToString("N"));
        try{
            var blank=App.OpenFixtureThroughWelcome(path+".sqlite",true);var w=blank.SetupWindow();
            Field(w,"AccountName").Text="Workshop cash";Field(w,"OpeningDate").Text="2027-01-01";Field(w,"OpeningBalance").Text="200.00";Click(w,"_Next >");
            File.WriteAllText(path+".csv","Date,Unique Id,Payee,Amount\n2027/01/03,wiz-1,Fictional shop,-12.34\n");
            Field(w,"StatementPath").Text=path+".csv";Click(w,"_Next >");
            var grid=Controls<DataGrid>(w).Single();((ImportRow)grid.Items[0]).Category="Other";grid.Items.Refresh();Field(w,"ExpectedClosing").Text="187.66";
            RenderElement((FrameworkElement)w.Content,System.IO.Path.Combine(folder,"09-account-setup.png"),860,450);
            Click(w,"_Finish");blank.Close();var reopened=App.OpenFixtureThroughWelcome(path+".sqlite",false);
            if(reopened.Selected.Name!="Workshop cash"||reopened.Selected.Balance!=18766||((Row)reopened.register.Items[1]).Category!="Other")throw new Exception("First-run account did not reopen with its reviewed transaction");
            reopened.Close();
        }finally{Core.Db=old;File.Delete(path+".sqlite");File.Delete(path+".csv");}
    }
 }
}
