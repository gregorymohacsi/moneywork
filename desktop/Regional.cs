using System;
using System.Globalization;
using System.Windows.Data;

namespace Moneywork {
 sealed class FileFormats {
    public string dates {get;set;}
    public string numbers {get;set;}
    public string week {get;set;}
    internal string Pattern {get{return dates=="mdy"?"MM/dd/yyyy":dates=="dmy"?"dd/MM/yyyy":"yyyy-MM-dd";}}
    internal string Hint {get{return Pattern.ToUpperInvariant();}}
    internal DayOfWeek FirstDay {get{return week=="sun"?DayOfWeek.Sunday:DayOfWeek.Monday;}}
    internal string Key {get{return dates+":"+numbers+":"+week;}}
    internal static FileFormats Legacy(){return new FileFormats{dates="iso",numbers="dot",week="mon"};}
    internal static FileFormats Read(){
        var map=Core.Dict(Core.Call(Core.Req("regional_settings")));
        return new FileFormats{dates=(string)map["dates"],numbers=(string)map["numbers"],week=(string)map["week"]};
    }
    internal CultureInfo Culture(string unit){
        var c=(CultureInfo)CultureInfo.InvariantCulture.Clone();
        var n=c.NumberFormat;
        switch(unit){
            case "EUR":n.CurrencySymbol="€";break;
            case "GBP":n.CurrencySymbol="£";break;
            case "NZD":case "USD":case "CAD":case "AUD":n.CurrencySymbol="$";break;
            default:throw new InvalidOperationException("Unsupported money file currency.");
        }
        n.CurrencyNegativePattern=1;
        n.CurrencyDecimalSeparator=n.NumberDecimalSeparator=numbers=="comma"?",":".";
        n.CurrencyGroupSeparator=n.NumberGroupSeparator=numbers=="comma"?".":",";
        c.DateTimeFormat.ShortDatePattern=Pattern;
        c.DateTimeFormat.FirstDayOfWeek=FirstDay;
        return CultureInfo.ReadOnly(c);
    }
 }
 static partial class Core {
    internal static FileFormats Formats {get;private set;}
    internal static bool Comma {get{return Formats.numbers=="comma";}}
    internal static int WeekIndex(DateTime day){return (7+(int)day.DayOfWeek-(int)Formats.FirstDay)%7;}
    internal static bool TryDate(string text,out DateTime result){
        return DateTime.TryParseExact((text??"").Trim(),new[]{Formats.Pattern,"yyyy-MM-dd"},CultureInfo.InvariantCulture,DateTimeStyles.None,out result);
    }
    internal static string DateText(string value){
        DateTime day;
        return TryDate(value,out day)?day.ToString(Formats.Pattern,CultureInfo.InvariantCulture):value;
    }
    // Only ungrouped input is accepted here. A copied amount such as 12,34
    // must never be silently interpreted as 1234.
    internal static bool TryNumber(string text,bool signed,out decimal result){
        string input=(text??"").Trim();
        if(Comma)input=input.Replace(',','.');
        var style=NumberStyles.AllowDecimalPoint|(signed?NumberStyles.AllowLeadingSign:NumberStyles.None);
        result=0;
        int dot=input.IndexOf('.');
        return (dot<0||input.Length-dot<=3)&&decimal.TryParse(input,style,CultureInfo.InvariantCulture,out result);
    }
    internal static string ExactAmount(string text){
        decimal amount;
        if(!TryNumber(text,true,out amount))throw new FormatException("Enter an amount with up to two decimal places, without thousands separators.");
        return amount.ToString("0.00",CultureInfo.InvariantCulture);
    }
    internal static string WireNumber(string text){return Comma?text.Replace(',','.'):text;}
    internal static string LocalAmount(string text){return Comma?text.Replace('.',','):text;}
 }
 sealed class RegionalDateConverter:IValueConverter {
    public object Convert(object value,Type target,object parameter,CultureInfo culture){
        return value is string?Core.DateText((string)value):value;
    }
    public object ConvertBack(object value,Type target,object parameter,CultureInfo culture){
        DateTime day;
        return Core.TryDate(value as string,out day)?(object)day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):Binding.DoNothing;
    }
 }
}
