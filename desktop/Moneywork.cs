using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyInformationalVersion("0.5.0")]
[assembly: System.Reflection.AssemblyTitle("Moneywork")]
[assembly: System.Reflection.AssemblyVersion("0.5.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.5.0.0")]
namespace Moneywork {
 static partial class Core {
   internal static object PreviewProgramme(string path,long account,object plan){
      lock(gate){
          if(path!=file)throw new InvalidOperationException("The selected money file changed.");
          return Exchange(Req("programme_preview","id",account,"plan",plan),false);
      }
   }
   public static Dictionary<string,object> Req(string command, params object[] pairs) {
      var m=new Dictionary<string,object>();m["command"]=command;for(int i=0;i<pairs.Length;i+=2)m[(string)pairs[i]]=pairs[i+1];return m;
   }
   public static object Call(Dictionary<string,object> req,bool assistant=false) {
      return Exchange(req,assistant);
   }
   internal static Dictionary<string,object> CardPaydown(Dictionary<string,object> terms){return Db==null ? Dict(Execute(terms,"--card-paydown")) : Dict(Call(Req("card_paydown","terms",terms)));}
   public static object LoanProjection(Dictionary<string,object> terms){return Execute(terms,"--loan-projection");}
   internal static Dictionary<string,object> Snapshot(string source,string target,string verb,object review,string password=null){
      var action=new Dictionary<string,object>{{"type",verb}};
      if(review!=null){action["reviewed"]=review;action["approve"]=true;}
      Func<string,string> arg=p=>{
          if(String.IsNullOrWhiteSpace(p)||p.Contains("\"")||p.EndsWith("\\"))throw new Exception("Choose a local file.");
          return " \""+p+"\"";
      };
      var request=new Dictionary<string,object>{{"version",1},{"action",action}};
      if(password!=null)request["password"]=password;
      return Dict(Execute(request,
          "--snapshot"+arg(source)+(target==null?"":arg(target))));
   }
   static object Execute(Dictionary<string,object> req,string arguments){
      var json=new JavaScriptSerializer {MaxJsonLength=10000000};
      var pi=new ProcessStartInfo(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"moneywork-core.exe"),arguments){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
      using(var p=Process.Start(pi)){var payload=Encoding.UTF8.GetBytes(json.Serialize(req));p.StandardInput.BaseStream.Write(payload,0,payload.Length);p.StandardInput.Close();string s=p.StandardOutput.ReadToEnd();string err=p.StandardError.ReadToEnd();p.WaitForExit();if(p.ExitCode!=0)throw new Exception(err);
      var r=Dict(json.DeserializeObject(s));if(!(bool)r["ok"])throw new Exception(Convert.ToString(r["error"]));return r["data"];}
   }
   public static Dictionary<string,object> Dict(object o){return (Dictionary<string,object>)o;}
   public static object[] Arr(object o){return (object[])o;}
   public static long Num(object a){return Convert.ToInt64(a);}
   public static string SignedMoney(object cents){
      return cents==null?"—":(Num(cents)>0?"+":"")+Money(cents);
   }
   public static string Money(object n){return (Num(n)/100m).ToString("C2",Core.MoneyCulture);}
 }
 class Row { public string Tags,Matched,BankPayee; public bool BankCleared,Flagged; public string PayeeKey; public bool? StatementReviewed; public string Memo{get;set;}  public string[] SplitCategories;public bool NeedsReview{get;set;} public string Cleared{get;set;} public long Peer{get;set;} public string PeerName{get;set;} public bool ReviewLink{get;set;} public string State{get{return Cleared!=null?"Closed":NeedsReview?"Review":BankCleared?"Cleared":Kind=="transfer"?"Transfer":Matched=="Manual"||Matched=="Scheduled"?"Matched":StatementReviewed==true?"Reviewed":"";}}
   public bool MissingCategory{get{return Category=="Uncategorised"||SplitCategories!=null&&SplitCategories.Contains("Uncategorised");}}
   public bool CanCategorise{get{return Id!=0&&Peer==0&&Kind!="transfer"&&Kind!="loan_payment"&&SplitCategories.Length==0;}}
   public string MerchantIcon{get{
       if(Id==0)return "";
       var s=((Payee??"")+" "+(Category??"")).ToLowerInvariant();
       if(Peer!=0||Kind=="transfer")return "\uE8AB";
       if(s.Contains("grocer")||s.Contains("pak n save")||s.Contains("woolworth")||s.Contains("new world")||s.Contains("shopping"))return "\uE7BF";
       if(s.Contains("fuel")||s.Contains("transport")||s.Contains("petrol"))return "\uE804";
       if(s.Contains("housing")||s.Contains("loan")||s.Contains("mortgage"))return "\uE80F";
       if(s.Contains("dining")||s.Contains("cafe")||s.Contains("restaurant"))return "\uED56";
       if(s.Contains("mobile")||s.Contains("internet"))return "\uE701";
       if(s.Contains("school")||s.Contains("education"))return "\uE7BE";
       return Deposit.HasValue?"\uE896":"\uE8C7";
   }}
   public Brush TagTone{get{return Id==0?Brushes.Transparent:Appearance.Get(MissingCategory?"Warning":Peer!=0?"SliceViolet":Deposit.HasValue?"SliceGreen":
       MerchantIcon=="\uE7BF"?"SliceTeal":MerchantIcon=="\uED56"?"SliceOrange":MerchantIcon=="\uE804"?"SliceBlue":"Accent");}}
   public string ReviewAction{get{
       if(MissingCategory)return SplitCategories.Length>0?"Edit split":"Categorise";
       if(StatementReviewed==false)return "Check bank";
       if(Flagged)return "Check flag";
       return "Categorise";
   }}
   public string ReviewStatus{get{
       string status=Cleared!=null?"Statement reconciled through "+Cleared+". ":BankCleared?"Cleared on an open statement. ":"";
       if(MissingCategory)status+=SplitCategories.Length>0?"Choose a category for the missing part of the split. ":"Choose a category (Ctrl+Shift+K). ";
       if(StatementReviewed==false)status+="Check the imported bank entry. ";
       if(Flagged)status+="A transaction rule flagged this entry for review. ";
       if(Cleared!=null&&MissingCategory)status+="Changing the category keeps the statement closed.";
       return status.Length==0?State:status.Trim();
   }}
   public long Id{get;set;} public string Kind{get;set;}
   public string Date{get;set;} public string Payee{get;set;} public string Category{get;set;} public decimal? Payment{get;set;} public decimal? Deposit{get;set;} public decimal Balance{get;set;}
 }
 class Account : System.ComponentModel.INotifyPropertyChanged {
   public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
   string balanceCaption;
   public string InvestmentSummary{get;private set;}
   public void ShowBalance(string text,string summary=null){
      if(balanceCaption==text&&InvestmentSummary==summary)return;
      balanceCaption=text;InvestmentSummary=summary;
      if(PropertyChanged!=null){
          PropertyChanged(this,new System.ComponentModel.PropertyChangedEventArgs("DisplayBalance"));
          PropertyChanged(this,new System.ComponentModel.PropertyChangedEventArgs("NavigationName"));
      }
   }
   public long Id{get;set;} public string Name{get;set;} public string Type{get;set;} public long Balance{get;set;}
   public long ToReview;
   public string ReviewBadge{get{return ToReview==0?"":ToReview.ToString();}}
   public string Group{get{return Type=="Investment"?"Investing":Type=="Property"?"Property":Type=="Loan"||Type=="Mortgage"||Type=="Revolving credit"?"Debt":"Banking";}}
   public string Institution{get;set;}
   public bool ShowInstitution;
   public string NavigationName{get{return Display+", "+Type+(Institution==null?"":", "+Institution)+(InvestmentSummary==null?"":"\n"+InvestmentSummary);}}
   // A label that happens to say "No institution" must not absorb blank accounts.
   sealed class MissingGroup{public override string ToString(){return "No institution";}}
   static readonly object missingGroup=new MissingGroup();
   public object InstitutionGroup{get{return Institution==null?missingGroup:(object)Institution;}}
   public string DisplayBalance{get{return balanceCaption??Core.Money(Balance);}}
   public string AccountNote{get{return Type+(ShowInstitution&&Institution!=null?"    ·    "+Institution:"")+(ToReview==0?"":"    ·    "+ToReview+" to review");}}
   public string Display{get{return Name+"    "+DisplayBalance+(ToReview==0?"":"   ·   "+ToReview+" to review");}}
 }
 partial class ImportRow {
   public string Decision{get;set;} public long LinkedId;
   public string DecisionLabel{get{return LinkedId==0?Decision:Decision+" (#"+LinkedId+")";}}
   public event Action InclusionChanged; bool include; public bool Include{get{return include;}set{if(include==value)return;include=value;if(InclusionChanged!=null)InclusionChanged();}} public string Date{get;set;} public string Payee{get;set;} public decimal Amount{get;set;} public string Status{get;set;} public string ReviewLabel{get{return Status=="possible_duplicate"?"Possible duplicate":Status=="new"?"New":Status;}} public string Category{get;set;} public object Entry;
 }
 class Form : Window {
   Dictionary<string,Control> fields=new Dictionary<string,Control>(); StackPanel panel=new StackPanel{Margin=new Thickness(12)};
   public Form(string title) {Title=title;Width=480;SizeToContent=SizeToContent.Height;WindowStartupLocation=WindowStartupLocation.CenterOwner;ResizeMode=ResizeMode.NoResize;Content=panel;Foreground=Appearance.Get("Ink");DesktopType.WindowText(this);Background=Appearance.Get("Chrome");}
   public void Note(string text){panel.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,3)});}
   public void AddDate(string label,string value){Add(label,value,null,true);}
    public void Add(string label,string value,string[] options=null,bool date=false) {
      panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,8,0,3),FontWeight=FontWeights.SemiBold});
      if(options==null){TextBox t=date?new DateInput():new TextBox();t.Text=date?Core.DateText(value):value;t.Padding=new Thickness(3);t.MinHeight=24;System.Windows.Automation.AutomationProperties.SetName(t,label);fields[label]=t;panel.Children.Add(t);}
      else{var c=new ComboBox{ItemsSource=options,Text=value,IsEditable=true,Padding=new Thickness(3),MinHeight=24};c.SelectedItem=value;fields[label]=c;panel.Children.Add(c);}
   }
   public Control FieldControl(string label){return fields[label];}
   public string Val(string label) {Control c=fields[label];return c is DateInput?((DateInput)c).Text:c is TextBox?((TextBox)c).Text:((ComboBox)c).Text;}
   public void Finish(string label, Action save=null) {
      var b=new Button{Content=label,IsDefault=true,Margin=new Thickness(0,12,0,0),Padding=new Thickness(8,3,8,3),HorizontalAlignment=HorizontalAlignment.Right}; b.Click+=(s,e)=>{if(save==null){DialogResult=true;return;}try{save();Close();}catch(Exception ex){if(App.Smoke)throw;MessageBox.Show(this,ex.Message,Title,MessageBoxButton.OK,MessageBoxImage.Warning);}};var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};buttons.Children.Add(b);buttons.Children.Add(new Button{Content="Cancel",IsCancel=true,Padding=new Thickness(8,3,8,3),Margin=new Thickness(4,12,0,0)});panel.Children.Add(buttons);
   }
 }
 partial class MainWindow : Window {
   Brush ink=Appearance.Get("Ink"), primary=Appearance.Get("Accent"), border=Appearance.Get("Line");
   List<Account> accounts=new List<Account>(); ListBox list=new ListBox{MinWidth=120}; DataGrid register=new DataGrid();TextBlock header=new TextBlock();TextBlock registerDetails=new TextBlock();TabControl tabs=new WorkspaceTabs(); StackPanel home=new StackPanel();
   Grid calendar=new Grid();ForecastPlot graph=new ForecastPlot{Height=177};TextBlock explanation=new TextBlock{TextWrapping=TextWrapping.Wrap};TextBlock forecastSummary=new TextBlock(); ComboBox forecastAccount=new ComboBox{Width=155,DisplayMemberPath="Name",Margin=new Thickness(2)}; TextBox start=new TextBox{Text="2027-01-01",Width=116};TextBox opening=new TextBox{Text="2000.00",Width=112};TextBox buffer=new TextBox{Text="500.00",Width=95}; bool demo; DateTime? viewMonth; string forecastAnchor;
   StatusBarItem fileStatus=new StatusBarItem();
   Account Selected {get{return list.SelectedItem as Account;}}
   public MainWindow(bool isDemo){
      string windowFile=Core.Db;
      Closed+=(s,e)=>{StopCalendarWheel();if(Core.Db==windowFile)Core.StopEngine();};
      demo=isDemo;if(!demo){opening.Text=buffer.Text=cashBuffer.Text="0.00";start.Text=new DateTime(AkahuReader.Today.Year,AkahuReader.Today.Month,1).AddMonths(1).ToString("yyyy-MM-dd");}Title="Moneywork - "+(demo?"Synthetic demo":System.IO.Path.GetFileName(Core.Db));Width=Math.Min(1350,SystemParameters.WorkArea.Width);Height=Math.Min(870,SystemParameters.WorkArea.Height);WindowStartupLocation=WindowStartupLocation.CenterScreen;MinWidth=790;MinHeight=455;SnapsToDevicePixels=true;DesktopType.WindowText(this);Background=Appearance.Get("Chrome");Foreground=Appearance.Get("Ink");
      DockPanel root=new DockPanel{Background=Background};Content=root;Menu menu=new Menu();DockPanel.SetDock(menu,Dock.Top);root.Children.Add(menu);
      var file=new MenuItem{Header="_File"};menu.Items.Add(file);AddMenu(file,"New money file",()=>OpenFile(true,false));AddMenu(file,"Open money file",()=>OpenFile(false,false));AddMenu(file,"Open sample demo",()=>OpenFile(false,true));
      AddStartupOptions(file);
      AddMenu(file,"_Data and privacy...",OpenProtection);
      file.Items.Add(new Separator());AddMenu(file,"_Back up money file...",()=>SnapshotWindow.Open(this,false));
      AddMenu(file,"_Restore backup as copy...",()=>SnapshotWindow.Open(this,true));file.Items.Add(new Separator());AddMenu(file,"Exit",()=>Close());
      InstallProtection();InstallShortcuts();InstallWorkspaceMenus(menu);
      var status=new StatusBar();fileStatus.Content=demo?"Fictional household sample":"Local "+Core.Unit+" money file";status.Items.Add(fileStatus);status.Items.Add(backupWarning);DockPanel.SetDock(status,Dock.Bottom);root.Children.Add(status);

      tabs.Items.Add(new TabItem{Header="Budget",Content=Budget()});tabs.Items.Add(new TabItem{Header="Banking",Content=Banking()});tabs.Items.Add(new TabItem{Header="Cash-flow calendar",Content=Planning()});
      tabs.Items.Add(new TabItem{Header="Reports",Content=Reports()});tabs.Items.Add(new TabItem{Header="Overview",Content=new ScrollViewer{Content=home,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});InstallClassic(root);tabs.SelectionChanged+=(s,e)=>{if(e.OriginalSource==tabs){Safe(LeavePostingVisit);Safe(ChangePage);}if(e.OriginalSource==tabs && tabs.SelectedIndex==4)Safe(BuildHome);if(e.OriginalSource==tabs && tabs.SelectedIndex==2)Safe(EnterCalendar);if(e.OriginalSource==tabs && tabs.SelectedIndex==3)Safe(RefreshReport);if(e.OriginalSource==tabs && tabs.SelectedIndex==0)Safe(RefreshBudget);};
      var view=new MenuItem{Header="_View"};menu.Items.Add(view);AddMenu(view,"Regional settings...",EditRegionalSettings);AddMenu(view,"_Budget (Ctrl+B)",()=>tabs.SelectedIndex=0);AddMenu(view,"_Refresh (F5)",RefreshWorkspace);AddMenu(view,"_Banking",()=>tabs.SelectedIndex=1);AddMenu(view,"_Cash-flow calendar",()=>tabs.SelectedIndex=2);AddMenu(view,"_Report centre",OpenReportCentre,"Ctrl+R");
      AddMenu(view,"Search Moneywork",SearchMoneywork,"Ctrl+K");AddMenu(view,"Full screen",ToggleFullScreen,"F11");
      AddMenu(view,"_Find transactions",FindTransactions,"Ctrl+F");AddMenu(view,"Register filters...",RegisterFilters,"Ctrl+Shift+F");AddMenu(view,"Register layout...",RegisterLayout);InstallAccountGroups(view);
      AddMenu(view,"_Overview",()=>tabs.SelectedIndex=4);AddMenu(view,"Customize Overview...",CustomizeOverview);view.Items.Add(new Separator());AddMenu(view,"_Appearance...",AppearanceForm);
      AddMenu(view,"_Privacy mode",TogglePrivacy,"Ctrl+Shift+P");
      InstallProgrammeHelp(menu,this,()=>GuideTopic.Start);
      LoadAccounts();RestoreBudget();RestoreBudgetMonth();tabs.SelectedIndex=0;RefreshBudget();RefreshReminderFiles();if(!App.Smoke&&Selected!=null)tabs.SelectedIndex=4;RefreshBar();historyReady=true;Loaded+=(s,e)=>Safe(OfferSetup);
   }
   void AddMenu(MenuItem m,string title,Action action,string shortcut=""){var i=new MenuItem{Header=title,InputGestureText=shortcut};i.Click+=(s,e)=>Safe(action);m.Items.Add(i);}
   void RefreshWorkspace(){
      RefreshReminderFiles();
      int tab=tabs.SelectedIndex;
      // An external import can change both the grid and the account rail.
      // Rebind once without treating the refresh as a user account switch.
      if(tab==2||tab==3){
          long prior=Selected==null?0:Selected.Id;
          long variant=CurrentVariant==null?0:CurrentVariant.Id;
          rebuildingNavigation=true;
          try{LoadAccounts();}
          finally{rebuildingNavigation=false;}
          if(Selected!=null){
              forecastAccount.SelectedItem=Selected;
              if(Selected.Id!=prior||budgetCalendar.IsChecked==true)
                  opening.Text=(Selected.Balance/100m).ToString("0.00",CultureInfo.InvariantCulture);
              LoadVariants(Selected.Id==prior?variant:0);
          }
          if(tab==2)RefreshForecast();
          return;
      }
      LoadAccounts();if(tab==6)ShowAssets();else if(tab==5)ShowInvestments();
   }
   void Safe(Action a){try{a();}catch(Exception e){if(App.Smoke)throw;MessageBox.Show(this,e.Message,"Moneywork",MessageBoxButton.OK,MessageBoxImage.Warning);}}
   Button Btn(string text,Action click){var b=new Button{Content=text,Margin=new Thickness(2),Padding=new Thickness(7,3,7,3),MinHeight=25};b.Click+=(s,e)=>Safe(click);return b;}
   TextBlock Label(string text,double size=0){return new TextBlock{Text=text,FontSize=size==0?DesktopType.Body:size,Margin=new Thickness(4),VerticalAlignment=VerticalAlignment.Center};}
   DataGrid GridBase(){return new DataGrid{AutoGenerateColumns=true,IsReadOnly=true,AlternatingRowBackground=Appearance.Get("Stripe"),RowHeight=DesktopType.Row,EnableRowVirtualization=true,EnableColumnVirtualization=true,HeadersVisibility=DataGridHeadersVisibility.All,CanUserAddRows=false,CanUserDeleteRows=false,SelectionMode=DataGridSelectionMode.Single,GridLinesVisibility=DataGridGridLinesVisibility.All,VerticalGridLinesBrush=Appearance.Get("Line"),HorizontalGridLinesBrush=Appearance.Get("Line"),Background=Appearance.Get("Paper")};}
   // With item scrolling, ScrollIntoView alone may leave an already realized
   // selection outside a newly shortened viewport. Count whole visible rows.
   void RevealItem(ItemsControl listView,int index,bool keepLastSummary=false){
      if(index<0)return;
      var scroll=VisualControls<ScrollViewer>(listView).FirstOrDefault();
      if(scroll==null||!scroll.CanContentScroll||VirtualizingPanel.GetScrollUnit(listView)!=ScrollUnit.Item)return;
      double rows=Math.Floor(scroll.ViewportHeight);
      if(rows<1)return;
      int end=index+1;
      if(keepLastSummary&&rows>=2&&end==listView.Items.Count-1)end++;
      if(index<scroll.VerticalOffset)scroll.ScrollToVerticalOffset(index);
      else if(end>scroll.VerticalOffset+rows)scroll.ScrollToVerticalOffset(end-rows);
   }
   void ApplyLedgerSurface(DataGrid grid){
      grid.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=FindResource("MWLedgerScroll");
      grid.GridLinesVisibility=DataGridGridLinesVisibility.None;
      var cell=new Style(typeof(DataGridCell),(Style)FindResource(typeof(DataGridCell)));
      cell.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(0)));
      grid.CellStyle=cell;
   }
   UIElement Banking(){
      var right=new DockPanel{Margin=new Thickness(6,4,5,0)};
      BuildRegisterHeader(right);
      var ledgerFrame=new Border{BorderThickness=new Thickness(1),BorderBrush=Appearance.Get("Line"),Background=Appearance.Get("Paper")};
      var ledgerBody=new DockPanel{VerticalAlignment=VerticalAlignment.Top};ledgerFrame.Child=ledgerBody;var entryLink=InlineHost();DockPanel.SetDock(entryLink,Dock.Bottom);ledgerBody.Children.Add(entryLink);
      register=GridBase();InstallRegisterCommands();register.SelectionMode=DataGridSelectionMode.Extended;register.AutoGenerateColumns=false;
      register.HeadersVisibility=DataGridHeadersVisibility.Column;register.EnableColumnVirtualization=false;
      AddColumn(register,"Date","Date",120,false);
      // Use explicit widths here. A star column can shrink every adjacent
      // field to the 20 DIP minimum on first layout, breaking draft alignment.
      register.Columns.Add(new DataGridTemplateColumn{Header="Payee / description",SortMemberPath="Payee",Width=200,CellTemplate=(DataTemplate)FindResource("MWMerchant")});
      register.Columns.Add(new DataGridTemplateColumn{Header="Category",SortMemberPath="Category",Width=172,CellTemplate=(DataTemplate)FindResource("MWCategoryTag")});
      AddColumn(register,"Payment","Payment",90,true);AddColumn(register,"Deposit","Deposit",90,true);
      AddColumn(register,"Balance","Balance",106,true);
      register.Columns.Add(new DataGridTemplateColumn{Header="Status",SortMemberPath="State",Width=78,
          CellTemplate=(DataTemplate)FindResource("MWBankStatus")});
      AddColumn(register,"Memo","Memo",160,false);
      ApplyLedgerSurface(register);
      ConfigureRegister();InstallRowEdit();InstallDetails(right);
      register.SelectionChanged+=(s,e)=>{if(e.OriginalSource==register){UpdateRegisterDetails();UpdateInspector();}};
      register.BorderThickness=new Thickness(0);var rows=new Grid();rows.Children.Add(register);rows.Children.Add(noMatches);ledgerBody.Children.Add(rows);right.Children.Add(ledgerFrame);list.SelectionChanged+=(s,e)=>Safe(()=>{if(rebuildingNavigation)return;LoadRegister();if(Selected!=null){if(postingVisit!=null&&postingVisit.Destination!=Selected.Id)postingVisit=null;if(forecastAccount.SelectedItem!=Selected)forecastAccount.SelectedItem=Selected;opening.Text=(Selected.Balance/100m).ToString("0.00",CultureInfo.InvariantCulture);LoadVariants(variantAccount==Selected.Id&&CurrentVariant!=null?CurrentVariant.Id:0);RefreshForecast();}});return right;
   }
      void AddColumn(DataGrid dg,string title,string path,DataGridLength width,bool money){
       var binding=new Binding(path);if(path=="Date"||path=="Start"||path=="End"||path=="Due")binding.Converter=new RegionalDateConverter();if(money){binding.StringFormat="C2";binding.ConverterCulture=Core.MoneyCulture;binding.TargetNullValue="";}
       var col=new DataGridTextColumn{Header=title,Binding=binding,Width=width,SortMemberPath=path};
       col.ElementStyle=DesktopType.Role(money?"MWCellMoney":"MWCellText");
       if(money)col.HeaderStyle=DesktopType.Role("MWNumberHeader");
       dg.Columns.Add(col);
   }
   void LoadAccounts(){
      ReadCategories();
      long keep=Selected==null?0:Selected.Id;
      accounts=Core.Arr(Core.Call(Core.Req("accounts"))).Select(o=>{var a=Core.Dict(o);return new Account{Id=Core.Num(a["id"]),Name=(string)a["Name"],Type=(string)a["Type"],Institution=(string)a["institution"],ToReview=Core.Num(a["ToReview"]),Balance=Core.Num(a["Balance"])};}).ToList();
      BindAccounts();forecastAccount.ItemsSource=accounts;list.SelectedItem=accounts.FirstOrDefault(a=>a.Id==keep)??accounts.FirstOrDefault();
      RefreshBar();BuildHome();if(tabs.SelectedIndex==0)RefreshBudget();if(tabs.SelectedIndex==3)RefreshReport();

      LoadRegister();
   }
      GroupBox Section(string title,UIElement content){return new GroupBox{Header=title,Content=content,Margin=new Thickness(6),Padding=new Thickness(10),FontSize=DesktopType.Pane,FontWeight=FontWeights.SemiBold,Foreground=ink,BorderBrush=border,Background=Appearance.Get("Paper")};}
   void RequireAccount(){if(Selected==null)throw new Exception("Add or select an account first.");}
   void LoadRegister(){
      if(Selected==null){
          SetRegisterAccount(null);header.ToolTip=null;header.Text="Add your first account";postedLabel.Text="";
          register.ItemsSource=null;ApplySearch();return;
      }
      var data=Core.Dict(Core.Call(Core.Req("register","id",Selected.Id,"with_revision",true)));
      registerRevision=Core.Num(data["revision"]);
      SetRegisterAccount(Selected);
      header.Text=Selected.Name;header.ToolTip=Selected.Name;
      postedLabel.Text="Posted balance   "+Core.Money(data["balance"]);
      var sort=register.Columns.FirstOrDefault(c=>c.SortDirection.HasValue)??register.Columns[0];
      var dir=sort.SortDirection??ListSortDirection.Ascending;
      register.ItemsSource=Core.Arr(data["rows"]).Select(o=>{
          var a=Core.Dict(o);
          return new Row{
              BankPayee=a.ContainsKey("BankPayee")?(string)a["BankPayee"]:null,
              Tags=a.ContainsKey("Tags")?(string)a["Tags"]:"",Matched=a.ContainsKey("Matched")?(string)a["Matched"]:null,
              BankCleared=a.ContainsKey("BankCleared")&&(bool)a["BankCleared"],Flagged=a.ContainsKey("Flagged")&&(bool)a["Flagged"],
              NeedsReview=(bool)a["NeedsReview"],StatementReviewed=(bool?)a["StatementReviewed"],
              Memo=(string)a["Memo"],Id=Core.Num(a["Id"]),Kind=(string)a["Kind"],Cleared=(string)a["Cleared"],
              Peer=Core.Num(a["Peer"]),PeerName=(string)a["PeerName"],ReviewLink=(bool)a["ReviewLink"],
              SplitCategories=Core.Arr(a["SplitCategories"]).Cast<string>().ToArray(),Date=(string)a["Date"],
              Payee=(string)a["Payee"],PayeeKey=(string)a["PayeeKey"],Category=(string)a["Category"],
              Payment=Core.Num(a["Payment"])==0?(decimal?)null:Core.Num(a["Payment"])/100m,
              Deposit=Core.Num(a["Deposit"])==0?(decimal?)null:Core.Num(a["Deposit"])/100m,
              Balance=Core.Num(a["Balance"])/100m
          };
      }).ToList();
      postedLabel.Text+="    ·    "+Core.DateText(register.ItemsSource.Cast<Row>().Select(r=>r.Date).LastOrDefault());
      ApplyRegisterSort(sort,dir);ApplySearch();
   }
   void NewEntry(){OpenInline();}
   void Categorise(){
      var editor=CategoryEditor();
      if(App.Smoke)smokeCategoryEditor=editor;else editor.ShowDialog();
   }
   Form CategoryEditor(){
      RequireAccount();var rows=register.SelectedItems.Cast<Row>().ToList();
      if(rows.Count==0||rows.Any(r=>!r.CanCategorise))throw new Exception("Select ordinary transactions. Edit an existing split in the split editor.");
      var f=new Form("Categorise "+rows.Count+" transaction"+(rows.Count==1?"":"s"));if(IsLoaded)f.Owner=this;
      long account=Selected.Id,revision=registerRevision;
      var first=rows[0];
      if(rows.Count==1){
          f.Note(Core.DateText(first.Date)+"   ·   "+first.Payee+"   ·   "+((first.Deposit??0)-(first.Payment??0)).ToString("C2",Core.MoneyCulture));
          if(!String.IsNullOrWhiteSpace(first.Memo))f.Note(first.Memo);
      }else f.Note("The same category will apply to all "+rows.Count+" selected transactions.");
      if(rows.Any(r=>r.Cleared!=null))f.Note("The amount and date stay fixed. The statement stays reconciled.");
      if(rows.Any(r=>r.StatementReviewed==false))f.Note("You can check the bank entry separately after choosing a category.");
      var common=rows.All(x=>x.Category==first.Category)&&!first.MissingCategory?first.Category:"";
      f.Add("Category",common,Categories.Where(c=>c!="Uncategorised"&&c!="Transfer").ToArray());
      var categoryBox=(ComboBox)f.FieldControl("Category");
      f.Loaded+=(s,e)=>categoryBox.Focus();
      var choices=new List<string>{"This selection only","Suggest this category for these payees"};
      if(rows.Count==1)choices.Add("Create rule from this transaction");
      f.Add("Future imports","This selection only",choices.ToArray());
      f.Finish("_Apply",()=>{
          string category=f.Val("Category").Trim();
          if(category==""||category.Equals("Uncategorised",StringComparison.OrdinalIgnoreCase))throw new Exception("Choose or type a category before applying.");
          if(Selected==null||Selected.Id!=account)throw new Exception("The selected account changed. Choose the transactions again.");
          bool remember=f.Val("Future imports")=="Suggest this category for these payees";
          if(rows.Count==1&&!remember&&!category.Equals(first.Category,StringComparison.OrdinalIgnoreCase))
              AccountAction(account,"correct_review_group","entry_ids",new[]{first.Id},"payee",first.Payee,"previous",first.Category,
                  "income",first.Deposit.HasValue,"category",category,"expected_revision",revision,"approve",true);
          else Core.Call(Core.Req("categorize_selected","remember",remember,"id",account,"entry_ids",rows.Select(x=>x.Id).ToArray(),"category",category));
          LoadAccounts();
          if(f.Val("Future imports")=="Create rule from this transaction"){
              string picked=f.Val("Category");f.Closed+=(s,e)=>Safe(()=>EditFromRow(rows[0],picked));
          }
      });return f;
   }
   void Transfer(){RegisterEntry(true); }
   void CheckBalance(){StatementWindow().ShowDialog();}
   static string ReadStatement(string file){
      var bytes=File.ReadAllBytes(file);
      bool csv=String.Equals(System.IO.Path.GetExtension(file),".csv",StringComparison.OrdinalIgnoreCase);
      var marker=Encoding.ASCII.GetString(bytes,0,Math.Min(bytes.Length,256));
      if(!csv&&marker.IndexOf("CHARSET:1252",StringComparison.OrdinalIgnoreCase)>=0)return Encoding.GetEncoding(1252).GetString(bytes);
      try{
          using(var sr=new StreamReader(new MemoryStream(bytes),new UTF8Encoding(false,csv),true))return sr.ReadToEnd();
      }catch(DecoderFallbackException){
          if(!csv)throw;
          return Encoding.GetEncoding(1252).GetString(bytes);
      }
   }
   string ChooseDateOrder(){
      var f=new Form("QIF date convention"){Owner=this};f.Add("Date order","Detect only if unambiguous",new[]{"Detect only if unambiguous","Day / Month / Year","Month / Day / Year"});f.Finish("Preview");
      if(f.ShowDialog()!=true)return null;string v=f.Val("Date order");return v=="Day / Month / Year"?"dmy":v=="Month / Day / Year"?"mdy":"auto";
   }
   Window PreviewWindow(string label,string format,string raw,string order,object mapping=null){
      RequireAccount();
      if((format=="ofx"||format=="qfx")&&Core.Dict(Assistant("asb_status")["status"])["mapping"]!=null)
          return BankImportWindow(Selected.Id,new Dictionary<string,object>{{"source","ofx"},{"format",format},{"text",raw},{"source_name",label}});
      return CompareStatement(Selected.Id,label,format,raw,order,mapping);
   }
   void Import(){
      RequireAccount();
      string file=smokeImportFile;
      if(!App.Smoke){
          var f=new OpenFileDialog{Filter="Bank statements and screenshots|*.ofx;*.qfx;*.qif;*.csv;*.png;*.jpg;*.jpeg;*.bmp|Statements|*.ofx;*.qfx;*.qif;*.csv|Screenshots|*.png;*.jpg;*.jpeg;*.bmp",Multiselect=true};
          if(f.ShowDialog()!=true)return;
          var images=f.FileNames.Where(IsBankImage).ToArray();
          var statements=f.FileNames.Except(images).ToArray();
          if(statements.Length>1||images.Length>10)throw new Exception("Choose one statement and up to ten screenshots for the same account.");
          if(images.Length>0){
              long account=Selected.Id;
              if(statements.Length==1)ImportStatement(statements[0]);
              if(Selected!=null&&Selected.Id==account)BankScreens(images);
              return;
          }
          file=f.FileName;
      }
      if(IsBankImage(file)){BankScreens(new[]{file});return;}
      ImportStatement(file);
   }
   void ImportStatement(string file){
      if(new FileInfo(file).Length>3*1024*1024)throw new Exception("Import limit is 3 MiB per file.");
      string format=System.IO.Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
      string order=format=="qif"&&!App.Smoke?ChooseDateOrder():"auto";if(order==null)return;
      var raw=ReadStatement(file);var name=System.IO.Path.GetFileName(file);object previous=null;
      while(true){
          var map=format=="csv"?ChooseCsv(this,name,raw,previous):null;
          if(format=="csv"&&map==null)return;
          var preview=PreviewWindow(name,format,raw,order,map);
          if(App.Smoke){smokeImport=preview;return;}
          preview.ShowDialog();
          if(!Equals(preview.Tag,"remap"))return;
          previous=map;
      }
   }
      class ScheduleRow {
     public long Id{get;set;} public string Category{get;set;} public string Source{get;set;} public string Name{get;set;} public string Start{get;set;} public string End{get;set;} public string Frequency{get;set;} public decimal Amount{get;set;}
   }
   List<ScheduleRow> ReadSchedules(){
      return Core.Arr(Core.Call(Core.Req("bills","id",Selected.Id))).Select(o=>{var d=Core.Dict(o);return new ScheduleRow{Category=(string)d["category"],Source=(string)d["source"],Id=Core.Num(d["id"]),Name=(string)d["name"],Start=(string)d["start"],End=(string)d["end"],Frequency=Equals(d["frequency"],"monthly_previous_weekday")?"Monthly (previous weekday)":(string)d["frequency"],Amount=Core.Num(d["cents"])/100m};}).ToList();
   }
   Form BillEditor(Window owner,ScheduleRow row){
      var f=new Form(row==null?"New bill or deposit":"Edit bill or deposit");if(owner.IsLoaded)f.Owner=owner;
      f.Add("Description",row==null?"":row.Name);f.AddDate("First date",row==null?start.Text:row.Start);
      f.AddDate("Final date (optional)",row==null?"":row.End??"");f.Add("Frequency",row==null?"once":row.Frequency,new[]{"once","weekly","fortnightly","monthly","Monthly (previous weekday)","annual"});
      f.Add("Amount (negative for bill)",row==null?Core.LocalAmount("0.00"):row.Amount.ToString("0.00",Core.MoneyCulture));
      f.Add("Budget category",row==null?"Uncategorised":row.Category,Categories.Concat(new[]{"Transfer"}).ToArray());
      f.Finish("_Save",()=>{Core.Call(Core.Req("save_bill","category",f.Val("Budget category"),"id",Selected.Id,"bill_id",row==null?0:row.Id,"source",row==null?"once":row.Source,"name",f.Val("Description"),"start",f.Val("First date"),"end",f.Val("Final date (optional)"),"frequency",f.Val("Frequency")=="Monthly (previous weekday)"?"monthly_previous_weekday":f.Val("Frequency"),"amount",Core.ExactAmount(f.Val("Amount (negative for bill)"))));RefreshReminderAccount(Selected.Id);});
      return f;
   }
   Window ScheduleWindow(){
      RequireAccount();
      var w=new Window{Title="Bills and deposits - "+Selected.Name,Width=850,Height=430,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome")};if(IsLoaded)w.Owner=this;
      var panel=new DockPanel{Margin=new Thickness(8),Background=Appearance.Get("Chrome")};w.Content=panel;
      var help=Label("Forecast only · No automatic postings");help.TextWrapping=TextWrapping.Wrap;help.Foreground=Appearance.Get("Muted");
      var dg=GridBase();ApplyLedgerSurface(dg);dg.HeadersVisibility=DataGridHeadersVisibility.Column;dg.AutoGenerateColumns=false;dg.RowHeight=Double.NaN;dg.MinRowHeight=DesktopType.Row;
      AddColumn(dg,"Description","Name",new DataGridLength(1,DataGridLengthUnitType.Star),false);dg.Columns[0].MinWidth=150;
      AddColumn(dg,"First date","Start",94,false);AddColumn(dg,"Final date","End",94,false);
      AddColumn(dg,"Frequency","Frequency",185,false);AddColumn(dg,"Category","Category",130,false);AddColumn(dg,"Amount","Amount",120,true);
      var wrap=new Style(typeof(TextBlock),DesktopType.Role("MWCellText"));
      wrap.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap));
      foreach(var i in new[]{0,3,4})((DataGridTextColumn)dg.Columns[i]).ElementStyle=wrap;
      Action load=()=>{dg.ItemsSource=ReadSchedules();RefreshForecast();BuildHome();};
      var buttons=DesktopChrome.Bar();
      var actions=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(actions,Dock.Right);buttons.Children.Add(actions);
      buttons.Children.Add(DesktopType.Text("MWDialogTitle","Bills and deposits"));
      actions.Children.Add(DesktopChrome.Tool(Btn("New...",()=>{BillEditor(w,null).ShowDialog();load();}),DesktopChrome.Add,"New forecast schedule"));
      actions.Children.Add(DesktopChrome.Tool(Btn("Edit...",()=>{var row=dg.SelectedItem as ScheduleRow;if(row!=null){BillEditor(w,row).ShowDialog();load();}}),DesktopChrome.Edit,"Edit selected schedule"));
      actions.Children.Add(DesktopChrome.Tool(Btn("Reminder…",()=>{
          var row=dg.SelectedItem as ScheduleRow;
          if(row==null||row.Amount>=0){help.Text="Choose an outgoing bill for reminders.";return;}
          ReminderEditor(w,Selected.Id,row.Source,row.Id,()=>help.Text=reminderIssue==""?ReminderMode:reminderIssue);
      }),DesktopChrome.Bell,"Edit an outgoing bill reminder"));actions.Children.Add(Btn("Remove",()=>{var row=dg.SelectedItem as ScheduleRow;if(row==null)return;if(MessageBox.Show(w,"Remove this forecast schedule? Actual transactions are unaffected.","Remove schedule",MessageBoxButton.YesNo)==MessageBoxResult.Yes){Core.Call(Core.Req("remove_bill","id",Selected.Id,"bill_id",row.Id,"source",row.Source));RefreshReminderAccount(Selected.Id);load();}}));
      DockPanel.SetDock(buttons,Dock.Top);panel.Children.Add(buttons);
      var close=Btn("Close",()=>w.Close());close.IsCancel=true;
      var foot=new DockPanel();DockPanel.SetDock(close,Dock.Right);foot.Children.Add(close);foot.Children.Add(help);
      DockPanel.SetDock(foot,Dock.Bottom);panel.Children.Add(foot);panel.Children.Add(dg);dg.ItemsSource=ReadSchedules();return w;
   }
   void ManageSchedules(){ScheduleWindow().ShowDialog();}

   object[] baseDays=new object[0],scenarioDays=new object[0];long limit;
   long ParseCents(string s){return checked((long)(decimal.Parse(Core.ExactAmount(s),CultureInfo.InvariantCulture)*100));}
   void EditRegionalSettings(){
      if(inlineDraft!=null)throw new InvalidOperationException("Finish or cancel the transaction before changing regional settings.");
      FileFormats selected=null;
      App.CurrencyWindow((code,f)=>selected=f,true).ShowDialog();
      if(selected==null||selected.Key==Core.Formats.Key)return;
      var previous=Core.Formats;
      Core.Call(Core.Req("save_regional_settings","formats",selected));
      Core.UseUnit(Core.Unit,selected);
      try{ReopenWorkspace(demo);}
      catch{
          Core.UseUnit(Core.Unit,previous);
          Core.Call(Core.Req("save_regional_settings","formats",previous));throw;
      }
   }
   void ReopenWorkspace(bool sample){
      var next=new MainWindow(sample);
      next.Show();Application.Current.MainWindow=next;Close();
   }
   void OpenFile(bool create,bool sample){
      string oldFile=Core.Db,oldUnit=Core.Unit;var oldFormats=Core.Formats;
      if(!App.ChooseFile(create,sample))return;
      // WPF captures the culture in each binding when a grid is built.
      if(Core.Unit!=oldUnit||Core.Formats.Key!=oldFormats.Key||Core.Db!=oldFile){
          try{ReopenWorkspace(sample);}
          catch{Core.Db=oldFile;Core.UseUnit(oldUnit,oldFormats);throw;}
          return;
      }
      historyReady=false;previousPages.Clear();backLink.IsEnabled=false;allEntries.Content=holdings.Content=debts.Content=null;setupOffer.Visibility=Visibility.Collapsed;if(inAnnual)LeaveAnnual();CloseInline(false);paydays.Clear();automaticCutoffs.Clear();HideInspector();list.SelectedItem=null;selectedDate=null;calendarVisited=false;demo=sample;foldedAnnual.Clear();fileStatus.Content=demo?"Fictional household sample":"Local "+Core.Unit+" money file";Title="Moneywork - "+(demo?"Synthetic demo":System.IO.Path.GetFileName(Core.Db));budgetCalendar.IsChecked=false;variantAccount=0;budgetMonth.Text=(demo?new DateTime(2027,1,1):AkahuReader.Today).ToString("yyyy-MM");asOf.Text=demo?"2027-01-05":AkahuReader.Today.ToString("yyyy-MM-dd");LoadAccounts();RestoreBudget();RestoreBudgetMonth();tabs.SelectedIndex=0;RefreshBudget();RefreshReminderFiles();if(Selected!=null)tabs.SelectedIndex=4;historyReady=true;OfferSetup();}
   public string SmokeSummary(){return forecastSummary.Text;} public void RenderTo(string path){RenderElement((FrameworkElement)Content,path,1350,830);}
