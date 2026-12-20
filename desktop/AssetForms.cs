using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace Moneywork {
 partial class MainWindow {
    static Map ChangeFields(string operation,params object[] fields){
        var d=Core.Req("",fields);d.Remove("command");d["operation"]=operation;return d;
    }
    static Map ReviewedAsset(Map fields){return Core.Dict(AccountAction(0,"preview_asset_change","change",fields)["review"]);}
    static Map SaveAsset(Map review){return Core.Dict(AccountAction(0,"save_asset_change","reviewed",review,"approve",true)["result"]);}
    static string OptionalAmount(TextBox box){return String.IsNullOrWhiteSpace(box.Text)?null:Core.ExactAmount(box.Text);}
    static string Optional(TextBox box){return String.IsNullOrWhiteSpace(box.Text)?null:box.Text.Trim();}
    DateInput HoldingDate(EntryForm f,string title,string value){
        var day=new DateInput(title){Name="EffectiveDate",Text=value};f.Field(title,day);return day;
    }
    static TextBox HoldingText(EntryForm f,string title,string name){
        var field=new TextBox{Name=name};f.Field(title,field);return field;
    }
    void ReviewHolding(EntryForm f,Func<Map> read,Func<Map,string> describe,Action<Map> saved){
        var detail=Label("Preview before saving.");detail.Name="HoldingPreview";detail.TextWrapping=TextWrapping.Wrap;
        detail.FontWeight=FontWeights.SemiBold;f.Detail(detail);
        var serializer=new JavaScriptSerializer();
        Map reviewed=null;string input=null;
        var preview=f.ActionButton("_Preview",()=>{
            reviewed=null;detail.Text="";var fields=read();var proposed=ReviewedAsset(fields);
            detail.Text=describe(Core.Dict(proposed["effect"]));input=serializer.Serialize(fields);reviewed=proposed;
        });
        var commit=f.Finish("_Save",()=>{
            if(reviewed==null||input!=serializer.Serialize(read()))throw new Exception("Preview the current details before saving.");
            var result=SaveAsset(reviewed);
            return ()=>saved(result);
        });
        commit.IsDefault=false;preview.IsDefault=true;
        f.ScrollFields(Math.Min(600,SystemParameters.WorkArea.Height-76),140);
    }
    void RefreshHoldings(string day,Map result,bool isAsset){
        if(result.ContainsKey("account")){
            if(isAsset)chosenAsset=Core.Num(result["account"]);else chosenLoan=Core.Num(result["account"]);
        }
        if(String.CompareOrdinal(day,assetDay)>0)assetDay=day;
        LoadAccounts();ShowAssets();
        (isAsset?assetGrid:liabilityGrid).Focus();
    }
    void OpenHolding(bool debt){
        var f=new EntryForm(debt?"Add liability":"Add asset",debt?
            "One register per debt. For an existing loan use Link or release. Enter the amount owing before the first payment you will link.":
            "Property or other non-cash asset. Leave value blank if unknown. Use Investing for a portfolio.");
        var name=HoldingText(f,"_Name","HoldingName");
        var kind=new ComboBox{Name="HoldingKind",ItemsSource=new[]{"Mortgage","Loan"},SelectedIndex=0};
        if(debt)f.Field("_Type",kind);
        var day=HoldingDate(f,"_Opening date",assetDay);
        var amount=HoldingText(f,debt?"_Owing ("+Core.Unit+")":"_Value ("+Core.Unit+")","HoldingAmount");
        var source=HoldingText(f,"S_ource","HoldingSource");
        ReviewHolding(f,()=>ChangeFields("open","kind",debt?(string)kind.SelectedItem:"Property","name",name.Text.Trim(),"day",InputDate(day),"amount",OptionalAmount(amount),"source",source.Text.Trim()),
            e=>e["name"]+"   ·   "+e["day"]+"   ·   "+(e["opening"]==null?"Value unknown":AssetMoney(e["opening"]))+
            (debt?" liability balance":"")+"    ·    "+e["source"],r=>RefreshHoldings(day.Text,r,!debt));
        Present(f);
    }
    void SecureHolding(){
        var loan=liabilityGrid.SelectedItem as HoldingLine;
        if(loan==null||!(loan.Kind=="Loan"||loan.Kind=="Mortgage"))throw new Exception("Select a loan or mortgage.");
        var f=new EntryForm("Link or release security",loan.Name+"    ·    "+AssetMoney(loan.Row["worth_cents"])+"    ·    Current link: "+loan.Security);
        var choice=new ComboBox{Name="SecurityChoice",DisplayMemberPath="Name"};
        foreach(HoldingLine item in assetGrid.Items)choice.Items.Add(item);
        choice.Items.Add(new HoldingLine{Name="Release security"});choice.SelectedIndex=-1;
        f.Field("_Secured by",choice);
        var day=HoldingDate(f,"_Effective date",assetDay);
        ReviewHolding(f,()=>{
            var selected=choice.SelectedItem as HoldingLine;if(selected==null)throw new Exception("Choose the asset or release security.");
            return ChangeFields("secure","loan",loan.Id,"asset",selected.Id==0?(long?)null:selected.Id,"day",InputDate(day));
        },e=>loan.Name+"    →    "+(e["secured_by"]??"Unsecured")+"    ·    "+e["day"]+"\nBalances stay unchanged.",r=>RefreshHoldings(day.Text,r,false));
        Present(f,liabilityGrid);
    }
    void RecordValue(){
        var property=SelectedAsset();var model=Core.Dict(property.Row["indicators"]);
        var f=new EntryForm("Record property value",property.Name+"    ·    "+AssetMoney(property.Row["worth_cents"])+" as of "+assetDay);
        var mode=new ComboBox{Name="ValueMethod",ItemsSource=new[]{"Manual value","Use model estimate"},SelectedIndex=0};
        f.Field("_Method",mode);
        var day=HoldingDate(f,"_Value date",assetDay);
        var amount=HoldingText(f,"_Value ("+Core.Unit+")","HoldingAmount");
        var source=HoldingText(f,"S_ource","HoldingSource");
        mode.SelectionChanged+=(s,e)=>{f.ShowField(amount,mode.SelectedIndex==0);f.ShowField(source,mode.SelectedIndex==0);};
        if(model["median"]!=null)mode.SelectedIndex=1;
        ReviewHolding(f,()=>{
            bool manual=mode.SelectedIndex==0;
            if(manual&&OptionalAmount(amount)==null)throw new Exception("Enter a value or choose the model estimate.");
            return ChangeFields("value","asset",property.Id,"day",InputDate(day),"source",manual?source.Text.Trim():"Median","amount",manual?OptionalAmount(amount):null);
        },e=>{
            var value=Core.Dict(e["snapshot"]);
            return value["source"]+"   ·   "+value["as_of"]+"\n"+AssetMoney(value["previous_worth_cents"])+"   →   "+AssetMoney(value["value_cents"])+
                (value["supersedes"]!=null?"   ·   Replaces the same date in history":"")+
                (mode.SelectedIndex==1?"\nSpread "+AssetMoney(e["spread"])+((bool)e["divergent"]?"   ·   High spread — check sources":""):"");
        },r=>RefreshHoldings(day.Text,r,true));
        Present(f,assetGrid);
    }
    void AddObservation(){
        var property=SelectedAsset();
        var f=new EntryForm("Add valuation evidence",property.Name+"    ·    Evidence only. Record value separately to update net worth.");
        var type=new ComboBox{Name="EvidenceKind",ItemsSource=new[]{"Estimate","Rating valuation","Settled sale","Market trend"},SelectedIndex=0};
        f.Field("_Type",type);var day=HoldingDate(f,"_Effective date",assetDay);
        var seen=HoldingDate(f,"_Observed",assetDay);seen.Name="ObservedDate";
        day.ToolTip="When the model, rating, sale or trend applies. Use the observation date if unknown.";
        seen.ToolTip="When you saw the evidence. Earlier reports exclude later observations.";
        var source=HoldingText(f,"_Source","HoldingSource");
        var model=HoldingText(f,"Original _provider","ModelName");
        model.ToolTip="Optional for Homes, Trade Me or OneRoof. Otherwise use the original provider name for all mirrors.";
        var low=HoldingText(f,"_Value / low ("+Core.Unit+")","EvidenceLow");var high=HoldingText(f,"_High (optional)","EvidenceHigh");
        var note=HoldingText(f,"_Context","EvidenceNote");note.ToolTip="For a settled sale or trend, identify the comparable or area and period.";
        var url=HoldingText(f,"_Link (optional)","EvidenceUrl");url.ToolTip="Public https reference, no query or credentials. Stored locally, never fetched.";
        type.SelectionChanged+=(s,e)=>{f.ShowField(model,type.SelectedIndex==0);f.ShowField(high,type.SelectedIndex==0);f.ShowField(low,type.SelectedIndex!=3);};
        ReviewHolding(f,()=>ChangeFields("evidence","asset",property.Id,"kind",type.SelectedItem,"as_of",InputDate(day),"observed",InputDate(seen),
            "source",source.Text.Trim(),"model",type.SelectedIndex==0?Optional(model):null,"low",type.SelectedIndex==3?null:OptionalAmount(low),
            "high",type.SelectedIndex==0?OptionalAmount(high):null,"note",Optional(note),"url",Optional(url)),
            e=>e["kind"]+"   ·   "+e["source"]+"   ·   "+e["as_of"]+"\n"+(e["low"]==null?e["note"]:AssetMoney(e["low"])+(Equals(e["low"],e["high"])?"":" – "+AssetMoney(e["high"])))+
            (type.SelectedIndex==0?"   ·   "+e["provider"]:"   ·   Context only"),r=>RefreshHoldings(seen.Text,r,true));
        Present(f,assetGrid);
    }
    EntryForm LenderCredit(Window owner,Func<Map,Map> payment,string cashDate){
        var f=new EntryForm("Record lender credit","Only when the principal credit is absent. Check the lender statement. This adds one credit to the debt register and links the existing cash withdrawal.");
        var choice=new ComboBox{Name="LenderChoice",DisplayMemberPath="Name",ItemsSource=accounts.Where(a=>a.Type=="Mortgage"||a.Type=="Loan").ToList()};
        f.Field("_Loan",choice);var day=HoldingDate(f,"Credit _date",cashDate);
        var closing=HoldingText(f,"Closing _owing","ClosingOwing");
        var source=HoldingText(f,"S_ource","HoldingSource");
        ReviewHolding(f,()=>{
            var target=choice.SelectedItem as Account;if(target==null)throw new Exception("Choose the loan register.");
            return payment(new Map{{"mode","statement"},{"loan",target.Id},{"day",InputDate(day)},{"closing",Core.ExactAmount(closing.Text)},{"source",source.Text.Trim()}});
        },e=>{
            var credit=Core.Dict(e["statement"]);
            return credit["name"]+"    ·    "+credit["day"]+"\n"+Core.Money(credit["before"])+"   →   "+Core.Money(credit["after"])+
              "\nPrincipal "+Core.Money(e["principal"])+"   ·   Interest "+Core.Money(e["interest"])+"\nChecking unchanged.";
        },r=>{owner.Close();LoadAccounts();});
        if(owner.IsLoaded)f.Owner=owner;
        return f;
    }
 }
}
