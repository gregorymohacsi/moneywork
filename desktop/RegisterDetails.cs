using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
namespace Moneywork {
 partial class MainWindow {
    readonly ScrollViewer registerInspector=new ScrollViewer{Width=232,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Visibility=Visibility.Collapsed};
    bool? showInspector;
    void InstallDetails(DockPanel host){
        DockAt(host,registerInspector,Dock.Right);
        host.SizeChanged+=(s,e)=>{if(e.WidthChanged)SizeInspector(host.ActualWidth);};
        UpdateInspector();
    }
    void ToggleDetails(){
        showInspector=registerInspector.Visibility!=Visibility.Visible;
        SizeInspector(((DockPanel)registerInspector.Parent).ActualWidth);
    }
    void SizeInspector(double width){
        registerInspector.Visibility=(showInspector??width>=1170)?Visibility.Visible:Visibility.Collapsed;
    }
    void UpdateInspector(){
        var box=new StackPanel();
        var card=Surface(box);card.Margin=new Thickness(6,0,0,0);
        registerInspector.Content=card;
        box.Children.Add(CaptionText("Transaction details","Accent",14,true));
        var r=register.SelectedItem as Row;
        if(r==null||r.Id==0||register.SelectedItems.Count!=1||Selected==null){
            box.Children.Add(CaptionText("Select one transaction to see its details."));return;
        }
        long account=Selected.Id,revision=registerRevision;
        var payee=CaptionText(r.Payee,"Ink",16,true);payee.Margin=new Thickness(0,14,0,3);box.Children.Add(payee);
        box.Children.Add(CaptionText(r.Date+"  ·  "+Selected.Name));
        decimal amount=(r.Deposit??0)-(r.Payment??0);
        box.Children.Add(CaptionText(WorthMoney(amount),amount<0?"Ink":"Accent",22,true));
        box.Children.Add(CaptionText("Balance  "+WorthMoney(r.Balance)));
        box.Children.Add(new Separator{Margin=new Thickness(0,14,0,12)});
        box.Children.Add(CaptionText("Category","Ink",13,true));
        if(r.CanCategorise){
            var picker=new ComboBox{Name="InspectorCategory",IsEditable=true,ItemsSource=Categories.Where(c=>c!="Uncategorised"&&c!="Transfer").ToArray(),
                Text=r.MissingCategory?"":r.Category,Margin=new Thickness(0,5,0,5),MaxDropDownHeight=320};
            AutomationProperties.SetName(picker,"Transaction category");box.Children.Add(picker);
            var save=Btn("Save category",()=>{
                if(inlineDraft!=null||Selected==null||Selected.Id!=account||register.SelectedItem!=r||register.SelectedItems.Count!=1)
                    throw new Exception("Finish the current edit and select this transaction again.");
                string category=picker.Text.Trim();
                if(category==""||category.Equals("Uncategorised",StringComparison.OrdinalIgnoreCase)||category.Equals("Transfer",StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Choose an income or expense category.");
                if(category.Equals(r.Category,StringComparison.OrdinalIgnoreCase))return;
                AccountAction(account,"correct_review_group","entry_ids",new[]{r.Id},"payee",r.Payee,"previous",r.Category,
                    "income",r.Deposit.HasValue,"category",category,"expected_revision",revision,"approve",true);
                RevealPosting(account,r.Id);
            });
            save.Margin=new Thickness(0,0,0,8);box.Children.Add(save);
        }else box.Children.Add(CaptionText(r.Category));
        if(!String.IsNullOrWhiteSpace(r.ReviewStatus))box.Children.Add(CaptionText(r.ReviewStatus,r.MissingCategory?"Warning":"Muted"));
        if(!String.IsNullOrWhiteSpace(r.Memo)){
            box.Children.Add(new Separator{Margin=new Thickness(0,14,0,12)});
            box.Children.Add(CaptionText("Memo","Ink",13,true));box.Children.Add(CaptionText(r.Memo));
        }
        if(!String.IsNullOrEmpty(r.Tags))box.Children.Add(CaptionText(r.Tags));
        registerInspector.ScrollToTop();
    }
 }
}
