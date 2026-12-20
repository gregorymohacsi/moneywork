using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    const string RateScopeNote="Earlier months and explicit overrides stay as entered.\nBill dates and amounts stay the same. No payments are posted.";
    // Monthly and Annual pass the identical review back to the core. The
    // window only formats dates and money, including a preserved zero.
    Action PreviewRate(string month,string category,string flow,string amount,long revision,Action after){
        var review=Core.Dict(AccountAction(0,"preview_budget_rate","month",month,"category",category,
            "flow",flow,"amount",amount)["review"]);
        if(Core.Num(review["revision"])!=revision)
            throw new Exception("The budget changed. Reopen the target to review the latest figures.");
        var start=Core.Dict(review["start"]);
        var next=review["next"]==null?null:Core.Dict(review["next"]);
        var first=RateDate(start);
        string span=first.ToString("MMMM yyyy");
        if(next==null)span+=" onward";
        else if(RateDate(next)>first.AddMonths(1))span+=" – "+RateDate(next).AddMonths(-1).ToString("MMMM yyyy");
        var form=new EntryForm("Review recurring target","Baseline    |    "+flow+"    ·    "+category){Width=535};
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Action<string,string,bool> line=(label,value,emphasis)=>{
            int n=grid.RowDefinitions.Count;grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var caption=new TextBlock{Text=label,Margin=new Thickness(0,4,18,5),Foreground=Appearance.Get("Muted")};
            var text=new TextBlock{Text=value,Margin=new Thickness(0,3,0,5),TextWrapping=TextWrapping.Wrap};
            if(emphasis){text.FontSize=DesktopType.Pane;text.FontWeight=FontWeights.SemiBold;}
            Grid.SetRow(caption,n);Grid.SetRow(text,n);Grid.SetColumn(text,1);
            grid.Children.Add(caption);grid.Children.Add(text);
        };
        Func<object,string> money=n=>n==null?"Unset":Core.Money(n);
        line(review["existing_cents"]==null?"Monthly target":"Replace rate",money(review["existing_cents"]??review["inherited_cents"])+"   →   "+Core.Money(start["cents"]),true);
        line("Effective",span,false);
        if(next!=null)line("Next rate kept",Core.Money(next["cents"])+" from "+RateDate(next).ToString("MMMM yyyy"),false);
        long count=Core.Num(review["override_count"]);
        var kept=Core.Arr(review["first_overrides"]).Select(Core.Dict).Select(r=>RateDate(r).ToString("MMM yyyy")+"  "+Core.Money(r["cents"])).ToList();
        if(count>kept.Count)kept.Add("and "+(count-kept.Count)+" more");
        line("Overrides kept",count==0?"None in this period":String.Join("    ·    ",kept),false);
        line(first.Year+" category plan",money(review["year_before_cents"])+"   →   "+Core.Money(review["year_after_cents"]),true);
        form.Detail(grid);
        form.Detail(new TextBlock{Text=RateScopeNote,
            TextWrapping=TextWrapping.Wrap,Foreground=Appearance.Get("Muted")});
        form.Finish("Apply target",()=>{
            EditPlan(month,new Dictionary<string,object>{{"operation","recurring"},{"review",review}},revision);
            return after;
        });
        form.StartOnDefault();return ()=>Present(form);
    }
    static DateTime RateDate(Dictionary<string,object> row){
        return DateTime.ParseExact((string)row["month"],"yyyy-MM-dd",CultureInfo.InvariantCulture);
    }
 }
}
