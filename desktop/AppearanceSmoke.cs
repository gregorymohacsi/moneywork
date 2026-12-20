using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Web.Script.Serialization;

namespace Moneywork {
 partial class App {
    internal static string AppearanceProbeId;
    static void ProbeAppearance(string[] args){
        Guid id;if(args.Length!=3||!Guid.TryParseExact(args[1],"N",out id)){Environment.ExitCode=2;return;}
        Smoke=true;AppearanceProbeId=id.ToString("N");
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try{
            Appearance.Initialize(app);
            if(args[2]=="save"){
                NewSample("sample_household");var w=new MainWindow(true);
                try{w.SaveProbeAppearance();}finally{w.Close();}
            }else if(args[2]!="restore"||Appearance.Mode!="Dark"||!Appearance.Teal){throw new InvalidOperationException("Appearance failed to restore at startup.");}
        }catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;}
        finally{if(args[2]=="restore")File.Delete(MainWindow.PreferenceFile("appearance-v1"));
            Core.StopEngine();if(Core.Db!=null)File.Delete(Core.Db);MainWindow.CleanTestBudgetSelections();}
    }
 }
 partial class MainWindow {
    internal void SaveProbeAppearance(){
        InvokeMenu(this,"_Appearance...");Combo(openEntry,"AppearanceMode").SelectedItem="Dark";
        Controls<CheckBox>(openEntry).Single().IsChecked=true;Click(openEntry,"_Save");
    }
    internal void ExerciseColourEditor(string folder){
        string file=PreferenceFile("appearance-v1");
        var bytes=Digest();
        try{
            Check(Appearance.Roles.OrderBy(x=>x).SequenceEqual(colourLabels.Keys.OrderBy(x=>x)),"A colour is missing from Appearance.");
            Appearance.Apply("Slate",false);
            InvokeMenu(this,"_Appearance...");
            Combo(openEntry,"AppearanceMode").SelectedItem="Slate";
            var roles=Combo(openEntry,"ColourRole");var hex=Field(openEntry,"ColourHex");
            foreach(var key in Appearance.Roles){
                roles.SelectedValue=key;
                Check(hex.Text=="#"+Appearance.Snapshot(key).Color.ToString().Substring(3),"Missing or stale "+key+" "+hex.Text);
            }
            roles.SelectedValue="Accent";
            RenderElement((FrameworkElement)openEntry.Content,Path.Combine(folder,"appearance.png"),524,442);
            hex.Text="123";Click(openEntry,"_Save");Check(openEntry!=null,"Bad RGB accepted.");
            hex.Text="#3D5988";roles.SelectedValue="Header";hex.Text="E2E6ED";
            Click(openEntry,"_Save");Check(openEntry==null,"Appearance save failed.");
            Appearance.Restore();
            Check(Appearance.Mode=="Slate"&&Appearance.Get("Accent").Color==Color.FromRgb(61,89,136)&&
                Appearance.Get("Header").Color==Color.FromRgb(226,230,237),"Custom colours did not persist.");
            InvokeMenu(this,"_Appearance...");
            Click(openEntry,"Reset preset");Click(openEntry,"Cancel");Appearance.Restore();
            Check(Appearance.Get("Accent").Color==Color.FromRgb(61,89,136),"Cancel changed preference.");
            InvokeMenu(this,"_Appearance...");
            Combo(openEntry,"AppearanceMode").SelectedItem="Midnight";
            Check(Field(openEntry,"ColourHex").Text=="#9CBDEA","Another preset was affected.");
            Combo(openEntry,"AppearanceMode").SelectedItem="Slate";
            Click(openEntry,"Reset");Check(Field(openEntry,"ColourHex").Text=="#305681","Reset one colour failed.");
            Click(openEntry,"Reset preset");Click(openEntry,"_Save");Appearance.Restore();
            Check(Appearance.Get("Header").Color==Color.FromRgb(233,238,244),"Reset preset failed.");
            Check(bytes.SequenceEqual(Digest()),"Appearance changed the ledger.");
        }finally{File.Delete(file);Appearance.Restore();}
    }
    static void ExerciseAppearance(string folder){
        string previous=Core.Db;MainWindow w=null;
        string file=Path.Combine(Path.GetTempPath(),"Moneywork-Appearance-"+Guid.NewGuid().ToString("N")+".sqlite");
        try{Core.Db=file;Core.Call(Core.Req("sample_household"));w=new MainWindow(true);w.CheckAppearance(folder);}
        finally{if(w!=null)w.Close();Core.Db=previous;File.Delete(file);}
    }
    static void CheckContrast(string ink,string paper){
        double a=RelativeLight(Appearance.Get(ink).Color),b=RelativeLight(Appearance.Get(paper).Color);
        Check((Math.Max(a,b)+0.05)/(Math.Min(a,b)+0.05)>=4.5,"Low text contrast: "+ink+" on "+paper);
    }
    // Render the real offscreen content. These are raster DPI checks, not
    // monitor-change simulations. Never persist a palette during the sweep.
    void CheckGridType(DataGrid grid,string file){
        Check(grid.FontFamily.Equals(SystemFonts.MessageFontFamily)&&grid.FontSize==DesktopType.Body&&
            grid.GridLinesVisibility==DataGridGridLinesVisibility.None&&grid.EnableRowVirtualization,
            "Unexpected table face, density or virtualization in "+file);
        var headers=VisualControls<System.Windows.Controls.Primitives.DataGridColumnHeader>(grid)
            .Where(h=>h.Column!=null&&h.Column.HeaderStyle==DesktopType.Role("MWNumberHeader")).ToList();
        var values=VisualControls<TextBlock>(grid).Where(t=>t.Text.Contains("$")&&t.TextAlignment==TextAlignment.Right).ToList();
        Check(headers.Count>0&&headers.All(h=>h.HorizontalContentAlignment==HorizontalAlignment.Right&&h.FontWeight==FontWeights.SemiBold)
            &&values.Count>0&&values.All(t=>t.FontSize==DesktopType.Body&&t.Typography.NumeralAlignment==FontNumeralAlignment.Tabular&&
            t.VerticalAlignment==VerticalAlignment.Center),"Money alignment or digits changed in "+file);
    }
    void CheckBudgetMenu(string output,int dpi){
        var menu=categoriesGrid.ContextMenu;
        menu.Measure(new Size(480,620));
        var file=Path.Combine(output,"budget-menu-"+Appearance.Mode+"-"+dpi+".png");
        RenderElement(menu,file,(int)Math.Ceiling(menu.DesiredSize.Width),(int)Math.Ceiling(menu.DesiredSize.Height),dpi);
        Check(menu.Items.OfType<MenuItem>().All(i=>i.Style==FindResource(typeof(MenuItem))),
            "Budget command lost its shared menu style in "+file);
        // Sample the empty icon column. The native template can paint it white even with a dark Background.
        using(var stream=File.OpenRead(file)){
            var bitmap=BitmapFrame.Create(stream);
            var pixel=new byte[4];
            bitmap.CopyPixels(new Int32Rect(10*dpi/96,bitmap.PixelHeight/2,1,1),pixel,4,0);
            Check(Color.FromArgb(pixel[3],pixel[2],pixel[1],pixel[0])==Appearance.Get("Paper").Color,
                "Budget menu icon column ignored the theme in "+file);
        }
    }
    void RenderMatrix(string folder,string surface,FrameworkElement root,int width,int height){
        var output=Directory.CreateDirectory(Path.Combine(folder,"display")).FullName;
        var mode=Appearance.Mode;bool teal=Appearance.Teal;var before=Digest();
        try{
            foreach(var theme in Appearance.Modes){
                Appearance.Apply(theme,false);graph.InvalidateVisual();
                if(surface.StartsWith("annual"))annualPlot.InvalidateVisual();
                if(surface=="reports"){
                    spendRing.InvalidateVisual();
                    foreach(string tone in new[]{"Blue","Orange","Green","Violet","Pink","Teal","Gold","Indigo"})
                        CheckContrast("SliceInk","Slice"+tone);
                }
                CheckContrast("Muted","Paper");CheckContrast("Ink","Header");
                if(surface=="register"||surface=="annual")CheckContrast("LedgerBandInk","LedgerBand");
                foreach(int dpi in new[]{96,120,144}){
                    string file=surface+"-"+theme+"-"+dpi+".png";
                    RenderElement(root,Path.Combine(output,file),width,height,dpi);
                    if(surface=="annual-result")CheckResultInk(file);
                    if(surface=="register")CheckGridType(register,file);
                    if(surface=="reports")CheckGridType(spendGrid,file);
                    if(surface=="quick-entry"||surface=="register"){
                        Check(register.Columns.All(c=>c.ActualWidth>=70),"Register column collapsed in "+file);
                        if(surface=="quick-entry")AssertAligned(inlineDraft);
                    }
                    if(surface=="budget"){
                        CheckGridType(categoriesGrid,file);
                        CheckBudgetMenu(output,dpi);
                        Check(householdTotals.Children.Count>=4&&categoriesGrid.ActualHeight>150,"Summary crowded the budget table.");
                        var amounts=VisualControls<TextBlock>(householdTotals).Select(t=>t.Text).ToArray();
                        Check(amounts.Contains("$497.44")&&amounts.Contains("$680.00")&&amounts.Contains("$836.54")&&
                            amounts.Contains("$2,697.48")&&cashText.Text.Contains("$1,300.00")&&cashText.Text.Contains("$802.56"),
                            "Household summary and Data status disagree.");
                    }
                    if(surface=="calendar"){
                        Check(calendar.Children.OfType<Button>().Count()==31&&selectedCell.ActualHeight>=45&&graph.SelectedIndex==19,
                            "Calendar cells collapsed or lost selection.");
                    }
                    if(surface=="inbox")Check(InboxGrid("InboxRows").ActualHeight>=96,"Statement rows crowded out.");
                }
            }
        }finally{Appearance.Apply(mode,teal);graph.InvalidateVisual();}
        Check(before.SequenceEqual(Digest()),"Rendering changed the money file.");
    }
    void CheckDialogChrome(string folder,string id,Window w,int width,int height){
        var mode=Appearance.Mode;bool teal=Appearance.Teal;var before=Digest();
        var output=Directory.CreateDirectory(Path.Combine(folder,"display")).FullName;
        try{
            foreach(var theme in new[]{"Light","Dark","Classic"}){
                Appearance.Apply(theme,false);
                foreach(var dpi in new[]{96,120,144}){
                    var root=(FrameworkElement)w.Content;
                    RenderElement(root,Path.Combine(output,id+"-"+theme+"-"+dpi+".png"),width,height,dpi);
                    var commands=VisualControls<Button>(root).Where(b=>b.Style==DesktopType.Role("MWCommand")).ToArray();
                    Check(commands.Length>0&&commands.All(b=>b.IsTabStop&&b.ActualWidth>=50&&b.ActualHeight>=25&&
                        VisualControls<TextBlock>(b).Any(t=>t.FontFamily.Source=="Segoe MDL2 Assets"&&t.Text.Length==1)),id+" toolbar missing icon, focus or label.");
                    Check(VisualControls<DataGrid>(root).Any(g=>g.ActualHeight>=80&&g.GridLinesVisibility==DataGridGridLinesVisibility.None),id+" list too short or grid lines restored.");
                }
            }
        }finally{Appearance.Apply(mode,teal);}
        Check(before.SequenceEqual(Digest()),id+" style review changed the fixture.");
    }
    void CheckBudgetHeader(string folder,bool comparing){
        var before=Digest();
        string name=comparing?"26-scenario-125.png":"25-baseline-125.png";
        RenderElement((FrameworkElement)Content,Path.Combine(folder,name),1040,680,120);
        var text=VisualControls<TextBlock>(householdTotals).Select(t=>t.Text).ToArray();
        Check(text.Length==(comparing?10:8)&&text.Contains("$497.44")&&text.Contains("$836.54")&&
            text.Contains("$2,697.48")&&text.Contains("$421.54")==comparing&&text.Contains("$2,217.48")==comparing,
            "Wrong surplus or forecast low in the summary.");
        Check(dataStatus.IsTabStop&&!Controls<TextBlock>(this).Contains(cashText)&&householdTotals.ActualHeight<=52&&
            categoriesGrid.TranslatePoint(new Point(),monthlySheet).Y<130&&categoriesGrid.ActualHeight>=340,
            "Budget metadata displaced the working grid.");
        var columns=categoriesGrid.Columns.Where(c=>c.Visibility==Visibility.Visible).ToList();
        double used=columns.Sum(c=>c.ActualWidth);
        Check(used<=categoriesGrid.ActualWidth&&columns.All(c=>c.ActualWidth>=60),
            "Budget columns need "+used+" of "+categoriesGrid.ActualWidth+" DIPs at 125%.");
        Check(!VisualControls<Viewbox>(householdTotals).Any(),"Budget figures should never be scaled down.");
        foreach(var amount in VisualControls<TextBlock>(householdTotals).Where(t=>t.Text.Contains("$"))){
            Check(amount.FontSize==DesktopType.Figure&&amount.ActualHeight<DesktopType.Figure*1.6,
                "Summary value wrapped or resized: "+amount.Text);
        }
        if(comparing){
            Activate(dataStatus);
            Check(inspectorMode=="Data status"&&Controls<TextBlock>(inspectorHost).Contains(cashText)&&
                cashText.Text.Contains("12 entries dated")&&cashText.Text.Contains("Reconciled through 2027-01-31"),
                "No dated coverage in Data status.");
            RenderElement((FrameworkElement)Content,Path.Combine(folder,"68-budget-data-status.png"),1040,680,120);
            Check(!VisualControls<ScrollViewer>(categoriesGrid).Any(scroll=>scroll.ScrollableWidth>1),
                "Opening Data status hid the last budget column.");
            Press(inspectorHost,Key.Escape,Keyboard.PreviewKeyDownEvent);
            Check(inspectorMode==""&&CurrentVariant.Id!=0,"Closing status lost comparison.");
        }else{
            InvokeMenu(this,"_Data status");Check(inspectorMode=="Data status","Data status menu failed.");
            Click(this,"Close pane");
        }
        Check(before.SequenceEqual(Digest()),"Showing coverage changed the money file.");
    }
    void CheckAppearance(string folder){
        string pref=PreferenceFile("appearance-v1");
        var serializer=new JavaScriptSerializer();
        Func<string> query=()=>serializer.Serialize(AccountAction(0,"household_report","month","2027-02-01","through","2027-02-17"));
        string report=query();var hash=Digest();
        try{
            tabs.SelectedIndex=1;var prior=register.Items.Cast<Row>().First();register.SelectedItem=prior;
            RenderMatrix(folder,"register",(FrameworkElement)Content,1100,690);
            foreach(string mode in new[]{"Dark","Classic","Light","Slate","Graphite","Midnight","System"}){
                InvokeMenu(this,"_Appearance...");var picker=Combo(openEntry,"AppearanceMode");
                Check(FocusManager.GetFocusedElement(openEntry)==picker&&picker.Focusable,"Appearance initial focus missed its selector.");
                picker.SelectedItem=mode;Controls<CheckBox>(openEntry).Single().IsChecked=mode=="Classic";
                Click(openEntry,"_Save");
                Check(Appearance.Mode==mode&&register.SelectedItem==prior,"Changing appearance lost register context.");
                CheckContrast("Ink","Paper");CheckContrast("Muted","Chrome");CheckContrast("SelectedInk","Selection");
                CheckContrast("Danger","DangerPaper");CheckContrast("Warning","WarningPaper");CheckContrast("Accent","Paper");
                if(mode=="Light"){RenderElement((FrameworkElement)Content,Path.Combine(folder,"59-register-Light.png"),1100,690,96);}
                if(mode=="Dark"||mode=="Classic"){
                    RenderElement((FrameworkElement)Content,Path.Combine(folder,"55-register-"+mode+".png"),1100,690,96);
                    InvokeMenu(this,"Full transaction _form...");Field(openEntry,"EntryPayee").Text="Fictional appearance review";
                    Combo(openEntry,"EntryCategory").Text="Household / Groceries";
                    Check(Combo(openEntry,"Source").SelectedItem==Selected,"Themed form lost source account.");
                    CaptureEntry(openEntry,Path.Combine(folder,"60-entry-"+mode+".png"));Click(openEntry,"Cancel");
                    Check(register.SelectedItem==prior,"Cancel lost the selected register row.");
                    tabs.SelectedIndex=0;RenderElement((FrameworkElement)Content,Path.Combine(folder,"56-budget-"+mode+".png"),1100,690,120);
                    BudgetCalendarOpen();RenderElement((FrameworkElement)Content,Path.Combine(folder,"57-calendar-"+mode+".png"),1180,760,120);
                    InvokeMenu(this,"_Appearance...");CaptureEntry(openEntry,Path.Combine(folder,"58-form-"+mode+".png"));Combo(openEntry,"AppearanceMode").SelectedItem="Light";Click(openEntry,"Cancel");
                    Appearance.Apply("System",false);Appearance.Restore();
                    Check(Appearance.Mode==mode&&Appearance.Teal==(mode=="Classic"),"Appearance preference did not survive reload or cancel.");
                    tabs.SelectedIndex=1;
                }
            }
            BudgetCalendarOpen();string month=budgetMonth.Text,cutoff=asOf.Text;
            var move=(RoutedUICommand)InputBindings.OfType<KeyBinding>().Single(b=>b.Key==Key.Right&&b.Modifiers==ModifierKeys.Alt).Command;
            move.Execute(null,this);Check(calendarMonth.Content.ToString().Contains(MonthDate(month).AddMonths(1).ToString("MMMM yyyy")),"Calendar keyboard month change failed.");
            PickContext(calendarMonth,"_Jump to month…");Combo(openEntry,"JumpMonth").SelectedIndex=MonthDate(month).Month-1;Field(openEntry,"JumpYear").Text=MonthDate(month).Year.ToString();Click(openEntry,"Go to month");
            Check(budgetMonth.Text==month&&asOf.Text==cutoff&&AutomationProperties.GetName(calendarMonth).Contains("month"),"Calendar jump lost context or label.");
            Check(query()==report&&hash.SequenceEqual(Digest()),"Appearance or calendar browsing changed assistant report or money file.");
        }finally{File.Delete(pref);Appearance.Restore();}
    }
 }
}
