using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Moneywork {
partial class MainWindow {
    internal static void InstitutionJourney(string folder,string stage){
        string prior=Core.Db;
        MainWindow w=null;
        bool create=stage=="institutions",legacy=stage=="institution-legacy";
        string file=Path.Combine(folder,create?"Fictional-source.sqlite":legacy?"Fictional-old.sqlite":"Fictional-restored.sqlite");
        var before=create?null:File.ReadAllBytes(file);
        try{
            w=App.OpenFixtureThroughWelcome(file,create);
            if(legacy){
                Check(w.accounts.Count>0&&w.accounts.All(a=>a.Institution==null)&&w.list.Items.Groups!=null&&w.list.Items.Groups.Cast<CollectionViewGroup>().All(g=>w.accounts.Any(a=>a.Group==g.Name.ToString())),"Older file inferred an institution.");
                w.tabs.SelectedIndex=1;
                InvokeMenu(w,"Account _details...");
                Check(Combo(w.openEntry,"Institution").Text==""&&Combo(w.openEntry,"Institution").Items.Count==0,"Older file contains an invented suggestion.");
                Click(w.openEntry,"Cancel");
            }else{
                if(create)w.MakeInstitutionFile(folder);
                w.CheckInstitutionFile(folder,create);
            }
            if(!create)Check(before.SequenceEqual(File.ReadAllBytes(file)),"Inspecting a restored ledger wrote to it.");
        }finally{if(w!=null)w.Close();Core.Db=prior;}
    }
    void MakeInstitutionFile(string folder){
        string path=Path.Combine(folder,"Fictional.ofx");
        File.WriteAllText(path,FictionalOfx(FictionalOfxRow("20270103","fictional-books","Sample bookshop","-25.00")+
            FictionalOfxRow("20270105","fictional-return","Sample return","10.00"),"20270105","985.00"));
        var setup=SetupWindow();
        Field(setup,"AccountName").Text="Everyday cheque";
        Field(setup,"OpeningDate").Text="2027-01-01";Field(setup,"OpeningBalance").Text="1000.00";
        var picker=Combo(setup,"Institution");
        picker.ApplyTemplate();
        var input=(TextBox)picker.Template.FindName("PART_EditableTextBox",picker);
        Check(picker.IsEditable&&input.Focusable&&input.IsTabStop&&input.Visibility==Visibility.Visible,"Institution text field cannot receive tab focus.");
        Check(picker.Items.Count==0&&String.IsNullOrEmpty(picker.Text),"Blank ledger prefilled an institution.");
        input.Text="Bridge Bank";Check(picker.Text=="Bridge Bank","Typed label did not reach the picker.");
        RenderElement((FrameworkElement)setup.Content,Path.Combine(folder,"setup.png"),530,260,120);
        Click(setup,"_Next >");Field(setup,"StatementPath").Text=path;Click(setup,"_Next >");
        Click(setup,"< _Back");Click(setup,"< _Back");
        Check(picker.Text=="Bridge Bank","Back lost the chosen institution.");
        Click(setup,"_Next >");Click(setup,"_Next >");Click(setup,"_Finish");
        Check(Selected.Balance==98500&&Selected.Institution=="Bridge Bank","Setup lost bank or posting.");
        var card=SetupWindow();
        Field(card,"AccountName").Text="Visa";Combo(card,"AccountType").SelectedItem="Credit card";
        Field(card,"OpeningDate").Text="2027-01-01";Field(card,"OpeningBalance").Text="-40.00";
        var stored=Combo(card,"Institution");
        Check(stored.Items.Count==1&&stored.Text=="","Picker should suggest only names from this ledger and never preselect them.");
        stored.SelectedItem="Bridge Bank";Click(card,"_Next >");Click(card,"_Next >");Click(card,"_Finish");
        Check(Selected.Institution=="Bridge Bank"&&Selected.Type=="Credit card"&&Selected.Balance==-4000,"Card setup changed liability.");
        Action<string,string,string,string> add=(name,kind,bank,amount)=>{
            InvokeMenu(this,"Add account...");
            Field(openEntry,"AccountName").Text=name;Combo(openEntry,"AccountType").SelectedItem=kind;
            Field(openEntry,"OpeningDate").Text="2027-01-01";Field(openEntry,"OpeningBalance").Text=amount;
            Combo(openEntry,"Institution").Text=bank;Click(openEntry,"Create account");
            Check(openEntry==null&&Selected.Name==name,"Quick account setup failed.");
        };
        add("Rainy day","Savings","Leaf Savings","300.00");
        add("Portfolio","Investment","Summit Funds","200.00");
        add("Wallet","Cash","","20.00");
        Core.Call(Core.Req("transfer","from",1,"to",3,"date","2027-01-06","amount","75.00"));
        LoadAccounts();ChooseFixtureAccount("Everyday cheque");
        var original=Selected;
        search.Text="bookshop";
        var row=register.Items.Cast<Row>().Single(r=>r.Payee=="Sample bookshop");register.SelectedItem=row;
        var before=Digest();
        InvokeMenu(this,"Account _details...");
        var box=Combo(openEntry,"Institution");
        Check(box.Items.Count==3&&box.Text=="Bridge Bank"&&FocusManager.GetFocusedElement(openEntry)==box,"Wrong account context or initial focus.");
        box.Text="Not saved";Click(openEntry,"Cancel");
        Check(Digest().SequenceEqual(before)&&Selected==original&&register.SelectedItem==row,"Cancel wrote or lost selection.");
        Press(list,Key.F2,Keyboard.PreviewKeyDownEvent);
        box=Combo(openEntry,"Institution");box.Text=new string('a',81);Click(openEntry,"Save");
        Check(openEntry.HasProblem&&before.SequenceEqual(Digest()),"Invalid edit changed file.");
        box.SelectedItem="Leaf Savings";Click(openEntry,"Save");
        Check(openEntry==null&&Selected==original&&Selected.Institution=="Leaf Savings"&&register.SelectedItem==row,"Edit lost account or posting.");
        Check(GroupSize("Bridge Bank")==1&&GroupSize("Leaf Savings")==2,"One label changed a sibling.");
        Press(list,Key.F2,Keyboard.PreviewKeyDownEvent);Combo(openEntry,"Institution").Text="";Click(openEntry,"Save");
        Check(Selected.Institution==null&&GroupSize("No institution")==2,"Clear did not unassign.");
        InvokeMenu(this,"Account _details...");
        Combo(openEntry,"Institution").SelectedItem="Bridge Bank";
        CaptureEntry(openEntry,Path.Combine(folder,"details.png"));Click(openEntry,"Save");
        Check(Selected==original&&register.SelectedItem==row&&Selected.Balance==91000&&search.Text=="bookshop"&&register.Items.Count==1,"Restoring a group changed account or filter state.");
        search.Text="";
    }
    int GroupSize(string label){
        return list.Items.Groups.Cast<CollectionViewGroup>().Single(g=>g.Name.ToString()==label).ItemCount;
    }
    void CheckInstitutionFile(string folder,bool create){
        ChooseFixtureAccount("Everyday cheque");
        Check(groupInstitutions&&list.Items.Groups.Count==4&&GroupSize("Bridge Bank")==2&&GroupSize("Leaf Savings")==1&&
            GroupSize("Summit Funds")==1&&GroupSize("No institution")==1,"Expected four groups.");
        Check(accounts.Select(a=>a.Balance).SequenceEqual(new long[]{91000,-4000,37500,20000,2000}),"Balances changed.");
        Check(accounts.Select(a=>a.Type).SequenceEqual(new[]{"Everyday","Credit card","Savings","Investment","Cash"}),"Account types changed.");
        Check(accounts.Select(a=>a.Institution).SequenceEqual(new string[]{"Bridge Bank","Bridge Bank","Leaf Savings","Summit Funds",null}),"Unexpected institution.");
        var before=Digest();
        Check(TextSearch.GetTextPath(list)=="Name","Account list lost type-to-select.");
        var startAccount=Selected;var posting=register.Items.Cast<Row>().Single(r=>r.Payee=="Sample bookshop");
        register.SelectedItem=posting;
        InvokeMenu(this,"Group accounts by _institution");
        Check(list.Items.Groups.Count==2&&GroupSize("Banking")==4&&GroupSize("Investing")==1&&list.Items.Count==5&&Selected==startAccount&&register.SelectedItem==posting,"Account-type view lost selection.");
        if(create){
            var again=new MainWindow(false);
            try{Check(!again.groupInstitutions&&again.list.Items.Groups.Count==2&&again.GroupSize("Banking")==4,"Grouping preference did not reopen.");}
            finally{again.Close();}
        }
        InvokeMenu(this,"Group accounts by _institution");
        Check(Selected==startAccount&&register.SelectedItem==posting&&GroupSize("Bridge Bank")==2,"Regroup changed selected account.");
        foreach(var acct in list.Items.Cast<Account>().ToArray()){
            list.SelectedItem=acct;Check(Selected.Id==acct.Id&&header.Text==acct.Name,"Navigation selected wrong account.");
        }
        ChooseFixtureAccount("Everyday cheque");register.SelectedItem=register.Items.Cast<Row>().Single(r=>r.Id==posting.Id);
        RenderElement((FrameworkElement)Content,Path.Combine(folder,create?"grouped.png":"reopened.png"),create?1040:940,650,create?96:144);
        if(collapsed){
            Activate(collapseLink);
            RenderElement((FrameworkElement)Content,Path.Combine(folder,create?"grouped.png":"reopened.png"),create?1040:940,650,create?96:144);
        }
        Check(VisualControls<TextBlock>(list).Count(t=>t.Text=="Bridge Bank")==1,"Missing or repeated Bridge Bank header.");
        var selectedItem=(ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(Selected);
        Check(selectedItem!=null&&System.Windows.Automation.AutomationProperties.GetName(selectedItem).Contains("Bridge Bank"),"Account navigation has no accessible institution name.");
        Check(before.SequenceEqual(Digest()),"Browsing or grouping changed the ledger.");
    }
}
}
