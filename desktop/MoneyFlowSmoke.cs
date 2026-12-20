using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    void FlowJourney(string folder,long split){
        detailedHome=true;
        var before=Digest();var root=(FrameworkElement)Content;
        InvokeMenu(this,"Customize Overview...");
        var order=Controls<ListBox>(layoutWindow).Single();
        var options=order.Items.Cast<CheckBox>().ToList();
        var item=options.Single(c=>Equals(c.Content,CardTitle("flow")));
        Check(item.IsChecked!=true,"Flow must be opt-in.");
        item.IsChecked=true;Click(layoutWindow,"Cancel");
        Check(!mixCards.ContainsKey("flow"),"Customise Cancel enabled flow.");
        InvokeMenu(this,"Customize Overview...");
        order=Controls<ListBox>(layoutWindow).Single();
        foreach(var box in order.Items.Cast<CheckBox>()){
            if(Equals(box.Content,CardTitle("mix"))||Equals(box.Content,CardTitle("mix2")))box.IsChecked=false;
            if(Equals(box.Content,CardTitle("flow"))){box.IsChecked=true;order.SelectedItem=box;}
        }
        while(order.SelectedIndex>0)Click(layoutWindow,"Move _up");
        MixSnapshot((FrameworkElement)layoutWindow.Content,folder,"flow-layout",415,378,120);
        Check(Equals(((CheckBox)order.SelectedItem).Foreground,Appearance.Get("SelectedInk")),"Selected card text has poor contrast.");
        Click(layoutWindow,"_Save");
        var proof=new Dictionary<string,object>{{"month",mixCards["flow"].Data}};
        ChooseMixScope("flow",0,1);
        var card=mixCards["flow"];var chart=(MoneyFlowPlot)card.Plot;
        proof["cycle"]=card.Data;
        Check(chart.Net=="+$1,614.05"&&chart.DifferenceSide=="Surplus"&&chart.InputTotal==360000&&
            chart.OutputTotal==360000&&chart.Slices.Count==8&&card.Status.Text=="Partial coverage","Surplus or scope wrong.");
        foreach(var theme in new[]{"Dark","Classic","Light"}){
            Appearance.Apply(theme,false);chart.InvalidateVisual();
            foreach(int dpi in new[]{96,120,144}){
                MixSnapshot(root,folder,"flow-"+theme+"-"+dpi,dpi==144?900:1110,625,dpi);
                Check(chart.ActualWidth>255&&chart.TranslatePoint(new Point(0,chart.ActualHeight),root).Y<550,"Flow clipped.");
                foreach(var label in VisualControls<TextBlock>(card.Frame).Where(t=>t.Text.Contains("$"))){
                    var run=new FormattedText(label.Text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                        new Typeface(label.FontFamily,label.FontStyle,label.FontWeight,label.FontStretch),label.FontSize,label.Foreground,1);
                    Check(label.ActualWidth+2>=run.Width&&label.ActualHeight+2>=run.Height,"Flow amount clipped "+label.Text);
                }
            }
        }
        foreach(var slice in chart.Slices)
            Check(chart.Pick(chart.Sample(slice))&&chart.Selected==slice,"Flow hit missed "+slice.Description);
        var credit=chart.Slices.Single(s=>s.Category=="Groceries"&&s.Income);
        var debit=chart.Slices.Single(s=>s.Category=="Groceries"&&!s.Income);
        Check(credit.Cents==2500&&debit.Cents==19600&&credit.Postings.Count==1&&debit.Postings.Count==2,"Refund or split mixed.");
        chart.ActivateAt(chart.Sample(credit),credit);
        Check(Controls<DataGrid>(mixEvidence).Single().Items.Cast<BudgetPosting>().Single().Amount==25m,"Ribbon opened wrong credit.");
        Click(mixEvidence,"Close");
        Check(FocusManager.GetFocusedElement(this)==chart,"Lost chart focus.");
        Press(chart,Key.Home,Keyboard.KeyDownEvent);Press(chart,Key.Right,Keyboard.KeyDownEvent);Press(chart,Key.Enter,Keyboard.KeyDownEvent);
        Check(Controls<DataGrid>(mixEvidence).Single().Items.Cast<BudgetPosting>().Single().Amount==375m,"Keyboard flow evidence wrong.");
        Click(mixEvidence,"Close");
        Activate(chart.LinkFor(debit));var grid=Controls<DataGrid>(mixEvidence).Single();
        grid.SelectedItem=grid.Items.Cast<BudgetPosting>().Single(p=>p.Id==split&&p.Amount==-12.34m);
        MixSnapshot((FrameworkElement)mixEvidence.Content,folder,"flow-postings",786,343,120);
        Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(Selected.Id==2&&((Row)register.SelectedItem).Id==split&&((Row)register.SelectedItem).Payment==22.34m,"Wrong flow register posting.");
        InvokeMenu(this,"_Overview");
        Check(mixCards["flow"].Plot.Selected.Key==debit.Key&&FocusManager.GetFocusedElement(this)==mixCards["flow"].Plot,"Return lost flow focus or category.");
        Check(Selected.Id==1&&Core.Num(Core.Dict(BudgetData()["provenance"])["forecast_account_id"])==1&&
            CurrentVariant.Id==1&&asOf.Text=="2027-04-21"&&forecastAccount.SelectedItem==Selected&&
            Equals(mixCards["flow"].Data["from"],"2027-04-16")&&ReadMixChoice("mix2").Period=="year_to_date",
            "Wrong forecast account, scenario or widget scope on return.");
        Check(overviewValues["low"].Contains("Check later postings"),"Later posting treated as a verified projection.");
        MixSnapshot(root,folder,"flow-surplus",1140,727,120);
        ChooseMixScope("flow",2,0);proof["wallet"]=mixCards["flow"].Data;
        Check(mixCards["flow"].Plot.Net=="-$112.34"&&((MoneyFlowPlot)mixCards["flow"].Plot).DifferenceSide=="Shortfall","Debit-only shortfall.");
        ChooseMixScope("flow",3,2);proof["incomeOnly"]=mixCards["flow"].Data;
        Check(mixCards["flow"].Plot.Net=="+$500.00","Credit-only surplus.");
        ChooseMixScope("flow",4,0);proof["quiet"]=mixCards["flow"].Data;
        Check(mixCards["flow"].Plot.State=="Even"&&!mixCards["flow"].Postings.IsEnabled,"Covered zero became missing.");
        ChooseMixScope("flow",5,0);proof["missing"]=mixCards["flow"].Data;
        Check(mixCards["flow"].Plot.State=="No data"&&!mixCards["flow"].Postings.IsEnabled,"No data became zero.");
        MixSnapshot(root,folder,"flow-missing",920,635);
        ChooseMixScope("flow",0,2);proof["year"]=mixCards["flow"].Data;
        ChooseMixScope("flow",0,1);
        InvokeMenu(this,"_Period and buffer");Field(openEntry,"ViewCutoff").Text="2027-04-22";Click(openEntry,"Apply view");
        InvokeMenu(this,"_Overview");
        var gap=(MoneyFlowPlot)mixCards["flow"].Plot;
        proof["shortfall"]=mixCards["flow"].Data;
        Check(gap.InputTotal==498595&&gap.OutputTotal==498595&&gap.Net=="-$1,385.95"&&gap.DifferenceSide=="Shortfall","Unbalanced shortfall.");
        gap.Choose(gap.Slices.Single(s=>s.Category=="Car repair"));
        MixSnapshot(root,folder,"flow-shortfall",1140,727,120);
        Press(gap,Key.Enter,Keyboard.KeyDownEvent);
        Check(Controls<DataGrid>(mixEvidence).Single().Items.Cast<BudgetPosting>().Single().Amount==-3000m,"Shortfall evidence lost the repair.");
        Click(mixEvidence,"Close");
        // Follow a split into Wallet again, now with the out-of-cutoff repair included.
        gap.Choose(gap.Slices.Single(s=>s.Category=="Groceries"&&!s.Income));
        Press(gap,Key.Enter,Keyboard.KeyDownEvent);
        var rows=Controls<DataGrid>(mixEvidence).Single();
        rows.SelectedItem=rows.Items.Cast<BudgetPosting>().Single(p=>p.Id==split);
        Press(rows,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(Selected.Id==2&&((Row)register.SelectedItem).Id==split,"Wallet evidence did not open.");
        tabs.SelectedIndex=4;
        Check(Selected.Id==1&&CurrentVariant.Id==1&&mixCards["flow"].Plot.Selected.Key==debit.Key&&
            asOf.Text=="2027-04-22"&&budgetMonth.Text=="2027-04"&&ParseCents(cashBuffer.Text)==30000&&
            Equals(mixCards["flow"].Data["from"],"2027-04-16")&&ReadMixChoice("mix2").Period=="year_to_date",
            "Tab return lost the forecast, cutoff, selection or independent widget.");
        RenderElement(root,Path.Combine(folder,"overview-return.png"),1135,744,120);
        CheckBalanceCards(folder,"return","2027-04-25",386639);
        OpenOverviewCard("low");
        Check(selectedDate=="2027-04-25"&&Selected.Id==1&&DailyClose(scenarioDays,selectedDate)==386639,"Calendar lost the selected minimum.");
        InvokeMenu(this,"_Overview");
        Press(mixCards["flow"].Plot,Key.Enter,Keyboard.KeyDownEvent);
        rows=Controls<DataGrid>(mixEvidence).Single();
        rows.SelectedItem=rows.Items.Cast<BudgetPosting>().Single(p=>p.Id==split);
        Press(rows,Key.Enter,Keyboard.PreviewKeyDownEvent);
        ChooseFixtureAccount("Bonus");InvokeMenu(this,"_Overview");
        Check(Selected.Id==3,"Return overwrote a deliberate Banking account switch.");
        File.WriteAllText(Path.Combine(folder,"flow-native.json"),new JavaScriptSerializer().Serialize(proof));
        Check(before.SequenceEqual(Digest()),"Money flow changed the ledger.");
    }
 }
}
