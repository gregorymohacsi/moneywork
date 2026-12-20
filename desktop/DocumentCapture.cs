using System;
using System.Globalization;
using System.Diagnostics;
using System.Text;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Moneywork {
 static class DocumentReader {
    // Decoder and graphics-driver failures in Windows must not terminate the open ledger.
    public static Task<string> ReadAsync(string path,int pageNumber,bool bank=false){
        return Task.Run(()=>{
            var json=new JavaScriptSerializer();
            var info=new ProcessStartInfo(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Moneywork.exe"),"--local-ocr"){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8};
            using(var process=Process.Start(info)){
                byte[] input=Encoding.UTF8.GetBytes(json.Serialize(new {path=path,page=pageNumber,bank=bank}));
                process.StandardInput.BaseStream.Write(input,0,input.Length);process.StandardInput.Close();
                var output=process.StandardOutput.ReadToEndAsync();
                if(!process.WaitForExit(45000)){process.Kill();process.WaitForExit();throw new IOException("Document recognition timed out.");}
                if(process.ExitCode!=0)throw new IOException("Windows document recognition stopped before it completed. Paste the text or try another image.");
                var response=json.Deserialize<Dictionary<string,object>>(output.GetAwaiter().GetResult());
                if(response.ContainsKey("error"))throw new IOException((string)response["error"]);return (string)response["text"];
            }
        });
    }
    public static void Worker(){
        var json=new JavaScriptSerializer();object result;
        try{
            Dictionary<string,object> request;
            using(var reader=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8))request=json.Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
            string recognised=Task.Run(()=>RecognisePage((string)request["path"],Convert.ToInt32(request["page"]),request.ContainsKey("bank")&&Equals(request["bank"],true))).GetAwaiter().GetResult();
            result=new {text=recognised};
        }catch(Exception e){result=new {error=e.GetBaseException().Message};}
        using(var writer=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)))writer.Write(json.Serialize(result));
    }
    static async Task<string> RecognisePage(string path,int pageNumber,bool bank){
        if(String.IsNullOrWhiteSpace(path))throw new ArgumentException("Select a document first.");
        var file=new FileInfo(path);
        if(!file.Exists)throw new IOException("The selected document could not be found.");
        string extension=file.Extension.ToLowerInvariant();
        if(!new[]{".png",".jpg",".jpeg",".bmp",".tif",".tiff",".pdf"}.Contains(extension))
            throw new ArgumentException("Choose a PNG, JPEG, BMP, TIFF or PDF document.");
        var engine=OcrEngine.TryCreateFromUserProfileLanguages();
        if(engine==null)throw new InvalidOperationException("Windows has no OCR language available. Paste the document text to continue.");
        if(extension==".pdf"){
            using(var page=await RenderPdf(file.FullName,pageNumber))
            using(var stream=page.AsRandomAccessStream())return await Recognise(engine,stream,0);
        }
        var source=await StorageFile.GetFileFromPathAsync(file.FullName);
        if(pageNumber<1)throw new ArgumentException("Use a page number starting at 1.");
        using(var stream=await source.OpenAsync(FileAccessMode.Read))return await Recognise(engine,stream,(uint)(pageNumber-1),bank);
    }
    static async Task<MemoryStream> RenderPdf(string file,int page){
        if(page<1)throw new ArgumentException("Choose a page starting at 1.");
        string miktex=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","MiKTeX","miktex","bin","x64");
        var dirs=new[]{miktex}.Concat((Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator));
        string tool=dirs.Select(x=>x.Trim().Trim('"')).Where(x=>x.Length>0 && Path.IsPathRooted(x)).Select(x=>Path.Combine(x,"pdftoppm.exe")).FirstOrDefault(File.Exists);
        if(tool==null)throw new InvalidOperationException("PDF page capture needs an installed Poppler pdftoppm. Paste the text or select an image.");
        string number=page.ToString(CultureInfo.InvariantCulture);
        var args="-f "+number+" -l "+number+" -singlefile -scale-to 2200 -png \""+file+"\"";
        var info=new ProcessStartInfo(tool,args){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
        using(var p=Process.Start(info)){
            var buffer=new MemoryStream();var copy=p.StandardOutput.BaseStream.CopyToAsync(buffer);var errors=p.StandardError.ReadToEndAsync();
            if(!p.WaitForExit(20000)){p.Kill();p.WaitForExit();buffer.Dispose();throw new IOException("PDF page rendering timed out.");}
            await copy;await errors;
            if(p.ExitCode!=0 || buffer.Length==0){buffer.Dispose();throw new IOException("Could not render the selected PDF page. Check the page number and whether a password is required.");}
            buffer.Position=0;return buffer;
        }
    }
    // Bank apps often render the description and amount as separate columns.
    // Reassemble words by baseline before interpreting any monetary values.
    static string BankLines(OcrResult result){
        var lines=new List<List<OcrWord>>();
        foreach(var word in result.Lines.SelectMany(l=>l.Words).OrderBy(w=>w.BoundingRect.Top+w.BoundingRect.Height/2)){
            var rect=word.BoundingRect;
            var current=lines.LastOrDefault();
            if(current==null||rect.Top+rect.Height/2-current.Average(w=>w.BoundingRect.Top+w.BoundingRect.Height/2)>Math.Max(rect.Height,current.Average(w=>w.BoundingRect.Height))*0.6){
                current=new List<OcrWord>();lines.Add(current);
            }
            current.Add(word);
        }
        return String.Join(Environment.NewLine,lines.Select(line=>String.Join(" ",line.OrderBy(w=>w.BoundingRect.Left).Select(w=>w.Text))));
    }
    static async Task<string> Recognise(OcrEngine engine,IRandomAccessStream stream,uint frameNumber,bool bank=false){
        var decoder=await BitmapDecoder.CreateAsync(stream);
        if(frameNumber>=decoder.FrameCount)throw new ArgumentException("This image has "+decoder.FrameCount+" page(s).");
        var frame=await decoder.GetFrameAsync(frameNumber);
        double scale=Math.Min(bank?1.75:1,Math.Min(2400,OcrEngine.MaxImageDimension)/(double)Math.Max(frame.PixelWidth,frame.PixelHeight));
        var transform=new BitmapTransform{ScaledWidth=(uint)Math.Max(1,Math.Round(frame.PixelWidth*scale)),ScaledHeight=(uint)Math.Max(1,Math.Round(frame.PixelHeight*scale))};
        using(var bitmap=await frame.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,transform,ExifOrientationMode.RespectExifOrientation,ColorManagementMode.DoNotColorManage)){
            var result=await engine.RecognizeAsync(bitmap);
            string text=bank?BankLines(result):String.Join(Environment.NewLine,result.Lines.Select(x=>x.Text));
            if(String.IsNullOrWhiteSpace(text))throw new InvalidOperationException("No legible text on this page. Try a sharper image or paste the text.");
            return text;
        }
    }
 }
 partial class MainWindow {
    void CaptureControls(Window owner,StackPanel parent,TextBox output){
        var row=new WrapPanel();parent.Children.Insert(0,row);
        var file=new TextBox{Name="CaptureFile",Width=230};row.Children.Add(Label("Photo or PDF"));row.Children.Add(file);
        var browse=Btn("Browse...",()=>{var f=new OpenFileDialog{Filter="Receipt images and PDFs|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.pdf",CheckFileExists=true};if(f.ShowDialog(owner)==true)file.Text=f.FileName;});row.Children.Add(browse);
        var page=new TextBox{Name="CapturePage",Text="1",Width=35};row.Children.Add(Label("Page"));row.Children.Add(page);
        var read=new Button{Content="_Read page",Margin=new Thickness(3),Padding=new Thickness(6,2,6,2)};row.Children.Add(read);
        var status=Label("");status.Name="CaptureStatus";status.TextWrapping=TextWrapping.Wrap;parent.Children.Insert(1,status);
        read.Click+=async(s,e)=>{
            int number;if(!Int32.TryParse(page.Text,NumberStyles.None,CultureInfo.InvariantCulture,out number)||number<1){status.Text="Enter a positive page number.";return;}
            string selected=file.Text;output.Clear();output.IsReadOnly=true;read.IsEnabled=false;file.IsEnabled=false;page.IsEnabled=false;browse.IsEnabled=false;
            status.Text="Reading the selected page on this computer...";
            string recognised="",message;
            try{
                recognised=await DocumentReader.ReadAsync(selected,number).ConfigureAwait(false);
                message="Read page "+number+" of "+System.IO.Path.GetFileName(selected)+". Check the text and extract the fields.";
            }catch(Exception ex){message="Page could not be read. "+ex.GetBaseException().Message;}
            await owner.Dispatcher.InvokeAsync(()=>{
                output.Text=recognised;status.Text=message;output.IsReadOnly=false;
                read.IsEnabled=true;file.IsEnabled=true;page.IsEnabled=true;browse.IsEnabled=true;
            });
        };
    }
 }
}
