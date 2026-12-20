using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    readonly RoutedUICommand annualDetailsCommand=new RoutedUICommand("Annual cell details","AnnualDetails",typeof(MainWindow));
    Border annualDetails;
    ScrollViewer annualDetailsScroll;
    Button annualDetailsToggle,annualDetailsClose,annualPostings;
    TextBlock detailPeriod,detailPath,detailPlan,detailActual,detailOrigin,detailCoverage,detailScope;
    string yearPlans;
    object yearCapacity;

    void BindAnnualDetails(){
        CommandBindings.Add(new CommandBinding(annualDetailsCommand,(s,e)=>Safe(ToggleAnnualDetails),
            (s,e)=>e.CanExecute=inAnnual&&SelectedLine!=null));
        InputBindings.Add(new KeyBinding(annualDetailsCommand,Key.F4,ModifierKeys.None));
    }
    void AddAnnualDetailsButton(DockPanel head){
        annualDetailsToggle=ContextButton("AnnualDetailsToggle","Show or hide selected cell details (F4)",ToggleAnnualDetails);
        annualDetailsToggle.Content="Details";DesktopChrome.Tool(annualDetailsToggle,DesktopChrome.Info);
        DockPanel.SetDock(annualDetailsToggle,Dock.Right);head.Children.Add(annualDetailsToggle);
    }
    static TextBlock DetailLine(Panel panel,double size,bool strong,bool muted,int space){
        var line=new TextBlock{FontSize=size,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,
            Foreground=Appearance.Get(muted?"Muted":"Ink"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,space,0,0)};
        panel.Children.Add(line);return line;
    }
    static TextBlock DetailFigure(Panel panel,string label){
        var row=new DockPanel{Margin=new Thickness(0,6,0,0)};
        var name=DetailLine(row,DesktopType.Body,false,false,0);
        name.Text=label;name.VerticalAlignment=VerticalAlignment.Center;
        var value=DetailLine(row,DesktopType.Pane,true,false,0);
        value.TextAlignment=TextAlignment.Right;
        panel.Children.Add(row);return value;
    }
    void AddAnnualDetailsPane(DockPanel panel){
        var body=new DockPanel();
        var title=new DockPanel{Background=Appearance.Get("Header")};
        annualDetailsClose=ContextButton("CloseAnnualDetails","Close cell details (F4)",ToggleAnnualDetails);
        DesktopChrome.Icon(annualDetailsClose,DesktopChrome.Close,(string)annualDetailsClose.ToolTip);
        DockPanel.SetDock(annualDetailsClose,Dock.Right);title.Children.Add(annualDetailsClose);
        detailPeriod=DetailLine(title,DesktopType.Body,true,false,0);
        detailPeriod.VerticalAlignment=VerticalAlignment.Center;detailPeriod.Margin=new Thickness(10,4,0,4);
        DockPanel.SetDock(title,Dock.Top);body.Children.Add(title);
        var info=new StackPanel{Margin=new Thickness(10,8,10,3)};
        detailPath=DetailLine(info,DesktopType.Pane,true,false,0);
        detailScope=DetailLine(info,DesktopType.Body,false,true,3);
        info.Children.Add(new Separator{Margin=new Thickness(0,8,0,1)});
        detailPlan=DetailFigure(info,"Plan");
        detailActual=DetailFigure(info,"Actual");
        detailOrigin=DetailLine(info,DesktopType.Body,false,false,10);
        detailCoverage=DetailLine(info,DesktopType.Body,false,true,6);
        annualPostings=ContextButton("AnnualPostingLink","Open the recorded postings (Shift+Enter from the grid)",()=>OpenMonthly(true));
        annualPostings.HorizontalAlignment=HorizontalAlignment.Left;annualPostings.Foreground=Appearance.Get("Accent");
        annualPostings.Padding=new Thickness(0,4,5,4);annualPostings.Margin=new Thickness(0,5,0,0);
        info.Children.Add(annualPostings);
        annualDetailsScroll=new ScrollViewer{Content=info,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        body.Children.Add(annualDetailsScroll);
        annualDetails=new Border{Child=body,Width=248,Margin=new Thickness(5,0,0,0),BorderBrush=Appearance.Get("Line"),
            BorderThickness=new Thickness(1),Background=Appearance.Get("Paper"),Visibility=Visibility.Collapsed};
        AutomationProperties.SetName(annualDetails,"Annual budget cell details");
        annualDetails.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;ToggleAnnualDetails();}
        };
        DockPanel.SetDock(annualDetails,Dock.Right);panel.Children.Add(annualDetails);
    }
    void SetAnnualDetails(bool show){
        annualDetails.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        DesktopChrome.Active(annualDetailsToggle,show);
        if(show)UpdateAnnualDetails();
    }
    void ToggleAnnualDetails(){
        if(!inAnnual||SelectedLine==null)return;
        bool chart=annualPlot.Visibility==Visibility.Visible&&FocusManager.GetFocusedElement(this)==annualPlot;
        SetAnnualDetails(annualDetails.Visibility!=Visibility.Visible);
        annualSheet.UpdateLayout();
        if(chart){
            RevealYearCell();annualPlot.Focus();FocusManager.SetFocusedElement(this,annualPlot);
        }else FocusAnnual();
    }

    // Presentation only. Read the selected cell, its resolved layers and
    // coverage directly from the annual response, even for a zero override.
    void UpdateAnnualDetails(){
        var row=SelectedLine;
        if(annualDetails.Visibility!=Visibility.Visible||row==null)return;
        var m=SelectedMonth;bool monthly=HasMonthCell;
        var value=monthly?row.Cells[annualIndex]:row.Total;
        detailPeriod.Text=monthly?m.Display:FixedBudget?BudgetSpan(annualMonths[0].Start,annualMonths[11].End):m.Date.ToString("yyyy")+"   ·   Year total";
        detailPath.Text=row.Title;
        detailScope.Text=monthly?m.Name:(String.IsNullOrEmpty(yearPlans)?"Baseline":"Scenarios by month\n"+yearPlans);
        Func<object,string> format=n=>value.Result?Core.SignedMoney(n):Core.Money(n);
        detailPlan.Text=value.Planned==null?"Unset":format(value.Planned);
        detailActual.Text=value.Actual==null?"Unavailable":format(value.Actual);
        string source=monthly?AnnualBasis(value.Source,FixedBudget):FixedBudget?"Twelve cycles":"Calendar year total";
        if(row.IsSummary){
            source=row.Category=="Surplus"?"Income less spending":row.Category=="Income"?"Household income":"Household spending";
            if(!monthly&&row.Category=="Spending"&&Core.Num(yearCapacity)!=0)
                source+="\nUnallocated in caps   "+Core.Money(yearCapacity);
        }else if(monthly&&value.Source=="recurring"&&value.Layers!=null&&value.Layers.ContainsKey("recurring")){
            source="Recurring from "+RateDate(Core.Dict(value.Layers["recurring"])).ToString("MMMM yyyy");
        }else if(monthly&&value.Changed&&value.Planned!=null){
            source=FixedBudget?"Cycle override for "+m.ShortRange:AnnualBasis(value.Source)+" for "+m.Date.ToString("MMMM");
        }
        if(monthly&&m.Plan!=null&&!row.IsSummary&&!row.IsGroup&&value.Source!="scenario")source+=" (baseline)";
        detailOrigin.Text=source;
        detailCoverage.Text=monthly?m.Explain:postedCutoff.Text;
        bool can=CanInspectAnnual;
        annualPostings.Visibility=can?Visibility.Visible:Visibility.Collapsed;
        if(can){
            int count=value.PostingIds.Length;
            annualPostings.Content="View "+count+(count==1?" posting":" postings")+"  ›";
        }
        annualDetailsScroll.ScrollToTop();
    }
 }
}
