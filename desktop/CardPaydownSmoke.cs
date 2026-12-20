using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    internal static void ExerciseCardPaydown(string folder){
        var previous=Core.Db;var oldUnit=Core.Unit;var formats=Core.Formats;
        var path=Path.Combine(folder,"practice.sqlite");MainWindow w=null;
        try{
            Core.Db=null;Core.UseUnit("NZD");Appearance.Apply("Slate",false);
            var guide=CardHelpWindow(null);
            Check(Controls<TextBlock>(guide).Any(t=>t.Text=="How estimates work"),"Embedded help missing.");guide.Close();
            var standalone=new CardWizard(null,null,"2027-01-05");
            Window dialog=standalone.Window;
            Action<string,int,int> shot=(name,width,height)=>RenderElement((FrameworkElement)dialog.Content,Path.Combine(folder,name+".png"),width,height);
            Func<string,string> metric=name=>Controls<TextBlock>(dialog).Single(t=>t.Name==name).Text;
            Click(dialog,"_Next");Check(Controls<TextBox>(dialog).Any(t=>t.Name=="CardBalance"),"Accepted missing balance.");
            Combo(dialog,"CardSource").SelectedIndex=1;
            shot("start",804,470);
            Click(dialog,"_Next");shot("payments",804,478);Click(dialog,"_Compare plans");
            Check(metric("CardSaved")!="—"&&Core.Db==null,"No-file comparison failed.");
            shot("card-paydown",984,810);
            var track=VisualControls<Slider>(dialog.Content as FrameworkElement).Single(s=>s.Name=="CardSlider");
            var rail=track.Template.FindName("PART_Track",track) as System.Windows.Controls.Primitives.Track;
            Check(rail!=null&&rail.Value==50&&rail.Maximum==500,"Slider template disconnected.");
            foreach(var theme in new[]{"Classic","Midnight","Slate"}){
                Appearance.Apply(theme,true);
                Click(dialog,"_Back");Click(dialog,"_Compare plans");
                shot("card-"+theme,984,810);
            }
            var saved=metric("CardSaved");
            Click(dialog,"_Back");Field(dialog,"CardExtra").Text="0";Click(dialog,"_Compare plans");
            Check(metric("CardSaved")==Core.Money(0),"Zero top-up has savings.");
            Controls<Button>(dialog).Single(b=>b.Name=="TryExtra5000").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(metric("CardSaved")==saved,"Clickable scenario disagrees.");
            Combo(dialog,"CardGraphView").SelectedIndex=1;
            var tabs=Controls<TabControl>(dialog).Single(t=>t.Name=="CardTables");
            tabs.SelectedIndex=1;shot("interest-schedule",984,810);
            var grid=Controls<DataGrid>(dialog).Single(g=>g.Name=="CardSchedule");
            var end=(string[])grid.Items[grid.Items.Count-1];Check(end.Last()==Core.Money(0),"Final balance on trial schedule.");
            int length=grid.Items.Count;Combo(dialog,"CardSchedulePlan").SelectedIndex=1;
            Check(grid.Items.Count>length,"Usual schedule did not update.");
            Click(dialog,"_Back");Combo(dialog,"CardMode").SelectedIndex=1;
            Field(dialog,"CardUpfront").Text="3200";Click(dialog,"_Compare plans");
            Check(metric("CardInterest")==Core.Money(0),"Full payment did not clear interest.");
            Click(dialog,"_Start over");Check(Combo(dialog,"CardSource").SelectedIndex==1,"Restart lost source.");dialog.Close();
            w=App.OpenFixtureThroughWelcome(path,true,"EUR",new FileFormats{dates="dmy",numbers="comma",week="mon"});
            string day=AkahuReader.Today.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
            Core.Call(Core.Req("new_account","name","Practice credit","kind","Credit card","date",day,"amount","-2750.00"));
            Core.Call(Core.Req("add_entry","id",1,"date",day,"payee","Interest charged","category","Interest","amount","-32.12"));
            var data=Digest();
            w.OpenCardPaydown();dialog=w.activeCardWizard.Window;
            Check(Field(dialog,"CardBalance").Text=="2782,12","Did not pick up posted balance.");
            shot("history",860,572);
            Check(Controls<TextBlock>(dialog).Any(x=>x.Text.Contains(Core.Money(3212))),"Did not find actual interest.");
            Click(dialog,"_Next");
            Field(dialog,"CardPayment").Text="130";Field(dialog,"CardRate").Text="17,95";
            Controls<CheckBox>(dialog).Single(c=>c.Name=="RememberCard").IsChecked=true;
            Click(dialog,"_Compare plans");Check(metric("CardSaved").Contains("€"),"Currency lost.");
            var slider=Controls<Slider>(dialog).Single(s=>s.Name=="CardSlider");
            slider.Value=125;Click(dialog,"_Save settings");
            Check(Field(dialog,"CardExtra").Text=="125","Slider did not update the trial.");
            shot("regional",760,710);dialog.Close();
            w.OpenCardPaydown();dialog=w.activeCardWizard.Window;Click(dialog,"_Next");
            Check(Field(dialog,"CardRate").Text=="17,95"&&Field(dialog,"CardExtra").Text=="125","Card settings did not reload.");
            Field(dialog,"CardPayment").Text="1";Click(dialog,"_Compare plans");
            Check(metric("CardSaved")=="—","Unbounded baseline showed savings.");
            dialog.Close();Check(data.SequenceEqual(Digest()),"Calculator changed the register.");
        }finally{if(w!=null)w.Close();Core.Db=previous;Core.UseUnit(oldUnit,formats);File.Delete(path);}
    }
 }
}
