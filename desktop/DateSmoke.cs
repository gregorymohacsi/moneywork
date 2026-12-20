using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
partial class MainWindow {
    internal static void DateJourney(string folder){
        var prior=Core.Db;
        MainWindow w=null;
        string file=Path.Combine(folder,"Fictional-source.sqlite");
        try{
            w=App.OpenFixtureThroughWelcome(file,true);
            w.DateSetup(folder);
            var before=Digest();
            w.DateForms();
            Check(before.SequenceEqual(Digest()),"Browsing date fields changed the ledger.");
            w.Close();w=App.OpenFixtureThroughWelcome(file,false);
            Check(w.Selected.Balance==98500&&w.accounts.Count==1&&before.SequenceEqual(Digest()),
                "Reopened date fixture disagrees with setup.");
        }finally{if(w!=null)w.Close();Core.Db=prior;}
    }
    static void BrowseDay(DateInput input,DateTime day){
        var old=input.Text;
        Press(input,Key.F4,Keyboard.PreviewKeyDownEvent);
        Check(input.Browsing,"F4 did not open the date picker.");
        input.Picker.DisplayDate=day;input.Picker.SelectedDate=day;
        Check(input.Text==old,"Navigating through dates committed a value.");
    }
    static void PickDay(DateInput input,DateTime day){
        BrowseDay(input,day);
        Press(input.Picker,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(!input.Browsing&&input.Text==day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),
            "Calendar Enter lost the exact date.");
    }
    void DateSetup(string folder){
        string path=Path.Combine(folder,"Fictional.ofx");
        File.WriteAllText(path,FictionalOfx(FictionalOfxRow("20270105","example-return","Sample return","10.00")+
            FictionalOfxRow("20270103","example-books","Sample bookshop","-25.00"),"20270105","985.00"));
        var before=Digest();var setup=SetupWindow();
        Field(setup,"AccountName").Text="Everyday cheque";
        Combo(setup,"Institution").Text="ASB";Field(setup,"OpeningBalance").Text="1000.00";
        var date=(DateInput)Field(setup,"OpeningDate");
        var note=Controls<TextBlock>(setup).Single(t=>t.Name=="SetupValidation");
        foreach(string bad in new[]{"","2027-02-29"}){
            date.Text=bad;Click(setup,"_Next >");
            Check(note.Text.Contains("YYYY-MM-DD")&&Field(setup,"OpeningDate").Text==bad&&before.SequenceEqual(Digest()),
                "Empty or invalid opening date advanced setup.");
        }
        date.Text="2027-01-04";Click(setup,"_Next >");
        Field(setup,"StatementPath").Text=path;Click(setup,"_Next >");
        var finish=Controls<Button>(setup).Single(b=>Equals(b.Content,"_Finish"));
        Check(!finish.IsEnabled&&note.Text.Contains("2027-01-03")&&note.Text.Contains("opening date")&&date.Text=="2027-01-04",
            "Missing pre-opening selection warning.");
        RenderElement((FrameworkElement)setup.Content,Path.Combine(folder,"early.png"),855,440,120);
        Click(setup,"_Finish");
        Check(before.SequenceEqual(Digest())&&accounts.Count==0,"Premature Finish created a partial account.");
        var early=Controls<DataGrid>(setup).Single().Items.Cast<ImportRow>().Single(r=>r.Date=="2027-01-03");
        early.Include=false;
        Check(note.Text==""&&finish.IsEnabled,"An excluded row still blocks date validation.");
        early.Include=true;
        Check(!finish.IsEnabled&&note.Text.Contains("2027-01-03"),"Re-selecting an early row bypassed validation.");
        Click(setup,"< _Back");Click(setup,"< _Back");
        BrowseDay(date,new DateTime(2028,2,29));Press(date.Surface,Key.Escape,Keyboard.PreviewKeyDownEvent);
        Check(date.Text=="2027-01-04"&&!date.Browsing,"Esc changed the typed date.");
        PickDay(date,new DateTime(2028,2,29));
        date.Text="2027-01-04";
        foreach(var dpi in new[]{96,120,144}){
            RenderElement((FrameworkElement)setup.Content,Path.Combine(folder,"setup-"+dpi+".png"),530,260,dpi);
            Check(date.ExtentWidth<=date.ViewportWidth+1&&date.ViewportWidth>65,"Opening date is clipped.");
        }
        var button=(Button)date.Template.FindName("PART_CalendarButton",date);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(date.Browsing&&date.Picker.SelectedDate==new DateTime(2027,1,4),"Button ignored typed day.");
        date.Picker.SelectedDate=new DateTime(2027,1,3);
        var surface=date.Surface;surface.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
        var mode=Appearance.Mode;var accent=Appearance.Teal;
        try{
            foreach(var choice in new[]{"Light","Dark","Classic"}){
                Appearance.Apply(choice,false);
                RenderElement(surface,Path.Combine(folder,"calendar-"+choice+".png"),(int)Math.Ceiling(surface.DesiredSize.Width),
                    (int)Math.Ceiling(surface.DesiredSize.Height),144);
            }
        }finally{Appearance.Apply(mode,accent);}
        Controls<Button>(surface).Single(b=>Equals(b.Content,"_Use date")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(date.Text=="2027-01-03"&&before.SequenceEqual(Digest()),"Date confirmation must only edit the form.");
        Click(setup,"_Next >");Click(setup,"_Next >");
        Check(finish.IsEnabled&&note.Text=="","Corrected date still blocked.");
        Click(setup,"_Finish");
        Check(accounts.Count==1&&Selected.Balance==98500&&register.Items.Cast<Row>().Count(r=>r.Id!=0)==2,
            "Corrected setup did not post exactly two entries.");
    }
    void DateForms(){
        InvokeMenu(this,"_New transaction...");
        PickDay((DateInput)inlineDraft.Date,new DateTime(2027,1,7));
        Check(inlineDraft.Review==null,"Calendar Enter also submitted the transaction.");
        Press(inlineDraft.Date,Key.Escape,Keyboard.PreviewKeyDownEvent);
        InvokeMenu(this,"Full transaction _form...");
        PickDay((DateInput)Field(openEntry,"EntryDate"),new DateTime(2027,1,8));Click(openEntry,"Cancel");
        var bill=BillEditor(this,null);
        var last=(DateInput)bill.FieldControl("Final date (optional)");
        Press(last,Key.F4,Keyboard.PreviewKeyDownEvent);
        Check(last.Browsing&&!last.Picker.SelectedDate.HasValue,"Blank field defaulted to a picked day.");
        Press(last.Picker,Key.Enter,Keyboard.PreviewKeyDownEvent);
        Check(last.Browsing&&last.Text=="","An empty selection changed the optional date.");
        last.Picker.SelectedDate=new DateTime(2027,4,18);
        Press(last.Picker,Key.Escape,Keyboard.PreviewKeyDownEvent);
        Check(last.Text=="","Blank end date was auto-filled.");
        PickDay((DateInput)bill.FieldControl("First date"),new DateTime(2027,4,18));
        bill.Close();
        var statement=StatementWindow();
        PickDay((DateInput)Field(statement,"StatementEnd"),new DateTime(2027,1,3));
        Click(statement,"_Load period");
        Check(Controls<DataGrid>(statement).Single().Items.Count==1,"Reconciliation cutoff disagrees with chosen date.");
        statement.Close();
        InvokeMenu(this,"Register filters...");
        var from=(DateInput)Field(openEntry,"FilterFrom");var to=(DateInput)Field(openEntry,"FilterTo");
        from.Text="2027-01-05";PickDay(to,new DateTime(2027,1,3));
        Click(openEntry,"Apply filters");
        Check(openEntry!=null&&openEntry.HasProblem,"Invalid range accepted.");
        from.Text="2027-01-03";Click(openEntry,"Apply filters");
        Check(openEntry==null&&register.Items.Cast<Row>().Single(r=>r.Id!=0).Date=="2027-01-03","Typed and picked endpoints differ.");
        InvokeMenu(this,"Register filters...");Click(openEntry,"_Clear all filters");Click(openEntry,"Apply filters");
        Check(register.Items.Cast<Row>().Count(r=>r.Id!=0)==2,"Blank dates failed to clear range.");
    }
}
}
