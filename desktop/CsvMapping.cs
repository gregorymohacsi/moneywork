using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    // Share the dialog between account setup and the register.
    Action<Window> csvExercise;
    Map ChooseCsv(Window owner,string filename,string text,object previous=null){
        var dialog=new CsvWindow(this,owner,Path.GetFileName(filename),text,previous as Map);
        if(!App.Smoke)dialog.ShowDialog();
        else if(csvExercise!=null)csvExercise(dialog);
        else if(dialog.Ready)Click(dialog,"_Review statement");
        else throw new Exception("CSV fixture failed. "+dialog.Problem);
        return dialog.Selection;
    }
    sealed class CsvWindow:Window {
        readonly MainWindow host;
        readonly string raw;
        readonly string[] delimiters={",",";","\t","|"};
        readonly string[] orders={"dmy","mdy","ymd"};
        readonly string[] keys={"date","payee","amount","debit","credit","direction","memo","id","currency","bank_type"};
        readonly Dictionary<string,ComboBox> choices=new Dictionary<string,ComboBox>();
        readonly ComboBox separator=new ComboBox(),dates=new ComboBox(),numbers=new ComboBox(),mode=new ComboBox();
        readonly CheckBox header=new CheckBox{Content="Column headings",Name="CsvHeader"};
        readonly CheckBox reverse=new CheckBox{Content="Reverse money in and out",Name="CsvReverse"};
        readonly CheckBox remember=new CheckBox{Content="Remember these columns on this PC",Name="CsvRemember"};
        readonly TextBox skip=new TextBox{Name="CsvSkip",Text="0",Width=48,MaxLength=5};
        readonly TextBox footer=new TextBox{Name="CsvFooter",Text="0",Width=48,MaxLength=5};
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(260)};
        readonly DataGrid preview;
        readonly TextBlock status,summary;
        readonly Button next;
        bool loading,layoutDirty;
        string preference;
        bool loadedPreference;
        public Map Selection{get;private set;}
        public bool Ready{get{return next.IsEnabled;}}
        public string Problem{get{return status.Text;}}

        public CsvWindow(MainWindow main,Window owner,string filename,string text,Map previous){
            host=main;raw=text;
            Title="Map CSV columns";Width=Math.Min(994,SystemParameters.WorkArea.Width);Height=Math.Min(666,SystemParameters.WorkArea.Height);
            MinWidth=Math.Min(770,Width);MinHeight=Math.Min(480,Height);
            Background=Appearance.Get("Chrome");Foreground=Appearance.Get("Ink");DesktopType.WindowText(this);
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            if(owner!=null&&owner.IsVisible){Owner=owner;WindowStartupLocation=WindowStartupLocation.CenterOwner;}
            var root=new DockPanel();
            Content=new Border{Background=Background,Padding=new Thickness(14,10,14,10),Child=root};
            var heading=new DockPanel{Margin=new Thickness(3,2,3,6)};
            DockAt(heading,DesktopType.Text("MWTitle","Map CSV columns"),Dock.Left);
            var caption=host.Label(filename+"     ·     "+Core.Unit);caption.TextTrimming=TextTrimming.CharacterEllipsis;
            caption.HorizontalAlignment=HorizontalAlignment.Right;heading.Children.Add(caption);
            DockAt(root,heading,Dock.Top);
            var bottom=new StackPanel();
            status=host.Label("");status.Name="CsvStatus";status.TextWrapping=TextWrapping.Wrap;status.MinHeight=20;
            bottom.Children.Add(status);
            var buttons=new DockPanel();
            next=host.Btn("_Review statement",Accept);next.Name="CsvReview";next.IsDefault=true;next.MinWidth=145;
            var cancel=host.Btn("Cancel",Close);cancel.IsCancel=true;cancel.MinWidth=88;
            DockAt(buttons,cancel,Dock.Right);DockAt(buttons,next,Dock.Right);
            remember.Margin=new Thickness(4);remember.VerticalAlignment=VerticalAlignment.Center;
            remember.ToolTip="Save column numbers and formats for these exact headings and currency. No transactions or filenames are saved in this preference. Clear the tick and continue to remove it.";
            buttons.Children.Add(remember);bottom.Children.Add(buttons);DockAt(root,bottom,Dock.Bottom);
            var body=new StackPanel();
            root.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false});
            var options=new WrapPanel{Margin=new Thickness(0,0,0,6)};
            Init(separator,"CsvDelimiter","Separator",new[]{"Comma (,)","Semicolon (;)","Tab","Pipe (|)"});
            separator.Width=136;
            options.Children.Add(host.Label("Separator"));options.Children.Add(separator);
            foreach(var box in new[]{skip,footer}){
                string label=box==skip?"Skip top lines":"Skip bottom lines";
                AutomationProperties.SetName(box,label);box.VerticalContentAlignment=VerticalAlignment.Center;box.Margin=new Thickness(2);
                options.Children.Add(host.Label("  "+label));options.Children.Add(box);
            }
            header.VerticalAlignment=VerticalAlignment.Center;header.Margin=new Thickness(16,0,10,0);
            options.Children.Add(header);options.Children.Add(host.Btn("_Detect again",()=>LoadColumns(true,false,null)));
            options.Children.Add(host.Btn("View source...",ShowSource));
            body.Children.Add(options);

            var pairs=new Grid{Background=Appearance.Get("Paper")};
            var left=Group(pairs,"Transaction");var right=Group(pairs,"Extra columns and formats");
            body.Children.Add(pairs);
            Column(left,"date","Date");Column(left,"payee","Payee / description");
            Init(mode,"CsvMode","Amount layout",new[]{"One signed amount","Money out and money in","Amount and debit / credit indicator"});
            Field(left,"Amount layout",mode);
            Column(left,"amount","Amount");Column(left,"debit","Money out");Column(left,"credit","Money in");Column(left,"direction","Debit / credit");
            reverse.Margin=new Thickness(141,5,0,5);left.Children.Add(reverse);
            Column(right,"memo","Memo / reference");Column(right,"id","Transaction ID");
            Column(right,"currency","Currency code");Column(right,"bank_type","Transaction type");
            Init(dates,"CsvDates","Statement dates",new[]{"Day first   ·   24/03/2027","Month first   ·   03/24/2027","Year first   ·   2027-03-24"});
            Init(numbers,"CsvNumbers","Statement numbers",new[]{"Decimal point   ·   1,234.56","Decimal comma   ·   1.234,56"});
            Field(right,"Statement dates",dates);Field(right,"Statement numbers",numbers);
            var help=host.Label("Choose by column number, heading and example. Use a unique bank ID only if it stays the same across exports.");
            help.TextWrapping=TextWrapping.Wrap;body.Children.Add(help);
            summary=DesktopChrome.Section("");summary.Name="CsvSummary";summary.Margin=new Thickness(4,4,4,6);
            body.Children.Add(summary);
            preview=main.GridBase();preview.Name="CsvPreview";preview.IsReadOnly=true;preview.Height=184;
            preview.AutoGenerateColumns=false;preview.HeadersVisibility=DataGridHeadersVisibility.Column;
            preview.CanUserSortColumns=false;preview.CanUserAddRows=false;
            main.AddColumn(preview,"Date","Date",102,false);
            main.AddColumn(preview,"Payee / description","Payee",new DataGridLength(1.3,DataGridLengthUnitType.Star),false);
            main.AddColumn(preview,"Memo","Memo",new DataGridLength(1,DataGridLengthUnitType.Star),false);
            main.AddColumn(preview,"Money out","Payment",118,true);
            main.AddColumn(preview,"Money in","Deposit",118,true);
            main.AddColumn(preview,"Bank ID","Key",108,false);
            preview.Columns[1].MinWidth=156;preview.Columns[2].MinWidth=104;
            preview.SizeChanged+=(s,e)=>{
                double space=Math.Max(260,e.NewSize.Width-102-118-118-108-6);
                preview.Columns[1].Width=Math.Floor(space*.55);
                preview.Columns[2].Width=Math.Floor(space*.45);
            };
            body.Children.Add(preview);
            foreach(var box in choices.Values.Concat(new[]{mode,dates,numbers}))box.SelectionChanged+=(s,e)=>Queue(false);
            separator.SelectionChanged+=(s,e)=>Queue(true);
            header.Click+=(s,e)=>Queue(true);reverse.Click+=(s,e)=>Queue(false);
            skip.TextChanged+=(s,e)=>Queue(true);footer.TextChanged+=(s,e)=>Queue(true);
            timer.Tick+=(s,e)=>RefreshNow();
            Closed+=(s,e)=>timer.Stop();
            LoadColumns(true,true,previous);
        }

        void ShowSource(){
            var source=new Window{Title="CSV source   ·   Read only",Width=Math.Min(900,SystemParameters.WorkArea.Width),
                Height=Math.Min(530,SystemParameters.WorkArea.Height),Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Background=Background,Foreground=Foreground};
            var root=new DockPanel{Margin=new Thickness(10)};
            var close=host.Btn("Close",source.Close);close.IsCancel=true;close.HorizontalAlignment=HorizontalAlignment.Right;
            DockAt(root,close,Dock.Bottom);
            DockAt(root,host.Label("Physical line numbers help you skip introductory text or a footer."),Dock.Top);
            var lines=raw.Split('\n').Select((line,i)=>(i+1).ToString().PadLeft(4)+"   "+line.TrimEnd('\r'));
            var list=new ListBox{ItemsSource=lines,FontFamily=new System.Windows.Media.FontFamily("Consolas")};
            ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Auto);
            root.Children.Add(list);source.Content=root;source.ShowDialog();
        }

        StackPanel Group(Grid grid,string title){
            int col=grid.ColumnDefinitions.Count;
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var stack=new StackPanel{Margin=new Thickness(10,6,10,9)};
            Grid.SetColumn(stack,col);grid.Children.Add(stack);
            var heading=DesktopChrome.Section(title);heading.Foreground=Appearance.Get("Accent");heading.Margin=new Thickness(3,2,3,5);
            stack.Children.Add(heading);return stack;
        }
        static void Init(ComboBox box,string name,string label,string[] values){
            box.Name=name;box.Margin=new Thickness(2);box.Padding=new Thickness(6,4,6,4);box.MinHeight=26;
            box.MaxDropDownHeight=352;box.ItemsSource=values;box.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            AutomationProperties.SetName(box,label);
        }
        void Column(StackPanel panel,string key,string label){
            var box=new ComboBox();Init(box,"Csv_"+key,label,null);choices[key]=box;Field(panel,label,box);
        }
        void Field(StackPanel panel,string label,ComboBox box){
            var row=new DockPanel();var caption=host.Label(label);caption.Width=130;
            DockAt(row,caption,Dock.Left);row.Children.Add(box);panel.Children.Add(row);
        }
        void AmountFields(){
            foreach(string key in new[]{"amount","debit","credit","direction"}){
                bool show=key=="amount"?mode.SelectedIndex!=1:key=="direction"?mode.SelectedIndex==2:mode.SelectedIndex==1;
                ((DockPanel)choices[key].Parent).Visibility=show?Visibility.Visible:Visibility.Collapsed;
            }
        }
        void Queue(bool layout){
            if(loading)return;
            layoutDirty|=layout;next.IsEnabled=false;AmountFields();
            preview.ItemsSource=null;summary.Text="Checking statement…";status.Text="";
            timer.Stop();timer.Start();
        }
        static int Count(TextBox box){
            int n;if(!Int32.TryParse(box.Text,NumberStyles.None,CultureInfo.InvariantCulture,out n)||n>10000)
                throw new Exception("Enter a line count from 0 to 10,000.");
            return n;
        }
        object Layout(){
            return new{delimiter=delimiters[separator.SelectedIndex],skip=Count(skip),footer=Count(footer),header=header.IsChecked==true};
        }
        void Error(string message){
            preview.ItemsSource=null;next.IsEnabled=false;summary.Text="Check the file layout and selected columns";
            status.Foreground=Appearance.Get("Danger");status.Text=message;
        }
        static string Clean(string text){return (text??"").Replace('\r',' ').Replace('\n',' ').Trim();}
        void LoadColumns(bool detect,bool reuse=true,Map previous=null){
            timer.Stop();loading=true;layoutDirty=true;
            try{
                var data=Core.Dict(AccountAction(0,"inspect_csv","text",raw,"layout",previous!=null?previous["layout"]:detect?null:Layout())["columns"]);
                var map=Core.Dict(data["suggestion"]);var layout=Core.Dict(map["layout"]);
                var headers=Core.Arr(data["headers"]);var samples=Core.Arr(data["samples"]).Select(Core.Arr).ToArray();
                separator.SelectedIndex=Array.IndexOf(delimiters,(string)layout["delimiter"]);
                header.IsChecked=(bool)layout["header"];skip.Text=layout["skip"].ToString();footer.Text=layout["footer"].ToString();
                var names=new List<string>{"—   Not mapped"};
                for(int i=0;i<headers.Length;i++){
                    string heading=Clean((string)headers[i]);
                    string example=samples.Where(r=>i<r.Length).Select(r=>Clean((string)r[i])).FirstOrDefault(v=>v.Length>0);
                    names.Add((i+1)+"   "+(heading==""?"Column "+(i+1):heading)+(example==null?"":"   ·   "+example));
                }
                preference=data["key"]==null?null:PreferenceFile("csv-v1-"+data["key"]);
                remember.IsEnabled=preference!=null;remember.IsChecked=false;
                loadedPreference=false;
                if(reuse){
                    if(preference!=null&&File.Exists(preference)){
                        try{
                            var saved=new JavaScriptSerializer().Deserialize<Map>(File.ReadAllText(preference));
                            foreach(string key in keys.Concat(new[]{"dates","numbers","reverse"}))if(saved.ContainsKey(key))map[key]=saved[key];
                            remember.IsChecked=true;loadedPreference=true;
                        }catch(ArgumentException){}catch(IOException){}catch(UnauthorizedAccessException){}
                    }
                }
                if(previous!=null)map=previous;
                foreach(var key in keys){
                    var box=choices[key];box.ItemsSource=names;
                    box.SelectedIndex=map[key]==null?0:1+(int)Core.Num(map[key]);
                }
                mode.SelectedIndex=map["amount"]==null&&(map["debit"]!=null||map["credit"]!=null)?1:map["direction"]!=null?2:0;
                dates.SelectedIndex=Array.IndexOf(orders,(string)map["dates"]);
                numbers.SelectedIndex=(string)map["numbers"]=="comma"?1:0;
                reverse.IsChecked=(bool)map["reverse"];AmountFields();layoutDirty=false;
                ValidatePreview();
            }catch(Exception ex){Error(ex.Message);}
            finally{loading=false;}
        }
        Map Mapping(){
            var result=new Map{{"layout",Layout()},{"dates",orders[dates.SelectedIndex]},
                {"numbers",numbers.SelectedIndex==0?"dot":"comma"},{"reverse",reverse.IsChecked==true}};
            foreach(string key in keys){
                var box=choices[key];
                result[key]=((DockPanel)box.Parent).Visibility==Visibility.Collapsed||box.SelectedIndex<=0?null:(object)(box.SelectedIndex-1);
            }
            return result;
        }
        void ValidatePreview(){
            try{
                var r=Core.Dict(AccountAction(0,"preview_csv","text",raw,"csv_mapping",Mapping())["preview"]);
                var rows=Core.Arr(r["rows"]).Select(Core.Dict).Select(row=>{
                    decimal n=Core.Num(row["cents"])/100m;
                    return new {Date=(string)row["date"],Payee=(string)row["payee"],Memo=(string)row["memo"],Key=(string)row["source_id"],
                        Payment=n<0?(decimal?)-n:null,Deposit=n>=0?(decimal?)n:null};
                }).ToList();
                preview.ItemsSource=rows;
                summary.Text="Preview   ·   "+rows.Count+" of "+r["count"]+"     |     Out   "+Core.Money(-Core.Num(r["outgoing"]))+
                    "     In   "+Core.Money(r["incoming"])+"     Net   "+Core.SignedMoney(r["net"])+"  "+Core.Unit;
                next.IsEnabled=true;status.Foreground=Appearance.Get("Ink");
                status.Text=(loadedPreference?"Saved layout. ":"")+"Check dates and payment signs. Next, review all rows and possible duplicates.";
            }catch(Exception ex){Error(ex.Message);}
        }
        public void RefreshNow(){
            timer.Stop();if(layoutDirty)LoadColumns(false);else ValidatePreview();
        }
        void Accept(){
            RefreshNow();if(!Ready)return;
            var map=Mapping();
            try{
                if(preference!=null){
                    if(remember.IsChecked==true)WritePreference(preference,map);
                    else if(File.Exists(preference))File.Delete(preference);
                }
            }catch(Exception ex){status.Text="Could not update the layout preference. "+ex.Message;return;}
            Selection=map;Close();
        }
    }
 }
}
