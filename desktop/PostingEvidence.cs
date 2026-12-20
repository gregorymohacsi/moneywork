using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moneywork {
 partial class MainWindow {
    // A displayed share may be smaller than the posting opened in Banking.
    sealed class BudgetPosting {
        public long Id,AccountId;
        public string Date{get;set;}
        public string Account{get;set;}
        public string Payee{get;set;}
        public string Category{get;set;}
        public decimal Amount{get;set;}

        public static List<BudgetPosting> Read(object rows){
            return Core.Arr(rows).Select(Core.Dict).Select(p=>new BudgetPosting{
                Id=Core.Num(p["entry_id"]), AccountId=Core.Num(p["account_id"]),
                Date=(string)p["date"], Account=(string)p["account_name"],
                Payee=(string)p["payee"], Category=(string)p["category"],
                Amount=Core.Num(p["cents"])/100m
            }).ToList();
        }
    }

    // Double-click only actual rows. Sorting, selection and Enter never
    // acknowledge an import or change a posting.
    void OpenRowOnActivate(DataGrid grid,Action open){
        grid.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Enter&&grid.SelectedItem!=null&&Keyboard.Modifiers==ModifierKeys.None){
                e.Handled=true;Safe(open);
            }
        };
        grid.MouseDoubleClick+=(s,e)=>{
            if(ItemsControl.ContainerFromElement(grid,e.OriginalSource as DependencyObject) is DataGridRow){
                e.Handled=true;Safe(open);
            }
        };
    }

    DataGrid PostingGrid(string name,bool categories,Action open){
        var grid=GridBase();
        grid.Name=name;grid.AutoGenerateColumns=false;
        grid.HeadersVisibility=DataGridHeadersVisibility.Column;
        grid.EnableColumnVirtualization=false;
        AutomationProperties.SetName(grid,"Posted shares. Enter opens the full transaction in Banking.");
        AddColumn(grid,"Date","Date",100,false);
        AddColumn(grid,"Account","Account",180,false);
        AddColumn(grid,"Payee","Payee",255,false);
        if(categories)AddColumn(grid,"Category","Category",195,false);
        AddColumn(grid,"Posted share","Amount",120,true);
        OpenRowOnActivate(grid,open);
        return grid;
    }
 }
}
