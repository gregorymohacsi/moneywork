using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    Button registerAdd;
    Button RegisterEntryLink(){
        var row=new DockPanel{LastChildFill=true};var hint=new TextBlock{Text="Ctrl+N",Foreground=Appearance.Get("Ink"),Margin=new Thickness(8,0,12,0)};
        DockPanel.SetDock(hint,Dock.Right);row.Children.Add(hint);row.Children.Add(new TextBlock{Text="+  New transaction",FontWeight=FontWeights.SemiBold,Foreground=Appearance.Get("Accent"),Margin=new Thickness(6,0,0,0)});
        registerAdd=new Button{Content=row,Command=newPosting,CommandTarget=this,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            Padding=new Thickness(2,5,2,5),Background=Appearance.Get("Editor"),Foreground=Appearance.Get("Ink"),
            ToolTip="New transaction. Tab here and press Enter or Space, or use Ctrl+N."};
        var focus=new Style(typeof(Button),(Style)FindResource(typeof(Button)));focus.Setters.Add(new Setter(Control.BorderBrushProperty,Appearance.Get("Line")));focus.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(0,1,0,0)));var focused=new Trigger{Property=UIElement.IsKeyboardFocusedProperty,Value=true};
        focused.Setters.Add(new Setter(Control.BorderBrushProperty,Appearance.Get("Accent")));focused.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(2)));
        focus.Triggers.Add(focused);registerAdd.Style=focus;
        AutomationProperties.SetName(registerAdd,"New register entry");AutomationProperties.SetAcceleratorKey(registerAdd,"Ctrl+N");
        return registerAdd;
    }
    static readonly string[] fields={"Date","Payee","Category","Memo","State","Payment","Deposit","Balance"};
    static bool RequiredColumn(string path){return path=="Date"||path=="Payment"||path=="Deposit"||path=="Balance";}
    static readonly string[] wheelChoices={"Use Windows setting","1 row per click","2 rows per click","3 rows per click"};
    public class RegisterPreferences{
        // Existing layouts predate WheelRows. Zero explicitly delegates to Windows.
        public RegisterPreferences(){WheelRows=1;}
        public int Version{get;set;} public bool Detailed{get;set;} public bool Stripes{get;set;}
        public int WheelRows{get;set;} public CardOption[] Columns{get;set;}
    }
    static RegisterPreferences BasicRegister(){return new RegisterPreferences{Version=1,Stripes=true,Columns=fields.Select(x=>new CardOption{Id=x,Visible=true}).ToArray()};}
    RegisterPreferences registerPrefs;Window registerLayoutWindow;
    // Keep the balance and sortable headings visible at the compact window
    // width. All widths stay explicit for the aligned inline editor. Once
    // the user resizes a column, their widths win over automatic fitting.
    void FitRegisterColumns(){
        var cols=fields.Select(key=>register.Columns.Single(c=>c.SortMemberPath==key)).ToArray();
        var path=PreferenceFile("register-widths");
        bool fixedWidths=false;
        if(File.Exists(path))try{
            var saved=new JavaScriptSerializer().Deserialize<Dictionary<string,double>>(File.ReadAllText(path));
            if(saved!=null&&cols.All(c=>saved.ContainsKey(c.SortMemberPath)&&saved[c.SortMemberPath]>=36&&saved[c.SortMemberPath]<=3000)){
                foreach(var col in cols)col.Width=saved[col.SortMemberPath];fixedWidths=true;
            }
        }catch(IOException){}catch(ArgumentException){}catch(InvalidOperationException){}
        var original=cols.Select(c=>c.Width.Value).ToArray();
        var previous=original.ToArray();
        double[] compact={116,104,92,70,70,77,77,86};
        foreach(var col in cols.Where(c=>c.SortMemberPath=="Memo")){
            var cell=new Style(typeof(TextBlock),DesktopType.Role("MWCellText"));
            cell.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
            cell.Setters.Add(new Setter(ToolTipProperty,new Binding(col.SortMemberPath)));
            ((DataGridTextColumn)col).ElementStyle=cell;
        }
        var balance=cols.OfType<DataGridTextColumn>().Single(c=>c.SortMemberPath=="Balance");
        var emphasis=new Style(typeof(TextBlock),balance.ElementStyle);
        emphasis.Setters.Add(new Setter(TextBlock.FontWeightProperty,FontWeights.SemiBold));
        balance.ElementStyle=emphasis;
        register.SizeChanged+=(s,e)=>{
            if(fixedWidths||!e.WidthChanged||e.NewSize.Width<=0||cols.Where((c,i)=>c.Width.Value!=previous[i]).Any())return;
            double room=e.NewSize.Width-SystemParameters.VerticalScrollBarWidth-3;
            // Spend the first extra width on names before expanding the memo and figures.
            double[] standard={116,180,150,70,70,77,77,86};
            var lower=room<standard.Sum()?compact:standard;
            var upper=room<standard.Sum()?standard:original;
            double scale=Math.Max(0,Math.Min(1,(room-lower.Sum())/(upper.Sum()-lower.Sum())));
            for(int i=0;i<cols.Length;i++){
                double width=lower[i]+Math.Floor((upper[i]-lower[i])*scale);
                if(i==1||i==3)width+=Math.Max(0,Math.Floor((room-original.Sum())/2));
                if(width==previous[i])continue;
                previous[i]=width;cols[i].Width=new DataGridLength(width);
            }
            cols[1].Header=previous[1]<150?"Payee":"Payee / description";
        };
    }
    void InstallRegisterWheel(DataGrid grid){
        int remainder=0;
        grid.MouseLeave+=(s,e)=>remainder=0;
        grid.PreviewMouseWheel+=(s,e)=>{
            int speed=registerPrefs.WheelRows;
            if(speed==0||Keyboard.Modifiers!=ModifierKeys.None){remainder=0;return;}
            var scroll=VisualControls<ScrollViewer>(grid).FirstOrDefault();
            if(scroll==null||!scroll.CanContentScroll||VirtualizingPanel.GetScrollUnit(grid)!=ScrollUnit.Item)return;

            // WPF otherwise applies a whole Windows wheel step to every small
            // delta. Keep fractional rows, but never fight a change of direction.
            e.Handled=true;
            if(Math.Sign(remainder)!=Math.Sign(e.Delta))remainder=0;
            remainder+=e.Delta*speed;
            int rows=remainder/Mouse.MouseWheelDeltaForOneLine;
            remainder%=Mouse.MouseWheelDeltaForOneLine;
            for(int i=0;i<Math.Abs(rows);i++){
                if(rows>0)scroll.LineUp();else scroll.LineDown();
            }
        };
    }
    void ConfigureRegister(){
        FitRegisterColumns();
        register.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
            new System.Windows.Controls.Primitives.DragCompletedEventHandler((s,e)=>{
                if(!(e.OriginalSource is System.Windows.Controls.Primitives.Thumb))return;
                var thumb=(System.Windows.Controls.Primitives.Thumb)e.OriginalSource;
                if(!(thumb.TemplatedParent is System.Windows.Controls.Primitives.DataGridColumnHeader))return;
                Safe(()=>{string file=PreferenceFile("register-widths");WritePreference(file,register.Columns.ToDictionary(c=>c.SortMemberPath,c=>c.ActualWidth));if(App.Smoke)testSelections.Add(file);});
            }),true);
        InstallPayeeHeading(register.Columns.Single(c=>c.SortMemberPath=="Payee"));
        registerPrefs=BasicRegister();var path=PreferenceFile("register-v1");
        if(File.Exists(path))try{var p=new JavaScriptSerializer().Deserialize<RegisterPreferences>(File.ReadAllText(path));
            if(p!=null&&p.Columns!=null&&p.Columns.Length==7&&p.Columns.All(c=>c!=null&&c.Id!="Memo"))
                p.Columns=p.Columns.Concat(new[]{new CardOption{Id="Memo",Visible=false}}).ToArray();
            if(p!=null&&p.Version==1&&p.Columns!=null&&p.Columns.Length==fields.Length&&p.Columns.All(c=>c!=null&&fields.Contains(c.Id))&&p.Columns.Select(c=>c.Id).Distinct().Count()==fields.Length)registerPrefs=p;
        }catch(IOException){}catch(ArgumentException){}catch(InvalidOperationException){}
        if(registerPrefs.WheelRows<0||registerPrefs.WheelRows>=wheelChoices.Length)registerPrefs.WheelRows=1;
        InstallRegisterWheel(register);
        var text=new FrameworkElementFactory(typeof(TextBlock));text.SetBinding(TextBlock.TextProperty,new Binding("Memo"));text.SetValue(FrameworkElement.MarginProperty,new Thickness(14,0,4,3));
        var memoStyle=new Style(typeof(TextBlock));var blank=new DataTrigger{Binding=new Binding("Memo"),Value=""};
        blank.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Collapsed));memoStyle.Triggers.Add(blank);text.SetValue(FrameworkElement.StyleProperty,memoStyle);
        text.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);register.RowDetailsTemplate=new DataTemplate{VisualTree=text};
        var heading=new FrameworkElementFactory(typeof(StackPanel));heading.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);
        var caption=new FrameworkElementFactory(typeof(TextBlock));caption.SetBinding(TextBlock.TextProperty,new Binding());heading.AppendChild(caption);
        var indicator=new FrameworkElementFactory(typeof(TextBlock));var style=new Style(typeof(TextBlock));
        foreach(var direction in new[]{ListSortDirection.Ascending,ListSortDirection.Descending}){var trig=new DataTrigger{Binding=new Binding("SortDirection"){RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(System.Windows.Controls.Primitives.DataGridColumnHeader),1)},Value=direction};
            trig.Setters.Add(new Setter(TextBlock.TextProperty,direction==ListSortDirection.Ascending?"  ▴":"  ▾"));style.Triggers.Add(trig);}
        indicator.SetValue(FrameworkElement.StyleProperty,style);heading.AppendChild(indicator);
        var headerStyle=new DataTemplate{VisualTree=heading};foreach(var col in register.Columns)col.HeaderTemplate=headerStyle;
        register.AddHandler(Keyboard.PreviewKeyDownEvent,new KeyEventHandler((s,e)=>{
            var h=e.OriginalSource as System.Windows.Controls.Primitives.DataGridColumnHeader;
            if(h!=null&&h.Column!=null&&(e.Key==Key.Enter||e.Key==Key.Space)){e.Handled=true;SortRegister(h.Column);}
        }));
        ApplyRegisterLayout();
        register.ColumnReordered+=(s,e)=>Safe(()=>{
            registerPrefs.Columns=register.Columns.OrderBy(c=>c.DisplayIndex).Select(c=>new CardOption{Id=c.SortMemberPath,Visible=c.Visibility==Visibility.Visible}).ToArray();
            WritePreference(PreferenceFile("register-v1"),registerPrefs);
        });
        register.Sorting+=(s,e)=>{e.Handled=true;SortRegister(e.Column);};
        KeyboardNavigation.SetTabIndex(search,0);KeyboardNavigation.SetTabIndex(clearFind,1);
        KeyboardNavigation.SetTabIndex(filterButton,2);KeyboardNavigation.SetTabIndex(clearScope,3);
        KeyboardNavigation.SetTabIndex(register,4);KeyboardNavigation.SetTabIndex(registerAdd,5);
    }
    void SortRegister(DataGridColumn col){
        ApplyRegisterSort(col,col.SortDirection==ListSortDirection.Ascending?ListSortDirection.Descending:ListSortDirection.Ascending);
    }
    void ApplyRegisterSort(DataGridColumn col,ListSortDirection next){
        var keep=register.SelectedItem;var view=CollectionViewSource.GetDefaultView(register.ItemsSource);if(view==null||!view.CanSort)return;
        using(view.DeferRefresh()){view.SortDescriptions.Clear();view.SortDescriptions.Add(new SortDescription(col.SortMemberPath,next));
            if(col.SortMemberPath!="Date")view.SortDescriptions.Add(new SortDescription("Date",ListSortDirection.Ascending));view.SortDescriptions.Add(new SortDescription("Id",ListSortDirection.Ascending));}
        foreach(var item in register.Columns)item.SortDirection=item==col?(ListSortDirection?)next:null;
        if(keep!=null&&view.Contains(keep)){register.SelectedItem=keep;register.ScrollIntoView(keep);}
    }
    void ApplyRegisterLayout(){
        register.RowDetailsVisibilityMode=registerPrefs.Detailed?DataGridRowDetailsVisibilityMode.Visible:DataGridRowDetailsVisibilityMode.Collapsed;
        register.AlternatingRowBackground=registerPrefs.Stripes&&!SystemParameters.HighContrast?Appearance.Get("Stripe"):Appearance.Get("Paper");
        int i=0;foreach(var opt in registerPrefs.Columns){var col=register.Columns.Single(c=>c.SortMemberPath==opt.Id);col.DisplayIndex=i++;
            col.Visibility=opt.Visible||RequiredColumn(opt.Id)?Visibility.Visible:Visibility.Collapsed;}
    }
    void RegisterLayout(){
        var w=new Window{Title="Register layout",Width=430,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome")};
        DesktopType.WindowText(w);w.Foreground=Appearance.Get("Ink");
        if(IsLoaded)w.Owner=this;var root=new StackPanel{Margin=new Thickness(14),Background=w.Background};w.Content=root;
        var mode=Choice("RegisterDensity",new[]{"Compact","Detailed (memo on second line)"},registerPrefs.Detailed?"Detailed (memo on second line)":"Compact");
        root.Children.Add(Label("Row layout"));root.Children.Add(mode);
        var stripe=new CheckBox{IsChecked=registerPrefs.Stripes,Content="_Alternate row shading",Margin=new Thickness(4)};root.Children.Add(stripe);
        var speed=Choice("RegisterWheelRows",wheelChoices,wheelChoices[registerPrefs.WheelRows]);
        AutomationProperties.SetName(speed,"Scroll speed");
        speed.ToolTip="Mouse wheel and touchpad scrolling in account registers and All Transactions.";
        root.Children.Add(Label("Scroll speed"));root.Children.Add(speed);
        root.Children.Add(Label("Columns in display order"));var order=new ListBox{Name="ColumnOrder",Height=182};root.Children.Add(order);
        var draft=registerPrefs.Columns.Select(c=>c.Copy()).ToList();
        Action<int> draw=index=>{order.Items.Clear();foreach(var opt in draft){var col=register.Columns.Single(c=>c.SortMemberPath==opt.Id);
            var cb=new CheckBox{Content=col.Header,IsChecked=opt.Visible||RequiredColumn(opt.Id),IsEnabled=!RequiredColumn(opt.Id),Margin=new Thickness(3)};
            cb.Checked+=(s,e)=>opt.Visible=true;cb.Unchecked+=(s,e)=>opt.Visible=false;cb.GotKeyboardFocus+=(s,e)=>order.SelectedItem=cb;order.Items.Add(cb);}
            order.SelectedIndex=index;};draw(0);
        var bar=new WrapPanel();root.Children.Add(bar);Action<int> move=d=>{int i=order.SelectedIndex,j=i+d;if(i<0||j<0||j>=draft.Count)return;var x=draft[i];draft.RemoveAt(i);draft.Insert(j,x);draw(j);order.Focus();};
        bar.Children.Add(Btn("Move _up",()=>move(-1)));bar.Children.Add(Btn("Move _down",()=>move(1)));
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};root.Children.Add(actions);
        var save=Btn("_Save",()=>{var next=new RegisterPreferences{Version=1,Detailed=mode.SelectedIndex==1,Stripes=stripe.IsChecked==true,WheelRows=speed.SelectedIndex,Columns=draft.ToArray()};
            WritePreference(PreferenceFile("register-v1"),next);registerPrefs=next;ApplyRegisterLayout();w.Close();});save.IsDefault=true;actions.Children.Add(save);
        var cancel=Btn("Cancel",()=>w.Close());cancel.IsCancel=true;actions.Children.Add(cancel);FocusManager.SetFocusedElement(w,mode);
        registerLayoutWindow=w;w.Closed+=(s,e)=>registerLayoutWindow=null;if(!App.Smoke)w.ShowDialog();
    }
 }
}
