using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    void CompareJourney(string folder,string stage){
        var before=Digest();
        string prior=Appearance.Mode;bool accent=Appearance.Teal;
        try{
            Appearance.Apply("Light",false);
            InvokeMenu(this,"_Compare budgets...");
            var w=smokeCompare;
            var legend=Controls<DataGrid>(w).Single(g=>g.Name=="VersionTable");
            var grid=Controls<DataGrid>(w).Single(g=>g.Name=="CompareLines");
            var chart=Controls<BudgetCurves>(w).Single();
            var period=Combo(w,"CompareMonth");var year=Combo(w,"CompareYear");
            Func<int,VersionRow> row=i=>(VersionRow)legend.Items[i];
            Action<string,int,int,int> shot=(name,width,height,dpi)=>RenderElement((FrameworkElement)w.Content,Path.Combine(folder,name+".png"),width,height,dpi);
            if(stage=="year-compare-create"){
                Check(legend.Items.Count==0&&grid.Items.Count==0&&year.Items.Count==0,"Unexpected starting plans.");
                w.Close();Check(before.SequenceEqual(Digest()),"Initial inspection wrote data.");return;
            }
            Check((int)year.SelectedItem==2027&&legend.Items.Count==3&&row(0).Shown&&row(1).Shown&&!row(2).Shown,"Expected two visible lines.");
            Check(row(0).Total==Core.SignedMoney(-49000)&&row(1).Total==row(0).Total,"Initial deficit.");
            Press(chart,Key.End,Keyboard.KeyDownEvent);Press(chart,Key.Right,Keyboard.KeyDownEvent);
            Check(period.SelectedIndex==11&&row(0).Total==Core.SignedMoney(1286439)&&row(1).Total==Core.SignedMoney(2384200),"December cumulative surplus.");
            Press(chart,Key.Home,Keyboard.KeyDownEvent);Press(chart,Key.Left,Keyboard.KeyDownEvent);
            Check(period.SelectedIndex==0,"Chart range.");
            for(int i=0;i<3;i++)Press(chart,Key.Right,Keyboard.KeyDownEvent);
            Check(period.SelectedIndex==3&&row(0).Total==Core.SignedMoney(12271)&&row(1).Total==Core.SignedMoney(82200),"April cumulative result.");
            Check(row(1).Net==Core.SignedMoney(229200)&&grid.Items.Count==5&&((DifferenceRow)grid.Items[0]).Impact==Core.SignedMoney(128479),"Category comparison.");
            Check(Controls<TextBlock>(w).Single(t=>t.Name=="CompareHeading").Text.Contains(Core.SignedMoney(69929)),"April surplus gap.");
            bool reopen=stage=="year-compare-read";
            if(!reopen)shot("compare-april",1090,630,96);
            else{Appearance.Apply("Classic",false);shot("compare-classic",892,526,144);}
            var show=VisualControls<CheckBox>(legend).Single(b=>b.DataContext==row(2));
            show.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(row(2).Shown&&row(2).Total==row(0).Total,"Legend checkbox did not add the overlay.");
            Press(legend,Key.Space,Keyboard.PreviewKeyDownEvent);
            Check(!row(2).Shown&&row(1).Shown,"Legend did not retain selection.");
            legend.SelectedIndex=1;
            chart.Pick(chart.Center(6));Check(period.SelectedIndex==6&&row(1).Total==Core.SignedMoney(945450)
                &&Controls<TextBlock>(w).Single(t=>t.Name=="CompareHeading").Text.Contains(Core.SignedMoney(128479)),"July pointer and monthly change.");
            period.SelectedIndex=3;
            legend.SelectedIndex=2;
            Press(legend,Key.Space,Keyboard.PreviewKeyDownEvent);
            Check(row(2).Shown&&row(2).Total==row(0).Total&&row(2).Net==row(0).Net&&grid.Items.Count==0,"Overlapping series.");
            Press(chart,Key.Enter,Keyboard.KeyDownEvent);
            Check(grid.Items.Count==8&&grid.SelectedIndex==0,"Coincident target detail.");
            if(!reopen){Appearance.Apply("Dark",false);shot("compare-overlap",1040,600,120);}
            Press(legend,Key.I,Keyboard.PreviewKeyDownEvent);
            Check(row(2).Shown&&!row(0).Shown&&!row(1).Shown&&grid.Items.Count==8,"Isolated budget.");
            Press(legend,Key.I,Keyboard.PreviewKeyDownEvent);
            Check(legend.Items.Cast<VersionRow>().All(x=>x.Shown),"Restore failed.");
            legend.SelectedIndex=1;Click(w,"Use as _reference");
            Check(((DifferenceRow)grid.Items[0]).Impact==Core.SignedMoney(-128479)&&period.SelectedIndex==3,"Reversed reference.");
            year.SelectedItem=2026;
            var warning=Controls<TextBlock>(w).Single(t=>t.Name=="CompareNotice").Text;
            Check(legend.Items.Count==1&&row(0).Total==Core.SignedMoney(null)&&warning.Contains("missing income"),"Partial targets misreported. "+year.SelectedItem+" / "+legend.Items.Count+" / "+row(0).Total+" / "+warning);
            year.SelectedItem=2027;
            Check(legend.Items.Count==3&&!row(2).Shown&&period.SelectedIndex==3,"Year switch.");
            w.Close();
        }finally{Appearance.Apply(prior,accent);}
        Check(before.SequenceEqual(Digest()),"Comparing changed the money file.");
    }
 }
}
