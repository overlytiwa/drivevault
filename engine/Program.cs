using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, WriteIndented = true };
try {
    if (args.Length < 2) throw new Exception("Expected config path and command.");
    var configPath = Path.GetFullPath(args[0]);
    Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
    using var guard = new FileStream(configPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    var config = File.Exists(configPath) ? Read<Config>(configPath) : new Config();
    var command = args[1];
    object response;
    switch (command) {
        case "status":
            response = Status(config);
            break;
        case "add":
            foreach (var raw in args.Skip(2)) {
                var p = Path.GetFullPath(raw);
                if (!File.Exists(p) && !Directory.Exists(p)) throw new Exception("Source is unavailable: " + p);
                RejectLinks(p);
                if (config.Destination is not null && Resolve(config.Destination) is string d && Overlaps(p,d)) throw new Exception("A source cannot contain or overlap the backup folder.");
                if (!config.Sources.Any(x => Equal(x.Path,p))) config.Sources.Add(new Source(Guid.NewGuid().ToString("N"), p, Directory.Exists(p)));
            }
            config.LastSuccess=null; Save(); response=Status(config); break;
        case "remove":
            config.Sources.RemoveAll(x => x.Id == args[2]); Save(); response=Status(config); break;
        case "destination":
            var folder=Path.GetFullPath(args[2]); RejectLinks(folder);
            if (!Directory.Exists(folder)) throw new Exception("Choose an existing folder.");
            var volume=Path.GetPathRoot(folder)!;
            if (OperatingSystem.IsWindows() && Equal(volume,Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))!)) throw new Exception("Choose a drive other than the Windows system drive.");
            if (config.Sources.Any(x => Overlaps(x.Path, folder))) throw new Exception("The destination cannot overlap a selected source.");
            var id=VolumeId(volume);
            var store=Path.Combine(folder,"DriveVault-"+Guid.NewGuid().ToString("N")[..12]);
            Directory.CreateDirectory(store);
            var token=Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(store,"vault.id"),token);
            config.Destination=new Destination(id,Path.GetRelativePath(volume,store),token,store);
            config.LastSuccess=null; config.LastAttempt=null; config.Message=null; config.Errors.Clear(); Save(); response=Status(config); break;
        case "backup":
            if (config.Destination is null || config.Sources.Count==0) throw new Exception("Choose a destination and at least one source.");
            var attached=Resolve(config.Destination) ?? throw new Exception("Selected drive is not connected.");
            var target=StoragePath(config.Destination,attached);
            config.LastAttempt=DateTimeOffset.Now; config.Message="Backup in progress"; Save();
            var entries=new List<Entry>(); var errors=new List<string>(); long copied=0; int newFiles=0;
            var snapshotId=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")[..8];
            var blobDir=Path.Combine(target,"content"); var snapDir=Path.Combine(target,"snapshots");
            Directory.CreateDirectory(blobDir); Directory.CreateDirectory(snapDir); RejectLinks(blobDir); RejectLinks(snapDir);
            foreach (var source in config.Sources) {
                try {
                    if (Overlaps(source.Path,attached)) throw new Exception("Source overlaps backup destination.");
                    if (source.Folder) Walk(source,source.Path,"");
                    else Copy(source,source.Path,Path.GetFileName(source.Path));
                } catch(Exception e) { errors.Add(source.Path+": "+e.Message); }
            }
            var snapshot=new Snapshot(snapshotId,DateTimeOffset.Now,entries,errors);
            VerifyTarget();
            AtomicWrite(Path.Combine(snapDir,snapshotId+".json"),snapshot,false);
            if (errors.Count==0) config.LastSuccess=DateTimeOffset.Now;
            config.Message=errors.Count==0 ? $"Backed up {entries.Count(x=>!x.Directory)} files. {newFiles} new or changed." : $"Partial backup: {errors.Count} errors. Previous backups retained.";
            config.Errors=errors.Take(50).ToList(); Save();
            response=Status(config);
            void VerifyTarget() { if (Resolve(config.Destination!) is not string mounted || !Equal(StoragePath(config.Destination!,mounted),target)) throw new IOException("Drive disconnected or replaced."); }
            void Walk(Source s,string current,string rel) {
                RejectLinks(current);
                if (!Directory.Exists(current)) throw new IOException("Folder missing.");
                entries.Add(new Entry(s.Id,s.Path,rel,true,null,0,Directory.GetLastWriteTimeUtc(current)));
                foreach (var path in Directory.EnumerateFileSystemEntries(current)) {
                    var r=Path.Combine(rel,Path.GetFileName(path));
                    try {
                        if ((File.GetAttributes(path)&FileAttributes.Directory)!=0) Walk(s,path,r); else Copy(s,path,r);
                    } catch(Exception e) { errors.Add(path+": "+e.Message); }
                }
            }
            void Copy(Source s,string path,string rel) {
                RejectLinks(path);
                VerifyTarget();
                using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1024*1024,FileOptions.SequentialScan);
                var len=input.Length; var modified=File.GetLastWriteTimeUtc(path);
                var hash=Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
                var prefix=Path.Combine(blobDir,hash[..2]); Directory.CreateDirectory(prefix); RejectLinks(prefix);
                var blob=Path.Combine(prefix,hash);
                if (File.Exists(blob)) {
                    RejectLinks(blob);
                    using var b=File.OpenRead(blob);
                    if (b.Length!=len || !Equal(Convert.ToHexString(SHA256.HashData(b)),hash)) throw new IOException("Stored content failed integrity check; previous backup preserved.");
                } else {
                    var temp=Path.Combine(prefix,".partial-"+Guid.NewGuid().ToString("N"));
                    try {
                        input.Position=0;
                        using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,1024*1024)) {input.CopyTo(output); output.Flush(true);}
                        using(var check=File.OpenRead(temp)) {
                            if (check.Length!=len || !Equal(Convert.ToHexString(SHA256.HashData(check)),hash)) throw new IOException("Copy verification failed.");
                        }
                        if(input.Length!=len || File.GetLastWriteTimeUtc(path)!=modified) throw new IOException("Source changed during backup.");
                        VerifyTarget(); File.Move(temp,blob,false); copied+=len; newFiles++;
                    } finally { try { if (File.Exists(temp) && Resolve(config.Destination!) is string mounted && Equal(StoragePath(config.Destination!,mounted),target)) File.Delete(temp); } catch {} }
                }
                if(input.Length!=len || File.GetLastWriteTimeUtc(path)!=modified) throw new IOException("Source changed during backup.");
                entries.Add(new Entry(s.Id,s.Path,rel,false,hash,len,modified));
            }
            break;
        case "snapshots":
            var snapshotRoot=Resolve(config.Destination??throw new Exception("No selected destination"))??throw new Exception("Drive is not connected.");
            var snapshotPath=Path.Combine(StoragePath(config.Destination!,snapshotRoot),"snapshots");
            response=Directory.Exists(snapshotPath)? Directory.EnumerateFiles(snapshotPath,"*.json").OrderByDescending(x=>x).Select(x=>Read<Snapshot>(x)).Select(x=>new {x.Id,x.Created,Files=x.Entries.Count(e=>!e.Directory),Errors=x.Errors.Count}).ToArray() : Array.Empty<object>();
            break;
        case "restore":
            var mountedVault=Resolve(config.Destination??throw new Exception("No selected destination"))??throw new Exception("Drive not connected.");
            var vault=StoragePath(config.Destination!,mountedVault);
            var sid=args[2];
            if(sid!=Path.GetFileName(sid) || sid.Contains("..")) throw new Exception("Invalid snapshot.");
            var chosen=Read<Snapshot>(Path.Combine(vault,"snapshots",sid+".json"));
            var restore=Path.GetFullPath(args[3]);
            RejectLinks(restore);
            if (!Directory.Exists(restore) || Directory.EnumerateFileSystemEntries(restore).Any() || Overlaps(mountedVault,restore)) throw new Exception("Restore to a new empty directory outside the vault.");
            foreach(var e in chosen.Entries) {
                if (!Guid.TryParseExact(e.SourceId,"N",out _)) throw new Exception("Invalid source identifier.");
                var baseName=Path.GetFileName(Path.TrimEndingDirectorySeparator(e.SourcePath));
                if(string.IsNullOrEmpty(baseName)) baseName="Drive";
                var dir=Path.Combine(restore,baseName+"-"+e.SourceId[..8]);
                if(!Inside(dir,restore)) throw new Exception("Unsafe restore name.");
                var file=Path.GetFullPath(Path.Combine(dir,e.RelativePath));
                if(!Inside(file,dir)) throw new Exception("Unsafe restore path.");
                if(e.Directory) {Directory.CreateDirectory(file); continue;}
                if(e.Hash is null || e.Hash.Length!=64 || e.Hash.Any(c=>!Uri.IsHexDigit(c))) throw new Exception("Invalid content hash.");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var original=Path.Combine(vault,"content",e.Hash[..2],e.Hash);
                RejectLinks(original); var part=file+".part-"+Guid.NewGuid().ToString("N");
                try {
                    File.Copy(original,part,false);
                    using(var r=File.OpenRead(part)) if(r.Length!=e.Size||!Equal(Convert.ToHexString(SHA256.HashData(r)),e.Hash)) throw new IOException("Restore verification failed: "+e.RelativePath);
                    File.Move(part,file,false); File.SetLastWriteTimeUtc(file,e.Modified);
                } finally {if(File.Exists(part)) File.Delete(part);}
            }
            response=new {restored=chosen.Entries.Count(e=>!e.Directory),warnings=chosen.Errors}; break;
        default: throw new Exception("Unknown command.");
    }
    Console.WriteLine(JsonSerializer.Serialize(new {ok=true,result=response},json));
    void Save()=>AtomicWrite(configPath,config,true);
    T Read<T>(string path)=>JsonSerializer.Deserialize<T>(File.ReadAllText(path),json)??throw new Exception("Invalid data.");
    void AtomicWrite<T>(string path,T obj,bool replace) {
        var temp=path+".tmp-"+Guid.NewGuid().ToString("N");
        try {
            using(var fs=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){ JsonSerializer.Serialize(fs,obj,json); fs.Flush(true); }
            File.Move(temp,path,replace);
        } finally { try { if(File.Exists(temp)) File.Delete(temp); } catch {} }
    }
} catch(Exception e) { Console.WriteLine(JsonSerializer.Serialize(new {ok=false,error=e.Message},json)); Environment.ExitCode=1; }

