using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
namespace Moneywork {
 partial class App{
    static readonly System.Collections.Generic.List<string> demoFiles=new System.Collections.Generic.List<string>();
    static void CleanDemos(){
        foreach(string file in demoFiles){
            try{File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    static void SelectDb(string path,string command,string unit=null,FileFormats formats=null){
        string previous=Core.Db;
        Core.Db=path;
        try{
            if(unit!=null)Core.UseUnit((string)Core.Call(Core.Req("create_file","currency",unit,"formats",formats)),FileFormats.Read());
            else {
                Core.Call(Core.Req(command));
                Core.UseUnit((string)Core.Call(Core.Req("file_currency")),FileFormats.Read());
            }
        }catch{Core.Db=previous;throw;}
    }
    static void NewSample(string command){
        string path=Path.Combine(Path.GetTempPath(),"Moneywork-Demo-"+Guid.NewGuid().ToString("N")+".sqlite");
        try{SelectDb(path,command);}catch{if(File.Exists(path))File.Delete(path);throw;}
        if(!Smoke)demoFiles.Add(path);
    }
    static void CreateMoneyFile(string path,string unit="NZD",FileFormats formats=null){
        using(var reserved=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
        SelectDb(path,"create_file",unit,formats);
    }
    public static bool ChooseFile(bool create,bool demo){
        if(demo){NewSample("sample_household");return true;}
        if(create){
            string unit=null;FileFormats formats=null;
            CurrencyWindow((code,fm)=>{unit=code;formats=fm;}).ShowDialog();
            if(unit==null)return false;
            var f=new SaveFileDialog{Filter="Moneywork database (*.sqlite)|*.sqlite",FileName="Household.sqlite"};
            if(f.ShowDialog()!=true)return false;
            CreateMoneyFile(f.FileName,unit,formats);return true;
        }
        var op=new OpenFileDialog{Filter="Moneywork database (*.sqlite)|*.sqlite",CheckFileExists=true};
        if(op.ShowDialog()!=true)return false;SelectDb(op.FileName,"accounts");return true;
    }
    internal static Window Welcome(Action<MainWindow> open,Func<bool,bool,bool> choose=null,bool unavailable=false){
        if(choose==null)choose=ChooseFile;
        var w=new Window{Title="Moneywork",Width=445,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterScreen,ResizeMode=ResizeMode.NoResize,Background=Appearance.Get("Chrome")};
        var panel=new StackPanel();w.Content=new Border{Background=w.Background,Padding=new Thickness(14),Child=panel};
        panel.Children.Add(new TextBlock{Text="Moneywork",Style=DesktopType.Role("MWTitle"),Margin=new Thickness(0,0,0,3)});
        panel.Children.Add(new TextBlock{Text="Personal finance   ·   Local files",Foreground=Appearance.Get("Ink"),Margin=new Thickness(0,0,0,12)});
        StartupNotice(w,panel,unavailable);
        Action<string,bool,bool> choice=(label,create,sample)=>{
            var b=new Button{Content=label,IsDefault=sample,HorizontalContentAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,2,0,2),Padding=new Thickness(8,5,8,5)};
            b.Click+=(s,e)=>{try{if(choose(create,sample)){open(new MainWindow(sample));w.Close();}}catch(Exception ex){if(Smoke)throw;MessageBox.Show(w,ex.Message,"Moneywork",MessageBoxButton.OK,MessageBoxImage.Warning);}};
            panel.Children.Add(b);
        };
        choice("Explore a _fictional household",false,true);
        panel.Children.Add(new TextBlock{Text="The NZD demo resets each time.",TextWrapping=TextWrapping.Wrap,Foreground=Appearance.Get("Ink"),Margin=new Thickness(8,2,8,12)});
        choice("_Create a new money file...",true,false);choice("_Open an existing money file...",false,false);
        var restore=new Button{Content="_Restore backup as copy...",HorizontalContentAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(0,2,0,2),Padding=new Thickness(8,5,8,5)};
        restore.Click+=(s,e)=>SnapshotWindow.Open(w,true);panel.Children.Add(restore);
        var tool=new Button{Content="Credit card _payoff calculator…",ToolTip="Compare payment amounts without opening a money file.",
            Margin=new Thickness(0,9,0,0),HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(8,5,8,5)};
        tool.Click+=(s,e)=>MainWindow.OpenStandaloneCard(w);panel.Children.Add(tool);return w;
    }
    public static MainWindow OpenFixtureThroughWelcome(string file,bool create,string unit="NZD",FileFormats formats=null){
        if(!Smoke)throw new InvalidOperationException();
        MainWindow result=null;var welcome=Welcome(w=>result=w,(newFile,sample)=>{
            if(newFile!=create||sample)throw new Exception("Wrong welcome choice.");
            if(create)CreateMoneyFile(file,unit,formats);else SelectDb(file,"accounts");return true;});
        MainWindow.ChooseFixtureWelcome(welcome,create);return result;
    }
    static void CheckWelcomeSample(string folder){
        MainWindow sample=null;var welcome=Welcome(win=>sample=win);
        MainWindow.RenderElement((FrameworkElement)welcome.Content,Path.Combine(folder,"24-start.png"),430,310);
        try{MainWindow.InvokeSample(welcome);sample.CheckSample(folder);}
        finally{if(sample!=null)sample.Close();Core.StopEngine();if(Core.Db!=null)File.Delete(Core.Db);Core.Db=null;}
    }
 }
 partial class MainWindow{
    public static void ChooseFixtureWelcome(Window w,bool create){Click(w,create?"_Create a new money file...":"_Open an existing money file...");}
    public static void InvokeSample(Window w){Click(w,"Explore a _fictional household");}
    internal static void CheckWorkspace(string folder){
        ExerciseAppearance(folder);ExerciseBudgetPlans(folder);ExerciseBudgetAllocation(folder);ExerciseSpendingReport(folder);ExercisePaydayCalendar(folder);
    }
    public void CheckSample(string folder){
        if(tabs.SelectedIndex!=0||Selected.Balance!=288448||!cashText.Text.Contains("$2,697.48 on 2027-02-17"))throw new Exception("Welcome sample did not open the expected February budget.");
        RenderTo(System.IO.Path.Combine(folder,"25-sample-budget.png"));
        CheckBudgetHeader(folder,false);budgetVariant.SelectedIndex=1;
        if(!cashText.Text.Contains("$2,217.48 on 2027-02-17")||!budgetWarnings.Text.Contains("buffer breach"))throw new Exception("Sample scenario did not predict the cash buffer breach.");
        RenderTo(System.IO.Path.Combine(folder,"26-sample-scenario.png"));
        CheckBudgetHeader(folder,true);tabs.SelectedIndex=2;if(budgetCalendar.IsChecked!=true)throw new Exception("Calendar tab lost budget context.");RenderTo(System.IO.Path.Combine(folder,"27-sample-calendar.png"));ExerciseRefinement(folder);ExerciseMonthTools(folder);ExerciseSplit(folder);ExercisePayeeRule(folder);ExerciseInbox(folder);ExerciseInline(folder);ExerciseEntryPaths(folder);ExerciseLoanProjection(folder);ExerciseAccountDates(folder);ExerciseAppearance(folder);ExerciseBudgetPlans(folder);ExerciseBudgetAllocation(folder);ExerciseSpendingReport(folder);ExercisePaydayCalendar(folder);
    }
 }
}
