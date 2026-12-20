using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Moneywork {
 partial class MainWindow {
    static string CoverageDates(Dictionary<string,object> span){
        return Equals(span["start"],span["end"])?(string)span["start"]:span["start"]+" – "+span["end"];
    }
    // Use the same account's inclusive, merged windows in preview and inbox.
    // Never treat quiet days or a matching closing balance as gap evidence.
    static Dictionary<string,object> ShowCoverage(TextBlock caption,Dictionary<string,object> data,bool preview){
        var coverage=Core.Dict(data["coverage"]);
        var incoming=coverage["incoming"] as Dictionary<string,object>;
        var spans=Core.Arr(coverage["ranges"]).Select(Core.Dict).ToList();
        var gaps=Core.Arr(coverage["gaps"]).Select(Core.Dict).ToList();
        var open=gaps.Where(g=>!(bool)g["acknowledged"]).ToList();
        var gap=open.FirstOrDefault();
        bool unknown=Core.Num(coverage["unknown_batches"])!=0;
        string display=preview?(incoming==null?"Export coverage unknown":"Export dates   "+CoverageDates(incoming)):
            (spans.Count==0?"Export coverage unknown":"Latest export range   "+CoverageDates(spans.Last()));
        if(unknown&&(!preview||incoming!=null)&&spans.Count!=0)display+="   ·   Some statement dates unknown";
        if(preview&&incoming==null)gap=null;
        if(gap!=null){
            display+="     ·     Uncovered   "+CoverageDates(gap)+(open.Count>1?"   (+"+(open.Count-1)+" more)":"");
        }else if(!preview&&gaps.Count!=0)display+="     ·     Acknowledged gaps   "+gaps.Count;
        caption.Name="CoverageStatus";caption.Text=display;caption.TextWrapping=TextWrapping.Wrap;
        caption.Foreground=Appearance.Get(gap==null?"Ink":"Danger");
        caption.FontWeight=gap==null?FontWeights.Normal:FontWeights.SemiBold;
        caption.ToolTip=String.Join("\n",spans.Select(s=>"Declared   "+CoverageDates(s))
            .Concat(gaps.Select(g=>((bool)g["acknowledged"]?"Acknowledged, still uncovered   ":"Uncovered   ")+CoverageDates(g)))
            .Concat(new[]{"Export dates describe file coverage only. Check balances and reconcile separately."}));
        return gap;
    }
 }
}