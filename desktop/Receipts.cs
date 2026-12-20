using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    Dictionary<string,object> Assistant(string type,params object[] args){
        RequireAccount();return AccountAction(Selected.Id,type,args);
    }
    static Dictionary<string,object> AccountAction(long account,string type,params object[] args){
        var action=new Dictionary<string,object>();action["type"]=type;
        for(int i=0;i<args.Length;i+=2)action[(string)args[i]]=args[i+1];
        return Core.Dict(Core.Call(new Dictionary<string,object>{{"version",1},{"account_id",account},{"action",action}},true));
    }
    class ReceiptMatch{public long Id;public string Label{get;set;}}
    void ViewEvidence(){
        RequireAccount();var row=register.SelectedItem as Row;if(row==null||row.Id==0)throw new Exception("Select a register transaction.");
        var docs=Core.Arr(Assistant("read_evidence","entry_id",row.Id)["documents"]);
        var w=new Window{Title="Evidence - "+row.Payee,Owner=this,Width=620,Height=430,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        w.Content=new TextBox{Text=docs.Length==0?"No documents attached.":String.Join("\r\n\r\n",docs.Select(Convert.ToString)),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};w.ShowDialog();
    }
    Window ReceiptWindow(){
        RequireAccount();
        var w=new Window{Title="Review receipt or invoice - "+Selected.Name,Width=810,Height=625,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome")};
        if(IsLoaded)w.Owner=this;
        var panel=new DockPanel{Margin=new Thickness(8)};w.Content=panel;
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
        top.Children.Add(Label("Document text"));var raw=new TextBox{Name="DocumentText",AcceptsReturn=true,Height=115,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,TextWrapping=TextWrapping.Wrap};top.Children.Add(raw);CaptureControls(w,top,raw);
        var actions=new WrapPanel();top.Children.Add(actions);var feedback=Label("");feedback.TextWrapping=TextWrapping.Wrap;
        var edit=new WrapPanel();top.Children.Add(edit);
        Func<string,int,TextBox> input=(label,width)=>{edit.Children.Add(Label(label));var box=new TextBox{Width=width,Name="Receipt"+label};edit.Children.Add(box);return box;};
        var payee=input("Merchant",170);edit.Children.Add(Label("Date"));var day=new DateInput("Receipt date"){Name="ReceiptDate",Width=120};edit.Children.Add(day);var total=input("Total",95);var currency=input("Currency",55);
        edit.Children.Add(Label("Category"));var category=new ComboBox{ItemsSource=Categories,IsEditable=true,Width=180};edit.Children.Add(category);
        top.Children.Add(feedback);var matches=new ComboBox{Name="ReceiptMatches",DisplayMemberPath="Label",MinWidth=380};
        var matchBar=new WrapPanel();top.Children.Add(matchBar);matchBar.Children.Add(matches);
        var paid=new CheckBox{Name="Paid",Content="I verified this is a paid "+Core.Unit+" expense",Margin=new Thickness(4)};
        var distinct=new CheckBox{Name="Distinct",Content="I reviewed the matches and this is a separate payment",Margin=new Thickness(4)};
        top.Children.Add(paid);top.Children.Add(distinct);
        var status=Label("");status.TextWrapping=TextWrapping.Wrap;top.Children.Add(status);
        var buttons=new WrapPanel();top.Children.Add(buttons);
        string token=null;bool checkedMatches=false;
        Action invalidate=()=>{token=null;checkedMatches=false;matches.ItemsSource=null;status.Text="";};
        foreach(var box in new[]{payee,day,total,currency})box.TextChanged+=(s,e)=>invalidate();
        raw.TextChanged+=(s,e)=>{payee.Clear();day.Clear();total.Clear();currency.Clear();category.Text="";feedback.Text="";paid.IsChecked=false;distinct.IsChecked=false;invalidate();};
        category.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((s,e)=>invalidate()));
        category.SelectionChanged+=(s,e)=>invalidate();paid.Unchecked+=(s,e)=>invalidate();distinct.Unchecked+=(s,e)=>invalidate();
        actions.Children.Add(Btn("_Extract fields",()=>{
            var d=Core.Dict(Assistant("extract_receipt","text",raw.Text)["fields"]);
            payee.Text=(string)d["merchant"];day.Text=(string)d["date"]??"";total.Text=d["total_cents"]==null?"":Core.LocalAmount(AmountText(Core.Num(d["total_cents"])));currency.Text=(string)d["currency"]??"";category.Text=(string)d["category"];
            feedback.Text=(d["gst_cents"]==null?"":"GST "+Core.Money(d["gst_cents"])+". ")+String.Join(" ",Core.Arr(d["warnings"]).Select(Convert.ToString));
        }));
        Action find=()=>{
            if(currency.Text.Trim().ToUpperInvariant()!=Core.Unit)throw new Exception("Check the source and enter the confirmed "+Core.Unit+" amount and currency.");
            var rows=Core.Arr(Assistant("receipt_matches","date",day.Text,"total",Core.WireNumber(total.Text))["rows"]).Select(Core.Dict).Select(d=>new ReceiptMatch{Id=Core.Num(d["id"]),Label=(string)d["date"]+"   "+(string)d["payee"]+"   "+Core.Money(d["cents"])}).ToList();
            matches.ItemsSource=rows;matches.SelectedIndex=-1;checkedMatches=true;token=null;status.Text=rows.Count+" register matches by amount within 31 days.";
        };
        matchBar.Children.Add(Btn("Find _matches",find));
        matchBar.Children.Add(Btn("_Attach text to selected",()=>{
            var selected=matches.SelectedItem as ReceiptMatch;if(!checkedMatches||selected==null)throw new Exception("Find and select a register match.");
            Assistant("attach_evidence","entry_id",selected.Id,"text",raw.Text,"approve",true);status.Text="Text attached to "+selected.Label+".";
        }));
        buttons.Children.Add(Btn("Prepare _draft",()=>{
            if(!checkedMatches) find();
            var reviewed=new Dictionary<string,object>{{"date",day.Text},{"payee",payee.Text},{"total",Core.WireNumber(total.Text)},{"currency",currency.Text.Trim().ToUpperInvariant()},{"category",category.Text},{"paid",paid.IsChecked==true}};
            var d=Assistant("draft_receipt","reviewed",reviewed,"distinct_payment",distinct.IsChecked==true);token=(string)d["token"];
            status.Text="Review payment of "+Core.Money(ParseCents(total.Text))+" to "+payee.Text+" on "+day.Text+" before posting.";
        }));
        buttons.Children.Add(Btn("_Post reviewed payment",()=>{
            if(token==null)throw new Exception("Prepare and review the current fields first.");
            Assistant("commit","token",token,"rows",new[]{0},"approve",true,"confirm_duplicates",distinct.IsChecked==true);
            LoadAccounts();find();status.Text="Payment posted. Select its register match to attach the text if desired.";
        }));
        buttons.Children.Add(Btn("Close",()=>w.Close()));return w;
    }
    void ExerciseReceipt(string folder){
        var w=ReceiptWindow();var raw=Field(w,"DocumentText");
        foreach(string doc in new[]{"INVOICE","RECEIPT"}){
            raw.Text=doc+"\nFictional Grocer\n02/01/2027\nGST 3.26\nTOTAL NZD 25.00";Click(w,"_Extract fields");Click(w,"Find _matches");
            var box=Controls<ComboBox>(w).Single(x=>x.Name=="ReceiptMatches");if(box.Items.Count!=1)throw new Exception("Document did not find existing bank posting");
            box.SelectedIndex=0;Click(w,"_Attach text to selected");Click(w,"_Attach text to selected");
        }
        var row=register.Items.Cast<Row>().Single(x=>x.Payee=="Example groceries");
        if(Core.Arr(Assistant("read_evidence","entry_id",row.Id)["documents"]).Length!=2||register.Items.Count!=4)throw new Exception("Evidence count or posting count incorrect");
        RenderElement((FrameworkElement)w.Content,System.IO.Path.Combine(folder,"13-receipt.png"),790,570);w.Close();
    }
 }
}