public static void RenderElement(FrameworkElement root,string path,int width,int height,double dpi=96){root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(width*dpi/96),(int)Math.Ceiling(height*dpi/96),dpi,dpi,PixelFormats.Pbgra32);bmp.Render(root);var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));using(var file=File.Create(path)){png.Save(file);}}
public void ExerciseNative(string folder){
   ExerciseSetup(folder);
   tabs.SelectedIndex=2;budgetCalendar.IsChecked=false;ExerciseScenario(folder);RenderTo(System.IO.Path.Combine(folder,"02-calendar.png"));
   var day=calendar.Children.OfType<Button>().First(b=>Grid.GetRow(b)==2&&Grid.GetColumn(b)==6);day.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(!explanation.Text.Contains("2027-01-10")||!explanation.Text.Contains("-$200.00"))throw new Exception("Calendar click did not select correct day.");

   string csv="Date,Unique Id,Payee,Amount\n2027/01/02,sample-1,Example groceries,-25.00\n2027/01/03,sample-2,Example power,-100.00\n2027/01/04,sample-3,Example income,500.00\n";
   var preview=PreviewWindow("Fictional statement.csv","csv",csv,"auto");RenderElement((FrameworkElement)preview.Content,System.IO.Path.Combine(folder,"03-import.png"),1080,620);preview.Close();
   var result=Core.Dict(Core.Call(Core.Req("statement_preview","id",Selected.Id,"format","csv","text",csv,"date_order","auto")));
   var r=Core.Arr(result["rows"]).Select(o=>Core.Dict(o)["entry"]).ToArray();Core.Call(Core.Req("commit","id",Selected.Id,"entries",r));var reg=Core.Dict(Core.Call(Core.Req("register","id",Selected.Id)));foreach(var rr in Core.Arr(reg["rows"]).Select(Core.Dict).Where(row=>Core.Num(row["Id"])>0)){string p=(string)rr["Payee"];Core.Call(Core.Req("categorize","id",Selected.Id,"entry_id",Core.Num(rr["Id"]),"category",p.Contains("groceries")?"Household / Groceries":p.Contains("power")?"Household / Power":"Income / Salary"));}LoadAccounts();tabs.SelectedIndex=1;RenderTo(System.IO.Path.Combine(folder,"04-register.png"));
   ExerciseStatement(folder);
   search.Text="groceries";if(register.Items.Count!=1)throw new Exception("Register search failed");search.Clear();if(register.Items.Count!=4)throw new Exception("Register count wrong");register.SelectedIndex=1;tabs.SelectedIndex=4;RenderTo(System.IO.Path.Combine(folder,"05-home.png"));
   Core.Call(Core.Req("save_schedule","id",Selected.Id,"schedule_id",0,"name","Example monthly bill","start","2027-01-31","end","2027-03-31","frequency","monthly","amount","-100.00"));
   var once=ReadSchedules().First(x=>x.Source=="once");var editor=BillEditor(this,once);((TextBox)editor.FieldControl("Description")).Text="Fictional booking";Click(editor,"_Save");if(ReadSchedules().Single(x=>x.Source=="once" && x.Id==once.Id).Name!="Fictional booking")throw new Exception("One-time bill edit failed");
   var sched=ScheduleWindow();RenderElement((FrameworkElement)sched.Content,System.IO.Path.Combine(folder,"06-schedules.png"),820,390);sched.Close();
   tabs.SelectedIndex=2;opening.Text="2000.00";RefreshForecast();if(!forecastSummary.Text.Contains("Closing $1,750.00"))throw new Exception("Recurring bill was not reflected in forecast");ExerciseReport(folder);ExerciseReceipt(folder);ExerciseBudgetJourney(folder);ExerciseHousehold(folder);ExerciseCapture(folder);ExerciseTransferReview(folder);ExerciseLoan(folder);
}
 }
 partial class App {
   public static bool Smoke;
   [STAThread] public static void Main(string[] args){
     // A notification click can only open Welcome. Never take commands or file names from a URI.
     if(args.Any(arg=>arg.StartsWith("moneywork-bills:",StringComparison.OrdinalIgnoreCase)))args=new[]{"--welcome"};
     if(args.Length>0&&args[0]=="--smoke-appearance"){ProbeAppearance(args);return;}
     if(args.Length==1 && args[0]=="--local-ocr"){DocumentReader.Worker();return;}
     // Let WPF use Direct3D on capable local displays. Keep software rendering
     // for remote sessions, lower tiers and the explicit recovery option.
     if(args.Contains("--software")||SystemParameters.IsRemoteSession||RenderCapability.Tier<0x20000||
        (args.Contains("--smoke")&&args.Last()!="graphics")||
        File.Exists(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"software-rendering.txt")))
         System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
     args=args.Where(arg=>arg!="--software").ToArray();
     Smoke=args.Contains("--smoke");var app=new Application();if(Smoke){app.ShutdownMode=ShutdownMode.OnExplicitShutdown;try{
       Appearance.Initialize(app);
       if(args.Length>3 && !(args.Length==5 && args[4]=="native")){
           if(args.Length==5 && args[4]=="csv-mapping"){
               MainWindow.ExerciseCsvMapping(args[3]);
               File.WriteAllText(args[1],"PASS CSV setup, cancel, custom split columns, memo, encoding, layout reuse and duplicate review");return;
           }
           if(args.Length==5 && args[4]=="currency"){
               MainWindow.ExerciseCurrency(args[3]);
               File.WriteAllText(args[1],"PASS six file currencies, regional settings, date order, example import, holiday options and reopen");return;
           }
           if(args.Length==5 && args[4]=="quickstart"){
               MainWindow.ExerciseQuickstart(args[3]);
               File.WriteAllText(args[1],"PASS welcome, fictional household, statement import and reopen");return;
           }
           if(args.Length==5&&args[4]=="streamlined"){
               NewSample("sample_household");var check=new MainWindow(true);
               try{check.ExerciseStreamlined(args[3]);}finally{check.Close();}
               File.WriteAllText(args[1],"PASS budget and report navigation, read-only checks and layouts");return;
           }
           if(args.Length==5&&args[4]=="suite"){
               NewSample("sample_household");var suite=new MainWindow(true);
               try{suite.ExerciseSuite(args[3]);}finally{suite.Close();}
               File.WriteAllText(args[1],"PASS household dashboard and reporting workflows");return;
           }
           if(args.Length==5 && args[4]=="statement-inbox"){
               MainWindow.ExerciseInbox(args[3]);File.WriteAllText(args[1],"PASS account inbox, review, close and reopen");return;
           }
           if(args.Length==5 && args[4]=="intelligent"){
               MainWindow.ExerciseIntelligent(args[3]);File.WriteAllText(args[1],"PASS local statement review, bulk and keyboard choices, saved clearance, reconciliation, replay, rules and spending room");return;
           }
           if(args.Length==5 && args[4]=="programme"){
               MainWindow.ExerciseProgramme(args[3]);File.WriteAllText(args[1],"PASS Cash Flow Programme, project wizard, help navigation, context menus, draft safety, scheduling, scenarios and actuals");return;
           }
           if(args.Length==5 && args[4]=="cashflow"){
               MainWindow.ExerciseCashPlanner(args[3]);File.WriteAllText(args[1],"PASS cash flow forecast and comparisons");return;
           }
           if(args.Length==5 && (args[4]=="assets" || args[4]=="assets-reopen")){
               MainWindow.ExerciseAssets(args[3],args[4]=="assets-reopen");
               File.WriteAllText(args[1],"PASS property, two secured debts, evidence spread, equity, missing and stale values, principal allocation, budget interest and agent parity");return;
           }
           if(args.Length==5 && args[4]=="worth-history"){
               MainWindow.ExerciseWorthHistory(args[3]);File.WriteAllText(args[1],"PASS net worth history and drill-down");return;
           }
           if(args.Length==5 && args[4]=="categories"){
               MainWindow.ExerciseCategories(args[3]);File.WriteAllText(args[1],"PASS categories, working budget and activity reports");return;
           }
           if(args.Length==5 && new[]{"year-create","year-correct","year-reopen","year-versions","year-read","year-pay","year-pay-read","year-compare-create","year-compare","year-compare-read"}.Contains(args[4])){
                MainWindow.YearReviewJourney(args[3],args[4]);
                File.WriteAllText(args[1],"PASS "+args[4]+" through native controls");return;
           }
           if(args.Length==5 && args[4]=="workspace"){
               NewSample("sample_household");MainWindow.CheckWorkspace(args[3]);File.WriteAllText(args[1],"PASS Appearance, planning, reports and calendar");return;
           }
           if(args.Length==5 && args[4]=="household"){
               MainWindow.ExerciseAccountDates(args[3]);File.WriteAllText(args[1],"PASS Dated household variants");return;
           }
           if(args.Length==5 && args[4]=="welcome"){
               CheckWelcomeSample(args[3]);File.WriteAllText(args[1],"PASS Welcome sample and household workflows");return;
           }
           if(args.Length==5 && args[4]=="repayment"){
               MainWindow.ExerciseComponents(args[3]);
               File.WriteAllText(args[1],"PASS separate loan debit and lender credit, replay, evidence, year bridge and reopen");return;
           }
           if(args.Length==5 && args[4]=="classic"){
               NewSample("sample_household");MainWindow.ExerciseClassic(args[3]);
               File.WriteAllText(args[1],"PASS Home edit, refreshed date and low, calendar, Back, register density, annual views and restart");return;
           }
           if(args.Length==5 && args[4]=="row-entry"){
               MainWindow.ExerciseInline(args[3]);File.WriteAllText(args[1],"PASS row-entry");return;
           }
           if(args.Length==5 && args[4]=="second-drop"){
                MainWindow.SecondDropJourney(args[3]);
                File.WriteAllText(args[1],"PASS second-drop through native controls");return;
           }
           if(args.Length==5 && args[4]=="starter"){
                MainWindow.StarterJourney(args[3]);
                File.WriteAllText(args[1],"PASS starter through native controls");return;
           }
           if(args.Length==5 && args[4]=="merchants"){
                MainWindow.MerchantJourney(args[3]);
                File.WriteAllText(args[1],"PASS merchants through native controls");return;
           }
           if(args.Length==5 && args[4]=="dates"){
                MainWindow.DateJourney(args[3]);
                File.WriteAllText(args[1],"PASS dates through native controls");return;
            }
            if(args.Length==5 && (args[4]=="institutions"||args[4]=="institution-copy"||args[4]=="institution-legacy")){
               MainWindow.InstitutionJourney(args[3],args[4]);
               File.WriteAllText(args[1],"PASS "+args[4]+" through native controls");return;
           }
           if(args.Length==5 && args[4]=="range"){
               MainWindow.ExercisePaydayCalendar(args[3]);
               File.WriteAllText(args[1],"PASS calendar preview, inclusive ranges, zoom, scope, posted sources and read-only hash");return;
           }
           if(args.Length==5 && args[4]=="whatif"){
               MainWindow.ExerciseWhatIf(args[3]);
               File.WriteAllText(args[1],"PASS What-if workbench, date replacement and reopen");return;
           }
           if(args.Length==5 && args[4]=="hierarchy"){
               MainWindow.ExerciseHierarchy(args[3]);
               File.WriteAllText(args[1],"PASS annual hierarchy, scopes, focus and register");return;
           }
           if(args.Length==5 && args[4]=="weekly"){
               MainWindow.ExerciseWeeklyReview(args[3]);
               File.WriteAllText(args[1],"PASS weekly inbox, evidence, scoped sources and read-only navigation");return;
           }
           if(args.Length==5 && args[4]=="reminders"){
               MainWindow.ExerciseReminders(args[3]);
               File.WriteAllText(args[1],"PASS Upcoming bills, Windows payload and dry queue");return;
           }
           if(args.Length==5 && args[4]=="payday"){
               MainWindow.ExerciseCashConfidence(args[3]);
               File.WriteAllText(args[1],"PASS Reviewed, stale and delayed payday");return;
           }
           if(args.Length==5 && args[4]=="charts"){
               MainWindow.ExerciseSpendingCharts(args[3]);
               File.WriteAllText(args[1],"PASS Spending ring, totals, scope and source");return;
           }
           if(args.Length==5 && args[4]=="overview"){
               MainWindow.ExerciseOverview(args[3]);
               File.WriteAllText(args[1],"PASS Overview, household and focused widget");return;
           }
           if(args.Length==5 && args[4]=="compare"){
               MainWindow.ExerciseImportReview(args[3]);
               File.WriteAllText(args[1],"PASS Compare to register, file menu, both orders, collision, decisions, cancel, reopen and stale approval");return;
           }
           if(args.Length==5 && args[4]=="investing"){
               MainWindow.ExerciseInvesting(args[3]);
               File.WriteAllText(args[1],"PASS portfolio values, bank payment search, monthly drill-down and register links");return;
           }
           if(args.Length==5 && args[4]=="values"){
               MainWindow.ExerciseAccountValues(args[3]);
               File.WriteAllText(args[1],"PASS Dated investment and savings values, history, isolated cash and transfers");return;
           }
           if(args.Length==5 && (args[4]=="backup"||args[4]=="restore"||args[4]=="reopen-copy")){
               MainWindow.SnapshotJourney(args[3],args[4]);
               File.WriteAllText(args[1],"PASS "+args[4]+" through native controls");return;
           }
           if(args.Length==5 && (args[4]=="cycles"||args[4]=="cycle-copy")){
              MainWindow.CycleJourney(args[3],args[4]=="cycle-copy");
              File.WriteAllText(args[1],"PASS "+args[4]+" through native controls");return;
           }
           if(args.Length==5 && args[4]=="holds"){
               MainWindow.ExerciseHolds(args[3]);
               File.WriteAllText(args[1],"PASS Savings holds, linked bill, release, reopen, early payroll and Saturday low");return;
           }
           if(args.Length==5 && args[4]=="goal"){
               MainWindow.ExerciseSavingsGoal(args[3]);
               File.WriteAllText(args[1],"PASS Dated savings goal preview, scope, keyboard, rendering and ledger hash");return;
           }
           if(args.Length==5 && args[4]=="mix"){
               MainWindow.ExerciseMix(args[3]);
               File.WriteAllText(args[1],"PASS Overview rings and money flow, cycle, scope, drill, themes, persistence and hash");return;
           }
           if(args.Length==5 && args[4]=="protection"){
               MainWindow.ProtectionJourney(args[3]);
               File.WriteAllText(args[1],"PASS encrypted backup, retention, history, recovery, integrity, export, undo and privacy mode");return;
           }
           if(args.Length==5 && args[4]=="colours"){
               NewSample("sample_household");var preview=new MainWindow(true);
               try{preview.ExerciseColourEditor(args[3]);}finally{preview.Close();}
               File.WriteAllText(args[1],"PASS colour editor, presets, overrides, validation, persistence, cancellation and reset");return;
           }
           if(args.Length==5 && args[4]=="card"){
               MainWindow.ExerciseCardPaydown(args[3]);
               File.WriteAllText(args[1],"PASS card payoff wizard, rate, charts, schedule, trial amounts, local settings and unchanged register");return;
           }
           if(args.Length==5 && args[4]=="startup"){
               MainWindow.ExerciseStartup(args[3]);
               File.WriteAllText(args[1],"PASS preferred file, regional settings, welcome, missing and invalid files, demo isolation");return;
           }
           if(args.Length==5 && args[4]=="asb"){
               MainWindow.ExerciseAsb(args[3]);
               File.WriteAllText(args[1],"PASS fictional ASB pages, NZ midnight, overlap, retry, exact reconciliation and unchanged reads");return;
           }
           if(args.Length==5 && args[4]=="annual-view"){
               MainWindow.ExerciseAnnualView(args[3]);
               File.WriteAllText(args[1],"PASS annual view, exact posted and planned results, no file changes");return;
           }
           if(args.Length==5 && args[4]=="rates"){
               MainWindow.ExerciseBudgetRates(args[3]);
               File.WriteAllText(args[1],"PASS Dated target preview, reopen, undo and scheduled payment isolation");return;
           }
           if(args.Length==5 && args[4]=="motion"){
               NewSample("sample_household");var motion=new MainWindow(true);
               try{motion.MotionJourney(args[3]);}finally{motion.Close();}
               File.WriteAllText(args[1],"PASS zoom, navigation, drag preview, cancellation, file isolation and incremental refresh");return;
           }
           if(args.Length==5 && args[4]=="graphics"){
               using(var window=new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("Moneywork chart check",1024,600){WindowStyle=0})){
                   window.RootVisual=new ForecastPlot();
                   File.WriteAllText(args[1],"PASS WPF tier "+(RenderCapability.Tier>>16)+", rendering "+RenderOptions.ProcessRenderMode+", remote "+SystemParameters.IsRemoteSession);
               }
               return;
           }
           if(args.Length==5 && args[4]=="speed"){
               NewSample("sample_household");var speed=new MainWindow(true);
               try{speed.SpeedJourney(args[3]);}finally{speed.Close();}
               File.WriteAllText(args[1],"PASS Overview, Calendar, payment and rendering benchmark");return;
           }
           if(args.Length==5 && args[4]=="everyday"){
               MainWindow.ExerciseEveryday(args[3]);
               File.WriteAllText(args[1],"PASS bank screenshot review, unknown format, matching, pending, day-by-day spending, Overview and reopen");return;
           }
           if(args.Length==5 && args[4]=="budget-entry"){
               MainWindow.ExerciseBudgetEntry(args[3]);
               File.WriteAllText(args[1],"PASS budget entry, next category, scopes, validation, reset, annual typing, reopen and register isolation");return;
           }
           if(args.Length==5 && args[4]=="annual"){
               MainWindow.ExerciseAnnualBudget(args[3]);
               File.WriteAllText(args[1],"PASS Annual and Monthly budget, move and undo");return;
           }
           if(args.Length==5 && args[4]=="register"){
               MainWindow.ExerciseRegisterSearch(args[3]);
               File.WriteAllText(args[1],"PASS Register search and payees");return;
           }
           MainWindow.ExerciseForecastReview(args[3]);
           if(args.Length==5 && args[4]=="forecast"){
               File.WriteAllText(args[1],"PASS Forecast vs Actual");return;
           }
           MainWindow.ExerciseRegisterSearch(args[3]);
           MainWindow.ExerciseAnnualBudget(args[3]);
           MainWindow.ExerciseBudgetRates(args[3]);
           MainWindow.ExerciseAsb(args[3]);
           MainWindow.ExerciseImportReview(args[3]);
           MainWindow.ExerciseMix(args[3]);
           MainWindow.ExerciseAccountValues(args[3]);
           MainWindow.ExerciseSavingsGoal(args[3]);
           MainWindow.ExerciseHolds(args[3]);
           MainWindow.ExerciseCashConfidence(args[3]);
           MainWindow.ExerciseReminders(args[3]);
           MainWindow.ExerciseWeeklyReview(args[3]);
           MainWindow.ExerciseHierarchy(args[3]);
           MainWindow.ExerciseWhatIf(args[3]);
           CheckWelcomeSample(args[3]);
       }
       NewSample("demo");var win=new MainWindow(true);var s=win.SmokeSummary();if(!s.Contains("Baseline low $300.00")||!s.Contains("Closing $2,350.00"))throw new Exception(s);File.WriteAllText(args[1],s);if(args.Length>2)win.RenderTo(args[2]);if(args.Length>3)win.ExerciseNative(args[3]);win.Close();}catch(Exception e){File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}finally{MainWindow.CleanTestBudgetSelections();Core.StopEngine();if(Core.Db!=null)File.Delete(Core.Db);}return;}
     Appearance.Initialize(app);var w=FirstWindow(args.Length!=0||(System.Windows.Input.Keyboard.Modifiers&System.Windows.Input.ModifierKeys.Shift)!=0,main=>{app.MainWindow=main;main.Show();});try{app.Run(w);}finally{Core.StopEngine();CleanDemos();}
   }
 }
}
