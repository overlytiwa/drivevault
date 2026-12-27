using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using System.IO.Compression;

var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
try {
    if (args.Length < 2) throw new Exception("Expected config path and command.");
    var configPath = Path.GetFullPath(args[0]);
    Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
    using var guard = new FileStream(configPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    var config = File.Exists(configPath) ? Read<Config>(configPath) : new Config();
    config.Migrate();
    object response;
    switch (args[1]) {
        case "status": response=Status(); break;
        case "add":
        case "add-targeted":
            var targeted=args[1]=="add-targeted";
            var assigned=targeted?ParseTargets(args[2]):null;
            foreach(var raw in args.Skip(targeted?3:2)) {
                var p=Path.GetFullPath(raw);
                if(!File.Exists(p)&&!Directory.Exists(p))throw new IOException("Source unavailable: "+p);
                RejectLinks(p);
                if(config.Destinations.Any(d=>Resolve(d) is string mounted && Overlaps(p,mounted))) throw new IOException("A source cannot overlap a backup vault.");
                var index=config.Sources.FindIndex(x=>Equal(x.Path,p));
                if(index<0){
                    var source=new Source(Guid.NewGuid().ToString("N"),p,Directory.Exists(p),assigned);
                    config.Sources.Add(source);MarkDue(source);
                }else if(targeted){
                    MarkDue(config.Sources[index]);
                    config.Sources[index]=config.Sources[index] with {DestinationTokens=assigned};
                    MarkDue(config.Sources[index]);
                }
            }
            Save();response=Status();break;
        case "assign":
            var targets=ParseTargets(args[2]);
            var sourceIds=args.Skip(3).ToHashSet(StringComparer.Ordinal);
            if(sourceIds.Count==0||!sourceIds.IsSubsetOf(config.Sources.Select(s=>s.Id)))throw new IOException("Select existing files or folders.");
            for(int i=0;i<config.Sources.Count;i++)if(sourceIds.Contains(config.Sources[i].Id)){
                MarkDue(config.Sources[i]);
                config.Sources[i]=config.Sources[i] with {DestinationTokens=targets};
                MarkDue(config.Sources[i]);
            }
            Save();response=Status();break;
        case "remove":
            foreach(var source in config.Sources.Where(x=>x.Id==args[2]))MarkDue(source);
            config.Sources.RemoveAll(x=>x.Id==args[2]);
            Save();response=Status();break;
        case "destination":
            var folder=Path.GetFullPath(args[2]);RejectLinks(folder);
            if(!Directory.Exists(folder))throw new IOException("Choose an existing folder.");
            var volume=Path.GetPathRoot(folder)!;
            if(OperatingSystem.IsWindows() && Equal(volume,Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))!))
                throw new IOException("Choose a drive other than the Windows system drive.");
            if(config.Sources.Any(s=>Overlaps(s.Path,folder)))throw new IOException("The destination cannot overlap a selected source.");
            var volumeId=VolumeId(volume);
            if(OperatingSystem.IsWindows() && new DriveInfo(volume).DriveType is not (DriveType.Fixed or DriveType.Removable))
                throw new IOException("Choose a local external hard drive or flash drive.");
            var existingMarker=Path.Combine(folder,"vault.id");
            string store,token;
            if(File.Exists(existingMarker)) {
                RejectLinks(existingMarker);
                token=File.ReadAllText(existingMarker).Trim();
                if(!Guid.TryParseExact(token,"N",out _))throw new IOException("Invalid DriveVault marker.");
                store=folder;
                if(config.Destinations.Any(d=>d.Token==token))throw new IOException("This vault is already in your list. Remove its old entry before reattaching it.");
            } else {
                if(config.Destinations.Any(d=>Resolve(d) is string mounted && Overlaps(folder,mounted)))throw new IOException("Choose a different drive or select an existing vault directly.");
                token=Guid.NewGuid().ToString("N");
                store=Path.Combine(folder,"DriveVault-"+Guid.NewGuid().ToString("N")[..12]);
                Directory.CreateDirectory(store);
                using var marker=new FileStream(Path.Combine(store,"vault.id"),FileMode.CreateNew,FileAccess.Write,FileShare.None);
                marker.Write(Encoding.UTF8.GetBytes(token));marker.Flush(true);
            }
            config.Destinations.Add(new Destination { Volume=volumeId,Relative=Path.GetRelativePath(volume,store),Token=token,SelectedPath=store });
            Save();response=Status();break;
        case "remove-destination":
            if(config.Destinations.RemoveAll(d=>d.Token==args[2])==0)throw new IOException("Vault not found.");
            Save();response=Status();break;
        case "backup":
        case "backup-due":
        case "backup-drivers":
            bool drivers=args[1]=="backup-drivers", due=args[1]=="backup-due";
            var chosen=drivers ? new List<Source>{new("df7b203c44d74f8f929c6a4851f97365", Path.GetFullPath(args[2]),true)} : config.Sources;
            if(chosen.Count==0)throw new IOException("Select files or folders first.");
            if(drivers && (!Directory.Exists(chosen[0].Path)||!Directory.EnumerateFiles(chosen[0].Path,"*.inf",SearchOption.AllDirectories).Any()))
                throw new IOException("No exported driver packages were found.");
            var ready=config.Destinations.Where(d=>Resolve(d)!=null && (drivers||chosen.Any(s=>Assigned(s,d))) && (!due||IsDue(d))).ToList();
            if(ready.Count==0)throw new IOException("No selected drive is connected and ready for backup.");
            var runErrors=new List<string>();
            int completed=0;
            foreach(var d in ready) {
                if(!drivers) {d.LastAttempt=DateTimeOffset.Now;d.Message="Backup in progress";Save();}
                try {
                    var perDrive=drivers?chosen:chosen.Where(s=>Assigned(s,d)).ToList();
                    var result=Backup(d,perDrive,drivers?"drivers":"files");
                    if(!drivers) {
                        d.Errors=result.Errors.Take(50).ToList();
                        d.Message=result.Errors.Count==0?$"Backed up {result.Entries.Count(e=>!e.Directory)} files.":$"Partial backup: {result.Errors.Count} errors. Previous backups retained.";
                        if(result.Errors.Count==0)d.LastSuccess=DateTimeOffset.Now;
                    }
                    if(result.Errors.Count==0)completed++; else runErrors.AddRange(result.Errors.Select(e=>d.SelectedPath+": "+e));
                } catch(Exception e) {
                    runErrors.Add(d.SelectedPath+": "+e.Message);
                    if(!drivers){d.Message="Backup failed; previous versions retained.";d.Errors=new(){e.Message};}
                }
                Save();
            }
            if(drivers) response=new {completed,connected=ready.Count,configured=config.Destinations.Count,errors=runErrors.Take(100).ToList()};
            else response=Status();
            break;
        case "snapshots":
            var snapshots=new List<SnapshotSummary>();
            foreach(var d in config.Destinations) {
                if(Resolve(d) is not string mounted)continue;
                var dir=Path.Combine(StoragePath(d,mounted),"snapshots");
                if(!Directory.Exists(dir))continue;
                RejectLinks(dir);
                foreach(var p in Directory.EnumerateFiles(dir,"*.json").OrderByDescending(x=>x)) {
                    RejectLinks(p);
                    var snap=Read<Snapshot>(p);
                    snapshots.Add(new SnapshotSummary(d.Token,mounted,snap.Id,snap.Created,snap.Entries.Count(e=>!e.Directory),snap.Errors.Count,snap.Kind??"files"));
                }
            }
            response=snapshots.OrderByDescending(s=>s.Created).ToArray();break;
        case "restore":
            var selected=config.Destinations.SingleOrDefault(d=>d.Token==args[2])??throw new IOException("Choose a connected vault.");
            var mountedVault=Resolve(selected)??throw new IOException("Drive not connected.");
            var vault=StoragePath(selected,mountedVault);
            var sid=args[3];
            if(!SafeName(sid)||sid.Contains(".."))throw new IOException("Invalid snapshot.");
            var snapshotFile=Path.Combine(vault,"snapshots",sid+".json");RejectLinks(snapshotFile);
            var snapshot=Read<Snapshot>(snapshotFile);
            var restore=Path.GetFullPath(args[4]);RejectLinks(restore);
            if(!Directory.Exists(restore)||Directory.EnumerateFileSystemEntries(restore).Any()||config.Destinations.Any(d=>Resolve(d) is string p&&Overlaps(p,restore)))
                throw new IOException("Restore to a new empty folder outside all vaults.");
            var restored=0;
            foreach(var e in snapshot.Entries) {
                if(!Guid.TryParseExact(e.SourceId,"N",out _))throw new IOException("Invalid source identifier.");
                var baseName=snapshot.Kind=="drivers"?"Windows Drivers":Path.GetFileName(Path.TrimEndingDirectorySeparator(e.SourcePath));
                if(!SafeName(baseName))baseName="Source";
                var dir=Path.Combine(restore,baseName+"-"+e.SourceId[..8]);
                if(!Inside(dir,restore))throw new IOException("Unsafe restore name.");
                if(e.RelativePath.Length>0 && (Path.IsPathRooted(e.RelativePath)||e.RelativePath.Split(new[]{'/','\\'},StringSplitOptions.None).Any(p=>!SafeName(p))))throw new IOException("Unsafe restore path.");
                var file=Path.GetFullPath(Path.Combine(dir,e.RelativePath));
                if(!Inside(file,dir))throw new IOException("Unsafe restore path.");
                RejectLinks(file);
                if(e.Directory){Directory.CreateDirectory(file);continue;}
                if(e.Hash is null||e.Hash.Length!=64||e.Hash.Any(c=>!Uri.IsHexDigit(c))||e.Size<0)throw new IOException("Invalid content hash or size.");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);RejectLinks(Path.GetDirectoryName(file)!);
                var part=file+".part-"+Guid.NewGuid().ToString("N");
                try {
                    if(Resolve(selected) is not string connected||!Equal(StoragePath(selected,connected),vault))throw new IOException("Drive disconnected.");
                    using(var output=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                        ReadBlob(Path.Combine(vault,"content",e.Hash[..2],e.Hash),e.Codec,e.Size,e.Hash,output);
                        output.Flush(true);
                    }
                    File.Move(part,file,false);File.SetLastWriteTimeUtc(file,e.Modified);restored++;
                } finally {if(File.Exists(part))File.Delete(part);}
            }
            response=new {restored,warnings=snapshot.Errors};break;
        default:throw new Exception("Unknown command.");
    }
    Console.WriteLine(JsonSerializer.Serialize(new {ok=true,result=response},json));
    object Status()=>new {
        config.Sources,
        destinations=config.Destinations.Select(d=>{var p=Resolve(d);return new {d.Volume,d.Relative,d.Token,d.SelectedPath,connected=p!=null,resolved=p,d.LastSuccess,d.LastAttempt,d.Message,d.Errors,assignedCount=config.Sources.Count(s=>Assigned(s,d)),due=config.Sources.Any(s=>Assigned(s,d))&&IsDue(d)};}).ToArray(),
        errors=config.Destinations.SelectMany(d=>d.Errors.Select(e=>d.SelectedPath+": "+e)).Take(100).ToList()
    };
    List<string>? ParseTargets(string spec){
        if(spec=="all")return null;
        var tokens=spec.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
        if(tokens.Count==0||tokens.Any(t=>!config.Destinations.Any(d=>d.Token==t)))throw new IOException("Choose at least one of your configured drives.");
        return tokens;
    }
    void MarkDue(Source s){foreach(var d in config.Destinations.Where(d=>Assigned(s,d))){d.LastSuccess=null;d.LastAttempt=null;}}
    void Save()=>AtomicWrite(configPath,config,true);
    T Read<T>(string p)=>JsonSerializer.Deserialize<T>(File.ReadAllText(p),json)??throw new IOException("Invalid data.");
    void AtomicWrite<T>(string p,T obj,bool replace) {
        var temp=p+".tmp-"+Guid.NewGuid().ToString("N");
        try {
            using(var fs=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){JsonSerializer.Serialize(fs,obj,json);fs.Flush(true);}
            File.Move(temp,p,replace);
        } finally {try{if(File.Exists(temp))File.Delete(temp);}catch{}}
    }
    Snapshot Backup(Destination d,List<Source> inputs,string kind) {
        var attached=Resolve(d)??throw new IOException("Selected drive is not connected.");
        var target=StoragePath(d,attached);
        var entries=new List<Entry>();var errors=new List<string>();
        var id=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")[..8];
        var blobDir=Path.Combine(target,"content");var snapDir=Path.Combine(target,"snapshots");
        VerifyTarget();RejectLinks(blobDir);RejectLinks(snapDir);Directory.CreateDirectory(blobDir);Directory.CreateDirectory(snapDir);
        foreach(var s in inputs) {
            try{
                // Check against every mounted vault, not just the current destination.
                if(config.Destinations.Any(x=>Resolve(x) is string p&&Overlaps(s.Path,p)))throw new IOException("Source overlaps a backup vault.");
                if(s.Folder)Walk(s,s.Path,"");else Copy(s,s.Path,Path.GetFileName(s.Path));
            }catch(Exception e){errors.Add(s.Path+": "+e.Message);}
        }
        var snapshot=new Snapshot(id,DateTimeOffset.Now,entries,errors,kind);
        VerifyTarget();AtomicWrite(Path.Combine(snapDir,id+".json"),snapshot,false);
        return snapshot;
        void VerifyTarget(){if(Resolve(d) is not string p||!Equal(StoragePath(d,p),target))throw new IOException("Drive disconnected or replaced.");}
        void Walk(Source s,string current,string rel) {
            RejectLinks(current);
            if(!Directory.Exists(current))throw new IOException("Folder missing.");
            entries.Add(new Entry(s.Id,s.Path,rel,true,null,0,Directory.GetLastWriteTimeUtc(current)));
            foreach(var path in Directory.EnumerateFileSystemEntries(current)) {
                var r=Path.Combine(rel,Path.GetFileName(path));
                try{if((File.GetAttributes(path)&FileAttributes.Directory)!=0)Walk(s,path,r);else Copy(s,path,r);}
                catch(Exception e){errors.Add(path+": "+e.Message);}
            }
        }
        void Copy(Source s,string path,string rel) {
            RejectLinks(path);VerifyTarget();
            using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1024*1024,FileOptions.SequentialScan);
            long len=input.Length;var modified=File.GetLastWriteTimeUtc(path);
            var hash=Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
            var prefix=Path.Combine(blobDir,hash[..2]);RejectLinks(prefix);Directory.CreateDirectory(prefix);
            var raw=Path.Combine(prefix,hash);var packed=raw+".pack";
            string? codec=null;
            if(Directory.Exists(packed)) {
                codec="pack1";ReadBlob(raw,codec,len,hash,Stream.Null);
            } else if(File.Exists(raw)) {
                // v2 content remains readable and is never rewritten or deleted.
                ReadBlob(raw,null,len,hash,Stream.Null);
            } else {
                var temp=Path.Combine(prefix,".partial-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
                try {
                    input.Position=0; WritePack(input,temp,len,VerifyTarget);
                    VerifyPack(temp,len,hash,Stream.Null);
                    if(input.Length!=len||File.GetLastWriteTimeUtc(path)!=modified)throw new IOException("Source changed during backup.");
                    VerifyTarget();Directory.Move(temp,packed);codec="pack1";
                }finally{try{if(Directory.Exists(temp)&&Resolve(d) is string p&&Equal(StoragePath(d,p),target)){RejectLinks(temp);Directory.Delete(temp,true);}}catch{}}
            }
            if(input.Length!=len||File.GetLastWriteTimeUtc(path)!=modified)throw new IOException("Source changed during backup.");
            VerifyTarget();entries.Add(new Entry(s.Id,s.Path,rel,false,hash,len,modified,codec));
        }
    }
}catch(Exception e){Console.WriteLine(JsonSerializer.Serialize(new {ok=false,error=e.Message},json));Environment.ExitCode=1;}

