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
    static void MixSnapshot(FrameworkElement content,string folder,string name,int width=1100,int height=735,int dpi=96){
        RenderElement(content,Path.Combine(folder,"mix-"+name+".png"),width,height,dpi);
    }
    public static void ExerciseMix(string folder){
        string previous=Core.Db,file=Path.Combine(Path.GetTempPath(),"Moneywork-Mix-"+Guid.NewGuid().ToString("N")+".sqlite");
        string layout=PreferenceFile("overview-v1");
        if(File.Exists(layout))throw new Exception("Unexpected smoke layout");
        var oldMode=Appearance.Mode;bool teal=Appearance.Teal;MainWindow w=null;
        try{
            var previousCards=new[]{"accounts","low","budget","payday"}.Select(id=>new CardOption{Id=id,Visible=id!="budget"}).ToArray();
            WritePreference(layout,new LayoutFile{Version=1,Cards=previousCards});
            var migrated=ReadLayout();
            Check(migrated.Count==7&&migrated[6].Id=="flow"&&!migrated[6].Visible&&migrated[0].Id=="accounts"&&!migrated[2].Visible&&!migrated[4].Visible&&!migrated[5].Visible,"Four-card preference migration.");
            WritePreference(layout,new LayoutFile{Version=1,Cards=DefaultLayout().Take(6).ToArray()});
            Check(ReadLayout().Count==7&&!ReadLayout()[6].Visible,"New flow changed saved six-card layout.");
            File.Delete(layout);
            w=App.OpenFixtureThroughWelcome(file,true);
            long split=w.MixFixture();
            var before=Digest();
            w.MixJourney(folder,split);
            w.Close();w=App.OpenFixtureThroughWelcome(file,false);
            w.ShowAprilMix();
            var a=w.mixCards["mix"];var b=w.mixCards["mix2"];
            Check(a.Plot.Net=="+$1,614.05"&&Equals(a.Data["from"],"2027-04-16")&&
                b.Plot.Net=="+$1,574.05"&&Equals(b.Data["period"],"year_to_date"),"Independent widget choices changed on reopen.");
            MixSnapshot((FrameworkElement)w.Content,folder,"reopen",1120,790,120);
            w.FlowJourney(folder,split);
            w.Close();w=App.OpenFixtureThroughWelcome(file,false);
            Check(w.Selected.Id==1&&w.CurrentVariant.Id==1&&w.asOf.Text=="2027-04-21"&&w.budgetMonth.Text=="2027-04","Saved forecast changed while browsing Wallet.");
            w.ShowAprilMix();
            Check(w.mixCards.Count==1&&w.mixCards["flow"].Plot.Net=="+$1,614.05"&&w.overviewLayout[0].Id=="flow"&&
                ReadMixChoice("mix2").Period=="year_to_date","Flow choices did not survive independently.");
            w.Close();w=null;
            Check(before.SequenceEqual(Digest()),"Mix or preference writes changed money file.");
            File.Copy(file,Path.Combine(Directory.CreateDirectory(Path.Combine(folder,"walkthrough")).FullName,"Fictional-mix.sqlite"),true);
        }finally{
            Appearance.Apply(oldMode,teal);
            if(w!=null)w.Close();
            File.Delete(MixFile("mix"));File.Delete(MixFile("mix2"));File.Delete(MixFile("flow"));File.Delete(layout);
            Core.Db=previous;File.Delete(file);
        }
    }
    long MixFixture(){
        MakeCashAccount("2026-12-01","1000");
        foreach(string name in new[]{"Fictional wallet","Bonus","Quiet savings","No statement"})
            Core.Call(Core.Req("new_account","name",name,"kind","Savings","date","2026-12-01","amount","50"));
        Func<int,string,string,string,string,long> add=(id,date,payee,category,amount)=>
            Core.Num(Core.Dict(Core.Call(Core.Req("add_entry","id",id,"date",date,"payee",payee,"category",category,"amount",amount)))["id"]);
        add(1,"2026-12-31","Prior year","Prior","5000");
        add(3,"2027-01-24","Sample award","Bonus","500");
        add(2,"2027-03-31","Sample uniform","School","-140");
        add(1,"2027-04-01","Sample trip","School","-400");
        add(1,"2027-04-16","Sample employer","Salary","3200");
        add(1,"2027-04-17","Sample market","Groceries","-183.66");
        add(1,"2027-04-17","Sample rental","Housing","-1550");
        add(1,"2027-04-18","Sample market return","Groceries","25");
        add(1,"2027-04-19","Sample tutoring","Tutoring","375");
        add(1,"2027-04-20","Sample insurer","Insurance","-139.95");
        add(2,"2027-04-20","Sample fuel","Transport","-90");
        long split=add(2,"2027-04-21","Fictional mixed shop","Supplies","-22.34");
        Core.Call(Core.Req("save_split","id",2,"entry_id",split,"revision",0,"parts",new[]{
            new{category="Groceries",amount="12.34"},new{category="Household / Maintenance and garden supplies",amount="10"}}));
        add(1,"2027-04-22","Sample garage","Car repair","-3000");
        Core.Call(Core.Req("transfer","from",1,"to",2,"date","2027-04-18","amount","250"));
        LoadAccounts();ChooseFixtureAccount("Quiet savings");
        var statement=StatementWindow("2027-04-21",5000);Click(statement,"_Finish statement");
        ChooseFixtureAccount("Fictional everyday");
        CalendarBill("2027-01-18","Sample monthly pay","3200","Salary",true);
        PaydayPeriod("2027-04-21","300");
        var scenario=ScenarioEditor(null);Field(scenario,"ScenarioName").Text="Service quote";
        Field(scenario,"ChangeDate").Text="2027-04-25";Field(scenario,"ChangeName").Text="Fictional service";
        Field(scenario,"ChangeAmount").Text="-210";Click(scenario,"_Add change");Click(scenario,"_Save");
        RememberBudget();
        return split;
    }
    void ShowAprilMix(){
        detailedHome=true;
        ChooseFixtureAccount("Fictional everyday");
        InvokeMenu(this,"_Period and buffer");Field(openEntry,"ViewMonth").Text="2027-04";Field(openEntry,"ViewCutoff").Text="2027-04-21";
        Field(openEntry,"ViewReserve").Text="300";Click(openEntry,"Apply view");
        InvokeMenu(this,"_Overview");
    }
    void ChooseMixScope(string key,long account,int period){
        Activate(mixCards[key].Configure);
        var scope=Combo(mixSettings,"MixAccount");
        scope.SelectedItem=scope.Items.Cast<ComboBoxItem>().Single(opt=>(long)opt.Tag==account);
        Combo(mixSettings,"MixPeriod").SelectedIndex=period;
        if(period==1)Combo(mixSettings,"MixSchedule").SelectedIndex=0;
        Click(mixSettings,"_Save");
        Check(mixSettings==null,"Mix settings not saved.");
    }
    void MixJourney(string folder,long split){
        var root=(FrameworkElement)Content;
        ShowAprilMix();
        Check(mixCards.Count==1,"Default widget visibility.");
        var first=mixCards["mix"];
        Check(first.Plot.Net=="+$1,214.05"&&Equals(first.Data["coverage"],"partial"),"Monthly total or period coverage wrong.");
        var model=new Dictionary<string,object>{{"month",first.Data}};
        MixSnapshot(root,folder,"month");
        Check(first.Status.Text=="Partial coverage"&&first.Configure.IsTabStop&&
            System.Windows.Automation.AutomationProperties.GetName(first.Configure).Contains("Configure Widget"),"Missing coverage or settings name.");
        var details=Controls<Border>(home).Single(b=>b.Name=="OverviewDetails");
        Check(details.Visibility==Visibility.Collapsed,"Metadata expanded by default.");
        Press(first.Plot,Key.F4,Keyboard.PreviewKeyDownEvent);
        Check(details.Visibility==Visibility.Visible&&Controls<TextBlock>(details).Any(t=>t.Text.Contains("2027-04-01")&&t.Text.Contains("refunds")),"Details lost scope or definitions.");
        Activate(Controls<Button>(home).Single(b=>b.Name=="OverviewInfo"));
        Check(details.Visibility==Visibility.Collapsed,"Details did not collapse.");
        var command=(MenuItem)first.Frame.ContextMenu.Items[0];
        command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Combo(mixSettings,"MixPeriod").SelectedIndex=1;
        var schedule=Combo(mixSettings,"MixSchedule");
        Check(schedule.Items.Count==1&&schedule.SelectedIndex==-1&&!Controls<Button>(mixSettings).Single(x=>Equals(x.Content,"_Save")).IsEnabled,"Implicit payday.");
        schedule.SelectedIndex=0;
        MixSnapshot((FrameworkElement)mixSettings.Content,folder,"configure",453,346,120);
        Click(mixSettings,"Cancel");
        Check(!File.Exists(MixFile("mix"))&&mixCards["mix"]==first,"Widget Cancel changed scope.");
        ChooseMixScope("mix",0,1);
        var card=mixCards["mix"];var chart=card.Plot;model["cycle"]=card.Data;
        Check(chart.Net=="+$1,614.05"&&Equals(card.Data["from"],"2027-04-16")&&Equals(card.Data["next_payday"],"2027-05-18"),"Salary weekend or net wrong.");
        foreach(var theme in new[]{"Light","Dark","Classic"}){
            Appearance.Apply(theme,false);chart.InvalidateVisual();
            foreach(int dpi in new[]{96,120,144}){
                var viewport=(ScrollViewer)((TabItem)tabs.Items[4]).Content;
                root.Measure(new Size(dpi==144?900:1120,dpi==144?615:724));
                root.Arrange(new Rect(0,0,dpi==144?900:1120,dpi==144?615:724));root.UpdateLayout();
                viewport.ScrollToBottom();root.UpdateLayout();
                MixSnapshot(root,folder,theme+"-"+dpi,dpi==144?900:1120,dpi==144?615:724,dpi);
                Check(chart.ActualHeight>=chart.Height&&chart.TranslatePoint(new Point(0,chart.ActualHeight),root).Y<=root.ActualHeight,"Ring clipped at "+chart.TranslatePoint(new Point(0,chart.ActualHeight),root).Y+" height "+chart.ActualHeight+" expected "+chart.Height);
                foreach(var t in VisualControls<TextBlock>(card.Frame).Where(t=>t.Text.Contains("$")||t.Text.EndsWith("%"))){
                    if(t.ActualWidth>0&&t.TextWrapping==TextWrapping.NoWrap){
                        var run=new FormattedText(t.Text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                            new Typeface(t.FontFamily,t.FontStyle,t.FontWeight,t.FontStretch),t.FontSize,t.Foreground,1);
                        Check(t.ActualWidth+2>=run.Width,"Clipped amount: "+t.Text);
                    }
                }
            }
        }
        Appearance.Apply("Light",false);
        foreach(var slice in chart.Slices)
            Check(chart.Pick(chart.Sample(slice))&&chart.Selected==slice&&((ListBoxItem)(slice.Income?card.Credits:card.Debits).SelectedItem).Tag==slice,"Ring hit test or share failed.");
        Press(chart,Key.Home,Keyboard.KeyDownEvent);
        Check(chart.Selected.Income&&chart.Selected.Category=="Salary","Keyboard failed to reach income.");
        Press(chart,Key.Right,Keyboard.KeyDownEvent);
        Check(chart.Selected.Category=="Tutoring","Keyboard category order.");
        Press(chart,Key.Enter,Keyboard.KeyDownEvent);
        Check(Controls<DataGrid>(mixEvidence).Single().Items.Cast<BudgetPosting>().Single().Amount==375m,"Wrong credit evidence.");
        Click(mixEvidence,"Close");Check(FocusManager.GetFocusedElement(this)==chart,"Lost focus on closing evidence.");
        var grocery=chart.Slices.Single(s=>!s.Income&&s.Category=="Groceries");
        Check(chart.Pick(chart.Sample(grocery))&&grocery.Cents==19600&&grocery.Share=="9.9%","Refund changed the debit slice.");
        chart.ActivateAt(chart.Sample(grocery),chart.Slices[0]);Check(mixEvidence==null,"Dragging across segments activated a different item.");
        chart.ActivateAt(chart.Sample(grocery),grocery);
        Check(Controls<DataGrid>(mixEvidence).Single().Items.Count==2,"Segment did not open its evidence.");
        Click(mixEvidence,"Close");
        var row=(ListBoxItem)card.Debits.SelectedItem;
        row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent});
        row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,1,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonUpEvent});
        Check(Controls<DataGrid>(mixEvidence).Single().Items.Count==2,"Single click on category failed.");
        Click(mixEvidence,"Close");
        card.Postings.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(Controls<DataGrid>(mixEvidence).Single().Items.Count==2,"Context menu lost category.");
        Click(mixEvidence,"Close");
        MixSnapshot(root,folder,"selected",1100,700,120);
        Press(card.Debits,Key.Enter,Keyboard.PreviewKeyDownEvent);
        var grid=Controls<DataGrid>(mixEvidence).Single();
        grid.SelectedItem=grid.Items.Cast<BudgetPosting>().Single(p=>p.Id==split);
        Check(((BudgetPosting)grid.SelectedItem).Amount==-12.34m,"Missing split contribution.");
        MixSnapshot((FrameworkElement)mixEvidence.Content,folder,"postings",786,343,120);
        Press(grid,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(tabs.SelectedIndex==1&&Selected.Id==2&&((Row)register.SelectedItem).Id==split&&((Row)register.SelectedItem).Payment==22.34m,"Register drill lost split or account.");
        MixSnapshot(root,folder,"register",1090,660,120);
        InvokeMenu(this,"_Overview");
        Check(mixCards["mix"].Plot.Selected.Key==grocery.Key&&FocusManager.GetFocusedElement(this)==mixCards["mix"].Plot,"Overview return lost focus or category.");
        Check(Selected.Id==1&&CurrentVariant.Id==1&&asOf.Text=="2027-04-21"&&
            Equals(mixCards["mix"].Data["from"],"2027-04-16"),"Ring return changed forecast or pay period.");
        ChooseMixScope("mix",2,0);
        Check(mixCards["mix"].Plot.Net=="-$112.34"&&mixCards["mix"].Plot.State=="Shortfall","Scoped deficit contains transfer.");
        model["wallet"]=mixCards["mix"].Data;
        var scoped=new MainWindow(true);
        try{
            scoped.ShowAprilMix();
            Check(scoped.mixCards["mix"].Plot.Net=="-$112.34"&&Core.Num(scoped.mixCards["mix"].Data["account_id"])==2,"Saved account silently followed the active register.");
        }finally{scoped.Close();}
        MixSnapshot(root,folder,"deficit",940,640,120);
        ChooseMixScope("mix",3,2);Check(mixCards["mix"].Plot.Net=="+$500.00"&&mixCards["mix"].Debits.Items.Count==0,"Income-only scope.");
        model["incomeOnly"]=mixCards["mix"].Data;
        ChooseMixScope("mix",4,0);Check(mixCards["mix"].Plot.Net=="$0.00"&&!mixCards["mix"].Postings.IsEnabled,"Reconciled zero missing.");
        model["quiet"]=mixCards["mix"].Data;
        MixSnapshot(root,folder,"quiet",970,655);
        ChooseMixScope("mix",5,0);Check(mixCards["mix"].Plot.Net=="—"&&!mixCards["mix"].Postings.IsEnabled,"Missing data became zero.");
        model["missing"]=mixCards["mix"].Data;
        MixSnapshot(root,folder,"missing",970,655);
        ChooseMixScope("mix",0,1);
        var saved=ReadMixChoice("mix");saved.Identity="changed";
        bool refused=false;
        try{MixRead(saved,"2027-04-21");}catch(InvalidOperationException){refused=true;}
        Check(refused,"Reused schedule identity silently accepted.");
        InvokeMenu(this,"Customize Overview...");
        var order=Controls<ListBox>(layoutWindow).Single();
        var item=order.Items.Cast<CheckBox>().Single(c=>Equals(c.Content,CardTitle("mix2")));item.IsChecked=true;
        var primaryItem=order.Items.Cast<CheckBox>().Single(c=>Equals(c.Content,CardTitle("mix")));
        order.SelectedItem=primaryItem;int steps=order.SelectedIndex;
        for(int i=0;i<steps;i++)Click(layoutWindow,"Move _up");
        order.SelectedItem=order.Items.Cast<CheckBox>().Single(c=>Equals(c.Content,CardTitle("mix2")));
        steps=order.SelectedIndex-1;for(int i=0;i<steps;i++)Click(layoutWindow,"Move _up");
        Click(layoutWindow,"_Save");
        ChooseMixScope("mix2",0,2);
        model["year"]=mixCards["mix2"].Data;
        Check(overviewLayout[0].Id=="mix"&&overviewLayout[1].Id=="mix2","Second widget order not retained.");
        File.WriteAllText(Path.Combine(folder,"mix-native.json"),new JavaScriptSerializer().Serialize(model));
    }
 }
}
