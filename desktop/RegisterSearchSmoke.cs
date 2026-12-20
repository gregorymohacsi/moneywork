using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    const string LongPayee="Kōwhai Books & Stationery — a fictional shop with an unusually long description at the lakeside shopping centre, South Branch";
    public static void ExerciseRegisterSearch(string folder){
        string prior=Core.Db;
        string path=Path.Combine(Path.GetTempPath(),"Moneywork-RegisterFind-"+Guid.NewGuid().ToString("N")+".sqlite");
        MainWindow w=null;
        try{
            Core.Db=path;Core.Call(Core.Req("sample_household"));
            foreach(var fields in new[]{
                new[]{"09","Station Cafe West","-6.20","Breakfast"},
                new[]{"10","STATION CAFE","-4.10","Coffee"},
                new[]{"11","Sample bakery","-11.00","Tickets near Station Cafe"},
                new[]{"12",LongPayee,"-3.75","Paper"}
            })Core.Call(Core.Req("add_entry","id",1,"date","2027-02-"+fields[0],"payee",fields[1],
                "category","Dining / Coffee","amount",fields[2],"memo",fields[3]));
            Core.Call(Core.Req("add_entry","id",2,"date","2027-02-11","payee","Station Cafe","category","Other","amount","-1"));
            w=App.OpenFixtureThroughWelcome(path,false);
            w.SearchJourney(folder);w.Close();
            // Load a pre-speed layout, including two-line memo rows.
            string prefs=PreferenceFile("register-v1");
            testSelections.Add(prefs);
            WritePreference(prefs,new {Version=1,Detailed=true,Stripes=true,Columns=BasicRegister().Columns});
            w=App.OpenFixtureThroughWelcome(path,false);
            w.CheckRegisterWheel(folder);w.Close();
            w=App.OpenFixtureThroughWelcome(path,false);
            Check(w.registerPrefs.WheelRows==2&&w.registerPrefs.Detailed,"Reopening lost scroll speed or row layout.");
            w.Close();w=null;
            File.Delete(prefs);
            var examples=Directory.CreateDirectory(Path.Combine(folder,"walkthrough"));
            File.Copy(path,Path.Combine(examples.FullName,"Fictional-register.sqlite"),true);
        }finally{if(w!=null)w.Close();Core.Db=prior;if(File.Exists(path))File.Delete(path);}
    }
    void CheckRegisterWheel(string folder){
        var before=Digest();
        tabs.SelectedIndex=1;
        register.SelectedIndex=1;
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"register-wheel.png"),1150,625);
        var scroll=VisualControls<ScrollViewer>(register).First();
        scroll.ScrollToTop();register.UpdateLayout();
        Action<int,int> wheel=(delta,expected)=>{
            var e=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta){RoutedEvent=Mouse.PreviewMouseWheelEvent};
            scroll.RaiseEvent(e);scroll.UpdateLayout();
            Check(e.Handled==(registerPrefs.WheelRows!=0)&&scroll.VerticalOffset==expected,
                "Wheel "+delta+" expected row "+expected+", got "+scroll.VerticalOffset);
        };
        Check(registerPrefs.WheelRows==1&&registerPrefs.Detailed,"Existing register layout lost or wrong default speed.");
        wheel(-120,1);wheel(120,0);wheel(-30,0);wheel(-90,1);wheel(-240,3);
        wheel(-60,3);wheel(120,2);
        InvokeMenu(this,"Register layout...");
        var speed=Combo(registerLayoutWindow,"RegisterWheelRows");
        Check(speed.SelectedIndex==1,"Wrong speed shown.");
        var form=(FrameworkElement)registerLayoutWindow.Content;
        form.Measure(new Size(410,Double.PositiveInfinity));
        RenderElement(form,Path.Combine(folder,"scroll-speed.png"),410,(int)Math.Ceiling(form.DesiredSize.Height),120);
        speed.SelectedIndex=3;Click(registerLayoutWindow,"Cancel");wheel(-120,3);
        foreach(int rows in new[]{0,3,2}){
            InvokeMenu(this,"Register layout...");
            Combo(registerLayoutWindow,"RegisterWheelRows").SelectedIndex=rows;
            Click(registerLayoutWindow,"_Save");
            wheel(-120,3+rows);wheel(120,3);
        }
        Check(register.SelectedIndex==1,"Scrolling changed selection.");
        tabs.SelectedIndex=7;
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"all-wheel.png"),1150,625);
        scroll=VisualControls<ScrollViewer>(allEntries).First();
        wheel(-120,2);wheel(120,0);
        Check(before.SequenceEqual(Digest()),"Scrolling changed the ledger.");
    }
    void SearchShortcut(ModifierKeys modifiers){
        var binding=InputBindings.OfType<KeyBinding>().Single(b=>b.Key==Key.F&&b.Modifiers==modifiers);
        ((RoutedUICommand)binding.Command).Execute(null,this);
    }
    void PayeeMenu(string label){
        var item=register.ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,label));
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
    static void SearchClick(Button b){
        Check(b.IsEnabled&&b.Visibility==Visibility.Visible,"Register action unavailable.");
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    void CheckPostingIds(string payee,string query,string from,string through,string category,string status){
        var answer=AccountAction(Selected.Id,"query","payee",payee,"search",query,"start",from,
            "end",through,"category",category,"status",status);
        var expected=Core.Arr(answer["rows"]).Select(x=>Core.Num(Core.Dict(x)["id"])).OrderBy(n=>n);
        var actual=register.Items.Cast<Row>().Where(r=>r.Id!=0).Select(r=>r.Id).OrderBy(n=>n);
        Check(actual.SequenceEqual(expected),"Desktop and local query returned different posting IDs.");
    }
    void CaptureRegister(string folder,string name,int width,int dpi){
        RenderElement((FrameworkElement)Content,Path.Combine(folder,name+".png"),width,660,dpi);
        Check(search.ActualWidth>=105&&filterButton.ActualWidth>=65&&postedLabel.ActualWidth>=145&&
            ((FrameworkElement)inlineHost.Parent).Parent is Border&&
            ((Border)((FrameworkElement)inlineHost.Parent).Parent).ActualHeight>=320+registerAdd.ActualHeight,
            "Find, Filters, balance or grid clipped at "+width);
        // With short results the New row follows the data. Each filtered row
        // must fit completely even when the grid is shorter than the frame.
        if(register.ActualHeight<320){
            Check(register.ActualHeight>=23&&register.Items.Count<=13,"Short register viewport.");
            for(int i=0;i<register.Items.Count;i++){
                var row=register.ItemContainerGenerator.ContainerFromIndex(i) as DataGridRow;
                Check(row!=null&&row.ActualHeight>0&&row.TranslatePoint(new Point(0,row.ActualHeight),register).Y<=register.ActualHeight+1,
                    "Filtered posting clipped at "+width);
            }
        }
        Check(scopeLine.Visibility!=Visibility.Visible||activeTerms.ActualWidth>175,"Active scope has no room.");
        Check(register.Columns.Sum(c=>c.ActualWidth)<=register.ActualWidth&&register.Columns.All(c=>c.ActualWidth>=70),
            "A posting column is off the right edge or unreadably narrow.");
        if(scopeLine.Visibility==Visibility.Visible){
            var text=new TextBlock{FontSize=activeTerms.FontSize,FontFamily=activeTerms.FontFamily,FontWeight=activeTerms.FontWeight,
                Text=activeTerms.Text,TextWrapping=TextWrapping.Wrap};
            text.Measure(new Size(activeTerms.ActualWidth,Double.PositiveInfinity));
            Check(text.DesiredSize.Height<=activeTerms.ActualHeight+1,"A filter label is clipped in "+name);
        }
    }
    void SearchJourney(string folder){
        var original=Digest();
        SearchShortcut(ModifierKeys.Control);
        Check(tabs.SelectedIndex==1&&FocusManager.GetFocusedElement(this)==search&&
            AutomationProperties.GetAcceleratorKey(search)=="Ctrl+F","Ctrl+F missed the Banking search field.");
        Check(Selected.Balance==285943&&filterSummary.Text=="47 postings","Wrong original register total.");
        var balances=register.Items.Cast<Row>().ToDictionary(r=>r.Id,r=>r.Balance);
        var quick=Controls<ComboBox>(this).Single(c=>c.Name=="QuickDates");
        foreach(string label in RegisterDates.Where(x=>x!="All dates"&&x!="Custom dates…"&&x!="Budget period"&&x!="Since payday")){
            quick.SelectedItem=label;
            var dates=RegisterDatesFor(label,AkahuReader.Today);
            var opened=new DateTime(2027,1,1);
            if(dates[1]<opened)Check(register.Items.Count==0,"Dates before the ledger returned postings.");
            else CheckPostingIds(null,"",Iso(dates[0]<opened?opened:dates[0]),Iso(dates[1]),"","all");
            Check(register.Items.Cast<Row>().All(row=>row.Balance==balances[row.Id]),"Filter recalculated balances.");
        }
        Check(RegisterDatesFor("Last month",new DateTime(2028,3,1))[1]==new DateTime(2028,2,29)
            &&RegisterDatesFor("Last week",new DateTime(2027,1,3))[0]==new DateTime(2026,12,21)
            &&RegisterDatesFor("Last quarter",new DateTime(2027,1,1))[0]==new DateTime(2026,10,1),"Date boundaries.");
        quick.SelectedItem="All dates";
        FocusFind();
        var target=register.Items.Cast<Row>().Single(r=>r.Date=="2027-01-07"&&r.Payee=="Station Cafe");
        register.SelectedItem=target;
        search.Text="station cafe";
        Check(register.Items.Count==16&&register.SelectedItem==target,"Text Find lost a memo, payee or selection.");
        CheckPostingIds(null,search.Text,"2027-01-01","2027-02-28","","all");
        register.SelectedItem=FixturePosting("Sample bakery");
        Check(registerDetails.Text.Contains("Matched memo: Tickets near Station Cafe"),"Find did not explain a memo-only result.");
        CaptureRegister(folder,"79-find-register",1100,96);
        register.SelectedItem=target;
        InvokeMenu(this,"_Find transactions");
        Check(search.SelectedText==search.Text,"Find did not select the old query.");
        Press(search,Key.Escape,Keyboard.PreviewKeyDownEvent);
        Check(search.Text==""&&register.Items.Count==48,"Escape did not clear Find.");
        PayeeMenu("Filter by this _payee");
        Check(register.Items.Count==14&&register.SelectedItem==target&&filterSummary.Text=="14 of 47 postings"&&
            activeTerms.Text.Contains("Payee: Station Cafe")&&scopeLine.Visibility==Visibility.Visible,
            "Exact payee did not isolate full names in the current account.");
        CheckPostingIds("Station Cafe","","2027-01-01","2027-02-28","","all");
        CaptureRegister(folder,"80-payee",1100,96);
        RenderMatrix(folder,"payee",(FrameworkElement)Content,1020,670);
        InvokeMenu(this,"_Refresh (F5)");
        Check(register.Items.Count==14&&((Row)register.SelectedItem).Id==target.Id,"Refresh lost payee or posting.");
        PayeeMenu("Clear payee filter");
        Check(register.Items.Count==48&&scopeLine.Visibility==Visibility.Collapsed,"Clear payee did not restore the register.");
        register.UpdateLayout();
        var heading=VisualControls<DataGridColumnHeader>(register).Single(h=>h.Column!=null&&h.Column.SortMemberPath=="Payee");
        Check(heading.ContextMenu!=null&&heading.ContextMenu!=register.ContextMenu,"Missing payee heading context menu.");
        ((MenuItem)heading.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(openEntry!=null&&FocusManager.GetFocusedElement(openEntry)==Combo(openEntry,"FilterPayee"),"Payee heading did not open its chooser.");
        Click(openEntry,"Cancel");
        SearchShortcut(ModifierKeys.Control|ModifierKeys.Shift);
        var listBox=Combo(openEntry,"FilterPayee");
        Check(FocusManager.GetFocusedElement(openEntry)==listBox&&listBox.IsTextSearchEnabled&&
            listBox.Items.Cast<PayeeOption>().Count(p=>p.Key=="station cafe")==1,"No initial payee focus or duplicate option.");
        Press(listBox,Key.Down,Keyboard.KeyDownEvent);
        Check(listBox.SelectedIndex==1,"The payee picker did not accept arrow keys.");
        Press(listBox,Key.Home,Keyboard.KeyDownEvent);
        Check(listBox.SelectedIndex==0,"Home did not return to all payees.");
        listBox.SelectedItem=listBox.Items.Cast<PayeeOption>().Single(p=>p.Name=="Station Cafe");
        Field(openEntry,"FilterFind").Text="cafe";
        Combo(openEntry,"FilterCategory").Text="Dining / Coffee";
        Combo(openEntry,"FilterStatus").SelectedItem="Cleared";
        Field(openEntry,"FilterFrom").Text="2027-01-04";Field(openEntry,"FilterTo").Text="2027-01-09";
        CaptureEntry(openEntry,Path.Combine(folder,"81-register-filters-125.png"));
        var form=(FrameworkElement)openEntry.Content;
        RenderMatrix(folder,"register-filters",form,495,(int)Math.Ceiling(form.DesiredSize.Height));
        Click(openEntry,"Apply filters");
        Check(register.Items.Count==3&&register.Items.Cast<Row>().Select(r=>r.Date).SequenceEqual(
            new[]{"2027-01-04","2027-01-07","2027-01-09"}),"Inclusive day, category, status or payee mismatch.");
        CheckPostingIds("station cafe","cafe","2027-01-04","2027-01-09","Dining / Coffee","cleared");
        CaptureRegister(folder,"82-combined-150",900,144);
        Check(activeTerms.Text.Contains("Cleared")&&activeTerms.ActualHeight<22,"Ordinary active filters did not fit in one line.");
        SearchClick(filterButton);Click(openEntry,"_Clear all filters");Click(openEntry,"Cancel");
        Check(register.Items.Count==3&&search.Text=="cafe","Cancelled reset leaked out of the dialog.");
        search.Text="Nothing like this";
        Check(register.Items.Count==0&&noMatches.Visibility==Visibility.Visible&&registerAdd.IsTabStop,"Filtered empty view lost recovery.");
        CaptureRegister(folder,"83-empty",960,120);
        SearchClick(clearFind);
        Check(register.Items.Count==3&&((Row)register.SelectedItem).Id==target.Id&&noMatches.Visibility==Visibility.Collapsed,
            "Clearing text also dropped the payee, date or remembered selection.");
        Press(search,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(register.CurrentItem==register.SelectedItem,"Enter missed the visible result.");
        var dateColumn=register.Columns.Single(c=>c.SortMemberPath=="Date");
        register.UpdateLayout();
        var head=VisualControls<DataGridColumnHeader>(register).Single(h=>h.Column==dateColumn);
        Press(head,Key.Space,Keyboard.PreviewKeyDownEvent);
        Check(register.Items.Cast<Row>().First().Date=="2027-01-09"&&register.Items.Cast<Row>().All(r=>r.Balance==balances[r.Id]),
            "Header sort changed the displayed posting balances.");
        SearchClick(clearScope);
        Check(register.Items.Count==48&&((Row)register.SelectedItem).Id==target.Id&&scopeLine.Visibility==Visibility.Collapsed,
            "Reset did not keep the selected posting.");
        search.Text="KŌWHAI";Press(search,Key.Down,Keyboard.PreviewKeyDownEvent);
        Check(register.Items.Count==1&&((Row)register.SelectedItem).Payee==LongPayee,"NZ text search failed.");
        CheckPostingIds(null,search.Text,"2027-01-01","2027-02-28","","all");
        PayeeMenu("Filter by this _payee");SearchClick(clearFind);
        Check((string)activeTerms.ToolTip=="Payee: "+LongPayee,"Long payee was lost.");
        CheckPostingIds(LongPayee,"","2027-01-01","2027-02-28","","all");
        CaptureRegister(folder,"84-long-payee-150",900,144);
        SearchClick(filterButton);CaptureEntry(openEntry,Path.Combine(folder,"84-long-dialog-125.png"));Click(openEntry,"Cancel");
        Check(register.Items.Count==1&&Selected.Id==1,"Cancelled filter lost account context.");
        CheckReportReveal(target.Id,folder);
        var payeeColumn=register.Columns.Single(c=>c.SortMemberPath=="Payee");
        payeeColumn.Width=new DataGridLength(182);
        RenderElement((FrameworkElement)Content,Path.Combine(folder,"86-savings.png"),1100,670,96);
        Check(payeeColumn.Width.Value==182,"A user-selected column width was overridden on resize.");
        Check(original.SequenceEqual(Digest()),"Register browsing changed money file.");
    }

    void CheckReportReveal(long target,string folder){
        // Start with a different exact payee, then activate the specific
        // 7 January share in the existing spending report.
        SetReportScope("2027-01-01","2027-01-31","Sample everyday","Dining / Coffee");
        spendEntries.SelectedItem=spendEntries.Items.Cast<BudgetPosting>().Single(p=>p.Id==target);
        Press(spendEntries,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(tabs.SelectedIndex==1&&Selected.Id==1&&((Row)register.SelectedItem).Id==target&&
            scopeLine.Visibility==Visibility.Collapsed&&register.Items.Count==48,"A prior payee hid a report posting.");
        CaptureRegister(folder,"85-report-return",1070,120);
        PayeeMenu("Filter by this _payee");
        InvokeMenu(this,"Spending by _category");
        var next=spendEntries.Items.Cast<BudgetPosting>().Single(p=>p.Date=="2027-01-09");
        spendEntries.SelectedItem=next;SearchClick(spendOpen);
        Check(tabs.SelectedIndex==1&&register.Items.Count==14&&((Row)register.SelectedItem).Id==next.Id,
            "A compatible report posting discarded the existing payee.");
        ChooseFixtureAccount("Sample savings");
        Check(scopeLine.Visibility==Visibility.Collapsed&&registerScope.Payee==null,"An account change carried the previous payee.");
        SearchClick(filterButton);
        var choices=Combo(openEntry,"FilterPayee");
        Check(choices.Items.Cast<PayeeOption>().All(p=>p.Name!=LongPayee),"Another account leaked into the payee list.");
        choices.SelectedItem=choices.Items.Cast<PayeeOption>().Single(p=>p.Name=="Station Cafe");
        Click(openEntry,"Apply filters");
        Check(register.Items.Count==1&&((Row)register.Items[0]).Payment==1m&&Selected.Balance==324900,
            "Savings payee included other-account postings.");
        CheckPostingIds("Station Cafe","","2027-01-01","2027-02-28","","all");
    }
 }
}
