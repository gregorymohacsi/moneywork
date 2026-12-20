using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    ProgrammeGuide lastGuide;
    void InstallProgrammeHelp(Menu menu,Window owner,Func<GuideTopic> current){
        var help=Group(menu,"_Help");
        if(owner==this)AddMenu(help,"Credit card _payoff help",()=>CardHelp(owner));
        AddMenu(help,"Cash Flow _Programme help",()=>ShowGuide(owner,current()),"F1");
        if(owner!=this)AddMenu(help,"_Plan your first project",()=>ShowGuide(owner,GuideTopic.Start));
        AddMenu(help,"_Staged payments",()=>ShowGuide(owner,GuideTopic.Payments));
        AddMenu(help,"_Dependencies and lag",()=>ShowGuide(owner,GuideTopic.Links));
        AddMenu(help,"_Compare two plans",()=>ShowGuide(owner,GuideTopic.Compare));
        help.Items.Add(new Separator());
        AddMenu(help,"_Mouse and keyboard shortcuts",()=>ShowGuide(owner,GuideTopic.Keys));
        BindGuide(owner,current);
    }
    void BindGuide(Window owner,Func<GuideTopic> current){
        owner.PreviewKeyDown+=(s,e)=>{
            if(e.Key!=Key.F1||Keyboard.Modifiers!=ModifierKeys.None)return;
            e.Handled=true;
            if(!e.IsRepeat)ShowGuide(owner,current());
        };
    }
    // Each modal editor can open its own modeless help window. It stays usable
    // while the owner is active, and closes with the editor that requested it.
    void ShowGuide(Window owner,GuideTopic topic){
        var window=owner.OwnedWindows.OfType<ProgrammeGuide>().FirstOrDefault();
        if(window==null){
            window=new ProgrammeGuide();
            if(owner.IsLoaded)window.Owner=owner;
            lastGuide=window;
            window.Closed+=(s,e)=>{if(lastGuide==s)lastGuide=null;};
        }
        window.Go(topic);
        if(App.Smoke)return;
        if(!window.IsVisible)window.Show();
        if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
        window.Activate();
    }

    sealed partial class ProgrammeGuide:Window {
        readonly TextBox query=new TextBox{Name="FindTopic",MinHeight=26,VerticalContentAlignment=VerticalAlignment.Center};
        readonly ListBox contents=new ListBox{Name="HelpContents",BorderThickness=new Thickness(0),
            Background=Appearance.Get("Paper"),Foreground=Appearance.Get("Ink"),Padding=new Thickness(3)};
        readonly TextBlock heading=DesktopType.Text("MWTitle"),count=DesktopType.Text("MWHelper");
        readonly StackPanel text=new StackPanel{Margin=new Thickness(19,14,22,16)};
        readonly ScrollViewer reader=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=true,Background=Appearance.Get("Paper")};
        readonly Button back,forward,clear;
        readonly List<GuideTopic> history=new List<GuideTopic>();
        int position=-1;
        bool selecting;
        internal GuideTopic Topic{get{return history[position];}}
        static Button Command(string caption,Action run){
            var b=new Button{Content=caption,Padding=new Thickness(9,3,9,3),MinHeight=26,Margin=new Thickness(2)};
            b.Click+=(s,e)=>run();return b;
        }
        public ProgrammeGuide(){
            Title="Cash Flow Programme help — Moneywork";DesktopType.WindowText(this);
            Width=Math.Min(868,SystemParameters.WorkArea.Width);Height=Math.Min(663,SystemParameters.WorkArea.Height);
            MinWidth=605;MinHeight=370;WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Background=Appearance.Get("Chrome");Foreground=Appearance.Get("Ink");
            var root=new DockPanel{Background=Background,Margin=new Thickness(7)};Content=root;
            var band=new DockPanel{Background=Appearance.Get("LedgerBand"),MinHeight=34};
            var caption=DesktopType.Text("MWPaneTitle","Cash Flow Programme help");
            caption.Margin=new Thickness(10,6,8,6);caption.Foreground=Appearance.Get("LedgerBandInk");
            band.Children.Add(caption);DockAt(root,band,Dock.Top);
            var tools=DesktopChrome.Bar();
            back=DesktopChrome.Tool(Command("_Back",()=>Travel(-1)),DesktopChrome.Back,"Previous page (Alt+Left)");
            forward=DesktopChrome.Tool(Command("_Forward",()=>Travel(1)),DesktopChrome.Forward,"Next page (Alt+Right)");
            DockAt(tools,back,Dock.Left);DockAt(tools,forward,Dock.Left);DockAt(tools,DesktopChrome.Divider(),Dock.Left);
            DockAt(tools,ForSelector("_Search help",query),Dock.Left);
            clear=Command("_Clear",()=>{query.Clear();query.Focus();});
            DockAt(tools,clear,Dock.Right);query.Margin=new Thickness(0,3,3,3);
            AutomationProperties.SetName(query,"Search all help topics");query.ToolTip="Find words anywhere in a topic (Ctrl+F)";
            tools.Children.Add(query);DockAt(root,tools,Dock.Top);
            var foot=new DockPanel{Margin=new Thickness(2,5,1,0)};
            var close=Command("Close",Close);close.MinWidth=80;DockAt(foot,close,Dock.Right);
            count.VerticalAlignment=VerticalAlignment.Center;count.Margin=new Thickness(4,0,3,0);
            count.Foreground=Appearance.Get("Muted");count.TextTrimming=TextTrimming.CharacterEllipsis;
            foot.Children.Add(count);DockAt(root,foot,Dock.Bottom);
            var body=new DockPanel{Background=Appearance.Get("Paper")};
            contents.MinWidth=203;contents.MaxWidth=285;
            AutomationProperties.SetName(contents,"Cash Flow Programme topics");
            ScrollViewer.SetHorizontalScrollBarVisibility(contents,ScrollBarVisibility.Disabled);
            var sidebar=new DockPanel{Width=Math.Max(222,Math.Min(285,DesktopType.Body*17.5))};
            var section=DesktopChrome.Section("Contents");section.Margin=new Thickness(10,9,6,7);
            DockAt(sidebar,section,Dock.Top);sidebar.Children.Add(contents);
            DockAt(body,new Border{Child=sidebar,BorderBrush=Appearance.Get("Line"),BorderThickness=new Thickness(0,0,1,0)},Dock.Left);
            reader.Content=text;body.Children.Add(reader);root.Children.Add(body);
            heading.TextWrapping=TextWrapping.Wrap;
            query.TextChanged+=(s,e)=>{if(!selecting)Filter(null,true);};
            query.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Enter||e.Key==Key.Down){
                    if(contents.SelectedIndex>=0){contents.Focus();if(e.Key==Key.Enter)reader.Focus();}
                    e.Handled=true;
                }
            };
            contents.SelectionChanged+=(s,e)=>{
                var page=contents.SelectedItem as Page;
                if(!selecting&&page!=null)Read(page,true);
            };
            PreviewKeyDown+=(s,e)=>{
                var key=e.Key==Key.System?e.SystemKey:e.Key;
                if(key==Key.Escape){if(query.Text.Length>0)query.Clear();else Close();}
                else if(Keyboard.Modifiers==ModifierKeys.Control&&key==Key.F){query.Focus();query.SelectAll();}
                else if(Keyboard.Modifiers==ModifierKeys.Alt&&(key==Key.Left||key==Key.Right))Travel(key==Key.Left?-1:1);
                else return;
                e.Handled=true;
            };
            FocusManager.SetFocusedElement(this,query);
        }
        internal void Go(GuideTopic topic){Filter(topic,true);}
        void Travel(int step){
            if(contents.SelectedItem==null&&position>=0){Filter(Topic,false);return;}
            if(position+step<0||position+step>=history.Count)return;
            position+=step;Filter(Topic,false);
        }
        void Filter(GuideTopic? topic,bool remember){
            selecting=true;
            try{
                if(topic.HasValue)query.Clear();
                var words=query.Text.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
                var found=pages.Where(p=>words.All(w=>p.Index.IndexOf(w,StringComparison.OrdinalIgnoreCase)>=0)).ToList();
                clear.IsEnabled=query.Text.Length!=0;
                contents.ItemsSource=found;
                var requested=topic??(position<0?GuideTopic.Start:Topic);
                var page=found.FirstOrDefault(p=>p.Id==requested)??found.FirstOrDefault();
                contents.SelectedItem=page;
                count.Text=found.Count+(found.Count==1?" topic":" topics")+"     •     Ctrl+F to search     •     Esc to clear search or close";
                if(page==null){
                    text.Children.Clear();heading.Text="No matching topics";text.Children.Add(heading);
                    Paragraph("Try a shorter phrase such as reserve, payment, salary or right-click. Choose Clear to see every topic.");
                    back.IsEnabled=position>=0;forward.IsEnabled=false;
                }else{
                    contents.ScrollIntoView(page);Read(page,remember);
                }
            }finally{selecting=false;}
        }
        void Paragraph(string body){
            text.Children.Add(new TextBlock{Text=body,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,3),
                LineHeight=Math.Ceiling(DesktopType.Body*1.48)});
        }
        void Read(Page page,bool remember){
            if(remember&&(position<0||Topic!=page.Id)){
                history.RemoveRange(position+1,history.Count-position-1);
                history.Add(page.Id);position++;
            }
            back.IsEnabled=position>0;forward.IsEnabled=position<history.Count-1;
            text.Children.Clear();heading.Text=page.Title;text.Children.Add(heading);
            Paragraph(page.Lead);
            for(int i=0;i<page.Body.Length;i+=2){
                var label=DesktopChrome.Section(page.Body[i]);label.Margin=new Thickness(0,11,0,0);
                label.TextWrapping=TextWrapping.Wrap;label.Foreground=Appearance.Get("Accent");
                text.Children.Add(label);Paragraph(page.Body[i+1]);
            }
            var related=new WrapPanel{Margin=new Thickness(0,15,0,3)};
            foreach(var next in page.Related){
                var link=pages.Single(p=>p.Id==next);
                var button=DesktopChrome.Tool(Command(link.Label,()=>Go(link.Id)),DesktopChrome.Forward,"Open "+link.Title);
                related.Children.Add(button);
            }
            text.Children.Add(related);
            reader.ScrollToTop();
        }
    }
 }
}
