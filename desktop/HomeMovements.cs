using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Moneywork {
 partial class MainWindow {
    readonly Dictionary<long,string> automaticCutoffs=new Dictionary<long,string>();
    string NextPay(string cutoff){
        string day;
        if(!paydays.TryGetValue(Selected.Id,out day)||String.CompareOrdinal(day,cutoff)<=0||automaticCutoffs.ContainsKey(Selected.Id)){
            automaticCutoffs[Selected.Id]=cutoff;
            var income=IncomeOutlook(cutoff);
            day=(string)income["date"]??(string)Core.Call(Core.Req("next_payday","cut",cutoff));
            paydays[Selected.Id]=day;
        }
        return day;
    }
    void EditMovement(Dictionary<string,object> d){
        if(d.ContainsKey("entry_id")&&d["entry_id"]!=null){RevealPosting(Selected.Id,Core.Num(d["entry_id"]));return;}
        if(d.ContainsKey("source")&&((string)d["source"]).StartsWith("reserve_")){tabs.SelectedIndex=4;BuildHome();return;}
        if(d.ContainsKey("source")&&(Equals(d["source"],"estimated_pay")||Equals(d["source"],"model_pay"))){OpenCashPlanner();return;}
        if(d.ContainsKey("scenario_event_id")){ScenarioEditor(EditableVariant()).ShowDialog();}
        else{
            var item=ReadSchedules().FirstOrDefault(b=>b.Id==Core.Num(d["bill_id"])&&b.Source==(string)d["source"]);
            if(item==null)throw new Exception("The schedule has changed. Refresh the forecast.");
            BillEditor(this,item).ShowDialog();
        }
        RefreshBudget();RefreshForecast();BuildHome();
        if(tabs.SelectedIndex==4){
            var target=Controls<Button>(home).FirstOrDefault(b=>b.Tag is Dictionary<string,object>&&
                new[]{"date","source","bill_id","scenario_event_id"}.All(k=>Equals(((Dictionary<string,object>)b.Tag).ContainsKey(k)?((Dictionary<string,object>)b.Tag)[k]:null,d.ContainsKey(k)?d[k]:null)));
            if(target!=null){target.Focus();target.BringIntoView();}
        }
    }
 }
}
