using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using DayCalendar=System.Windows.Controls.Calendar;

namespace Moneywork {
    // Keep the form's text, bindings, validation and dirty-state events authoritative.
    // Browsing a calendar never changes text. Only Use date commits a selection.
    sealed class DateInput : TextBox {
        // The WPF TextBox shows the file format. Existing date-based
        // commands and comparisons use the canonical date.
        public new string Text {
            get {DateTime day;return Core.TryDate(base.Text,out day)?day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):base.Text;}
            set {base.Text=Core.DateText(value);}
        }
        Button toggle;
        Popup flyout;
        internal DayCalendar Picker {get;private set;}
        internal Border Surface {get;private set;}
        internal bool Browsing {get;private set;}

        public DateInput(string label=null){
            if(label!=null)AutomationProperties.SetName(this,label);
            SetResourceReference(StyleProperty,"MWDateInput");
            AutomationProperties.SetHelpText(this,"Type "+Core.Formats.Hint+" or press F4 or Alt+Down to choose a date.");
            Unloaded+=(s,e)=>Dismiss(false);
        }
        public override void OnApplyTemplate(){
            if(toggle!=null)toggle.Click-=Toggle;
            base.OnApplyTemplate();
            toggle=GetTemplateChild("PART_CalendarButton") as Button;
            if(toggle!=null)toggle.Click+=Toggle;
        }
        protected override void OnPreviewKeyDown(KeyEventArgs e){
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(!IsReadOnly&&((key==Key.F4&&e.Key!=Key.System)||
                (key==Key.Down&&Keyboard.Modifiers==ModifierKeys.Alt))){
                if(!e.IsRepeat)Toggle(this,e);
                e.Handled=true;
            }else base.OnPreviewKeyDown(e);
        }
        void Toggle(object sender,RoutedEventArgs e){
            if(Browsing){Dismiss(true);return;}
            if(!IsEnabled||IsReadOnly)return;
            if(flyout==null)CreateCalendar();
            DateTime day;
            bool valid=Core.TryDate(base.Text,out day);
            Picker.DisplayMode=CalendarMode.Month;
            Picker.SelectedDate=valid?(DateTime?)day:null;
            Picker.DisplayDate=valid?day:AkahuReader.Today;
            Browsing=true;
            if(!App.Smoke)flyout.IsOpen=true;
        }
        void Dismiss(bool restore){
            if(!Browsing)return;
            Browsing=false;
            if(flyout.IsOpen)flyout.IsOpen=false;
            if(restore){Focus();SelectAll();}
        }
        void Accept(){
            if(!Browsing||!Picker.SelectedDate.HasValue||!IsEnabled||IsReadOnly)return;
            SetCurrentValue(TextProperty,Picker.SelectedDate.Value.ToString(Core.Formats.Pattern,CultureInfo.InvariantCulture));
            Dismiss(true);
        }
        void CreateCalendar(){
            Picker=new DayCalendar{SelectionMode=CalendarSelectionMode.SingleDate,FirstDayOfWeek=Core.Formats.FirstDay,
                Focusable=true,CalendarDayButtonStyle=(Style)FindResource("MWDay")};
            AutomationProperties.SetName(Picker,"Choose a date");
            var body=new StackPanel();
            KeyboardNavigation.SetTabNavigation(body,KeyboardNavigationMode.Cycle);
            body.Children.Add(Picker);
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            var use=new Button{Content="_Use date",IsEnabled=false,Padding=new Thickness(7,3,7,3),Margin=new Thickness(3)};
            var cancel=new Button{Content="Cancel",Padding=new Thickness(7,3,7,3),Margin=new Thickness(3)};
            use.Click+=(s,e)=>Accept();
            cancel.Click+=(s,e)=>Dismiss(true);
            Picker.SelectedDatesChanged+=(s,e)=>use.IsEnabled=Picker.SelectedDate.HasValue;
            buttons.Children.Add(use);buttons.Children.Add(cancel);
            body.Children.Add(buttons);
            Surface=new Border{Background=Appearance.Get("Paper"),BorderBrush=Appearance.Get("Line"),
                BorderThickness=new Thickness(1),Padding=new Thickness(4),Child=body};
            Surface.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Escape||e.Key==Key.F4){e.Handled=true;Dismiss(true);}
                else if(e.Key==Key.Enter&&Picker.DisplayMode==CalendarMode.Month&&
                    (e.OriginalSource is CalendarDayButton||e.OriginalSource==Picker||e.OriginalSource==use)){
                    e.Handled=true;Accept();
                }
            };
            flyout=new Popup{PlacementTarget=this,Placement=PlacementMode.Bottom,StaysOpen=false,Child=Surface};
            flyout.Opened+=(s,e)=>Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
                if(flyout.IsOpen)Keyboard.Focus(Picker);
            }));
            flyout.Closed+=(s,e)=>Browsing=false;
        }
    }
}
