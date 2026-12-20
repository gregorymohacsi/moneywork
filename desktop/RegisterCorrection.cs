using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    long registerRevision;
    RoutedUICommand editRegisterRow;
    void InstallRowEdit(){
        register.AreRowDetailsFrozen=true;
        register.LoadingRow+=(s,e)=>{
            var d=inlineDraft;
            if(d!=null&&d.Existing!=null&&e.Row.Item==d.Existing)AttachEdit(d,e.Row);
        };
        register.UnloadingRow+=(s,e)=>{
            var d=inlineDraft;if(d!=null&&d.Container==e.Row)DetachEdit(d);
        };
        register.SizeChanged+=(s,e)=>SizeEdit();
        register.SelectionChanged+=(s,e)=>{
            var d=inlineDraft;
            if(d!=null&&d.Existing!=null&&e.OriginalSource==register&&
                (register.SelectedItems.Count!=1||register.SelectedItem!=d.Existing))CloseInline(false);
        };
        register.MouseDoubleClick+=(s,e)=>{
            var origin=e.OriginalSource as DependencyObject;
            if(register.CurrentCell.Column!=null&&register.CurrentCell.Column.SortMemberPath=="State"&&register.SelectedItem is Row&&((Row)register.SelectedItem).NeedsReview)return;
            var row=origin==null?null:ItemsControl.ContainerFromElement(register,origin) as DataGridRow;
            if(row==null||register.SelectedItems.Count!=1||row.Item!=register.SelectedItem||inlineDraft!=null)return;
            e.Handled=true;Safe(EditRegisterRow);
        };
        register.PreviewKeyDown+=(s,e)=>{
            if(inlineDraft!=null)return;
            if(e.OriginalSource is DataGridColumnHeader||Keyboard.Modifiers!=ModifierKeys.None)return;
            if((e.Key==Key.Enter||e.Key==Key.F2)&&register.SelectedItems.Count==1){
                e.Handled=true;if(e.IsRepeat)return;
                var selected=register.SelectedItem as Row;
                if(e.Key==Key.Enter&&selected!=null&&selected.NeedsReview&&register.CurrentCell.Column!=null&&register.CurrentCell.Column.SortMemberPath=="State")
                    Safe(()=>ReviewPosting(selected));
                else Safe(EditRegisterRow);
            }
        };
        System.Windows.Automation.AutomationProperties.SetHelpText(register,"Use the Status link or press Enter in that cell. Ctrl+Shift+K chooses a category. Ctrl+N starts a transaction.");
    }
    void FocusRegisterRow(Row row){
        if(row==null||!register.Items.Contains(row))return;
        register.SelectedItem=row;
        register.CurrentCell=new DataGridCellInfo(row,register.Columns.First(c=>c.Visibility==Visibility.Visible));
        register.ScrollIntoView(row);register.Focus();
    }
    void SizeEdit(){
        var d=inlineDraft;if(d==null||d.Existing==null)return;
        d.Frame.Width=Math.Max(300,register.ActualWidth-SystemParameters.VerticalScrollBarWidth-3);
    }
    void AttachEdit(InlineDraft d,DataGridRow container){
        if(d.Container==container)return;
        DetachEdit(d);d.Container=container;
        var host=new FrameworkElementFactory(typeof(ContentPresenter));
        host.SetBinding(ContentPresenter.ContentProperty,new Binding{Source=d.Frame});
        container.DetailsTemplate=new DataTemplate{VisualTree=host};
        container.DetailsVisibility=Visibility.Visible;
        SizeEdit();
    }
    void DetachEdit(InlineDraft d){
        if(d.Container==null)return;
        var row=d.Container;d.Container=null;
        row.ClearValue(DataGridRow.DetailsVisibilityProperty);
        row.ClearValue(DataGridRow.DetailsTemplateProperty);
    }
    void ResumeEdit(){
        var d=inlineDraft;
        if(d.Existing==null){FocusInline(d.Date);return;}
        register.ScrollIntoView(d.Existing);
        register.UpdateLayout();
        var row=register.ItemContainerGenerator.ContainerFromItem(d.Existing) as DataGridRow;
        if(row!=null)AttachEdit(d,row);
        register.UpdateLayout();
        FocusInline(d.Category);
        if(IsLoaded)Dispatcher.BeginInvoke(new Action(()=>{
            if(inlineDraft!=d)return;
            var scroller=VisualControls<ScrollViewer>(register).FirstOrDefault();
            if(scroller!=null&&d.Container!=null){
                var extent=d.Container.TranslatePoint(new Point(0,d.Container.ActualHeight),register);
                if(extent.Y>register.ActualHeight-18 && scroller.CanContentScroll)
                    scroller.ScrollToVerticalOffset(scroller.VerticalOffset+Math.Ceiling((extent.Y-register.ActualHeight+18)/register.RowHeight));
            }
            d.Frame.BringIntoView();FocusInline(d.Category);
        }));
    }
    void EditRegisterRow(){
        RequireAccount();
        if(inlineDraft!=null){ResumeEdit();return;}
        var r=register.SelectedItem as Row;
        if(r==null||register.SelectedItems.Count!=1)return;
        if(r.Id==0){registerDetails.Text="Opening balance. Use Account details to inspect the account.";return;}
        if(r.Cleared!=null){
            registerDetails.Text="Reconciled "+r.Cleared+". The date and amount are protected.";
            if(r.MissingCategory)ReviewPosting(r);
            else if(r.CanCategorise)registerDetails.Text+=" Press Ctrl+Shift+K to change the category.";
            return;
        }
        if(r.Kind=="loan_payment"||r.Peer!=0||r.Kind=="transfer"){
            registerDetails.Text=r.Kind=="loan_payment"?"Loan payment. Use Allocate loan payment.":"Linked transfer. Use Review transfer.";return;
        }
        if(r.SplitCategories.Length>0){ShowExistingSplit();return;}
        var d=new InlineDraft{Existing=r,AccountId=Selected.Id,Revision=registerRevision};inlineDraft=d;registerAdd.Visibility=Visibility.Hidden;
        var panel=new StackPanel();d.Frame.Child=panel;
        d.Category.ItemsSource=Categories;d.Category.Text=r.Category;
        d.Order.Add(d.Category);
        var line=new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
        line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(3,GridUnitType.Star)});
        line.Children.Add(InlineField("Category",d.Category,true));
        if(r.Kind=="manual"&&r.StatementReviewed==null){
            d.Date.Text=r.Date;d.Payee.Text=r.Payee;d.Memo.Text=r.Memo;
            d.Payment.Text=r.Payment.HasValue?r.Payment.Value.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture):"";
            d.Deposit.Text=r.Deposit.HasValue?r.Deposit.Value.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture):"";
            var core=new Grid();
            foreach(double width in new[]{135.0,0.0,112.0,112.0})
                core.ColumnDefinitions.Add(new ColumnDefinition{Width=width==0?new GridLength(1,GridUnitType.Star):new GridLength(width)});
            foreach(var box in new[]{d.Date,d.Payee,d.Payment,d.Deposit}){
                var entry=InlineField(new[]{"Date","Payee","Payment","Deposit"}[core.Children.Count],box,true);
                Grid.SetColumn(entry,core.Children.Count);core.Children.Add(entry);d.Order.Add(box);
            }
            var notes=InlineField("Memo",d.Memo,true);Grid.SetColumn(notes,1);line.Children.Add(notes);d.Order.Add(d.Memo);
            panel.Children.Add(core);panel.Children.Add(line);InlineActions(d,panel);
            d.Note.Text="Manual entry   ·   Enter to save, Esc to cancel";
            ResumeEdit();return;
        }
        var memo=new TextBlock{Text=String.IsNullOrEmpty(r.Memo)?"Posted details are locked.":"Memo    "+r.Memo,ToolTip=r.Memo,
            TextTrimming=TextTrimming.CharacterEllipsis,Foreground=Appearance.Get("Muted"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(7,0,5,0)};
        Grid.SetColumn(memo,1);line.Children.Add(memo);panel.Children.Add(line);
        InlineActions(d,panel);
        d.Note.Text="Edit category only";
        d.Category.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler((s,e)=>{
            d.Note.Foreground=Appearance.Get("Ink");d.Note.Text="Edit category only";
        }));
        ResumeEdit();
    }
    void SaveCategory(InlineDraft d){
        var r=d.Existing;
        try{
            CheckContext(d);
            if(register.SelectedItem!=r||register.SelectedItems.Count!=1)throw new Exception("Reselect the transaction.");
            string category=d.Category.Text.Trim();
            if(r.Kind=="manual"&&r.StatementReviewed==null){
                var value=InlineValues(d);
                d.Busy=true;
                Core.Call(Core.Req("correct_manual","id",d.AccountId,"entry_id",r.Id,"date",value.Date,"amount",value.Amount,"category",value.Category,
                    "payee",value.Payee,"memo",value.Memo,"revision",d.Revision,"approve",true));
                CloseInline(false);DisplayNewPosting(d.AccountId,r.Id);return;
            }
            if(String.Equals(r.Category,category,StringComparison.OrdinalIgnoreCase)){CloseInline(true);return;}
            if(category.Length==0)throw new Exception("Choose a category.");
            d.Busy=true;
            AccountAction(d.AccountId,"correct_review_group","entry_ids",new[]{r.Id},"payee",r.Payee,"previous",r.Category,
                "income",r.Deposit.HasValue,"category",category,"expected_revision",d.Revision,"uncleared_only",true,"approve",true);
            CloseInline(false);DisplayNewPosting(d.AccountId,r.Id);
        }catch(Exception ex){d.Busy=false;d.Note.Foreground=Appearance.Get("Danger");d.Note.Text=ex.Message;}
    }
    void SplitExisting(InlineDraft d){
        CheckContext(d);
        if(d.Category.Text.Trim()!=d.Existing.Category){d.Note.Text="Save or cancel your category change before splitting.";return;}
        CloseInline(false);ShowExistingSplit();
    }
    void ShowExistingSplit(){
        var w=SplitWindow();if(App.Smoke)testSplit=w;else w.ShowDialog();
    }
 }
}