static object Status(Config c)=>new {c.Sources,c.Destination,connected=c.Destination is not null && Resolve(c.Destination) is not null,resolved=c.Destination is null?null:Resolve(c.Destination),c.LastSuccess,c.LastAttempt,c.Message,c.Errors};
static bool Equal(string a,string b)=>string.Equals(a,b,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.OrdinalIgnoreCase);
static bool Inside(string path,string root) {
    var rel=Path.GetRelativePath(root,path);
    return rel=="." || (!Path.IsPathRooted(rel) && rel!=".." && !rel.StartsWith(".."+Path.DirectorySeparatorChar));
}
static bool Overlaps(string a,string b)=>Inside(a,b)||Inside(b,a);
static void RejectLinks(string path) {
    var p=Path.GetFullPath(path);
    while(!string.IsNullOrEmpty(p)) {
        if((File.Exists(p)||Directory.Exists(p)) && (File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0) throw new IOException("Symbolic links and junctions are not backed up: "+p);
        var parent=Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(p)); if(parent==null||parent==p)break;p=parent;
    }
}
static string VolumeId(string root) {
    if(!OperatingSystem.IsWindows()) return root;
    var sb=new StringBuilder(1024);
    if(!Native.GetVolumeNameForVolumeMountPoint(root,sb,sb.Capacity)) throw new IOException("Could not identify this volume.");
    return sb.ToString();
}
static string StoragePath(Destination d,string mounted)=>OperatingSystem.IsWindows()?Path.Combine(d.Volume,d.Relative):mounted;
static string? Resolve(Destination d) {
    var matches=new List<string>();
    foreach(var drive in DriveInfo.GetDrives()) {
        try {
            if(!drive.IsReady||!Equal(VolumeId(drive.RootDirectory.FullName),d.Volume))continue;
            var candidate=Path.GetFullPath(Path.Combine(drive.RootDirectory.FullName,d.Relative));
            if(!Inside(candidate,drive.RootDirectory.FullName)) continue;
            RejectLinks(candidate); var marker=Path.Combine(candidate,"vault.id"); RejectLinks(marker);
            if(File.Exists(marker)&&File.ReadAllText(marker)==d.Token) matches.Add(candidate);
        } catch {}
    }
    return matches.Count==1?matches[0]:null;
}
record Source(string Id,string Path,bool Folder);
record Destination(string Volume,string Relative,string Token,string SelectedPath);
record Entry(string SourceId,string SourcePath,string RelativePath,bool Directory,string? Hash,long Size,DateTime Modified);
record Snapshot(string Id,DateTimeOffset Created,List<Entry> Entries,List<string> Errors);
class Config {
    public List<Source> Sources {get;set;}=new();
    public Destination? Destination {get;set;}
    public DateTimeOffset? LastSuccess {get;set;}
    public DateTimeOffset? LastAttempt {get;set;}
    public string? Message {get;set;}
    public List<string> Errors {get;set;}=new();
}
static class Native {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    internal static extern bool GetVolumeNameForVolumeMountPoint(string mount,StringBuilder name,int length);
}
