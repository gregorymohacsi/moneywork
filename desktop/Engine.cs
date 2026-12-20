using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Moneywork {
 static partial class Core {
    static readonly object gate=new object();
    static readonly Encoding utf8=new UTF8Encoding(false,true);
    static string file;
    static Process engine;
    static StreamWriter input;
    public static string Db{
        get{lock(gate)return file;}
        set{lock(gate){if(file!=value){StopEngine();file=value;}}}
    }
    internal static void StopEngine(){
        lock(gate){
            if(engine==null)return;
            try{
                // Every received reply is already complete. EOF releases the
                // read connection, even if the parent application later exits.
                try{engine.StandardInput.BaseStream.Close();}catch(IOException){}
                if(!engine.WaitForExit(3000))engine.Kill();
            }finally{engine.Dispose();engine=null;input=null;}
        }
    }
    static void StartEngine(){
        if(String.IsNullOrEmpty(file)||file.Contains("\""))throw new InvalidOperationException("Choose a money file.");
        var pi=new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"moneywork-core.exe"),"--desktop-session \""+file+"\""){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            RedirectStandardError=true,StandardOutputEncoding=utf8};
        engine=Process.Start(pi);
        engine.BeginErrorReadLine();
        input=new StreamWriter(engine.StandardInput.BaseStream,utf8,8192){NewLine="\n"};
    }
    static object Exchange(Dictionary<string,object> request,bool assistant){
        var json=new JavaScriptSerializer{MaxJsonLength=10000000};
        string body=json.Serialize(request);
        if(assistant&&utf8.GetByteCount(body)>4*1024*1024)throw new Exception("Request exceeds 4 MiB.");
        if(body.IndexOfAny(new[]{'\n','\r'})>=0)throw new InvalidOperationException("Unexpected line break.");
        lock(gate){
            if(engine!=null&&engine.HasExited)StopEngine();
            if(engine==null)StartEngine();
            Dictionary<string,object> reply;
            try{
                input.Write(assistant?"A ":"D ");input.WriteLine(body);input.Flush();
                string line=engine.StandardOutput.ReadLine();
                if(line==null)throw new EndOfStreamException();
                reply=Dict(json.DeserializeObject(line));
                if(reply==null||!reply.ContainsKey("ok")||!reply.ContainsKey("version")||Num(reply["version"])!=1)
                    throw new InvalidDataException("Invalid reply.");
            }catch(Exception error){
                // A payment may have committed just before a pipe failure.
                // Reconnect on the next request. Never replay a write here.
                StopEngine();
                throw new IOException("Moneywork lost the reply. Refresh and check the register before repeating a change.",error);
            }
            if(!Equals(reply["ok"],true))throw new Exception(Convert.ToString(reply["error"]));
            return reply["data"];
        }
    }
 }
}
