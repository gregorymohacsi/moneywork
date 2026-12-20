using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Moneywork {
partial class MainWindow {
    // Only the Banking list has a grouped view. Forecast, register and transfer
    // selectors continue to use the canonical account instances and IDs.
    bool groupInstitutions=true,rebuildingNavigation;
    MenuItem groupingCommand;
    const string groupingKey="account-groups-v1";

    ComboBox InstitutionPicker(string current){
        var names=accounts.Select(a=>a.Institution).Where(x=>!String.IsNullOrEmpty(x))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x,StringComparer.CurrentCultureIgnoreCase).ToList();
        var box=new ComboBox{Name="Institution",IsEditable=true,IsTextSearchEnabled=false,
            ItemsSource=names,Text=current??"",MinHeight=25,
            ToolTip="Optional. Type a name, choose one from this file, or clear to unassign."};
        AutomationProperties.SetName(box,"Bank or institution (optional)");
        AutomationProperties.SetHelpText(box,(string)box.ToolTip);
        return box;
    }
    void NewAccount(){NewAccountOfType("Everyday");}
    void NewInvestment(){NewAccountOfType("Investment");}
    void NewAccountOfType(string initialType){
        var f=new EntryForm("Add account","Opening balance in "+Core.Unit+". Enter debt as a negative amount.");
        var name=new TextBox{Name="AccountName"};
        var type=Choice("AccountType",AccountTypes,initialType);
        var bank=InstitutionPicker(null);
        var date=new DateInput{Name="OpeningDate",Text=AkahuReader.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)};
        var amount=new TextBox{Name="OpeningBalance",Text=Core.LocalAmount("0.00")};
        f.Field("Account _name",name);f.Field("Account _type",type);
        f.Field("_Institution (optional)",bank);
        f.Field("Opening _date ("+Core.Formats.Hint+")",date);f.Field("Opening _balance",amount);
        f.Finish("Create account",()=>{
            if(String.IsNullOrWhiteSpace(name.Text))throw new Exception("Enter an account name.");
            var made=Core.Dict(Core.Call(Core.Req("new_account","name",name.Text,"kind",type.Text,
                "date",InputDate(date),"amount",Core.ExactAmount(amount.Text),"institution",bank.Text)));
            return ()=>Safe(()=>SelectNewAccount(Core.Num(made["id"])));
        });Present(f);
    }
    void SelectNewAccount(long id){
        LoadAccounts();list.SelectedItem=accounts.Single(a=>a.Id==id);tabs.SelectedIndex=1;
        list.ScrollIntoView(Selected);
    }
    void AccountDetails(){
        RequireAccount();
        var account=Selected;
        var initial=Core.Dict(AccountAction(account.Id,"account_institution")["details"]);
        var form=new EntryForm("Account details",Equals(initial["name"],initial["kind"])?(string)initial["name"]:initial["name"]+"   ·   "+initial["kind"]);
        var bank=InstitutionPicker((string)initial["institution"]);
        form.Field("_Institution (optional)",bank);
        form.Finish("Save",()=>{
            if(Selected!=account)throw new Exception("Select the original account and reopen its details.");
            var review=Core.Dict(AccountAction(account.Id,"preview_institution","institution",bank.Text)["review"]);
            var current=Core.Dict(review["current"]);
            if(Core.Num(current["revision"])!=Core.Num(initial["revision"])||
                !Equals(current["name"],initial["name"])||!Equals(current["kind"],initial["kind"])||
                !Equals(current["institution"],initial["institution"]))
                throw new Exception("Account details changed. Refresh and review them again.");
            var saved=Core.Dict(AccountAction(account.Id,"save_institution","reviewed",review,"approve",true)["details"]);
            return ()=>Safe(()=>{
                account.Institution=(string)saved["institution"];
                RegroupAccounts();
            });
        });
        Present(form,tabs.SelectedIndex==1?list:null);
    }
    void InstallAccountGroups(MenuItem view){
        var path=PreferenceFile(groupingKey);
        bool saved;
        try{if(File.Exists(path)&&Boolean.TryParse(File.ReadAllText(path),out saved))groupInstitutions=saved;}
        catch(IOException){}catch(UnauthorizedAccessException){}
        groupingCommand=new MenuItem{Header="Group accounts by _institution",IsCheckable=true,IsChecked=groupInstitutions};
        groupingCommand.Click+=(s,e)=>Safe(()=>{
            try{
                WritePreference(path,!groupInstitutions);
                if(App.Smoke)testSelections.Add(path);
                groupInstitutions=!groupInstitutions;
                RegroupAccounts();
            }finally{groupingCommand.IsChecked=groupInstitutions;}
        });
        view.Items.Add(groupingCommand);
        TextSearch.SetTextPath(list,"Name");
        var itemStyle=new Style(typeof(ListBoxItem),(Style)FindResource(typeof(ListBoxItem)));
        itemStyle.Setters.Add(new Setter(AutomationProperties.NameProperty,new Binding("NavigationName")));
        list.ItemContainerStyle=itemStyle;
        list.GroupStyle.Add(new GroupStyle{HeaderTemplate=(DataTemplate)FindResource("MWInstitutionHeader")});
        VirtualizingPanel.SetIsVirtualizingWhenGrouping(list,true);
        list.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.F2&&Selected!=null){e.Handled=true;Safe(AccountDetails);}
        };
        list.PreviewMouseRightButtonDown+=(s,e)=>{
            var container=ItemsControl.ContainerFromElement(list,e.OriginalSource as DependencyObject) as ListBoxItem;
            if(container!=null){container.IsSelected=true;container.Focus();}
        };
        var context=new ContextMenu();
        var edit=new MenuItem{Header="Account _details...",InputGestureText="F2"};
        edit.Click+=(s,e)=>Safe(AccountDetails);
        context.Items.Add(edit);list.ContextMenu=context;
        list.ContextMenuOpening+=(s,e)=>{
            if(e.CursorLeft>=0&&ItemsControl.ContainerFromElement(list,e.OriginalSource as DependencyObject)==null)e.Handled=true;
        };
        context.Opened+=(s,e)=>edit.IsEnabled=Selected!=null;
        AutomationProperties.SetHelpText(list,"F2 edits the institution. View controls account grouping.");
    }
    void RegroupAccounts(){
        var keep=Selected;
        rebuildingNavigation=true;
        try{
            BindAccounts();
            list.SelectedItem=keep;
            if(keep!=null)list.ScrollIntoView(keep);
        }finally{rebuildingNavigation=false;}
    }
    void BindAccounts(){
        bool assigned=accounts.Any(a=>a.Institution!=null);
        groupingCommand.IsEnabled=assigned;
        bool grouped=assigned&&groupInstitutions;
        foreach(var a in accounts)a.ShowInstitution=!grouped;
        // A private view avoids grouping other controls that bind to accounts.
        var source=grouped?accounts.OrderBy(a=>a.Institution==null)
            .ThenBy(a=>a.Institution,StringComparer.OrdinalIgnoreCase).ToList():accounts;
        var view=new ListCollectionView(source);
        if(grouped)view.GroupDescriptions.Add(new PropertyGroupDescription("InstitutionGroup"){
            StringComparison=StringComparison.OrdinalIgnoreCase});
        if(!grouped)view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
        list.ItemsSource=view;
    }
}
}
