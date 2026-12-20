using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    // Layout order stays global. A register or schedule ID is meaningful only
    // inside this file. No account names, amounts or file paths go into JSON.
    public sealed class MixChoice {
        public long Account{get;set;}
        public string Period{get;set;}
        public long Schedule{get;set;}
        public string Identity{get;set;}
    }
    static readonly string[] mixPeriods={"month_to_date","pay_cycle","year_to_date"};
    static readonly string[] mixTitles={"Month to date","This pay cycle","Year to date"};
    static string MixHash(string text){
        using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","");
    }
    static string MixFile(string key){
        return PreferenceFile("overview-"+key+"-v1-"+MixHash(Path.GetFullPath(Core.Db).ToUpperInvariant()).Substring(0,24));
    }
    static MixChoice ReadMixChoice(string key){
        var path=MixFile(key);
        if(!File.Exists(path))return new MixChoice{Period=key=="mix2"?"year_to_date":"month_to_date"};
        var choice=new JavaScriptSerializer().Deserialize<MixChoice>(File.ReadAllText(path));
        if(choice==null||choice.Account<0||!mixPeriods.Contains(choice.Period)||String.IsNullOrEmpty(choice.Identity))
            throw new InvalidDataException("Choose the period and account again.");
        return choice;
    }
    static string MixIdentity(long id,string name,Dictionary<string,object> source){
        var key=id.ToString(CultureInfo.InvariantCulture)+"|"+name;
        // A deleted schedule ID can be reused. Do not silently select a replacement.
        if(source!=null)key+="|"+source["id"]+"|"+source["account_id"]+"|"+source["name"]+"|"+source["start"]+"|"+source["frequency"];
        return MixHash(key);
    }
    static Dictionary<string,object> MixRead(MixChoice choice,string cutoff){
        var data=Core.Dict(AccountAction(choice.Account,"income_spending","period",choice.Period,"as_of",cutoff,
            "schedule_id",choice.Schedule==0?null:(object)choice.Schedule)["mix"]);
        string identity=MixIdentity(choice.Account,(string)data["account_name"],data["schedule"]==null?null:Core.Dict(data["schedule"]));
        if(choice.Identity!=null&&identity!=choice.Identity)throw new InvalidOperationException("This account or pay schedule changed. Review the widget settings.");
        choice.Identity=identity;
        return data;
    }
    Window mixSettings;
    void ConfigureMix(string key,string cutoff){
        MixChoice current;
        try{current=ReadMixChoice(key);}catch(Exception){current=new MixChoice{Account=-1,Period="month_to_date"};}
        var w=new Window{Title="Configure Widget",Width=470,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink")};
        DesktopType.WindowText(w);if(IsLoaded)w.Owner=this;
        var body=new StackPanel();
        w.Content=new Border{Background=w.Background,Padding=new Thickness(16),Child=body};
        body.Children.Add(DesktopType.Text("MWTitle",CardTitle(key)));
        Func<string,string,ComboBox> field=(title,name)=>{
            var box=new ComboBox{Name=name,Margin=new Thickness(3,0,3,4),MinHeight=27,VerticalContentAlignment=VerticalAlignment.Center};
            body.Children.Add(new Label{Content=title,Target=box});body.Children.Add(box);return box;
        };
        var scope=field("_Account","MixAccount");
        scope.Items.Add(new ComboBoxItem{Content="All accounts",Tag=0L});
        foreach(var a in accounts)scope.Items.Add(new ComboBoxItem{Content=a.Name,Tag=a.Id});
        scope.SelectedItem=scope.Items.Cast<ComboBoxItem>().FirstOrDefault(i=>(long)i.Tag==current.Account);
        var period=field("_Period","MixPeriod");period.ItemsSource=mixTitles;period.SelectedIndex=Array.IndexOf(mixPeriods,current.Period);
        var source=field("Recurring _income for cycle dates","MixSchedule");
        var sourceLabel=(Label)body.Children[body.Children.Count-2];
        var info=Label("");info.TextWrapping=TextWrapping.Wrap;info.Margin=new Thickness(4,7,4,7);body.Children.Add(info);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};body.Children.Add(actions);
        Func<long> account=()=>scope.SelectedItem==null?-1:(long)((ComboBoxItem)scope.SelectedItem).Tag;
        Func<MixChoice> choice=()=>new MixChoice{Period=mixPeriods[period.SelectedIndex],Account=account(),
            Schedule=period.SelectedIndex==1&&source.SelectedItem!=null?(long)((ComboBoxItem)source.SelectedItem).Tag:0};
        var save=Btn("_Save",()=>{
            var picked=choice();MixRead(picked,cutoff);
            WritePreference(MixFile(key),picked);
            mixSelections.Remove(key);mixReturn=key;w.Close();BuildHome();
        });
        save.IsDefault=true;actions.Children.Add(save);
        var cancel=Btn("Cancel",w.Close);cancel.IsCancel=true;actions.Children.Add(cancel);
        bool binding=false;
        Action validate=()=>{
            if(binding)return;
            save.IsEnabled=false;
            info.Foreground=Appearance.Get("Warning");
            if(account()<0){info.Text="Choose which accounts to include.";return;}
            if(period.SelectedIndex==1&&source.SelectedItem==null){
                info.Text=source.Items.Count==0?"Set up recurring income in Bills or choose a different period.":"Choose the recurring income that starts your pay cycle.";
                return;
            }
            try{
                var summary=MixRead(choice(),cutoff);
                info.Foreground=Appearance.Get("Muted");
                info.Text="Posted entries    "+summary["from"]+"   –   "+cutoff+
                    (summary["next_payday"]==null?"":"\nNext scheduled payday    "+summary["next_payday"]+"   ·   Dates only");
                save.IsEnabled=true;
            }catch(Exception ex){info.Text=ex.Message;}
        };
        Action refresh=()=>{
            binding=true;
            try{
                bool cycle=period.SelectedIndex==1;
                sourceLabel.Visibility=source.Visibility=cycle?Visibility.Visible:Visibility.Collapsed;
                source.Items.Clear();
                if(cycle&&account()>=0){
                    foreach(var value in Core.Arr(AccountAction(account(),"income_schedules")["schedules"]).Select(Core.Dict)){
                        long id=Core.Num(value["id"]);
                        var owner=accounts.Single(a=>a.Id==Core.Num(value["account_id"]));
                        var item=new ComboBoxItem{Content=value["name"]+"   ·   "+owner.Name+"   ·   "+value["start"]+"   #"+id,Tag=id};
                        source.Items.Add(item);
                        if(id==current.Schedule&&account()==current.Account&&current.Identity==MixIdentity(current.Account,account()==0?null:owner.Name,value))
                            source.SelectedItem=item;
                    }
                }
            }catch(Exception ex){info.Text=ex.Message;save.IsEnabled=false;return;}
            finally{binding=false;}
            validate();
        };
        scope.SelectionChanged+=(s,e)=>refresh();period.SelectionChanged+=(s,e)=>refresh();
        source.SelectionChanged+=(s,e)=>validate();refresh();
        FocusManager.SetFocusedElement(w,scope);mixSettings=w;
        w.Closed+=(s,e)=>{mixSettings=null;if(mixReturn==null)FocusMix(key);};
        if(!App.Smoke)w.ShowDialog();
    }
 }
}
