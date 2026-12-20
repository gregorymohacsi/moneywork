using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;


namespace Moneywork {
 // File-scoped settings live next to the desktop preferences. The engine only
 // receives the password through stdin and never stores it in the ledger.
 internal sealed class BackupPlan {
    public sealed class Copy {
        public string FileName{get;set;}
        public string Digest{get;set;}
        public long Utc{get;set;}
        public bool Automatic{get;set;}
        public bool Encrypted{get;set;}
        public string LocalTime {get{return new DateTime(Utc,DateTimeKind.Utc).ToLocalTime().ToString("dd MMM yyyy  HH:mm");}}
        public string Type {get{return Automatic?"Automatic":"Manual";}}
        public string Protection {get{return Encrypted?"Password":"None";}}
        public string Name {get{return Path.GetFileName(FileName);}}
        public long Bytes{get;set;}
        public string Size {get{return (Bytes/1024d).ToString("N0")+" KB";}}
    }
    public sealed class Settings {
        public int Hours{get;set;}
        public int Keep{get;set;}
        public string Folder{get;set;}
        public bool Encrypted{get;set;}
        public string Secret{get;set;}
        public List<Copy> History{get;set;}
        public string Failure{get;set;}
        public Settings(){Keep=14;Encrypted=true;History=new List<Copy>();}
    }
    readonly string database,file,key;
    public BackupPlan(string path){
        database=Path.GetFullPath(path);
        using(var hash=SHA256.Create())
            key=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(database.ToUpperInvariant()))).Replace("-","");
        file=MainWindow.PreferenceFile("protection-"+key);
    }
    public static string DefaultFolder {
        get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Moneywork Community","Backups");}
    }
    string Area(Settings s){return Path.Combine(Path.GetFullPath(s.Folder),"MW-"+key.Substring(0,20));}
    internal void CleanTestSettings(){if(App.Smoke&&File.Exists(file))File.Delete(file);}
    public Settings Read(){
        if(!File.Exists(file))return new Settings{Folder=DefaultFolder};
        var s=new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(file));
        if(s==null||s.History==null||s.Keep<1||s.Keep>365||!new[]{0,1,24,168}.Contains(s.Hours)||
              String.IsNullOrWhiteSpace(s.Folder)||s.History.Any(x=>x==null||String.IsNullOrEmpty(x.FileName)||x.Utc<1||x.Utc>DateTime.MaxValue.Ticks))
            throw new Exception("Check the backup settings for this file.");
        return s;
    }
    // Exclude other sessions of the same app when changing the same plan.
    T Locked<T>(Func<Settings,T> work){
        using(var mutex=new Mutex(false,@"Local\MoneyworkProtection-"+key)){
            try{if(!mutex.WaitOne(TimeSpan.FromSeconds(10)))throw new Exception("Another backup is running.");}
            catch(AbandonedMutexException){}
            try{return work(Read());}finally{mutex.ReleaseMutex();}
        }
    }
    public static string Protect(string password){
        if(String.IsNullOrWhiteSpace(password)||password.Length<12||password.Length>256)
            throw new Exception("Choose a password of 12 to 256 characters.");
        var bytes=Encoding.UTF8.GetBytes(password);
        try{return Convert.ToBase64String(ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));}
        finally{Array.Clear(bytes,0,bytes.Length);}
    }
    static string Unlock(Settings s){
        if(!s.Encrypted)return null;
        if(String.IsNullOrEmpty(s.Secret))throw new Exception("Set a backup password.");
        var bytes=ProtectedData.Unprotect(Convert.FromBase64String(s.Secret),null,DataProtectionScope.CurrentUser);
        try{return Encoding.UTF8.GetString(bytes);}
        finally{Array.Clear(bytes,0,bytes.Length);}
    }
    public void Configure(int hours,int keep,string folder,bool encrypted,string password,DateTime now){
        if(!new[]{0,1,24,168}.Contains(hours)||keep<1||keep>365)throw new Exception("Keep 1 to 365 automatic backups.");
        Locked(s=>{
            if(hours!=0){
                if(String.IsNullOrWhiteSpace(folder)||!Path.IsPathRooted(folder)||folder.StartsWith(@"\")||folder.Length<3||folder[1]!=':'||folder[2]!='\\')
                    throw new Exception("Choose a local folder.");
                s.Folder=Path.GetFullPath(folder);
                if(encrypted&&!String.IsNullOrEmpty(password))s.Secret=Protect(password);
                if(encrypted&&String.IsNullOrEmpty(s.Secret))throw new Exception("Set a backup password first.");
                s.Encrypted=encrypted;
                if(encrypted)Unlock(s);
            }
            s.Hours=hours;s.Keep=keep;s.Failure=null;
            if(hours==0||!encrypted)s.Secret=null;
            if(hours!=0)return SaveCopy(s,now,true);
            MainWindow.WritePreference(file,s);return true;
        });
    }
    static string Hash(string path){
        using(var sha=SHA256.Create())using(var stream=File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
    }
    public static bool Matches(Copy item){return (File.GetAttributes(item.FileName)&FileAttributes.ReparsePoint)==0&&Hash(item.FileName)==item.Digest;}
    static Copy Record(Settings s,string path,bool auto,bool encrypted,DateTime now){
        var item=new Copy{FileName=path,Bytes=new FileInfo(path).Length,Automatic=auto,Encrypted=encrypted,Utc=now.Ticks,Digest=Hash(path)};
        s.History.RemoveAll(x=>String.Equals(x.FileName,path,StringComparison.OrdinalIgnoreCase));
        s.History.Insert(0,item);
        return item;
    }
    public void Remember(string path,bool encrypted){
        Locked(s=>{Record(s,path,false,encrypted,DateTime.UtcNow);MainWindow.WritePreference(file,s);return true;});
    }
    static void CheckFolder(string directory){
        var root=Path.GetPathRoot(directory);
        if(String.IsNullOrEmpty(root)||root.StartsWith(@"\")||new DriveInfo(root).DriveType==DriveType.Network)
            throw new Exception("Choose a local folder.");
        for(var d=new DirectoryInfo(directory);d!=null;d=d.Parent){
            if(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new Exception("Choose a folder without links.");
        }
    }
    static bool InArea(Copy item,string dir){
        return item.Automatic&&String.Equals(Path.GetDirectoryName(item.FileName),dir,StringComparison.OrdinalIgnoreCase);
    }
    static void Prune(Settings s,string dir){
        CheckFolder(dir);
        foreach(var old in s.History.Where(x=>InArea(x,dir)).Skip(s.Keep).ToList()){
            if(!System.Text.RegularExpressions.Regex.IsMatch(old.Name,@"^MW-auto-[0-9a-f]{32}\.mwbackup$"))continue;
            string path=Path.Combine(dir,old.Name);
            if(File.Exists(path)){
                // Only files created by this plan whose bytes still match. No
                // directory scans, wildcards, manual copies or linked files.
                if(!Matches(old))continue;
                File.Delete(path);
            }
            s.History.Remove(old);
        }
    }
    public bool Run(DateTime now,bool force){
        return Locked(s=>{
            if(s.Hours==0)return false;
            try{return SaveCopy(s,now,force);}
            catch(Exception ex){
                s.Failure=DateTime.Now.ToString("d MMM HH:mm")+"   "+ex.Message;
                MainWindow.WritePreference(file,s);throw;
            }
        });
    }
    bool SaveCopy(Settings s,DateTime now,bool force){
                var dir=Area(s);
                var last=s.History.FirstOrDefault(x=>InArea(x,dir)&&x.Encrypted==s.Encrypted);
                if(!force&&last!=null&&last.Utc<=now.Ticks&&now.Ticks-last.Utc<TimeSpan.FromHours(s.Hours).Ticks&&File.Exists(last.FileName))return false;
                string secret=Unlock(s);
                CheckFolder(dir);
                Directory.CreateDirectory(dir);
                string path=Path.Combine(dir,"MW-auto-"+Guid.NewGuid().ToString("N")+".mwbackup");
                var review=Core.Snapshot(database,path,"preview_backup",null,secret)["review"];
                if(!Equals(Core.Snapshot(database,path,"save_backup",review,secret)["published"],true))
                    throw new Exception("Backup was not published.");
                var check=Core.Dict(Core.Snapshot(path,null,"inspect_backup",null,secret)["review"]);
                if(!Equals(check["snapshot_sha256"],Core.Dict(review)["snapshot_sha256"]))throw new Exception("Backup differs from review.");
                Record(s,path,true,s.Encrypted,now);
                s.Failure=null;
                MainWindow.WritePreference(file,s);
                Prune(s,dir);
                MainWindow.WritePreference(file,s);
                return true;
    }
 }
}
