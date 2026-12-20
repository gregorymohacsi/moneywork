using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
namespace Moneywork {
 partial class MainWindow {
    void OpenMonthReview(DateTime? month=null){
        var cut=BudgetDate(asOf.Text);var first=month??new DateTime(cut.Year,cut.Month,1);
        ShowAnalysis("Monthly review",()=>MonthReviewPage(first,BudgetDate(asOf.Text)));
    }
    UIElement MonthReviewPage(DateTime first,DateTime cut){
        DateTime last=first.AddMonths(1).AddDays(-1);
        if(cut<first)return Btn("Review through "+Iso(cut),()=>OpenMonthReview());
        var end=last>cut?cut:last;
        var root=new DockPanel{Margin=new Thickness(14,6,14,10)};
        var bar=Toolbar(root);
        bar.Children.Add(DesktopChrome.Tool(Btn("Previous",()=>OpenMonthReview(first.AddMonths(-1))),DesktopChrome.Back));
        bar.Children.Add(CaptionText("  "+first.ToString("MMMM yyyy")+"  ","Ink",15,true));
        var next=DesktopChrome.Tool(Btn("Next",()=>OpenMonthReview(first.AddMonths(1))),DesktopChrome.Forward);
        next.IsEnabled=last<cut;bar.Children.Add(next);
        var status=CaptionText("","Accent",14,true);status.Margin=new Thickness(18,0,0,0);bar.Children.Add(status);
        var content=new StackPanel{MaxWidth=1130,Margin=new Thickness(0,4,0,8)};
        root.Children.Add(new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var path=FavouritePath("month-review");var saved=ReadFavourites<bool>(path);
        var prefix=first.ToString("yyyy-MM")+"/";
        var checks=new List<CheckBox>();
        Action progress=()=>status.Text=checks.Count(c=>c.IsChecked==true)+" of 6 reviewed";
        content.Children.Add(CaptionText("Through "+end.ToString("d MMM yyyy")+(last>end?"  ·  Month in progress":"")+"  ·  Ticks don’t reconcile statements."));
        Action<string,string,string,UIElement,UIElement> step=(key,title,description,action,below)=>{
            string id=prefix+key;bool done;saved.TryGetValue(id,out done);
            var line=new DockPanel();var check=new CheckBox{IsChecked=done,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)};
            AutomationProperties.SetName(check,"Reviewed "+title);checks.Add(check);DockAt(line,check,Dock.Left);
            check.Click+=(s,e)=>Safe(()=>{
                saved[id]=check.IsChecked==true;WritePreference(path,saved);if(App.Smoke)testSelections.Add(path);progress();
            });
            DockAt(line,action,Dock.Right);
            var labels=new StackPanel{Margin=new Thickness(0,0,12,0)};
            labels.Children.Add(CaptionText(title,"Ink",15,true));
            if(description.Length>0)labels.Children.Add(CaptionText(description));
            line.Children.Add(labels);
            var card=new StackPanel();card.Children.Add(line);if(below!=null)card.Children.Add(below);
            content.Children.Add(new Border{Child=card,BorderThickness=new Thickness(0,0,0,1),BorderBrush=Appearance.Get("Line"),Padding=new Thickness(7,9,2,9)});
        };
        var banks=accounts.Where(a=>CashKind(a.Type)||a.Type=="Credit card"||a.Type=="Revolving credit").ToList();
        var choose=new ComboBox{ItemsSource=banks,DisplayMemberPath="Name",Width=177,SelectedItem=banks.Contains(Selected)?Selected:banks.FirstOrDefault(),VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(choose,"Account to reconcile");
        var reconcile=new StackPanel{Orientation=Orientation.Horizontal};reconcile.Children.Add(choose);
        var go=DesktopChrome.Tool(Btn("Reconcile",()=>{var a=choose.SelectedItem as Account;if(a!=null){OpenAccount(a);CheckBalance();}}),"\uE73E","Compare the bank’s closing date and balance with this account.");
        go.IsEnabled=banks.Any();reconcile.Children.Add(go);
        step("bank","Bank statements","",reconcile,null);
        var all=BudgetPosting.Read(Core.Call(Core.Req("activity_report","from",Iso(first.AddMonths(-1)),"through",Iso(end),"id",0)));
        string monthStart=Iso(first);
        var now=all.Where(p=>String.CompareOrdinal(p.Date,monthStart)>=0).ToList();
        var missing=now.Where(p=>SamePath(p.Category,"Uncategorised")).ToList();
        var prior=new HashSet<string>(all.Except(now).Where(p=>p.Amount<0).Select(p=>p.Payee),StringComparer.OrdinalIgnoreCase);
        var unusual=now.Where(p=>p.Amount<=-100&&!prior.Contains(p.Payee)).OrderBy(p=>p.Amount).ToList();
        Action<string,string,string,List<BudgetPosting>> inspect=(key,title,hint,items)=>{
            DataGrid grid=null;grid=PostingGrid("Review"+key,true,()=>{var row=grid.SelectedItem as BudgetPosting;if(row!=null)RevealPosting(row.AccountId,row.Id);});
            grid.Height=156;grid.ItemsSource=items;grid.Visibility=Visibility.Collapsed;
            var open=DesktopChrome.Tool(Btn("Inspect  ·  "+items.Count,()=>grid.Visibility=grid.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible),DesktopChrome.Open,"Double-click a row to open it in the register.");
            open.IsEnabled=items.Count>0;
            step(key,title,hint,open,grid);
        };
        inspect("missing","Uncategorised transactions","",missing);
        inspect("new","Unusual expenses",Core.Symbol+"100+ purchases or splits at payees absent last month",unusual);
        var report=ReadStatement(first.Year,cut);int index=first.Month-1;
        var targets=report.Lines.Where(l=>l.Flow=="Expense"&&!l.IsGroup&&report.Number(l,index,1)>0).ToList();
        var over=targets.Where(l=>report.Number(l,index,0)>report.Number(l,index,1)).ToList();
        string note=targets.Any()?over.Count+" of "+targets.Count+" monthly targets exceeded. "+String.Join(", ",over.Take(3).Select(l=>l.Category)):
            "No calendar-month expense targets. Check any pay-cycle targets in Planning.";
        var compare=Btn("Compare",()=>{OpenStatement(first.Year);Controls<ComboBox>(analysisHost).Single(c=>c.Name=="StatementMode").SelectedIndex=2;});
        if(FixedBudget&&!targets.Any())compare=Btn("Pay-cycle budget",()=>OpenMonthly(false));
        step("budget","Spending vs budget",note,DesktopChrome.Tool(compare,DesktopChrome.Chart),null);
        step("values","Home and investments","",DesktopChrome.Tool(Btn("Account values",OpenAccountValues),DesktopChrome.History,"Check the value, date and source."),null);
        var finish=new StackPanel{Orientation=Orientation.Horizontal};
        finish.Children.Add(DesktopChrome.Tool(Btn("Export Excel",()=>SaveStatement(ReadStatement(first.Year,end))),"\uE896","Export the financial statement through "+Iso(end)));
        finish.Children.Add(DesktopChrome.Tool(Btn("Save snapshot",()=>SnapshotWindow.Open(this,false)),"\uE74E","Back up the current money file."));
        var margin=now.Sum(p=>p.Amount);
        step("statement","Household statement","Net income "+WorthMoney(margin),finish,null);
        progress();return root;
    }
 }
}
