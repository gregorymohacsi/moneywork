using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    // Statement review, allocation and rule flags can coexist on the same posting.
    // A status link always acts on one row. The context menu preserves multi-selection.
    void InstallReviewCommands(ContextMenu menu){
        register.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
            var button=e.OriginalSource as Button;
            if(button==null||button.Name!="ReviewPosting")return;
            e.Handled=true;
            var row=button.DataContext as Row;
            if(row==null||!row.NeedsReview||!register.Items.Contains(row))return;
            Safe(()=>{
                if(inlineDraft!=null){ResumeEdit();return;}
                register.SelectedItems.Clear();register.SelectedItem=row;
                ReviewPosting(row);
            });
        }));
        var category=new MenuItem{Header="Categorise...",InputGestureText="Ctrl+Shift+K"};
        category.Click+=(s,e)=>Safe(Categorise);menu.Items.Add(category);
        var bank=new MenuItem{Header="Check bank entry…"};
        bank.Click+=(s,e)=>Safe(()=>CheckBankEntry((Row)register.SelectedItem));menu.Items.Add(bank);
        var flags=new MenuItem{Header="Review rule flags…"};
        flags.Click+=(s,e)=>Safe(CheckFlags);menu.Items.Add(flags);
        var divider=new Separator();menu.Items.Add(divider);
        menu.Opened+=(s,e)=>{
            var selected=register.SelectedItems.Cast<Row>().ToArray();
            bool ready=inlineDraft==null&&selected.Length>0;
            category.Visibility=ready&&selected.All(r=>r.CanCategorise)?Visibility.Visible:Visibility.Collapsed;
            category.Header=selected.Any(r=>r.MissingCategory)?"Choose category…":"Categorise...";
            bank.Visibility=ready&&selected.Length==1&&selected[0].StatementReviewed==false?Visibility.Visible:Visibility.Collapsed;
            flags.Visibility=ready&&selected.All(r=>r.Flagged&&r.StatementReviewed!=false)?Visibility.Visible:Visibility.Collapsed;
            divider.Visibility=category.Visibility==Visibility.Visible||bank.Visibility==Visibility.Visible||flags.Visibility==Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
        };
    }
    void ReviewPosting(Row row){
        if(inlineDraft!=null){ResumeEdit();return;}
        if(row.MissingCategory&&row.SplitCategories.Length!=0){ShowExistingSplit();return;}
        if(row.MissingCategory){Categorise();return;}
        if(row.StatementReviewed==false){CheckBankEntry(row);return;}
        if(row.Flagged){CheckFlags();return;}
        Categorise();
    }
    void CheckFlags(){
        var selected=register.SelectedItems.Cast<Row>().ToArray();
        var form=new EntryForm("Review rule flags",selected.Length==1?selected[0].Date+"   ·   "+selected[0].Payee:
            selected.Length+" selected transactions");
        form.Detail(new TextBlock{Text="A transaction rule asked you to check this selection. Clearing the flag keeps the category and bank amount unchanged.",TextWrapping=TextWrapping.Wrap});
        form.Finish("_Clear flags",()=>{ResolveRuleFlags();return null;});
        Present(form);
    }
    void CheckBankEntry(Row row){
        RequireAccount();long account=Selected.Id;
        var inbox=Core.Dict(AccountAction(account,"statement_inbox")["inbox"]);
        foreach(var batch in Core.Arr(inbox["batches"]).Select(Core.Dict).Where(b=>Core.Num(b["pending"])>0)){
            long id=Core.Num(batch["id"]);
            var data=Core.Dict(AccountAction(account,"statement_batch","batch_id",id)["batch"]);
            var item=Core.Arr(data["rows"]).Select(Core.Dict).SingleOrDefault(r=>Core.Num(r["entry_id"])==row.Id);
            if(item==null|| (bool)item["reviewed"])continue;
            long revision=Core.Num(data["revision"]);
            if(registerRevision!=revision)break;
            var bank=Core.Dict(item["original"]);
            var form=new EntryForm("Check bank entry",Selected.Name+"   ·   "+batch["source"]);
            form.Detail(DesktopType.Text("MWPaneTitle","Bank entry"));
            form.Detail(new TextBlock{Text=bank["date"]+"   ·   "+bank["payee"]+"   ·   "+Core.Money(bank["cents"])+
                (bank.ContainsKey("memo")?"\n"+bank["memo"]:""),TextWrapping=TextWrapping.Wrap});
            form.Detail(DesktopType.Text("MWPaneTitle","In Moneywork"));
            form.Detail(new TextBlock{Text=row.Date+"   ·   "+row.Payee+"   ·   "+Core.Money(((row.Deposit??0)-(row.Payment??0))*100)+
                "\n"+row.Category,TextWrapping=TextWrapping.Wrap});
            form.Detail(new TextBlock{Text="Mark reviewed if these entries match. The statement stays open."+
                (row.MissingCategory?" You still need to choose a category.":"")+(row.Flagged?" This also clears the rule flag.":""),TextWrapping=TextWrapping.Wrap});
            form.Finish("_Mark reviewed",()=>{
                AccountAction(account,"review_statement_rows","batch_id",id,"entry_ids",new[]{row.Id},"revision",revision,"approve",true);
                return LoadAccounts;
            });
            form.ScrollFields(SystemParameters.WorkArea.Height-90,230);
            Present(form);return;
        }
        throw new Exception("This bank entry has changed. Press F5 to refresh the register.");
    }
 }
}
