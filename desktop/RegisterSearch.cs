using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    // All register views filter the same rows. Keep the original posting-order
    // balances even when a different column controls the display order.
    sealed class PayeeOption {
        public string Key,Name;
        public override string ToString(){return Name;}
    }
    sealed class RegisterScope {
        public string From="",Through="",Category="",Status="All";
        public bool UseBudget,SharedDates;public string Flow="All types",Preset="";
        public PayeeOption Payee;
    }
    RegisterScope registerScope=new RegisterScope();
    string registerFile;
    long registerAccount,lastRegisterId;
    bool settingScope;
    readonly TextBox search=new TextBox{Name="RegisterFind",BorderThickness=new Thickness(0),
        Padding=new Thickness(3,1,3,1),VerticalContentAlignment=VerticalAlignment.Center};
    readonly TextBlock postedLabel=new TextBlock{FontSize=DesktopType.Pane,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(16,0,10,0)};
    readonly DockPanel investmentBar=new DockPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(5,0,0,3)};
    readonly TextBlock investmentLabel=new TextBlock{VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(2,0,8,0),FontWeight=FontWeights.SemiBold};
    readonly TextBlock filterSummary=new TextBlock{Foreground=Appearance.Get("Muted"),VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(8,5,2,3)};
    readonly TextBlock noMatches=new TextBlock{Text="No matching transactions. Clear Find or change the filters.",
        Margin=new Thickness(12,40,12,0),VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Center,
        TextWrapping=TextWrapping.Wrap,Foreground=Appearance.Get("Muted"),IsHitTestVisible=false,Visibility=Visibility.Collapsed};
    readonly TextBlock activeTerms=new TextBlock{VerticalAlignment=VerticalAlignment.Center,
        FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,MaxHeight=54,TextTrimming=TextTrimming.CharacterEllipsis};
    readonly DockPanel scopeLine=new DockPanel{Margin=new Thickness(0,0,0,5),Visibility=Visibility.Collapsed};
    Button filterButton,clearScope,clearFind;
    const string FindHelp="Find in this account by payee, memo, category or date. Enter jumps to a result. Esc clears Find.";

    static FrameworkElement RegisterGlyph(string data){
        return new System.Windows.Shapes.Path{Data=Geometry.Parse(data),StrokeThickness=1.4,Stroke=Appearance.Get("Muted"),
            VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,
            StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,IsHitTestVisible=false};
    }
    Border FindBox(){
        var face=new Grid{Background=Appearance.Get("Paper")};
        var frame=new Border{BorderThickness=new Thickness(1),BorderBrush=Appearance.Get("Line"),Child=face,
            Width=206,Height=26,VerticalAlignment=VerticalAlignment.Center,ToolTip=FindHelp};
        var lens=RegisterGlyph("M 10,5.5 A 4.5,4.5 0 1 1 1,5.5 A 4.5,4.5 0 1 1 10,5.5 M 9,9 L 13,13");
        lens.HorizontalAlignment=HorizontalAlignment.Left;lens.Margin=new Thickness(6,0,0,0);face.Children.Add(lens);
        search.Margin=new Thickness(21,0,23,0);face.Children.Add(search);
        var hint=new DockPanel{Margin=new Thickness(25,0,7,0),IsHitTestVisible=false,VerticalAlignment=VerticalAlignment.Center};
        DockAt(hint,new TextBlock{Text="Ctrl+F",Style=DesktopType.Role("MWHelper")},Dock.Right);
        hint.Children.Add(new TextBlock{Text="Find in register",Foreground=Appearance.Get("Muted")});
        face.Children.Add(hint);
        clearFind=Btn("",()=>{search.Clear();FocusFind();});clearFind.Content=RegisterGlyph("M 1,1 L 9,9 M 9,1 L 1,9");
        clearFind.HorizontalAlignment=HorizontalAlignment.Right;clearFind.MinHeight=20;clearFind.Width=21;
        clearFind.Background=Brushes.Transparent;clearFind.BorderThickness=new Thickness(0);clearFind.Margin=new Thickness(1);
        clearFind.Padding=new Thickness(0);clearFind.Visibility=Visibility.Collapsed;clearFind.ToolTip="Clear Find (Esc)";
        AutomationProperties.SetName(clearFind,"Clear Find");face.Children.Add(clearFind);
        AutomationProperties.SetName(search,"Find in the selected register");
        AutomationProperties.SetHelpText(search,FindHelp);AutomationProperties.SetAcceleratorKey(search,"Ctrl+F");
        search.TextChanged+=(s,e)=>{
            hint.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            clearFind.Visibility=search.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
            if(!settingScope)ApplySearch();
        };
        face.MouseLeftButtonDown+=(s,e)=>FocusFind();
        frame.IsKeyboardFocusWithinChanged+=(s,e)=>frame.BorderBrush=Appearance.Get(frame.IsKeyboardFocusWithin?"Accent":"Line");
        search.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape&&search.Text.Length>0){search.Clear();e.Handled=true;}
            else if(e.Key==Key.Enter||e.Key==Key.Down||e.Key==Key.Escape){FocusResult();e.Handled=true;}
        };
        return frame;
    }
    void BuildRegisterHeader(DockPanel right){
        var top=DesktopChrome.Bar();
        filterButton=DesktopChrome.Tool(Btn("Filters…",RegisterFilters),DesktopChrome.Filter);
        filterButton.ToolTip="Filter by exact payee, category, status or dates (Ctrl+Shift+F)";
        AutomationProperties.SetName(filterButton,"Register filters including exact payee");
        AutomationProperties.SetAcceleratorKey(filterButton,"Ctrl+Shift+F");
        filterButton.Margin=new Thickness(4,1,2,1);
        var find=FindBox();DockAt(top,filterButton,Dock.Right);DockAt(top,find,Dock.Right);
        top.SizeChanged+=(s,e)=>find.Width=Math.Max(166,Math.Min(230,e.NewSize.Width*0.255));
        var heading=new DockPanel{HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(7,0,0,0)};
        DockAt(heading,postedLabel,Dock.Right);
        header.Style=DesktopType.Role("MWFigure");header.TextWrapping=TextWrapping.NoWrap;header.TextTrimming=TextTrimming.CharacterEllipsis;
        header.VerticalAlignment=VerticalAlignment.Center;heading.Children.Add(header);top.Children.Add(heading);
        DockAt(right,top,Dock.Top);
        DockAt(investmentBar,Btn("Account values…",OpenAccountValues),Dock.Right);
        investmentBar.Children.Add(investmentLabel);
        DockAt(right,investmentBar,Dock.Top);
        BuildSetupOffer(right);
        var quick=new WrapPanel{Margin=new Thickness(0,0,0,3)};
        var range=Choice("QuickDates",RegisterDates,"All dates");
        range.MaxDropDownHeight=500;
        range.ToolTip="Calendar ranges use today "+(Core.IsNZ?"in New Zealand":"on this PC")+". Weeks start on "+Core.Formats.FirstDay+". Budget and payday use the selected cutoff.";
        var flow=Choice("QuickType",new[]{"All types","Payments","Deposits","Transfers"},"All types");
        var state=Choice("QuickReview",RegisterStates,"All");
        syncQuick=()=>{
            updatingQuick=true;
            try{range.SelectedItem=registerScope.Preset!=""?registerScope.Preset:registerScope.UseBudget?"Budget period":
                    registerScope.From!=""||registerScope.Through!=""?"Custom dates…":"All dates";
                flow.SelectedItem=registerScope.Flow;state.SelectedItem=registerScope.Status;}
            finally{updatingQuick=false;}
        };
        range.SelectionChanged+=(s,e)=>{
            if(updatingQuick||range.SelectedItem==null)return;
            string label=(string)range.SelectedItem;
            Safe(()=>ChooseDates(label));
            syncQuick();
        };
        flow.SelectionChanged+=(s,e)=>{if(!updatingQuick){registerScope.Flow=(string)flow.SelectedItem;ApplySearch();}};
        state.SelectionChanged+=(s,e)=>{if(!updatingQuick){registerScope.Status=(string)state.SelectedItem;ApplySearch();}};
        foreach(var c in new[]{range,flow,state}){c.Width=c==range?155:121;c.Margin=new Thickness(2,2,5,2);c.IsEditable=false;}
        quick.Children.Add(range);quick.Children.Add(flow);quick.Children.Add(Label("Status"));quick.Children.Add(state);
        quick.Children.Add(Btn("Reset",ResetRegisterFilters));quick.Children.Add(Btn("Reconcile…",CheckBalance));
        quick.Children.Add(DesktopChrome.Tool(Btn("Details",()=>ToggleDetails()),"\uE8A4","Show or hide transaction details"));
        DockAt(right,quick,Dock.Top);

        clearScope=Btn("Clear all",()=>{ResetRegisterFilters();FocusResult();});
        DesktopChrome.Tool(clearScope,DesktopChrome.Close,"Reset active register filters");clearScope.Margin=new Thickness(8,0,0,0);
        DockAt(scopeLine,clearScope,Dock.Right);
        var marker=new Border{Width=3,Background=Appearance.Get("Accent"),Margin=new Thickness(0,2,7,2)};
        DockAt(scopeLine,marker,Dock.Left);
        scopeLine.Children.Add(activeTerms);DockAt(right,scopeLine,Dock.Top);
        var foot=new DockPanel();DockAt(foot,filterSummary,Dock.Right);
        registerDetails.TextWrapping=TextWrapping.Wrap;registerDetails.Margin=new Thickness(3,5,3,3);
        registerDetails.MaxHeight=72;registerDetails.TextTrimming=TextTrimming.CharacterEllipsis;
        foot.Children.Add(registerDetails);DockAt(right,foot,Dock.Bottom);
    }
    void FocusFind(){
        FocusManager.SetFocusedElement(this,search);search.Focus();search.SelectAll();
    }
    void FindTransactions(){tabs.SelectedIndex=1;FocusFind();}
    void FocusResult(){
        var item=register.SelectedItem as Row;
        if(item==null||item.Id==0)item=register.Items.Cast<Row>().FirstOrDefault(r=>r.Id!=0);
        if(item==null){register.Focus();return;}
        register.SelectedItem=item;
        var col=register.Columns.Where(c=>c.Visibility==Visibility.Visible).OrderBy(c=>c.DisplayIndex).First();
        register.CurrentCell=new DataGridCellInfo(item,col);register.ScrollIntoView(item,col);register.Focus();
    }
    void ClearPayee(){
        registerScope.Payee=null;ApplySearch();FocusResult();
    }
    void InstallPayeeHeading(DataGridColumn column){
        var menu=new ContextMenu();
        ContextItem(menu,"_Choose payee...",RegisterFilters);
        ContextItem(menu,"Clear payee filter",ClearPayee);
        menu.Opened+=(s,e)=>((MenuItem)menu.Items[1]).IsEnabled=registerScope.Payee!=null;
        var type=typeof(System.Windows.Controls.Primitives.DataGridColumnHeader);
        var style=new Style(type,(Style)FindResource(type));
        style.Setters.Add(new Setter(ContextMenuProperty,menu));
        style.Setters.Add(new Setter(ToolTipProperty,"Click to sort. Right-click to choose a payee or clear the payee filter (Ctrl+Shift+F)."));
        column.HeaderStyle=style;
    }
    void InstallPayeeCommands(ContextMenu menu){
        menu.Items.Add(new Separator());
        var choose=new MenuItem{Header="Filter by this _payee"};
        choose.Click+=(s,e)=>{
            var row=register.SelectedItem as Row;
            if(row==null||row.Id==0||String.IsNullOrEmpty(row.PayeeKey)||register.SelectedItems.Count!=1)return;
            registerScope.Payee=new PayeeOption{Key=row.PayeeKey,Name=row.Payee.Trim()};
            ApplySearch();FocusResult();
        };
        var remove=new MenuItem{Header="Clear payee filter"};
        remove.Click+=(s,e)=>ClearPayee();
        menu.Items.Add(choose);menu.Items.Add(remove);
        ContextItem(menu,"Register filters...",RegisterFilters);
        menu.Opened+=(s,e)=>{
            var row=register.SelectedItem as Row;
            choose.IsEnabled=row!=null&&row.Id!=0&&register.SelectedItems.Count==1&&!String.IsNullOrEmpty(row.PayeeKey);
            remove.Visibility=registerScope.Payee==null?Visibility.Collapsed:Visibility.Visible;
        };
        menu.Items.Add(new Separator());
    }

    void ShowRegisterInvestment(Account account){
        investmentLabel.Text=account==null?"":account.InvestmentSummary??"";
        investmentBar.Visibility=investmentLabel.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
    }
    void SetRegisterAccount(Account account){
        ShowRegisterInvestment(account);
        if(registerFile!=Core.Db){
            registerFile=Core.Db;registerAccount=0;registerScope=new RegisterScope();
            settingScope=true;try{search.Clear();}finally{settingScope=false;}
        }
        if(account==null)return;
        if(registerAccount!=account.Id){
            // A payee choice belongs to this account's list. A refresh of
            // the same account keeps it, including a round trip via Reports.
            registerAccount=account.Id;lastRegisterId=0;registerScope.Payee=null;
            if(registerScope.Preset=="Since payday"){
                registerScope.Preset=registerScope.From=registerScope.Through="";
                registerScope.SharedDates=false;
            }
        }
    }
    void SetRegisterScope(RegisterScope scope,string query){
        registerScope=scope;
        settingScope=true;try{search.Text=query;}finally{settingScope=false;}
        ApplySearch();
    }
    void ResetRegisterFilters(){SetRegisterScope(new RegisterScope(),"");}
    static bool Includes(string text,string part){return text!=null&&text.IndexOf(part,StringComparison.OrdinalIgnoreCase)>=0;}
    static bool HasCategory(Row r,string category){
        return String.Equals(r.Category,category,StringComparison.OrdinalIgnoreCase)||r.SplitCategories.Contains(category,StringComparer.OrdinalIgnoreCase);
    }
    void UpdateRegisterDetails(){
        var r=register.SelectedItem as Row;
        registerDetails.ToolTip=null;
        if(r==null){
            registerDetails.Text=register.ItemsSource==null?"":noMatches.Visibility==Visibility.Visible?
                "Ctrl+F to find    ·    Ctrl+Shift+F to change filters":"Select a transaction to inspect it.";
            return;
        }
        lastRegisterId=r.Id;
        var parts=new List<string>();
        if(r.NeedsReview)parts.Add(r.ReviewStatus);
        parts.Add(r.Date);parts.Add(r.Payee);
        var text=search.Text.Trim();
        if(text!=""&&Includes(r.Memo,text)&&!Includes(r.Payee,text)&&!Includes(r.Category,text)&&!Includes(r.Date,text))
            parts.Add("Matched memo: "+r.Memo);
        if(!String.IsNullOrEmpty(r.Category))parts.Add(r.Category);
        parts.Add("Balance "+r.Balance.ToString("C2",Core.MoneyCulture));
        if(r.StatementReviewed.HasValue)parts.Add(r.StatementReviewed.Value?"Statement row reviewed":"Statement row to review");
        if(r.Matched!=null)parts.Add(r.Matched);
        if(!String.IsNullOrWhiteSpace(r.Tags))parts.Add("Tags   "+r.Tags);
        if(!r.NeedsReview&&r.Cleared!=null)parts.Add("Reconciled "+r.Cleared);
        else if(!r.NeedsReview&&r.BankCleared)parts.Add("Cleared · statement open");
        if(r.PeerName!=null)parts.Add("Transfer with "+r.PeerName);
        registerDetails.Text=String.Join("   |   ",parts);
        registerDetails.ToolTip=registerDetails.Text;
    }
    static readonly string[] RegisterDates={"All dates","Since payday","Budget period","Next 7 days","Next 14 days","Next 30 days",
        "Today","Yesterday","Week to date","Last week","Last 7 days","Last 30 days","Last 90 days",
        "Month to date","Last month","Quarter to date","Last quarter","Year to date","Last year","Last 12 months","Custom dates…"};
    static DateTime[] RegisterDatesFor(string label,DateTime today){
        var end=today.Date;
        var week=end.AddDays(-Core.WeekIndex(end));
        var month=new DateTime(end.Year,end.Month,1);
        var quarter=month.AddMonths(-((month.Month-1)%3));
        var year=new DateTime(end.Year,1,1);
        DateTime first;
        switch(label){
            case "Today":first=end;break;
            case "Next 7 days":first=end;end=end.AddDays(6);break;
            case "Next 14 days":first=end;end=end.AddDays(13);break;
            case "Next 30 days":first=end;end=end.AddDays(29);break;
            case "Yesterday":first=end=end.AddDays(-1);break;
            case "Week to date":first=week;break;
            case "Last week":first=week.AddDays(-7);end=week.AddDays(-1);break;
            case "Last 7 days":first=end.AddDays(-6);break;
            case "Last 30 days":first=end.AddDays(-29);break;
            case "Last 90 days":first=end.AddDays(-89);break;
            case "Month to date":first=month;break;
            case "Last month":first=month.AddMonths(-1);end=month.AddDays(-1);break;
            case "Quarter to date":first=quarter;break;
            case "Last quarter":first=quarter.AddMonths(-3);end=quarter.AddDays(-1);break;
            case "Year to date":first=year;break;
            case "Last year":first=year.AddYears(-1);end=year.AddDays(-1);break;
            case "Last 12 months":first=end.AddDays(1).AddMonths(-12);break;
            default:throw new ArgumentException("Unknown date range.");
        }
        return new[]{first,end};
    }
    bool updatingQuick;Action syncQuick;
    static readonly string[] RegisterStates={"All","Review","No category","Bank review","Rule flag","Cleared","Outstanding","Reconciled","Transfer"};
    void ApplySearch(){
        if(syncQuick!=null)syncQuick();
        var rows=register.ItemsSource as List<Row>;
        filterButton.IsEnabled=rows!=null;
        if(rows==null){
            scopeLine.Visibility=noMatches.Visibility=Visibility.Collapsed;filterSummary.Text="";
            activeTerms.Text="";activeTerms.ToolTip=null;registerDetails.Text="";registerDetails.ToolTip=null;
            AutomationProperties.SetHelpText(search,FindHelp);AutomationProperties.SetHelpText(filterButton,"");
            return;
        }
        var scope=registerScope;
        string q=search.Text.Trim(),from=scope.From,to=scope.Through;
        if(scope.UseBudget){
            string first=BudgetFirst();
            string last=DateTime.ParseExact(first,"yyyy-MM-dd",CultureInfo.InvariantCulture).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            if(FixedBudget){var interval=ForStartMonth(first,budgetDay);first=(string)interval["start"];last=(string)interval["end"];}
            if(String.CompareOrdinal(from,first)<0)from=first;
            string cut=String.CompareOrdinal(asOf.Text,last)<0?asOf.Text:last;
            if(to==""||String.CompareOrdinal(to,cut)>0)to=cut;
        }
        var terms=new List<string>();
        if(scope.Payee!=null)terms.Add("Payee: "+scope.Payee.Name);
        if(from!=""||to!="")terms.Add((scope.UseBudget?"Budget  ":"")+RegisterPeriod(from,to));
        if(scope.Category!="")terms.Add("Category: "+scope.Category);
        if(scope.Flow!="All types")terms.Add(scope.Flow);
        if(scope.Status!="All")terms.Add(scope.Status=="Review"?"Needs review":scope.Status);
        bool filtered=terms.Count!=0||q!="";
        long keep=lastRegisterId;
        var view=CollectionViewSource.GetDefaultView(rows);
        view.Filter=!filtered?null:(Predicate<object>)(o=>{
            var r=(Row)o;
            if(r.Id==0||(scope.Payee!=null&&scope.Payee.Key!=r.PayeeKey))return false;
            if((from!=""&&String.CompareOrdinal(r.Date,from)<0)||(to!=""&&String.CompareOrdinal(r.Date,to)>0))return false;
            if((scope.Status=="Review"&&!r.NeedsReview)||(scope.Status=="Cleared"&&r.Cleared==null&&!r.BankCleared)||
               (scope.Status=="No category"&&!r.MissingCategory)||(scope.Status=="Bank review"&&r.StatementReviewed!=false)||
               (scope.Status=="Rule flag"&&!r.Flagged)||
               (scope.Status=="Outstanding"&&(r.Cleared!=null||r.BankCleared))||(scope.Status=="Transfer"&&r.Peer==0&&r.Kind!="transfer"))return false;
            if(scope.Flow=="Payments"&&!r.Payment.HasValue||scope.Flow=="Deposits"&&!r.Deposit.HasValue||
               scope.Flow=="Transfers"&&r.Peer==0&&r.Kind!="transfer"||scope.Status=="Reconciled"&&r.Cleared==null)return false;
            if(scope.Category!=""&&!HasCategory(r,scope.Category))return false;
            return q==""||Includes(r.Tags,q)||Includes(r.Payee,q)||Includes(r.Memo,q)||Includes(r.Category,q)||Includes(r.Date,q);
        });
        if(keep!=0&&register.SelectedItem==null){
            var prior=rows.FirstOrDefault(r=>r.Id==keep);
            if(prior!=null&&view.Contains(prior))register.SelectedItem=prior;
        }
        if(register.SelectedItem!=null)register.ScrollIntoView(register.SelectedItem);
        int total=rows.Count-1; // The opening is the sole non-posting row.
        int count=filtered?register.Items.Count:total;
        filterSummary.Text=(filtered?count+" of ":"")+total+(total==1?" posting":" postings");
        filterSummary.Foreground=Appearance.Get(filtered?"Accent":"Muted");
        noMatches.Visibility=filtered&&count==0?Visibility.Visible:Visibility.Collapsed;
        UpdateRegisterDetails();
        scopeLine.Visibility=terms.Count==0?Visibility.Collapsed:Visibility.Visible;
        activeTerms.Text=String.Join("   ·   ",terms);activeTerms.ToolTip=activeTerms.Text;
        clearScope.Content=scope.Payee!=null&&terms.Count==1&&q==""?"Clear payee":"Clear all";
        DesktopChrome.Active(filterButton,terms.Count!=0);
        AutomationProperties.SetHelpText(filterButton,terms.Count==0?"Choose a payee, dates, category or status.":activeTerms.Text);
        AutomationProperties.SetHelpText(search,FindHelp+" "+activeTerms.Text+" "+filterSummary.Text);
    }

    static string RegisterPeriod(string from,string through){
        if(from=="")return "Through "+through;
        if(through=="")return "From "+from;
        if(from==through)return from;
        DateTime a,b;
        if(!DateTime.TryParseExact(from,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out a)||
           !DateTime.TryParseExact(through,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out b))return from+" to "+through;
        string format=a.Year!=b.Year?"d MMM yyyy":a.Month!=b.Month?"d MMM":"%d";
        return a.ToString(format,CultureInfo.InvariantCulture)+" – "+b.ToString("d MMM yyyy",CultureInfo.InvariantCulture);
    }
    static List<PayeeOption> AccountPayees(IEnumerable<Row> rows){
        var choices=rows.Where(r=>r.Id!=0&&!String.IsNullOrEmpty(r.PayeeKey))
            .GroupBy(r=>r.PayeeKey).Select(g=>new PayeeOption{Key=g.Key,Name=g.First().Payee.Trim()})
            .OrderBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        choices.Insert(0,new PayeeOption{Name="All payees"});return choices;
    }
    void RegisterFilters(){
        tabs.SelectedIndex=1;RequireAccount();
        var rows=(IEnumerable<Row>)register.ItemsSource;
        var current=registerScope;
        var f=new EntryForm("Register filters",Selected.Name+"   ·   Both dates are inclusive.");
        var choices=AccountPayees(rows);
        var payee=new ComboBox{Name="FilterPayee",ItemsSource=choices,IsTextSearchEnabled=true,MaxDropDownHeight=265,
            SelectedItem=current.Payee==null?choices[0]:choices.FirstOrDefault(p=>p.Key==current.Payee.Key)??choices[0]};
        // Make the complete label available even when the combo is narrow.
        var label=new FrameworkElementFactory(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty,new Binding());label.SetBinding(ToolTipProperty,new Binding());
        label.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);
        label.SetValue(FrameworkElement.MaxWidthProperty,440.0);
        payee.ItemTemplate=new DataTemplate{VisualTree=label};
        payee.SetBinding(ToolTipProperty,new Binding("SelectedItem"){Source=payee});
        AutomationProperties.SetName(payee,"Exact payee in "+Selected.Name);
        AutomationProperties.SetHelpText(payee,"Type the start of a payee name, or choose All payees to remove this filter.");
        var find=new TextBox{Name="FilterFind",Text=search.Text,ToolTip=FindHelp};
        var from=new DateInput{Name="FilterFrom",Text=current.From};var to=new DateInput{Name="FilterTo",Text=current.Through};
        var category=new ComboBox{Name="FilterCategory",IsEditable=true,Text=current.Category,
            ItemsSource=Categories.Concat(rows.Where(r=>r.Id!=0).SelectMany(r=>r.SplitCategories.Concat(new[]{r.Category})))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x).ToList()};
        var status=Choice("FilterStatus",RegisterStates,current.Status);
        var period=new CheckBox{Content="Use _Budget period and actuals cutoff",IsChecked=current.UseBudget};
        f.Field("Exact _payee",payee);f.Field("_Find text",find);f.Field("_Category",category);f.Field("_Status",status);
        f.Field("F_rom ("+Core.Formats.Hint+")",from);f.Field("_Through",to);f.Field("Period",period);
        var clear=Btn("_Clear all filters",()=>{payee.SelectedIndex=0;find.Clear();from.Clear();to.Clear();
            category.SelectedIndex=-1;category.Text="";status.SelectedIndex=0;period.IsChecked=false;payee.Focus();});
        clear.HorizontalAlignment=HorizontalAlignment.Left;f.Field("",clear);
        var help=new TextBlock{Text="Find searches payee, memo, category and date within these filters. Balances stay in posting order.",TextWrapping=TextWrapping.Wrap,Foreground=Appearance.Get("Muted")};
        f.Detail(help);
        f.Finish("Apply filters",()=>{
            string a=from.Text.Trim()==""?"":InputDate(from),b=to.Text.Trim()==""?"":InputDate(to);
            if(a!=""&&b!=""&&String.CompareOrdinal(a,b)>0)throw new Exception("The end date must be on or after the start.");
            var scope=new RegisterScope{Flow=current.Flow,From=a,Through=b,Category=category.Text.Trim(),Status=(string)status.SelectedItem,
                Payee=payee.SelectedIndex<=0?null:(PayeeOption)payee.SelectedItem,UseBudget=period.IsChecked==true};
            if(!scope.UseBudget&&a==current.From&&b==current.Through)scope.Preset=current.Preset;
            scope.SharedDates=!scope.UseBudget&&a!=""&&b!=""&&(BudgetDate(b)-BudgetDate(a)).Days<3660;
            return ()=>{SetRegisterScope(scope,find.Text);FocusResult();};
        });
        Present(f);
    }
 }
}
