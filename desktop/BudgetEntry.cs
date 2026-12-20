using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    // Accept amounts copied from money columns. Validate grouping before
    // removing it so that a decimal comma cannot turn 12,50 into 1250.
    static bool BudgetAmount(string text,out decimal value){
        value=0;
        string amount=text.Trim();
        if(amount.StartsWith(Core.Symbol,StringComparison.Ordinal))amount=amount.Substring(Core.Symbol.Length).TrimStart();
        if(Core.Comma){
            if(!Regex.IsMatch(amount,@"\A(?:(?:[0-9]+|[0-9]{1,3}(?:\.[0-9]{3})+)(?:,[0-9]{0,2})?|,[0-9]{1,2})\z"))
                return ValidAmount(amount,true,out value);
            return ValidAmount(amount.Replace(".",""),true,out value);
        }
        if(!Regex.IsMatch(amount,@"\A(?:(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)(?:\.[0-9]{0,2})?|\.[0-9]{1,2})\z"))return false;
        return ValidAmount(amount.Replace(",",""),true,out value);
    }
    static string BudgetInput(TextBox box){
        decimal value;
        if(!BudgetAmount(box.Text,out value)){
            box.Focus();box.SelectAll();
            throw new Exception("Enter an amount such as 250 or " +1250.50m.ToString("C2",Core.MoneyCulture)+". Use 0 for a zero budget.");
        }
        return value.ToString("0.00",CultureInfo.InvariantCulture);
    }
    static bool BudgetKeystroke(TextCompositionEventArgs e){
        return Keyboard.Modifiers==ModifierKeys.None&&e.Text.Length==1&&(Core.Comma?"0123456789.,":"0123456789.").Contains(e.Text);
    }
    static void BeginBudgetTyping(EntryForm form,TextBox box,string first){
        if(first==null)return;
        box.Text=first;
        box.Select(first.Length,0);
        form.StartWith(box);
    }
    // Keep the order visible when editing began, even when a save re-sorts
    // the grid. Re-resolve each row against the newly read budget.
    void NextBudgetEntry(Queue<BudgetCategory> remaining,string month,int anchor,long planId){
        Action advance=()=>Safe(()=>{
            if(openEntry!=null||tabs.SelectedIndex!=0||inAnnual||BudgetFirst()!=month||budgetDay!=anchor||
                (WorkingPlan==null?0:WorkingPlan.Id)!=planId)return;
            while(remaining.Count>0){
                var key=remaining.Dequeue();
                var next=categoriesGrid.Items.Cast<BudgetCategory>().FirstOrDefault(x=>x.Name==key.Name&&x.Flow==key.Flow);
                if(next==null)continue;
                categoriesGrid.SelectedItem=next;
                categoriesGrid.CurrentCell=new DataGridCellInfo(next,categoriesGrid.Columns[2]);
                categoriesGrid.ScrollIntoView(next,categoriesGrid.Columns[2]);
                EditTarget(false,null,null,remaining);
                break;
            }
        });
        // Let the first modal window unwind before starting another.
        if(App.Smoke)advance();else Dispatcher.BeginInvoke(advance);
    }
 }
}
