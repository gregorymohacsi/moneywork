using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    Window asbWindow,bankPreview;
    Func<string,string> fictionalAsb;
    static string RefreshProblem(Exception error){
        if(error is AkahuReader.MissingLocalKey)return "Check both Akahu tokens in Windows Credential Manager. See Set up Akahu above.";
        var remote=error as AkahuReader.RemoteFailure;
        if(error is AkahuReader.AccountUnavailable)return "Check the ASB account ID, connection status and NZD currency.";
        if(remote!=null){
            if(remote.Status==401||remote.Status==403)return "Akahu denied access. Check local setup and account consent.";
            if(remote.Status==429)return "Akahu’s request limit was reached. Try later.";
            if(remote.Status==404)return "Akahu could not find that account.";
            return "Akahu is unavailable. Retry the entire period when connected.";
        }
        return "Account or page data was incomplete, inconsistent or outside the supported limits. Retry a shorter period or use OFX.";
    }
    static string AsbEvidence(Dictionary<string,object> data){
        return "Bank balance  "+Core.Money(data["balance_cents"])+"  at "+AkahuReader.Local((string)data["balance_at"])+
            "     ·     Transactions checked by Akahu  "+AkahuReader.Local((string)data["transactions_at"])+
            "\nRequested  "+data["from"]+" – "+data["through"]+" NZ     ·     Retrieved  "+AkahuReader.Local((string)data["checked_at"]);
    }
    void RefreshAsb(){
        if(demo||!Core.IsNZ)throw new InvalidOperationException("Select a local NZD file for ASB.");
        RequireAccount();
        long account=Selected.Id;
        var status=Core.Dict(AccountAction(account,"asb_status")["status"]);
        if(!(bool)status["eligible"])throw new Exception("Select the linked ASB account, or an existing NZD everyday or savings account for setup. This pilot supports one account per file.");
        var previous=status["mapping"]==null?null:Core.Dict(status["mapping"]);
        var w=new Window{Title="Refresh ASB",Width=588,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Appearance.Get("Chrome"),Foreground=Appearance.Get("Ink")};
        DesktopType.WindowText(w);if(IsLoaded)w.Owner=this;
        if(App.Smoke){asbWindow=w;bankPreview=null;}
        var body=new StackPanel();w.MaxHeight=SystemParameters.WorkArea.Height;
        w.Content=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=new Border{Background=w.Background,Padding=new Thickness(17),Child=body}};
        body.Children.Add(DesktopType.Text("MWTitle","Refresh ASB"));
        var destination=Label("Moneywork account    "+Selected.Name+"    ·    NZD",DesktopType.Pane);
        destination.TextWrapping=TextWrapping.Wrap;body.Children.Add(destination);
        var help=Label("Preview connects to Akahu to read settled transactions for up to 31 NZ days. Review entries before importing. No payments or background sync.");
        help.TextWrapping=TextWrapping.Wrap;body.Children.Add(help);
        var setup=Label("Link your ASB account to an Akahu personal app. In Windows Credential Manager → Windows Credentials, add two generic credentials. Use Moneywork as the username and each token as the password.\n\nMoneywork.Akahu.App    —    App ID Token\nMoneywork.Akahu.User    —    User Access Token\n\nEnter only the linked account ID below. Check the destination file and account before previewing.");
        setup.TextWrapping=TextWrapping.Wrap;setup.Margin=new Thickness(8,4,8,8);
        body.Children.Add(new Expander{Header="Set up Akahu on this PC",Content=setup,Margin=new Thickness(4,5,4,0)});
        var remote=new TextBox{Name="AkahuAccount",Text=previous==null?"":(string)previous["account"],
            IsReadOnly=previous!=null,Padding=new Thickness(4),Margin=new Thickness(4)};
        body.Children.Add(new Label{Content="Akahu _account ID (acc_…)",Target=remote});body.Children.Add(remote);
        var confirm=new CheckBox{Name="ConfirmAsb",Content="I confirm this ASB account belongs with the selected Moneywork account.",Margin=new Thickness(5,6,0,8)};
        if(previous==null)body.Children.Add(confirm);
        else{
            var last=Label("Last approved ASB import\n"+AsbEvidence(previous).Replace("     ·     Transactions", "\nTransactions"));
            last.Foreground=Appearance.Get("Muted");last.TextWrapping=TextWrapping.Wrap;body.Children.Add(last);
        }
        var dates=new StackPanel{Orientation=Orientation.Horizontal};
        DateTime today=AkahuReader.Today;
        Func<string,string,DateTime,TextBox> field=(name,label,value)=>{
            var box=new DateInput{Name=name,Width=128,Text=value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),Padding=new Thickness(4),Margin=new Thickness(4)};
            dates.Children.Add(new Label{Content=label,Target=box,VerticalAlignment=VerticalAlignment.Center});dates.Children.Add(box);return box;
        };
        var start=field("AsbStart","_From",today.AddDays(-13));var end=field("AsbEnd","_Through",today);
        body.Children.Add(dates);
        var problem=Label("");problem.Name="RefreshStatus";problem.TextWrapping=TextWrapping.Wrap;
        problem.Foreground=Appearance.Get("Muted");body.Children.Add(problem);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        body.Children.Add(buttons);
        var stop=new CancellationTokenSource();
        w.Closed+=(s,e)=>{stop.Cancel();asbWindow=null;};
        Action clear=()=>problem.Text="";
        confirm.Checked+=(s,e)=>clear();
        foreach(var box in new[]{remote,start,end})box.TextChanged+=(s,e)=>clear();
        var cancel=Btn("Cancel",w.Close);cancel.IsCancel=true;
        var fetch=new Button{Content="_Preview settled entries",IsDefault=false,Margin=new Thickness(2),Padding=new Thickness(7,3,7,3)};
        buttons.Children.Add(fetch);buttons.Children.Add(cancel);
        Action<string> message=text=>{problem.Foreground=Appearance.Get("Danger");problem.Text=text;};
        Action<bool> enable=on=>{fetch.IsEnabled=remote.IsEnabled=start.IsEnabled=end.IsEnabled=confirm.IsEnabled=on;};
        fetch.Click+=(s,e)=>{
            string code=remote.Text.Trim();DateTime first,last;
            if(!AkahuReader.ValidAccount(code)||(previous==null&&confirm.IsChecked!=true)){
                message("Enter the Akahu account ID and confirm the destination. Never enter a token here.");return;
            }
            if(!Core.TryDate(start.Text,out first)||
                !Core.TryDate(end.Text,out last)||
                first>last||last>today||(last-first).Days>=31){
                message("Choose 1–31 dates through today in "+Core.Formats.Hint+" form.");return;
            }
            enable(false);problem.Foreground=Appearance.Get("Muted");problem.Text="Reading the selected account. Waiting for all pages…";
            Func<Dictionary<string,object>> read=()=>{
                var reader=App.Smoke?new AkahuReader(fictionalAsb):AkahuReader.LocalConnection(stop.Token);
                return reader.Fetch(code,first,last);
            };
            Action<Dictionary<string,object>,Exception> done=(statement,error)=>{
                if(stop.IsCancellationRequested)return;enable(true);
                if(error!=null){message("Refresh failed. No data updated. "+RefreshProblem(error));return;}
                Window preview;
                try{
                    if(Selected==null||Selected.Id!=account)throw new InvalidOperationException();
                    preview=BankImportWindow(account,statement);
                }catch(Exception){message("Preview unavailable. Nothing imported. Check the account, dates and IDs, or use a smaller OFX export.");return;}
                w.Close();if(App.Smoke)bankPreview=preview;else preview.ShowDialog();
            };
            if(App.Smoke){
                Dictionary<string,object> answer;
                try{answer=read();}catch(Exception ex){done(null,ex);return;}done(answer,null);
            }else{
                var worker=new BackgroundWorker();
                worker.DoWork+=(sender,args)=>args.Result=read();
                worker.RunWorkerCompleted+=(sender,args)=>done(args.Error==null?Core.Dict(args.Result):null,args.Error);
                worker.RunWorkerAsync();
            }
        };
        FocusManager.SetFocusedElement(w,previous==null?remote:start);
        if(!App.Smoke)w.ShowDialog();
    }
 }
}
