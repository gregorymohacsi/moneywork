using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    sealed class HoldingLine {
        public long Id;
        public Map Row;
        public string Name{get;set;}
        public string Kind{get;set;}
        public string Security{get;set;}
        public string Source{get;set;}
        public decimal? Value{get;set;}
        public decimal? Secured{get;set;}
        public decimal? Equity{get;set;}
        public static HoldingLine Read(Map r){
            var proof=Core.Dict(r["worth_evidence"]);
            var line=new HoldingLine{Row=r,Id=Core.Num(r["id"]),Name=(string)r["name"],Kind=(string)r["kind"],
                Value=ReportMoney(r["worth_cents"]),Source=SourceLabel(proof)};
            if(Equals(proof["source"],"opening") && r.ContainsKey("origin") && r["origin"]!=null)
                line.Source=proof["as_of"]+(Equals(proof["status"],"stale")?" · stale":" · opening")+" · "+r["origin"];
            if(line.Value.HasValue&&Equals(proof["source"],"valuation"))
                line.Source=proof["as_of"]+(Equals(proof["status"],"dated")?"":" · "+proof["status"]);
            if(proof.ContainsKey("mismatch") && Equals(proof["mismatch"],true))line.Source+=" · mismatch";
            if(line.Kind=="Property"){
                line.Secured=ReportMoney(r["secured"]);line.Equity=ReportMoney(r["equity"]);
                if(Core.Arr(r["debt_warnings"]).Length>0)line.Source+=" · check loans";
            }else{
                var link=r["security"] as Map;
                line.Security=link==null||link["asset"]==null?"—":link["name"]+" · "+link["day"];
            }
            return line;
        }
    }
    sealed class PropertyFact {
        public string Day{get;set;} public string Source{get;set;} public string Kind{get;set;}
        public string Price{get;set;} public string Use{get;set;} public string Detail{get;set;}
        public static PropertyFact Read(Map r){
            var fact=new PropertyFact{Day=(string)r["as_of"],Source=(string)r["source"]};
            if(r.ContainsKey("value_cents")){
                fact.Kind="Recorded value";fact.Use=(bool)r["superseded"]?"Superseded":"Accepted";fact.Price=Core.Money(r["value_cents"]);
            }else{
                fact.Kind=(string)r["kind"];fact.Use=(string)r["use"];
                if(r["low"]!=null)fact.Price=Core.Money(r["low"])+(Equals(r["low"],r["high"])?"":" – "+Core.Money(r["high"]));
                fact.Detail=String.Join("   ·   ",new[]{r.ContainsKey("observed")?"Seen "+r["observed"]:null,(string)r["provider"],(string)r["note"],(string)r["url"]}.Where(x=>!String.IsNullOrWhiteSpace(x)));
            }
            return fact;
        }
    }
    string assetDay,assetFile;
    long chosenAsset,chosenLoan;
    DataGrid assetGrid,liabilityGrid,propertyGrid;
    TextBlock indicatorLine,sourceDetail;
    Map currentBook;
    HoldingLine SelectedAsset(){
        var item=assetGrid.SelectedItem as HoldingLine;
        if(item==null)throw new Exception("Select a property first.");
        return item;
    }
    static string AssetMoney(object value){return value==null?"Unavailable":Core.Money(value);}
    void ShowAssets(){
        if(assetFile!=Core.Db){assetFile=Core.Db;assetDay=null;chosenAsset=chosenLoan=0;}
        string day=assetDay??asOf.Text;
        currentBook=Core.Dict(AccountAction(0,"asset_book","through",day)["book"]);assetDay=day;
        var page=new DockPanel{Background=Appearance.Get("Paper"),Margin=new Thickness(6)};
        var bar=new WrapPanel();DesktopChrome.Band(bar);DockAt(page,bar,Dock.Top);
        var titleText=DesktopType.Text("MWTitle","Assets & liabilities");titleText.Margin=new Thickness(4,0,14,0);titleText.VerticalAlignment=VerticalAlignment.Center;bar.Children.Add(titleText);
        var when=new DateInput("Balance date"){Name="EquityAsOf",Text=day,Width=138,Margin=new Thickness(6,2,2,2)};
        Action refresh=()=>{var old=assetDay;assetDay=InputDate(when);try{ShowAssets();}catch{assetDay=old;throw;}};
        bar.Children.Add(Label("As of"));bar.Children.Add(when);bar.Children.Add(DesktopChrome.Tool(Btn("_Show",refresh),DesktopChrome.Refresh));
        when.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Safe(refresh);}};
        bar.Children.Add(DesktopChrome.Tool(Btn("Today",()=>{when.Text=AkahuReader.Today.ToString("yyyy-MM-dd");refresh();}),DesktopChrome.Calendar));
        var coverage=Core.Dict(currentBook["worth_coverage"]);
        string worth=Core.Num(coverage["accounts"])==0?"—":AssetMoney(currentBook["worth"]);
        var line=Label("Household net worth   "+worth+"     ·     "+PositionStatus(coverage,day));
        line.FontWeight=FontWeights.SemiBold;line.TextWrapping=TextWrapping.Wrap;DockAt(page,line,Dock.Top);
        var layout=new Grid{MinHeight=425};
        page.Children.Add(new ScrollViewer{Content=layout,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        Action<int,string,DataGrid,Button[]> section=(n,caption,grid,buttons)=>{
            layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(n==2?1.4:1,GridUnitType.Star),MinHeight=n==2?191:117});
            var sheet=new DockPanel{Margin=new Thickness(0,1,0,2)};Grid.SetRow(sheet,n);layout.Children.Add(sheet);
            var heading=new WrapPanel();DockAt(sheet,heading,Dock.Top);
            var title=Label(caption,DesktopType.Pane);title.FontWeight=FontWeights.SemiBold;heading.Children.Add(title);
            for(int i=0;i<buttons.Length;i++)heading.Children.Add(DesktopChrome.Tool(buttons[i],i==0?DesktopChrome.Add:n==0?DesktopChrome.Edit:"\uE71B"));
            if(n==2){
                indicatorLine=Label("");indicatorLine.Name="Median";indicatorLine.TextWrapping=TextWrapping.Wrap;DockAt(sheet,indicatorLine,Dock.Top);
                sourceDetail=Label("");sourceDetail.TextWrapping=TextWrapping.Wrap;sourceDetail.MaxHeight=48;
                DockAt(sheet,sourceDetail,Dock.Bottom);
            }
            sheet.Children.Add(grid);
        };
        assetGrid=WorthGrid("PropertyBalances");liabilityGrid=WorthGrid("DebtBalances");propertyGrid=WorthGrid("PropertySources");
        section(0,"Property",assetGrid,new[]{Btn("Add _asset…",()=>OpenHolding(false)),Btn("Record _value…",RecordValue)});
        section(1,"Liabilities",liabilityGrid,new[]{Btn("Add _loan…",()=>OpenHolding(true)),Btn("Link or _release…",SecureHolding)});
        section(2,"Valuation evidence",propertyGrid,new[]{Btn("Add _source…",AddObservation)});
        AddColumn(assetGrid,"Asset","Name",150,false);AddColumn(assetGrid,"Value","Value",124,true);
        AddColumn(assetGrid,"Secured debt","Secured",120,true);AddColumn(assetGrid,"Equity","Equity",122,true);
        AddColumn(assetGrid,"Evidence","Source",225,false);FillLedgerColumn(assetGrid,4,225);
        AddColumn(liabilityGrid,"Register","Name",148,false);AddColumn(liabilityGrid,"Type","Kind",95,false);
        AddColumn(liabilityGrid,"Balance","Value",121,true);AddColumn(liabilityGrid,"Secured by · from","Security",197,false);
        AddColumn(liabilityGrid,"Evidence","Source",200,false);FillLedgerColumn(liabilityGrid,4,200);
        AddColumn(propertyGrid,"As of","Day",95,false);AddColumn(propertyGrid,"Type","Kind",132,false);
        AddColumn(propertyGrid,"Source","Source",160,false);AddColumn(propertyGrid,"Value or range","Price",234,false);
        AddColumn(propertyGrid,"Use","Use",130,false);FillLedgerColumn(propertyGrid,2,160);
        propertyGrid.SelectionChanged+=(s,e)=>{
            var item=propertyGrid.SelectedItem as PropertyFact;
            sourceDetail.Text=item==null?"":item.Source+(String.IsNullOrWhiteSpace(item.Detail)?"":"    ·    "+item.Detail);
            sourceDetail.ToolTip=sourceDetail.Text;
        };
        assetGrid.SelectionChanged+=(s,e)=>ShowPropertyFacts();
        liabilityGrid.SelectionChanged+=(s,e)=>{var row=liabilityGrid.SelectedItem as HoldingLine;if(row!=null)chosenLoan=row.Id;};
        Action<DataGrid,string,long> populate=(grid,key,keep)=>{
            var rows=Core.Arr(currentBook[key]).Select(Core.Dict).Select(HoldingLine.Read).ToList();
            grid.ItemsSource=rows;grid.SelectedItem=rows.FirstOrDefault(r=>r.Id==keep)??rows.FirstOrDefault();
            if(grid.SelectedItem!=null)grid.ScrollIntoView(grid.SelectedItem);
            Action open=()=>{var r=grid.SelectedItem as HoldingLine;if(r!=null)OpenAccount(accounts.Single(a=>a.Id==r.Id));};
            grid.MouseDoubleClick+=(s,e)=>{if(ItemsControl.ContainerFromElement(grid,e.OriginalSource as DependencyObject) is DataGridRow)Safe(open);};
            grid.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Safe(open);}};
            grid.LoadingRow+=(s,e)=>{
                var item=e.Row.Item as HoldingLine;
                if(item!=null)e.Row.ToolTip=item.Name+"    "+item.Security+"    "+item.Source+"\nEnter or double-click opens the register";
            };
            grid.ToolTip="Enter or double-click opens the register";
        };
        populate(assetGrid,"assets",chosenAsset);populate(liabilityGrid,"liabilities",chosenLoan);
        ShowPropertyFacts();debts.Content=page;RefreshBar();
    }
    void ShowPropertyFacts(){
        var item=assetGrid.SelectedItem as HoldingLine;
        if(item==null){indicatorLine.Text="No property selected";propertyGrid.ItemsSource=null;return;}
        chosenAsset=item.Id;
        var model=Core.Dict(item.Row["indicators"]);
        var history=Core.Dict(item.Row["history"]);
        indicatorLine.Text=item.Name+"    ·    "+(model["median"]==null?"Need two independent estimates":(Core.Num(model["sources"])==2?"Two-model midpoint   ":"Indicative median   ")+Core.Money(model["median"])+"     Observed   "+Core.Money(model["min"])+" – "+Core.Money(model["max"]))+
            "    ·    "+model["sources"]+" current, "+model["stale"]+" stale"+((bool)model["divergent"]?"    ·    High spread — review sources":"");
        indicatorLine.ToolTip="Latest estimate per provider within 90 days. Median of model midpoints. Observed range only, not a confidence interval. Check spreads above 20%. Sales, trends and rating values are context only.";
        propertyGrid.ItemsSource=Core.Arr(history["history"]).Concat(Core.Arr(model["evidence"])).Select(Core.Dict).Select(PropertyFact.Read).OrderByDescending(x=>x.Day).ToList();
        propertyGrid.SelectedIndex=0;
    }
 }
}
