using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
namespace Moneywork {
 partial class MainWindow {
    public sealed class DesktopLayout {
        public bool Maximised,Folded,Detailed;
        public bool? Inspector;
        public double Accounts,Width,Height;
    }
    DesktopLayout RestoreDesktop(){
        var saved=new DesktopLayout();
        if(App.Smoke)return saved;
        try{
            string file=PreferenceFile("desktop-v1");
            if(File.Exists(file))saved=new JavaScriptSerializer().Deserialize<DesktopLayout>(File.ReadAllText(file))??saved;
        }catch(IOException){}catch(InvalidOperationException){}catch(ArgumentException){}catch(UnauthorizedAccessException){}
        if(saved.Width>=MinWidth)Width=Math.Min(saved.Width,SystemParameters.WorkArea.Width);
        if(saved.Height>=MinHeight)Height=Math.Min(saved.Height,SystemParameters.WorkArea.Height);
        if(saved.Maximised)WindowState=WindowState.Maximized;
        if(saved.Accounts>=175&&saved.Accounts<=370){
            expandedWidth=saved.Accounts;accountWidth.Width=new GridLength(expandedWidth);
        }
        showInspector=saved.Inspector;detailedHome=saved.Detailed;
        return saved;
    }
    Action switchFullScreen;
    void ToggleFullScreen(){if(switchFullScreen!=null)switchFullScreen();}
    void InstallFullScreen(DockPanel root,Grid layout,UIElement navigationBar,UIElement sidebar,UIElement divider,DesktopLayout saved){
        bool full=false;
        WindowState prior=WindowState.Normal;var style=WindowStyle;var resize=ResizeMode;
        var chrome=root.Children.Cast<UIElement>().Where(c=>c!=layout).Concat(new[]{navigationBar,sidebar,divider}).ToList();
        var pages=(DockPanel)((FrameworkElement)navigationBar).Parent;
        var exit=DesktopChrome.Tool(Btn("Exit full screen   Esc",ToggleFullScreen),"\uE73F");
        exit.HorizontalAlignment=HorizontalAlignment.Right;exit.Visibility=Visibility.Collapsed;
        DockPanel.SetDock(exit,Dock.Top);pages.Children.Insert(0,exit);
        switchFullScreen=()=>{
            full=!full;
            if(full)prior=WindowState;
            foreach(var el in chrome)el.Visibility=full?Visibility.Collapsed:Visibility.Visible;
            Grid.SetColumn(pages,full?0:2);Grid.SetColumnSpan(pages,full?3:1);
            exit.Visibility=full?Visibility.Visible:Visibility.Collapsed;
            WindowState=WindowState.Normal;
            WindowStyle=full?WindowStyle.None:style;
            ResizeMode=full?ResizeMode.NoResize:resize;
            WindowState=full?WindowState.Maximized:prior;
        };
        PreviewKeyDown+=(s,e)=>{if(full&&e.Key==Key.Escape&&Keyboard.Modifiers==ModifierKeys.None){e.Handled=true;ToggleFullScreen();}};
        Closing+=(s,e)=>{
            if(App.Smoke||!IsLoaded||e.Cancel)return;
            var bounds=RestoreBounds;
            if(!bounds.IsEmpty){saved.Width=bounds.Width;saved.Height=bounds.Height;}
            saved.Maximised=(full?prior:WindowState)==WindowState.Maximized;
            saved.Accounts=collapsed?expandedWidth:accountWidth.ActualWidth;saved.Inspector=showInspector;saved.Detailed=detailedHome;
            try{WritePreference(PreferenceFile("desktop-v1"),saved);}
            catch(IOException){}catch(UnauthorizedAccessException){}
        };
    }
    sealed class SearchHit {
        public string Display{get;set;}
        public string Terms;
        public Action Open;
    }
    IEnumerable<SearchHit> SearchItems(){
        foreach(var a in accounts)yield return new SearchHit{Display="Account    ·    "+a.Name+"    "+Core.Money(a.Balance),Terms=a.Type,Open=()=>OpenAccount(a)};
        foreach(var report in SavedReports().Concat(StandardReports()).Where(l=>l.Open!=null))
            yield return new SearchHit{Display=report.Section+"    ·    "+report.Title,Terms=report.Description,Open=report.Open};
        foreach(var row in AllEntries().OrderByDescending(r=>r.Date).ThenByDescending(r=>r.Id)){
            decimal amount=(row.Deposit??0m)-(row.Payment??0m);
            yield return new SearchHit{Display=row.Date+"    "+WorthMoney(amount)+"    "+row.Payee+"    ·    "+row.AccountName+"    ·    "+row.Category,
                Terms=row.Memo+" "+amount.ToString("0.00"),Open=()=>RevealPosting(row.Owner.Id,row.Id)};
        }
    }
    void SearchMoneywork(){
        var dialog=new Window{Title="Search Moneywork",Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=Math.Min(840,ActualWidth*.9),Height=Math.Min(550,ActualHeight*.86),Background=Appearance.Get("Paper")};
        DesktopType.WindowText(dialog);
        var body=new DockPanel{Margin=new Thickness(16)};dialog.Content=body;
        var query=new TextBox{FontSize=17,Padding=new Thickness(8,5,8,5)};
        System.Windows.Automation.AutomationProperties.SetName(query,"Search Moneywork");
        DockAt(body,query,Dock.Top);
        DockAt(body,CaptionText("Accounts, reports, favourites and transactions    ·    ↑ ↓ to select    ·    Enter to open    ·    Esc to close"),Dock.Top);
        var count=CaptionText("");DockAt(body,count,Dock.Bottom);
        var results=new ListBox{DisplayMemberPath="Display",Background=Appearance.Get("Paper"),Foreground=Appearance.Get("Ink")};
        body.Children.Add(results);
        var hits=SearchItems().ToList();
        Action filter=()=>{
            var words=query.Text.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            var found=hits.Where(h=>words.All(word=>Includes(h.Display,word)||Includes(h.Terms,word))).ToList();
            results.ItemsSource=found;results.SelectedIndex=found.Count>0?0:-1;
            if(found.Count>0)results.ScrollIntoView(found[0]);count.Text=found.Count==0?"No matches":found.Count+" results";
        };
        query.TextChanged+=(s,e)=>filter();filter();
        dialog.Loaded+=(s,e)=>query.Focus();
        Action open=null;
        Action choose=()=>{var hit=results.SelectedItem as SearchHit;if(hit!=null){open=hit.Open;dialog.Close();}};
        results.MouseDoubleClick+=(s,e)=>{if(ItemsControl.ContainerFromElement(results,e.OriginalSource as DependencyObject) is ListBoxItem)choose();};
        dialog.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;dialog.Close();}
            else if(e.Key==Key.Enter){e.Handled=true;choose();}
            else if((e.Key==Key.Down||e.Key==Key.Up)&&results.Items.Count>0){
                e.Handled=true;results.SelectedIndex=Math.Max(0,Math.Min(results.Items.Count-1,results.SelectedIndex+(e.Key==Key.Down?1:-1)));
                results.ScrollIntoView(results.SelectedItem);
            }
        };
        dialog.ShowDialog();if(open!=null)open();
    }
 }
}
