using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Moneywork {
 partial class MainWindow {
    static void WriteFixturePdf(string path){
        var objects=new List<string>{"<< /Type /Catalog /Pages 2 0 R >>","<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>"};
        for(int index=0;index<2;index++)objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 450 310] /Resources << /Font << /F1 5 0 R >> >> /Contents "+(6+index)+" 0 R >>");
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        foreach(string total in new[]{"10.00","25.00"}){
            string commands="BT /F1 22 Tf 32 255 Td 38 TL (Fictional Grocer) Tj T* (02/01/2027) Tj T* (TOTAL NZD "+total+") Tj ET\n";
            objects.Add("<< /Length "+commands.Length+" >>\nstream\n"+commands+"endstream");
        }
        var pdf=new StringBuilder("%PDF-1.4\n");var offsets=new List<int>();
        for(int i=0;i<objects.Count;i++){offsets.Add(pdf.Length);pdf.Append((i+1)+" 0 obj\n"+objects[i]+"\nendobj\n");}
        int start=pdf.Length;pdf.Append("xref\n0 "+(objects.Count+1)+"\n0000000000 65535 f \n");
        foreach(int offset in offsets)pdf.Append(offset.ToString("D10",CultureInfo.InvariantCulture)+" 00000 n \n");
        pdf.Append("trailer\n<< /Size "+(objects.Count+1)+" /Root 1 0 R >>\nstartxref\n"+start+"\n%%EOF\n");
        File.WriteAllBytes(path,Encoding.ASCII.GetBytes(pdf.ToString()));
    }
    static string ReadFixture(Window w,string path,int page){
        Field(w,"CaptureFile").Text=path;Field(w,"CapturePage").Text=page.ToString(CultureInfo.InvariantCulture);
        var read=Controls<Button>(w).Single(b=>Equals(b.Content,"_Read page"));read.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var frame=new DispatcherFrame();var watch=Stopwatch.StartNew();
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(30)};
        timer.Tick+=(s,e)=>{if(read.IsEnabled||watch.Elapsed.TotalSeconds>=30)frame.Continue=false;};
        if(!read.IsEnabled){timer.Start();Dispatcher.PushFrame(frame);timer.Stop();}
        if(!read.IsEnabled)throw new Exception("Local synthetic OCR timed out.");
        return Controls<TextBlock>(w).Single(x=>x.Name=="CaptureStatus").Text;
    }
    void ExerciseCapture(string folder){
        string prefix=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Moneywork-OCR-"+Guid.NewGuid().ToString("N"));
        try{
            var page=new StackPanel{Background=Brushes.White};
            foreach(string line in new[]{"Fictional Grocer","02/01/2027","GST 3.26","TOTAL NZD 25.00"})page.Children.Add(new TextBlock{Text=line,FontFamily=new FontFamily("Arial"),FontSize=38,Margin=new Thickness(20,7,15,5),Foreground=Brushes.Black});
            RenderElement(page,prefix+".png",700,320);WriteFixturePdf(prefix+".pdf");
            RenderElement(new Border{Background=Brushes.White},prefix+"-blank.png",240,180);
            var w=ReceiptWindow();long balance=Selected.Balance;
            foreach(string ext in new[]{".png",".pdf"}){
                string status=ReadFixture(w,prefix+ext,ext==".pdf"?2:1);
                if(!status.StartsWith("Read page"))throw new Exception("Synthetic "+ext+" OCR: "+status);
                Click(w,"_Extract fields");
                if(Field(w,"ReceiptDate").Text!="2027-01-02"||Field(w,"ReceiptTotal").Text!="25.00"||Field(w,"ReceiptCurrency").Text!="NZD")
                    throw new Exception("Synthetic "+ext+" OCR fields disagreed with fixture. Recognised: "+Field(w,"DocumentText").Text);
                Click(w,"Find _matches");if(Controls<ComboBox>(w).Single(x=>x.Name=="ReceiptMatches").Items.Count!=1)throw new Exception("OCR failed to match fictional bank transaction");
            }
            RenderElement((FrameworkElement)w.Content,System.IO.Path.Combine(folder,"21-local-pdf-review.png"),800,580);
            if(!ReadFixture(w,prefix+".pdf",3).Contains("page number"))throw new Exception("Missing PDF page was accepted");
            if(!ReadFixture(w,prefix+"-blank.png",1).Contains("No legible text"))throw new Exception("Blank image should require manual entry");
            if(!ReadFixture(w,prefix+"-absent.jpg",1).Contains("could not be found"))throw new Exception("Missing image did not explain the failure");
            if(Field(w,"DocumentText").Text.Length!=0||Selected.Balance!=balance)throw new Exception("OCR failure retained stale text or changed balance");
            // Simulate an out-of-focus image. Any legible fields remain proposals pending review.
            page.Effect=new System.Windows.Media.Effects.BlurEffect{Radius=19};RenderElement(page,prefix+"-blur.png",700,320);
            string blurred=ReadFixture(w,prefix+"-blur.png",1);
            if(blurred.StartsWith("Read page")){Click(w,"_Extract fields");}
            else if(!blurred.Contains("No legible text"))throw new Exception("Blurred image failed outside the recogniser");
            if(Controls<CheckBox>(w).Single(x=>x.Name=="Paid").IsChecked==true || Selected.Balance!=balance)throw new Exception("Blurred document bypassed review");
            w.Close();
        }finally{foreach(string suffix in new[]{".png",".pdf","-blank.png","-blur.png"})if(File.Exists(prefix+suffix))File.Delete(prefix+suffix);}
    }
 }
}
