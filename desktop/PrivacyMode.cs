using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    FrameworkElement privateRoot;
    string privateTitle;
    // Build a static, non-interactive picture from layout only. Never take a
    // bitmap of the real page. New controls and custom charts fail closed.
    static readonly HashSet<string> safeCaptions=new HashSet<string>{
        "File","Banking","Budget","Calendar","Analysis","Reports","View","Help","ACCOUNTS",
        "Home","Spending","Bills & Income","Planning","Investing","Property & Debt","Actions",
        "All Transactions","Net worth","Posted balance","Date","Payee / description","Category",
        "Memo","Status","Payment","Deposit","Balance","Income","Expenses","Transfers","Summary",
        "Find in register","Filters…","Reset","Details","Reconcile…","All dates","All types",
        "Monthly","Annual","Amount","Account","Year total","Spending by category","New transaction",
        "Plan","Posted","Actual","Difference","Surplus / shortfall","Forecast","Account balances"
    };
    static void DrawLayout(FrameworkElement root,Visual visual,DrawingContext dc,Rect bounds){
        var e=visual as FrameworkElement;
        if(e!=null){
            if(e.Visibility!=Visibility.Visible||e.Opacity==0||e.ActualWidth<1||e.ActualHeight<1)return;
            var box=e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
            box.Intersect(bounds);
            if(box.IsEmpty)return;
            if(e is DataGridRow||e is DataGridColumnHeader||e is Menu||e is Button||e is ListBoxItem||e is TextBox||e is ComboBox){
                bool header=e is DataGridColumnHeader||e is Menu;
                var brush=Appearance.Get(header?"Header":e is Button?"Navigation":"Stripe");
                dc.DrawRectangle(brush,new Pen(Appearance.Get("SoftEdge"),0.6),box);
            }
            if(e is TextBlock||e is AccessText||e is TextBox||e is PasswordBox||e is ComboBox){
                string caption=e is TextBlock?((TextBlock)e).Text:e is AccessText?((AccessText)e).Text.Replace("_",""):"";
                if(safeCaptions.Contains(caption)&&box.Width>=15){
                    var label=new FormattedText(caption,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,DesktopType.Regular,
                        DesktopType.Body-0.5,Appearance.Get("Ink"),1){MaxLineCount=1};
                    dc.DrawText(label,new Point(box.Left,box.Top+Math.Max(0,(box.Height-label.Height)/2)));
                }else{
                    double h=Math.Min(box.Height,8);
                    dc.DrawRoundedRectangle(Appearance.Get("Line"),null,new Rect(box.Left,box.Top+(box.Height-h)/2,Math.Min(82,box.Width),h),3,3);
                }
                return;
            }
            if(e is Canvas||e is Image){dc.DrawRoundedRectangle(Appearance.Get("Chrome"),null,box,3,3);return;}
        }
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(visual);i++){
            var child=VisualTreeHelper.GetChild(visual,i) as Visual;
            if(child!=null)DrawLayout(root,child,dc,bounds);
        }
    }
    void TogglePrivacy(){
        if(privateRoot!=null){
            Content=privateRoot;privateRoot=null;Title=privateTitle;privateTitle=null;
            return;
        }
        var page=(FrameworkElement)Content;
        var drawing=new DrawingGroup();
        var bounds=new Rect(page.RenderSize);
        using(var dc=drawing.Open()){
            dc.DrawRectangle(Appearance.Get("Paper"),null,bounds);
            try{DrawLayout(page,page,dc,bounds);}catch(InvalidOperationException){dc.DrawRectangle(Appearance.Get("Paper"),null,bounds);}
        }
        var frame=new DockPanel{Background=Appearance.Get("Paper")};
        var strip=new DockPanel{Background=Appearance.Get("Header"),LastChildFill=true};
        var show=Btn("Show my file",TogglePrivacy);
        show.Margin=new Thickness(9,5,12,5);DockPanel.SetDock(show,Dock.Right);strip.Children.Add(show);
        strip.Children.Add(new TextBlock{Text="Privacy mode    ·    Screen paused    ·    Ctrl + Shift + P",Foreground=Appearance.Get("Ink"),FontWeight=FontWeights.SemiBold,
            Margin=new Thickness(13,4,0,4),VerticalAlignment=VerticalAlignment.Center});
        DockPanel.SetDock(strip,Dock.Top);frame.Children.Add(strip);
        frame.Children.Add(new Image{Source=new DrawingImage(drawing),Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Top});
        Keyboard.ClearFocus();
        privateRoot=page;privateTitle=Title;Title="Moneywork · Privacy mode";Content=frame;
    }
 }
}