static bool Assigned(Source s,Destination d)=>s.DestinationTokens==null||s.DestinationTokens.Contains(d.Token,StringComparer.Ordinal);
static bool IsDue(Destination d)=>(d.LastSuccess?.LocalDateTime.Date!=DateTime.Today || (d.Errors.Count>0 && d.LastAttempt>d.LastSuccess)) && (d.LastAttempt==null||DateTimeOffset.Now-d.LastAttempt>=TimeSpan.FromMinutes(15));
static bool Equal(string a,string b)=>string.Equals(a,b,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
static bool Inside(string path,string root){var rel=Path.GetRelativePath(root,path);return rel=="."||(!Path.IsPathRooted(rel)&&rel!=".."&&!rel.StartsWith(".."+Path.DirectorySeparatorChar));}
static bool Overlaps(string a,string b)=>Inside(a,b)||Inside(b,a);
static bool SafeName(string? p){
    if(string.IsNullOrEmpty(p)||p=="."||p==".."||p.EndsWith('.')||p.EndsWith(' ')||p.IndexOfAny(Path.GetInvalidFileNameChars())>=0||p.IndexOfAny(new[]{':','/','\\','\0','<','>','"','|','?','*'})>=0)return false;
    if(p.Any(c=>c<32))return false;
    string stem=p.Split('.')[0].ToUpperInvariant();
    return stem is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$")
           && !(stem.Length==4&&(stem.StartsWith("COM")||stem.StartsWith("LPT"))&&"123456789¹²³".Contains(stem[3]));
}
static void RejectLinks(string path){
    var p=Path.GetFullPath(path);
    while(!string.IsNullOrEmpty(p)){
        try { if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("Symbolic links and junctions are not backed up: "+p); } catch(FileNotFoundException){} catch(DirectoryNotFoundException){}
        var parent=Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(p));if(parent==null||parent==p)break;p=parent;
    }
}
static string VolumeId(string root){
    if(!OperatingSystem.IsWindows())return root;
    var sb=new StringBuilder(1024);
    if(!Native.GetVolumeNameForVolumeMountPoint(root,sb,sb.Capacity))throw new IOException("Could not identify this volume.");
    return sb.ToString();
}
static string StoragePath(Destination d,string mounted)=>OperatingSystem.IsWindows()?Path.Combine(d.Volume,d.Relative):mounted;
static string? Resolve(Destination d){
    var matches=new List<string>();
    foreach(var drive in DriveInfo.GetDrives()){
        try{
            if(!drive.IsReady||!Equal(VolumeId(drive.RootDirectory.FullName),d.Volume))continue;
            var candidate=Path.GetFullPath(Path.Combine(drive.RootDirectory.FullName,d.Relative));
            if(!Inside(candidate,drive.RootDirectory.FullName))continue;
            RejectLinks(candidate);var marker=Path.Combine(candidate,"vault.id");RejectLinks(marker);
            if(File.Exists(marker)&&File.ReadAllText(marker).Trim()==d.Token)matches.Add(candidate);
        }catch{}
    }
    return matches.Count==1?matches[0]:null;
}
// Independent 64 MiB segments avoid FAT32's per-file limit. Compress at maximum
// Brotli quality; retain raw segments when compression would make them larger.
static void WritePack(FileStream input,string dir,long size,Action verify){
    const long chunk=64L*1024*1024;
    byte[] buffer=new byte[1024*1024];
    int i=0;long remaining=size;
    do{
        verify();long count=Math.Min(remaining,chunk);long start=input.Position;
        var name=Path.Combine(dir,i.ToString("D8"));var compressed=name+".br";
        using(var output=new FileStream(compressed,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            using(var codec=new BrotliStream(output,CompressionLevel.SmallestSize,true)) CopyExact(input,codec,count,buffer);
            output.Flush(true);
        }
        if(new FileInfo(compressed).Length>=count){
            input.Position=start;
            using(var output=new FileStream(name+".raw",FileMode.CreateNew,FileAccess.Write,FileShare.None)){CopyExact(input,output,count,buffer);output.Flush(true);}
            File.Delete(compressed);
        }
        verify();remaining-=count;i++;
    }while(remaining>0);
}
static void CopyExact(Stream input,Stream output,long size,byte[] buffer){
    while(size>0){int n=input.Read(buffer,0,(int)Math.Min(size,buffer.Length));if(n==0)throw new EndOfStreamException("Source shortened during backup.");output.Write(buffer,0,n);size-=n;}
}
static void ReadBlob(string raw,string? codec,long size,string hash,Stream output){
    if(codec=="pack1"){VerifyPack(raw+".pack",size,hash,output);return;}
    if(codec!=null)throw new IOException("Unsupported backup format.");
    RejectLinks(raw);using var input=File.OpenRead(raw);
    using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);long total=0;
    ReadVerified(input,output,digest,ref total,size,new byte[1024*1024]);
    CheckHash(total,size,digest,hash);
}
static void VerifyPack(string dir,long size,string hash,Stream output){
    RejectLinks(dir);if(!Directory.Exists(dir))throw new IOException("Compressed content missing.");
    using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    var paths=Directory.EnumerateFiles(dir).OrderBy(p=>p,StringComparer.Ordinal).ToArray();
    const long chunk=64L*1024*1024;
    long expected=Math.Max(1,size/chunk+(size%chunk==0?0:1));
    if(paths.LongLength!=expected)throw new IOException("Stored content failed integrity check: missing compressed segment.");
    long total=0;byte[] buffer=new byte[1024*1024];
    for(int i=0;i<paths.Length;i++){
        var p=paths[i];RejectLinks(p);
        string name=Path.GetFileName(p);var index=i.ToString("D8");
        if(name!=index+".raw"&&name!=index+".br")throw new IOException("Stored content failed integrity check: unexpected segment.");
        long boundary=Math.Min(size,total+chunk);
        using var f=File.OpenRead(p);
        if(name.EndsWith(".br",StringComparison.Ordinal)){
            using var br=new BrotliStream(f,CompressionMode.Decompress);ReadVerified(br,output,digest,ref total,boundary,buffer);
        }else ReadVerified(f,output,digest,ref total,boundary,buffer);
        if(total!=boundary)throw new IOException("Stored content failed integrity check: segment size.");
    }
    CheckHash(total,size,digest,hash);
}
static void ReadVerified(Stream input,Stream output,IncrementalHash digest,ref long total,long limit,byte[] buffer){
    int count;while((count=input.Read(buffer))>0){if(count>limit-total)throw new IOException("Stored content failed integrity check: exceeds expected size.");total+=count;digest.AppendData(buffer.AsSpan(0,count));output.Write(buffer,0,count);}
}
static void CheckHash(long total,long size,IncrementalHash digest,string hash){
    if(total!=size||!string.Equals(Convert.ToHexString(digest.GetHashAndReset()),hash,StringComparison.OrdinalIgnoreCase))
        throw new IOException("Stored content failed integrity check; previous backup preserved.");
}
record Source(string Id,string Path,bool Folder,List<string>? DestinationTokens=null);
class Destination{
    public string Volume{get;set;}="";public string Relative{get;set;}="";public string Token{get;set;}="";public string SelectedPath{get;set;}="";
    public DateTimeOffset? LastSuccess{get;set;} public DateTimeOffset? LastAttempt{get;set;} public string? Message{get;set;} public List<string> Errors{get;set;}=new();
}
record Entry(string SourceId,string SourcePath,string RelativePath,bool Directory,string? Hash,long Size,DateTime Modified,string? Codec=null);
record Snapshot(string Id,DateTimeOffset Created,List<Entry> Entries,List<string> Errors,string? Kind=null);
record SnapshotSummary(string DestinationToken,string DestinationPath,string Id,DateTimeOffset Created,int Files,int Errors,string Kind);
class Config{
    public List<Source> Sources{get;set;}=new();
    public List<Destination> Destinations{get;set;}=new();
    // Read v2's single-vault config without altering anything on disk until a mutation.
    public Destination? Destination{get;set;}
    public DateTimeOffset? LastSuccess{get;set;}public DateTimeOffset? LastAttempt{get;set;}public string? Message{get;set;}public List<string>? Errors{get;set;}
    public void Migrate(){
        if(Destination!=null&&!Destinations.Any(d=>d.Token==Destination.Token)){
            Destination.LastSuccess=LastSuccess;Destination.LastAttempt=LastAttempt;Destination.Message=Message;Destination.Errors=Errors??new();Destinations.Add(Destination);
        }
        Destination=null;LastSuccess=null;LastAttempt=null;Message=null;Errors=null;
    }
}
static class Native{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    internal static extern bool GetVolumeNameForVolumeMountPoint(string mount,StringBuilder name,int length);
}
