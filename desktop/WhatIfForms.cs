using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    sealed partial class Workbench {
        StackPanel StartForm(string title){
            Editor=new Window{Title=title,Width=535,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
                Background=Appearance.Get("Chrome"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
            if(IsVisible)Editor.Owner=this;
            var panel=new StackPanel();Editor.Content=new Border{Background=Editor.Background,Padding=new Thickness(14,10,14,12),Child=panel};
            return panel;
        }
        static TextBlock Paragraph(StackPanel panel,string text,bool strong=false){
            var p=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3,4,3,5),
                FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,FontSize=strong?DesktopType.Pane:DesktopType.Body};
            panel.Children.Add(p);return p;
        }
        void ShowForm(StackPanel panel,Control focus,params Button[] actions){
            var form=Editor;
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,7,0,0)};
            foreach(var action in actions)buttons.Children.Add(action);
            var cancel=host.Btn(actions.Length==0?"Close":"Cancel",form.Close);
            cancel.IsCancel=true;buttons.Children.Add(cancel);panel.Children.Add(buttons);
            FocusManager.SetFocusedElement(form,focus??cancel);
            if(!App.Smoke)form.ShowDialog();
        }
        void Saved(long b,bool creating=false){
            var selected=host.CurrentVariant==null?0:host.CurrentVariant.Id;
            Editor.Close();
            Choices(Id(left),b,creating);
            host.LoadVariants(selected);host.RefreshForecast();host.RefreshBudget();
            FocusManager.SetFocusedElement(this,plot);
            if(IsVisible)plot.Focus();
        }
        void NewScenario(){
            var panel=StartForm("New cash-flow scenario");
            Paragraph(panel,"New scenario for "+overview.ToolTip,true);
            Paragraph(panel,"Start with the baseline schedule. The new scenario will appear as B. Existing scenarios and account entries stay unchanged.");
            var name=new TextBox{Name="VariantName",MaxLength=80,Margin=new Thickness(3)};
            panel.Children.Add(ForSelector("Scenario _name",name));panel.Children.Add(name);
            var feedback=Paragraph(panel,"");feedback.Foreground=Appearance.Get("Danger");
            var save=host.Btn("_Create",()=>{
                long id;
                try{id=Core.Num(AccountAction(account,"create_scenario","name",name.Text,"approve",true)["scenario_id"]);}
                catch(Exception e){feedback.Text=e.Message;return;}
                Saved(id,true);
            });
            save.IsDefault=true;ShowForm(panel,name,save);
        }
        void Inspect(){
            var row=events.SelectedItem as TimingRow;
            if(row==null||data==null)return;
            var panel=StartForm("Forecast movement");
            Paragraph(panel,row.Item+"     "+Core.Money(row.Source["cents"])+" "+Core.Unit,true);
            var source=(string)row.Source["source"];
            bool bill=source=="recurring"||source=="once";
            Paragraph(panel,(bill?(source=="once"?"One-time":"Recurring")+" schedule #"+row.Source["source_id"]+"   ·   Due "+row.Original:
                "Scenario adjustment #"+row.Source["source_id"])+"   ·   "+row.Source["category"]);
            Paragraph(panel,"A   "+left.Text+"     "+(row.A??"Outside this forecast")+"\nB   "+right.Text+"     "+(row.B??"Outside this forecast"));
            if(row.Choice==null){
                Paragraph(panel,bill?"Select a named scenario in B that contains this occurrence to move it.":"This is a separate scenario adjustment. Edit it in Manage saved scenarios.");
                ShowForm(panel,null);return;
            }
            var edit=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(2,9,2,5)};
            var target=new DateInput{Name="MoveDate",Text=row.B,Width=120};
            edit.Children.Add(ForSelector("Move in B to _date",target));edit.Children.Add(target);
            panel.Children.Add(edit);
            Paragraph(panel,"Only this occurrence in "+right.Text+" will move. The actual bill, other dates and the register stay unchanged."+
                (row.B!=row.Original?" Enter "+row.Original+" to restore the scheduled date.":""));
            var message=Paragraph(panel,"Enter a date as "+Core.Formats.Hint+", then preview the effect.",true);
            Map reviewed=null;
            var save=host.Btn("_Save move",()=>{
                if(reviewed==null)return;
                long id;
                try{id=Core.Num(AccountAction(account,"save_scenario_move","reviewed",reviewed,"approve",true)["scenario_id"]);}
                catch(Exception e){
                    reviewed=null;message.Foreground=Appearance.Get("Danger");message.Text=e.Message;
                    Controls<Button>(Editor).Single(x=>x.Name=="SaveMove").IsEnabled=false;return;
                }
                Saved(id);
            });
            save.Name="SaveMove";save.IsEnabled=false;
            Action invalidate=()=>{reviewed=null;save.IsEnabled=false;message.Text="Preview this date before saving.";message.Foreground=Appearance.Get("Muted");};
            target.TextChanged+=(s,e)=>invalidate();
            var preview=host.Btn("_Preview",()=>{
                invalidate();
                try{
                    var result=Read(new Map{{"item",row.Choice},{"to",target.Text}});
                    var after=Core.Dict(result["right"]);
                    message.Text=Summary("B",Core.Dict(data["right"]))+"\n"+Summary("New B",after);
                    message.Foreground=Appearance.Get(Core.Num(after["low_cents"])<0?"Danger":"Ink");
                    reviewed=result;save.IsEnabled=true;
                }catch(Exception e){message.Text=e.Message;message.Foreground=Appearance.Get("Danger");}
            });
            preview.IsDefault=true;
            target.SelectAll();
            ShowForm(panel,target,preview,save);
        }
    }
 }
}
