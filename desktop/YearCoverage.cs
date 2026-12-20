using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    static string YearMetrics(Map totals,Map b,bool annual,bool partial,bool explain=true){
        if(!annual)return "";
        var rate=b["savings_rate"]==null?"Unavailable (no positive income)":Convert.ToDouble(b["savings_rate"]).ToString("0.0")+"%";
        return (partial?"Provisional    ·    ":"")+"Classified surplus  "+Core.SignedMoney(b["surplus"])+
            "    ·    Savings rate  "+rate+(explain?"   (income − spending) ÷ income":"")+"    ·    Covered through  "+(b["covered_through"]??"None");
    }
    Window smokeCoverage;
    void CoverageSheet(Window owner,Map data){
        var b=Core.Dict(data["bridge"]);
        var w=new Window{Title="Statement coverage and cash bridge   ·   "+data["year"],Width=1040,Height=570,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Paper"),Foreground=ink};
        if(owner.IsLoaded)w.Owner=owner;DesktopType.WindowText(w);
        var panel=new StackPanel{Margin=new Thickness(12)};
        w.Content=new ScrollViewer{Background=Appearance.Get("Paper"),Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
        panel.Children.Add(DesktopType.Text("MWTitle","Monthly statements through "+data["through"]+"    ·    "+Core.Unit));
        panel.Children.Add(Label("✓  Reconciled     ◐  Partial     ?  Missing     —  Future or unopened     ·     Verified exports are separate evidence in Year Review."));
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(204)});
        for(int i=0;i<12;i++)grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(54)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(116)});
        Action<int,string,string> cell=(col,name,hint)=>{
            var text=Label(name);text.ToolTip=hint;text.TextTrimming=TextTrimming.CharacterEllipsis;
            if(col>0)text.TextAlignment=TextAlignment.Center;
            int i=grid.RowDefinitions.Count-1;
            var frame=new Border{Background=Appearance.Get(i==0?"Header":i%2==1?"Stripe":"Paper"),Child=text};
            Grid.SetColumn(frame,col);Grid.SetRow(frame,i);grid.Children.Add(frame);
        };
        grid.RowDefinitions.Add(new RowDefinition());
        cell(0,"Account","Account");cell(13,"Last close","Last statement end");
        for(int j=1;j<=12;j++)cell(j,new DateTime(2026,j,1).ToString("MMM"),"Calendar month");
        foreach(var a in Core.Arr(b["coverage"]).Select(Core.Dict)){
            grid.RowDefinitions.Add(new RowDefinition());
            cell(0,(string)a["name"],(string)a["name"]);cell(13,(string)a["last"]??"—","Last statement end");
            int j=0;
            foreach(string s in Core.Arr(a["months"]))cell(++j,s=="covered"?"✓":s=="partial"||s=="to date"?"◐":s=="missing"?"?":"—",s);
        }
        panel.Children.Add(grid);
        if(data["observed"]!=null){
            var headline=DesktopType.Text("MWPaneTitle",YearMetrics(Core.Dict(data["observed"]),b,true,(bool)data["incomplete"]));
            headline.TextWrapping=TextWrapping.Wrap;headline.MaxWidth=955;headline.HorizontalAlignment=HorizontalAlignment.Left;
            headline.Margin=new Thickness(4,10,4,6);panel.Children.Add(headline);
            panel.Children.Add(Label("Linked principal repaid    "+Core.Money(b["principal"])+"        Interest expense    "+Core.Money(b["interest"])+"    ·    Included in spending"));
            panel.Children.Add(Label("Cash movement    "+Core.SignedMoney(b["cash"])+"    =    surplus − linked principal + other cash movements ("+Core.SignedMoney(b["other_cash"])+")"));
            panel.Children.Add(Label("Net worth change    "+Core.SignedMoney(b["worth_change"])+"    ·    Difference from classified surplus    "+Core.SignedMoney(b["other_worth"])));
            panel.Children.Add(Label("Spending plan less actual    "+Core.SignedMoney(b["variance"])+"    ·    "+b["compared"]+" complete periods with targets"));
            panel.Children.Add(Label("Other movements can include transfers out of cash, unresolved postings and credit settlements. Worth also reflects opening balances and valuations."));
        }else panel.Children.Add(Label("No observed actuals for this period."));
        var close=Btn("Close",w.Close);close.IsCancel=true;close.HorizontalAlignment=HorizontalAlignment.Right;panel.Children.Add(close);
        if(App.Smoke)smokeCoverage=w;else w.ShowDialog();
    }
 }
}
