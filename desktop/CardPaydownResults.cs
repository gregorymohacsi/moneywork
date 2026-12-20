using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    sealed partial class CardWizard {
        Slider slider;
        StackPanel output;
        TabControl tables;
        bool costs,regularSchedule;
        int tableIndex;
        Map result;
        static string DateLabel(object iso){return iso==null?"No payoff":BudgetDate(iso).ToString("d MMM yyyy",CultureInfo.InvariantCulture);}
        void Results(Map comparison){
            Begin(2);Detach(extra);Detach(upfront);loading=true;
            var title=new DockPanel{Margin=new Thickness(5,1,5,4)};
            DockAt(title,CaptionText(Code+"   ·   "+Money(Read(balance,"balance"))+" owing   ·   "+rate.Text+"% p.a.","Muted",13,true),Dock.Right);
            title.Children.Add(CaptionText(Card.Name+"    ·    "+(mode.SelectedIndex==0?Money(Read(payment,"payment"))+" / month":percent.Text+"% or "+Money(Read(floor,"floor"))+" minimum"),"Ink",15,true));stage.Children.Add(title);
            var inputs=new Grid();
            foreach(int width in new[]{155,0,155})inputs.ColumnDefinitions.Add(new ColumnDefinition{Width=width>0?new GridLength(width):new GridLength(1,GridUnitType.Star)});
            var topUp=Field("Extra per month",extra,"Add this to your usual payment. Enter an exact amount or use the slider.");inputs.Children.Add(topUp);
            var once=Field("One-off today",upfront,"Reduce the balance immediately. This applies to all the trial rows.");Grid.SetColumn(once,2);inputs.Children.Add(once);
            long max=Math.Max(50000,Math.Min(500000,10000*(Read(balance,"balance")/100000+1)));
            slider=new Slider{Name="CardSlider",Minimum=0,Maximum=Math.Max(max,Read(extra,"extra"))/100d,Value=Read(extra,"extra")/100d,
                TickFrequency=5,IsSnapToTickEnabled=true,SmallChange=5,LargeChange=50,VerticalAlignment=VerticalAlignment.Center};
            slider.SetResourceReference(Control.TemplateProperty,"MWPayoffSlider");
            AutomationProperties.SetName(slider,"Extra payment per month");
            var sliderBox=new StackPanel{Margin=new Thickness(15,4,15,4),VerticalAlignment=VerticalAlignment.Center};
            var ends=new DockPanel();DockAt(ends,CaptionText(Money((long)slider.Maximum*100)),Dock.Right);
            ends.Children.Add(CaptionText(Money(0),"Muted",12));
            sliderBox.Children.Add(ends);sliderBox.Children.Add(slider);Grid.SetColumn(sliderBox,1);inputs.Children.Add(sliderBox);
            slider.ValueChanged+=(s,e)=>{if(!loading)extra.Text=Input((long)Math.Round(slider.Value*100));};
            stage.Children.Add(inputs);output=new StackPanel();stage.Children.Add(output);stage.Children.Add(Assumptions());
            actions.Children.Add(Button("_Start over",()=>{LoadSource();Intro();}));
            if(CanSave)actions.Children.Add(Button("_Save settings",()=>{
                if(!remember.IsChecked.GetValueOrDefault())remember.IsChecked=true;
                UpdateResults();SaveTerms();error.Text="Settings saved.";
                error.Foreground=Appearance.Get("Accent");
            }));
            loading=false;DrawResults(comparison);
        }
        void PendingComparison(object sender,TextChangedEventArgs e){
            if(page!=2||loading||output==null)return;
            error.Text="";error.Foreground=Appearance.Get("Danger");timer.Stop();
            output.IsEnabled=false;output.Opacity=.52;timer.Start();
        }
        void UpdateResults(){
            timer.Stop();if(page!=2)return;
            try{
                var comparison=Calculate();
                loading=true;
                slider.Value=Math.Min(slider.Maximum,(double)Read(extra,"extra")/100);
                DrawResults(comparison);
            }catch{output.Children.Clear();throw;}
            finally{loading=false;output.IsEnabled=true;output.Opacity=1;}
        }
        static Border Metric(string title,string value,string note,string tone,string id){
            var box=new StackPanel();box.Children.Add(CaptionText(title));
            var figure=CaptionText(value,tone,23,true);figure.Name=id;box.Children.Add(figure);
            box.Children.Add(CaptionText(note,"Muted",12));
            return new Border{Child=box,BorderBrush=Appearance.Get("SoftEdge"),BorderThickness=new Thickness(id=="CardSaved"?0:1,0,0,0),Padding=new Thickness(14,0,8,0)};
        }
        void DrawResults(Map comparison){
            output.Children.Clear();result=comparison;
            var a=Core.Dict(result["regular"]);var b=Core.Dict(result["accelerated"]);
            var rows=Core.Arr(b["rows"]);long periods=Core.Num(result["payments_saved"]);
            string time=result["payments_saved"]==null?"Comparison unavailable":periods==0?"Same payoff date":periods+(periods==1?" payment earlier":" payments earlier");
            output.Children.Add(PayoffPanel(Pair(
                Metric("Interest saved",Amount(result["interest_saved"]),time,"ResultGain","CardSaved"),
                Metric("Trial payoff",DateLabel(b["payoff"]),"Usual   "+DateLabel(a["payoff"]),"Ink","CardEnd"),
                Metric("Trial interest",Amount(b["total_interest"]),"Usual   "+Amount(a["total_interest"]),"Ink","CardInterest"),
                Metric("Trial total paid",Amount(b["total_paid"]),"Usual   "+Amount(a["total_paid"]),"Ink","CardTotal"))));
            if(a["payoff"]==null||b["payoff"]==null)output.Children.Add(CaptionText(
                "The "+(b["payoff"]==null?"trial and usual plans do":"usual plan does")+" not clear the balance within 50 years. Try a larger payment. No lifetime savings shown.","Warning",13,true));
            else {
                var graph=new StackPanel();
                var head=new DockPanel();
                var switcher=new ComboBox{Name="CardGraphView",ItemsSource=new[]{"Balance remaining","Cumulative interest"},SelectedIndex=costs?1:0,MinWidth=174,MinHeight=26};
                AutomationProperties.SetName(switcher,"Graph metric");
                DockAt(head,switcher,Dock.Right);
                var key=new WrapPanel();key.Children.Add(CaptionText("– –  Usual payment     ","SliceOrange",13,true));
                key.Children.Add(CaptionText("━━  With extra     ","Accent",13,true));
                key.Children.Add(CaptionText("Hover for amounts","Muted",12));head.Children.Add(key);graph.Children.Add(head);
                var plot=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
                Action draw=()=>plot.Content=new CardGraph(a,b,day,Read(balance,"balance"),costs,Money);
                switcher.SelectionChanged+=(s,e)=>{costs=switcher.SelectedIndex==1;draw();};
                draw();graph.Children.Add(plot);output.Children.Add(PayoffPanel(graph));
            }
            var hint=CaptionText(rows.Length==0?"The one-off payment clears the entire balance today.":
                "Trial on "+Core.DateText(first.Text)+"    "+Amount(Core.Dict(rows[0])["paid"])+"    ·    Interest    "+Amount(Core.Dict(rows[0])["interest"])+
                "    ·    Principal    "+Money(Core.Num(Core.Dict(rows[0])["paid"])-Core.Num(Core.Dict(rows[0])["interest"]))+
                "    ·    Balance left    "+Amount(Core.Dict(rows[0])["closing"]),"Ink",13,true);
            hint.Margin=new Thickness(6,3,6,6);output.Children.Add(hint);
            tables=new TabControl{Name="CardTables",Margin=new Thickness(4,0,4,0),Height=209,Background=Appearance.Get("Paper"),BorderBrush=Appearance.Get("SoftEdge")};
            tables.Items.Add(new TabItem{Header="Compare amounts",Content=Options()});
            tables.Items.Add(new TabItem{Header="Monthly schedule"});
            if(Existing)tables.Items.Add(new TabItem{Header="Interest history"});
            Action show=()=>{
                if(tables.SelectedIndex<0)return;
                tableIndex=tables.SelectedIndex;
                var tab=(TabItem)tables.SelectedItem;
                if(tab.Content==null)tab.Content=tableIndex==1?Schedule():History();
            };
            tables.SelectionChanged+=(s,e)=>{if(e.OriginalSource==tables)show();};
            tables.SelectedIndex=Math.Min(tableIndex,tables.Items.Count-1);show();
            output.Children.Add(tables);
        }
        UIElement Options(){
            var panel=new StackPanel();
            if(Read(upfront,"upfront")>0)panel.Children.Add(CaptionText("  Includes "+Money(Read(upfront,"upfront"))+" today.","Muted",12));
            Func<string[],string,bool,UIElement> cells=(labels,tone,bold)=>{
                var row=new UniformGrid{Columns=5};
                foreach(string text in labels){
                    var cell=CaptionText(text,tone,13,bold);cell.TextAlignment=TextAlignment.Right;cell.Margin=new Thickness(2,1,12,1);
                    row.Children.Add(cell);
                }
                return row;
            };
            panel.Children.Add(cells(new[]{"Extra / month","First payment","Paid off","Total interest","Interest saved"},"Muted",true));
            foreach(var option in Core.Arr(result["options"]).Select(Core.Dict)){
                var item=option;long value=Core.Num(item["extra"]);bool current=value==Read(extra,"extra");
                var values=new[]{Money(value),Amount(item["first"]),DateLabel(item["payoff"]),Amount(item["interest"]),Amount(item["saved"])};
                var button=Button("",()=>{extra.Text=Input(value);UpdateResults();});button.Name="TryExtra"+value;
                button.Content=cells(values,current?"HighlightInk":"Ink",current);
                button.Margin=new Thickness(0);button.MinHeight=22;button.Padding=new Thickness(0,1,0,1);button.BorderThickness=new Thickness(0);
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                button.Background=Appearance.Get(current?"Highlight":panel.Children.Count%2==0?"Chrome":"Paper");
                button.ToolTip="Try "+values[0]+" extra per month";
                AutomationProperties.SetName(button,"Try "+values[0]+" extra each month. First payment "+values[1]+". Payoff "+values[2]+". Interest "+values[3]+". Saved "+values[4]);
                panel.Children.Add(button);
            }
            return new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        }
        static DataGrid Table(string name,params string[] columns){
            var grid=new DataGrid{Name=name,AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,IsReadOnly=true,
                CanUserSortColumns=false,HeadersVisibility=DataGridHeadersVisibility.Column,GridLinesVisibility=DataGridGridLinesVisibility.None,
                AlternatingRowBackground=Appearance.Get("Chrome"),EnableRowVirtualization=true,RowHeight=24};
            for(int i=0;i<columns.Length;i++){
                var style=new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty,i==0?TextAlignment.Left:TextAlignment.Right));
                style.Setters.Add(new Setter(TextBlock.PaddingProperty,new Thickness(6,3,8,0)));
                grid.Columns.Add(new DataGridTextColumn{Header=columns[i],Binding=new Binding("["+i+"]"),MinWidth=100,
                    HeaderStyle=i==0?(Style)Application.Current.FindResource(typeof(DataGridColumnHeader)):DesktopType.Role("MWNumberHeader"),
                    ElementStyle=style,Width=new DataGridLength(1,DataGridLengthUnitType.Star)});
            }
            grid.SizeChanged+=(s,e)=>{
                double width=Math.Max(104,Math.Floor((grid.ActualWidth-22)/columns.Length));
                foreach(var col in grid.Columns)col.Width=new DataGridLength(width);
            };
            return grid;
        }
        UIElement Schedule(){
            var panel=new DockPanel();
            var choose=new ComboBox{Name="CardSchedulePlan",ItemsSource=new[]{"Trial plan","Usual plan"},SelectedIndex=regularSchedule?1:0,Width=144,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(4,2,0,3)};
            AutomationProperties.SetName(choose,"Payment schedule");DockAt(panel,choose,Dock.Top);
            var grid=Table("CardSchedule","Payment date","Opening","Payment","Interest","Principal","Balance");
            Action show=()=>{
                regularSchedule=choose.SelectedIndex==1;
                Map plan=Core.Dict(result[regularSchedule?"regular":"accelerated"]);
                var lines=new List<string[]>();long now=Core.Num(plan["upfront"]);
                if(now>0)lines.Add(new[]{Core.DateText(day),Money(Read(balance,"balance")),Money(now),Money(0),Money(now),Money(Read(balance,"balance")-now)});
                foreach(var r in Core.Arr(plan["rows"]).Select(Core.Dict))
                    lines.Add(new[]{Core.DateText((string)r["date"]),Amount(r["opening"]),Amount(r["paid"]),Amount(r["interest"]),
                        Money(Core.Num(r["paid"])-Core.Num(r["interest"])),Amount(r["closing"])});
                grid.ItemsSource=lines;
            };
            choose.SelectionChanged+=(s,e)=>show();show();panel.Children.Add(grid);return panel;
        }
        UIElement History(){
            var panel=new DockPanel();
            DockAt(panel,CaptionText("  Identified debits   "+Money(history.Sum(r=>-Core.Num(r["cents"])))+"    ·    This year","Muted",12),Dock.Top);
            var grid=Table("CardCharges","Posted","Description","Category","Interest charged");
            grid.ItemsSource=history.Select(r=>new[]{Core.DateText((string)r["date"]),(string)r["payee"],(string)r["category"],Money(-Core.Num(r["cents"]))}).ToList();
            panel.Children.Add(grid);return panel;
        }
    }
 }
}
