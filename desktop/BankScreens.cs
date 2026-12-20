using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    static bool IsBankImage(string file){
        return Regex.IsMatch(file,@"\.(png|jpe?g|bmp)$",RegexOptions.IgnoreCase);
    }
    public class BankLine {
        public string State{get;set;}
        public string Payee{get;set;}
        public string Amount{get;set;}
        public string Category{get;set;}
        public string Result{get;set;}
        public BankLine(){State="Review";}
    }
    // This is only a transcription aid. Missing signs, unexplained lines and
    // foreign layouts require a decision. Never use the last number as a close.
    static string BankText(string raw,ObservableCollection<BankLine> rows){
        var lines=raw.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(s=>s.Trim()).ToArray();
        string money=@"([+\-−]?\s*"+Regex.Escape(Core.Symbol)+@"?\s*[0-9][0-9,]*\.[0-9]{2})";
        int title=Array.FindIndex(lines,s=>Regex.IsMatch(s,@"^Today\s+\$[0-9,]+\.[0-9]{2}$",RegexOptions.IgnoreCase));
        bool known=Core.IsNZ&&title>=0&&lines.Any(s=>Regex.IsMatch(s,@"^CARD\s+[0-9]{4}\s+",RegexOptions.IgnoreCase));
        BankLine last=null;
        foreach(string text in lines.Skip(known?title+1:0)){
            if(known&&Regex.IsMatch(text,@"^Yesterday\b",RegexOptions.IgnoreCase))break;
            if(known&&last!=null&&text.Equals("Pending",StringComparison.OrdinalIgnoreCase)){
                last.State="Pending";last=null;continue;
            }
            var m=Regex.Match(text,@"^(.+?)\s+"+money+@"\s*(Pending)?$",RegexOptions.IgnoreCase);
            if(!m.Success){
                if(known&&last!=null&&!Regex.IsMatch(text,@"^\d{8,}$")&&!text.Contains("$")&&!Regex.IsMatch(text,@"\d[.,]\d\d\b"))
                    last.Payee+=" "+text;
                else if((known&&!Regex.IsMatch(text,@"^\d{8,}$"))||text.Contains("$")||Regex.IsMatch(text,@"\d[.,]\d\d\b"))
                    rows.Add(new BankLine{Payee=text});
                continue;
            }
            var amount=m.Groups[2].Value.Replace("−","-").Replace(" ","");
            bool signed=amount.StartsWith("-")||amount.StartsWith("+");
            last=new BankLine{Payee=Regex.Replace(m.Groups[1].Value,@"^CARD\s+\d{4}\s+","",RegexOptions.IgnoreCase),
                Amount=signed||!known?amount:"-"+amount,
                State=!known||Regex.IsMatch(m.Groups[1].Value,@"\d[.,]\d\d\b")?"Review":m.Groups[3].Success?"Pending":signed?"Posted":"Review"};
            rows.Add(last);
        }
        return known?lines[title].Substring(lines[title].IndexOf('$')):"";
    }
    static long ScreenAmount(string input){
        string s=(input??"").Trim().Replace("−","-");decimal value;
        bool minus=s.StartsWith("-");
        if(minus||s.StartsWith("+"))s=s.Substring(1);
        if(!BudgetAmount(s,out value))throw new Exception("Enter a bank amount such as -25.50 or +100.00.");
        return decimal.ToInt64(value*(minus?-100:100));
    }
    void BankScreens(string[] files){
        var w=BankReview(files,null);
        if(App.Smoke)smokeImport=w;else w.ShowDialog();
    }
    Window BankReview(string[] files,string[] fixture){
        long account=Selected.Id;
        var w=new Window{Title="Review bank update  ·  "+Selected.Name,Width=1070,Height=665,MinWidth=850,MinHeight=510,
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        if(IsLoaded)w.Owner=this;
        var root=new DockPanel();
        DesktopType.WindowText(w);
        w.Content=new Border{Padding=new Thickness(14),Background=Appearance.Get("Paper"),Child=root};
        var date=new DateInput{Text=asOf.Text,Width=124,Name="ScreenDay"};
        var close=new TextBox{Width=110,Name="ScreenBalance"};
        var header=new WrapPanel();
        header.Children.Add(CaptionText(Selected.Name+"     ·     Bank date  ","Ink",14,true));header.Children.Add(date);
        header.Children.Add(CaptionText("     Posted balance  "));header.Children.Add(close);
        DockAt(root,header,Dock.Top);
        var hint=CaptionText("Reading on this PC…","Muted",13);hint.TextWrapping=TextWrapping.Wrap;hint.Margin=new Thickness(0,7,0,8);DockAt(root,hint,Dock.Top);
        var foot=new StackPanel{Margin=new Thickness(0,8,0,0)};
        DockAt(root,foot,Dock.Bottom);
        var totals=CaptionText("","Ink",13,true);totals.TextWrapping=TextWrapping.Wrap;foot.Children.Add(totals);
        var links=new CheckBox{Content="Confirm the bill links shown above",Name="ScreenLinks",Visibility=Visibility.Collapsed,Margin=new Thickness(0,4,0,2)};
        var approve=new CheckBox{Content="I checked the account, date, signs and all pending charges. Replace the previous pending list.",Name="ScreenApproval",IsEnabled=false,Margin=new Thickness(0,4,0,4)};
        foot.Children.Add(links);foot.Children.Add(approve);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        foot.Children.Add(actions);
        var source=new DockPanel{Width=268,Margin=new Thickness(0,0,12,0)};
        DockAt(root,source,Dock.Left);
        var choice=new ComboBox{ItemsSource=files.Select(f=>System.IO.Path.GetFileName(f)).ToArray(),Margin=new Thickness(0,0,0,6)};
        DockAt(source,choice,Dock.Top);
        var raw=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Height=175,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var extracted=new Expander{Header="Recognised text",Content=raw,IsExpanded=fixture!=null};
        if(fixture==null)DockAt(source,extracted,Dock.Bottom);
        else {raw.Height=Double.NaN;source.Children.Add(extracted);}
        var picture=new Image();
        if(fixture==null)source.Children.Add(new ScrollViewer{Content=picture,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var texts=new string[files.Length];
        choice.SelectionChanged+=(s,e)=>{
            int i=choice.SelectedIndex;if(i<0)return;raw.Text=texts[i];picture.Source=null;
            if(fixture!=null)return;
            try{
                var bitmap=new BitmapImage();
                bitmap.BeginInit();bitmap.UriSource=new Uri(files[i]);bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.DecodePixelWidth=720;bitmap.EndInit();picture.Source=bitmap;
            }catch(Exception){extracted.IsExpanded=true;}
        };
        var rows=new ObservableCollection<BankLine>();
        var table=new DataGrid{Name="ScreenRows",ItemsSource=rows,AutoGenerateColumns=false,CanUserAddRows=true,CanUserSortColumns=false,
            IsEnabled=false,MinRowHeight=30,GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,HorizontalGridLinesBrush=Appearance.Get("Line"),
            AlternatingRowBackground=Appearance.Get("Stripe"),BorderBrush=Appearance.Get("Line"),
            HeadersVisibility=DataGridHeadersVisibility.Column,CanUserDeleteRows=true,CanUserReorderColumns=false};
        table.Columns.Add(new DataGridComboBoxColumn{Header="Status",ItemsSource=new[]{"Review","Posted","Pending","Skip"},SelectedItemBinding=new Binding("State"),Width=94});
        var wrap=new Style(typeof(TextBlock));
        wrap.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap));
        wrap.Setters.Add(new Setter(TextBlock.MarginProperty,new Thickness(4,4,4,4)));
        foreach(string key in new[]{"Payee","Amount","Category","Result"})
            table.Columns.Add(new DataGridTextColumn{Header=key=="Amount"?"Amount ±":key=="Result"?"Preview":key,Binding=new Binding(key),IsReadOnly=key=="Result",
                ElementStyle=wrap,MinWidth=key=="Amount"?94:key=="Category"?124:153,
                Width=key=="Amount"?new DataGridLength(94):new DataGridLength(key=="Category"?1:1.5,DataGridLengthUnitType.Star)});
        root.Children.Add(table);
        Map input=null,review=null;
        Button save=Btn("Save update",()=>{
            if(approve.IsChecked!=true||review==null||!Equals(review["ready"],true))return;
            AccountAction(account,"save_bank_screen","screen",input,"stamp",review["stamp"],"approve",true,"confirm_links",links.IsChecked==true);
            w.Close();LoadAccounts();RefreshWorkspace();
        });
        save.Name="ScreenSave";save.IsEnabled=false;
        approve.Checked+=(s,e)=>save.IsEnabled=approve.IsEnabled;
        approve.Unchecked+=(s,e)=>save.IsEnabled=false;
        Button preview=null;
        preview=Btn("Check against register",()=>{
            if(table.IsReadOnly){
                table.IsReadOnly=false;date.IsEnabled=close.IsEnabled=true;
                approve.IsChecked=false;approve.IsEnabled=false;links.IsChecked=false;
                links.Visibility=Visibility.Collapsed;preview.Content="Check against register";totals.Text="";review=null;
                foreach(var r in rows)r.Result="";table.Items.Refresh();return;
            }
            if(!table.CommitEdit(DataGridEditingUnit.Cell,true)||!table.CommitEdit(DataGridEditingUnit.Row,true))return;
            if(!rows.Any(r=>r.State!="Skip")||rows.Any(r=>r.State=="Review"||r.State==null))
                throw new Exception("Set each row to Posted, Pending or Skip. Include at least one bank item.");
            input=new Map{{"as_of",InputDate(date)},{"balance_cents",ScreenAmount(close.Text)},
                {"rows",rows.Select(r=>new {payee=r.Payee??"",cents=r.State=="Skip"?0:ScreenAmount(r.Amount),
                    pending=r.State=="Pending",skip=r.State=="Skip",category=r.Category??""}).ToArray()}};
            review=Core.Dict(AccountAction(account,"preview_bank_screen","screen",input)["review"]);
            var decisions=Core.Arr(review["rows"]).Select(Core.Dict).ToArray();
            for(int i=0;i<rows.Count;i++){
                var d=decisions[i];string status=(string)d["status"];
                rows[i].Result=status=="check_overlap"?"Check duplicate or skip":status=="transfer"?"Review as transfer":status=="recorded"?"Already recorded":
                    status=="overlap"?"Repeated · skipped":status=="pending"?"Hold only":status=="skip"?"Skipped":d.ContainsKey("bill")?"Link · "+d["bill_name"]:"New entry";
                if(status=="new"&&d["suggestion"]!=null&&String.IsNullOrWhiteSpace(rows[i].Category))
                    rows[i].Result+=" · Try "+d["suggestion"];
            }
            table.Items.Refresh();
            var before=review["previous_holds"]==null?0:Core.Num(Core.Dict(review["previous_holds"])["pending_cents"]);
            totals.Text="Posted after update  "+Core.Money(review["calculated_cents"])+"     ·     Difference  "+Core.Money(review["difference_cents"])+
                "     ·     Pending  "+Core.Money(before)+"  →  "+Core.Money(review["pending_cents"]);
            if(!Equals(review["ready"],true)){totals.Text+="\nCheck differences, possible duplicates and transfers before saving.";return;}
            table.IsReadOnly=true;date.IsEnabled=close.IsEnabled=false;preview.Content="Edit rows";
            links.Visibility=decisions.Any(d=>d.ContainsKey("bill"))?Visibility.Visible:Visibility.Collapsed;
            approve.IsEnabled=true;
        });
        preview.IsEnabled=false;preview.Name="ScreenPreview";
        actions.Children.Add(Btn("Cancel",()=>w.Close()));actions.Children.Add(preview);actions.Children.Add(save);
        Action populate=()=>{
            var balances=texts.Select(t=>BankText(t,rows)).Distinct().ToList();
            bool known=balances.Count==1&&balances[0]!=""&&rows.Count>0;
            if(known)close.Text=balances[0];
            else {extracted.IsExpanded=true;foreach(var row in rows)row.State="Review";table.Items.Refresh();}
            choice.SelectedIndex=0;table.IsEnabled=preview.IsEnabled=true;
            hint.Text=(known?"Unsigned amounts are shown as possible debits.":"Layout unclear. Only enter bank transactions here. For a receipt, cancel and use receipt capture.")+
                " Use one account and one day. Check every status and sign (− payment, + deposit). Blank categories stay uncategorised.";
        };
        if(fixture!=null){fixture.CopyTo(texts,0);populate();}
        else w.Loaded+=async(s,e)=>{
            for(int i=0;i<files.Length;i++){
                try{texts[i]=await DocumentReader.ReadAsync(files[i],1,true);}
                catch(Exception err){texts[i]="";totals.Text="Could not read "+System.IO.Path.GetFileName(files[i])+". Enter the details manually. "+err.Message;}
                if(!w.IsLoaded)return;
            }
            populate();
        };
        return w;
    }
 }
}
