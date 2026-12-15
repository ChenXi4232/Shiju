using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using System.IO.Compression;
using System.Globalization;

namespace Shiju;

internal sealed class Note
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? ReplyTime { get; set; }
    public string SourceKind {get;set;}="codex";
    public string Revision {get;set;}="";
    public Dictionary<string,SourceMark> Imports {get;set;}=[];
    public string ThreadId { get; set; } = "";
    public string Origin { get; set; } = "";
    public string ChatUri { get; set; } = "";
    public string TurnId { get; set; } = "";
    public string ItemId { get; set; } = "";
    public string ContextRef {get;set;}="";
    public string ContextPart {get;set;}="";
    public bool SharedQuestion {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool FullTurn {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int Occurrence {get;set;}
    public int QuoteStart {get;set;}=-1;
    public int QuoteLength {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? QuestionPart {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public DisplayGap[]? QuoteFormatting {get;set;}
    [JsonIgnore] public bool ContextUnavailable {get;set;}
    public string ChatTitle { get; set; } = "";
    public string ProjectId { get; set; } = "inbox";
    public string Title { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public List<string> Links { get; set; } = [];
    public bool Starred { get; set; }
    public bool Deleted { get; set; }
    public bool KeepContext { get; set; } = true;
    public string Model { get; set; } = "";
    public string Effort { get; set; } = "low";
    public string State { get; set; } = "本地";
    public string Error { get; set; } = "";
    public int Limit { get; set; } = 3000;
    public long? LastTokens { get; set; }
    public string LastService { get; set; } = "";
    public int? BackgroundHistoryCount { get; set; }
    public bool BackgroundFromSnapshot { get; set; }
    [JsonIgnore] public string Quote { get; set; } = "";
    [JsonIgnore] public string Thought { get; set; } = "";
    [JsonIgnore] public string Question { get; set; } = "";
    [JsonIgnore] public string Context { get; set; } = "";
    [JsonIgnore] public string Background { get; set; } = "";
    [JsonIgnore] public string Insight { get; set; } = "";
    [JsonIgnore] public string FileName { get; set; } = "";
    [JsonIgnore] public DateTime WriteTime { get; set; }
    [JsonIgnore] public bool IsAntigravity=>SourceKind=="antigravity";
    [JsonIgnore] public bool ManualContext=>SourceKind=="chatgpt"||IsAntigravity&&!FullTurn;
    [JsonIgnore] public string Link => SourceKind=="chatgpt"?ChatLinks.CleanWeb(ChatUri):SourceKind=="codex"&&Guid.TryParse(ThreadId,out var tid)
        ? (ChatUri!="" && ChatLinks.ThreadFrom(ChatUri)==ThreadId && ChatLinks.IsChatLink(ChatUri) ? ChatUri : "codex://threads/"+tid) : "";
    public Note Copy()
    {
        Note n = (Note)MemberwiseClone();
        n.Tags = [.. Tags]; n.Links = [.. Links]; n.Imports=new(Imports);
        return n;
    }
    public static string Short(string s, int max = 30)
    {
        var compact = Regex.Replace(s.Trim(), @"\s+", " ");
        if (compact.Length <= max) return compact;
        if (char.IsHighSurrogate(compact[max-1])) max--;
        return compact[..max] + "…";
    }
}

internal sealed class Settings
{
    // Missing Service in 1.0–1.2 means the existing CLI configuration.
    public string Service { get; set; } = Ai.Cli;
    public string ChatModel { get; set; } = "";
    public string ChatEffort { get; set; } = "low";
    public bool ChatAuto { get; set; }
    public string AutoAccount { get; set; } = "";
    public Shelf? Unified {get;set;}
    public List<RemoteProfile> Servers {get;set;}=[];
    public Dictionary<string,Dictionary<string,string>> OtherMappings {get;set;}=[];
    public bool HideGuide { get; set; }
    public bool Compact { get; set; } = true;
    public bool ShowTokens { get; set; } = true;
    [JsonIgnore] public string ActiveModel=>Service==Ai.Chat?ChatModel:Model;
    [JsonIgnore] public string ActiveEffort=>Service==Ai.Chat?ChatEffort:Effort;
    [JsonIgnore] public bool Automatic=>Service==Ai.Chat?ChatAuto&&PlanLogin.ActiveKey!=""&&AutoAccount==PlanLogin.ActiveKey:Service==Ai.Cli&&AutoAI;
    public int HistoryRounds { get; set; } = 2;
    public string BackgroundPrompt { get; set; } = BackgroundPolicy.DefaultPrompt;
    public bool UseThought { get; set; } = true;
    public string VaultPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "拾句资料库");
    public string Hotkey { get; set; } = "Ctrl+Alt+J";
    public string Model { get; set; } = "";
    public string Effort { get; set; } = "low";
    public int Limit { get; set; } = 3000;
    public bool AutoAI { get; set; } = true;
    public bool Keep { get; set; } = true;
    public bool Dark { get; set; }
    public Dictionary<string,string> Mappings { get; set; } = [];
    public RemoteProfile? LastRemote { get; set; }
    public bool UseRemote { get; set; }
    public static string Home => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Shiju");
    public static Settings Load()
    {
        string file = Path.Combine(Home,"settings.json");
        return File.Exists(file) ? Parse(File.ReadAllText(file)) : Fresh();
    }
    internal static Settings Fresh()=>new(){Service=Ai.Chat,AutoAI=false};
    internal static Settings Parse(string text)
    {
        var settings=JsonSerializer.Deserialize<Settings>(text)??Fresh();
        if(settings.Service is not (Ai.Cli or Ai.Chat or Ai.Off))settings.Service=Ai.Off;
        settings.Servers??=[];settings.OtherMappings??=[];
        if(settings.LastRemote is {} last&&!settings.Servers.Any(x=>x.Alias==last.Alias))settings.Servers.Add(last);
        return settings;
    }
    public void Save() => Vault.Put(Path.Combine(Home,"settings.json"),JsonSerializer.Serialize(this,Vault.Json));
}

internal sealed record Project(string Id, string Name, string Folder);
internal sealed partial class Vault : IDisposable
{
    public static readonly JsonSerializerOptions Json = new() { Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public readonly string Root;
    public readonly List<Note> Notes = [];
    public readonly List<Project> Projects;
    public readonly SearchIndex Search;
    public int Skipped { get; private set; }
    private string Catalog => Path.Combine(Root,".shiju","projects.json");
    public static void Put(string path,string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + "."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllText(tmp,text,new UTF8Encoding(false)); File.Move(tmp,path,true); }
        finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
    public Vault(string root, string cache)
    {
        Root = Path.GetFullPath(root);
        storageKey=Root;
        var first = new Project("inbox","收件箱","收件箱");
        if (!File.Exists(Catalog))
        {
            if (Directory.Exists(Root) && Directory.EnumerateFileSystemEntries(Root).Any())
                throw new IOException("请打开包含 .shiju 的资料库根目录，或选择一个空文件夹新建资料库。");
            Put(Catalog, JsonSerializer.Serialize(new[]{first},Json));
        }
        catalogTime=File.GetLastWriteTimeUtc(Catalog);
        Projects = JsonSerializer.Deserialize<List<Project>>(File.ReadAllText(Catalog)) ?? [];
        if (!Projects.Contains(first) || Projects.Any(p=>string.IsNullOrWhiteSpace(p.Name)||p.Folder!=Safe(p.Folder)||p.Folder is ".shiju" or "回收站" ||
            (p.Id!="inbox"&&!Guid.TryParseExact(p.Id,"N",out _))) ||
            Projects.Select(p=>p.Id).Distinct().Count()!=Projects.Count)
            throw new InvalidDataException("项目列表格式无效，请检查资料库。");
        foreach (string dir in Projects.Select(p=>p.Folder).Append("回收站").Distinct())
        {
            string folder = Path.Combine(Root,dir);
            if(!Directory.Exists(folder)) continue;
            if(File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)){ Skipped++; continue; }
            foreach(string path in Directory.EnumerateFiles(folder,"*.md"))
            {
                try
                {
                    if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
                    Note n=Read(path);
                    if(Notes.Any(x=>x.Id==n.Id)) throw new InvalidDataException();
                    RestoreTurn(n);
                    if(n.State=="整理中") { n.State="待整理"; n.Error="上次整理中断，点击重新整理。"; }
                    Notes.Add(n);
                }
                catch { Skipped++; }
            }
        }
        Search=new SearchIndex(cache==":memory:"?cache:Path.Combine(cache,"search.sqlite"));
        Search.Rebuild(Notes);
    }
    public string ProjectName(string id) => Projects.Find(x=>x.Id==id)?.Name??"收件箱";
    private static string Safe(string name)
    {
        string s = string.Concat(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)||"<>:\"/\\|?*".Contains(c)||char.IsControl(c)?'＿':c)).Trim().TrimEnd('.').Trim();
        if(s.Length==0 || Regex.IsMatch(s,@"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)",RegexOptions.IgnoreCase)) s="_"+s;
        return Note.Short(s,52).TrimEnd('.').Trim();
    }
    public Project GetOrCreate(string name)
    {
        name = name.Trim();
        if(name.Length==0) return Projects[0];
        if(name.Length>60 || name.Contains('\n') || name.Contains('\r')) throw new IOException("项目名请使用 1–60 个字符。");
        var existing=Projects.Find(x=>x.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
        if(existing!=null) return existing;
        var id=Guid.NewGuid().ToString("N");
        string folder=Safe(name);
        if(Projects.Any(p=>p.Folder.Equals(folder,StringComparison.OrdinalIgnoreCase)) || folder.Equals(".shiju",StringComparison.OrdinalIgnoreCase) || folder=="回收站" || (Remote==null && Directory.Exists(Path.Combine(Root,folder))))
            folder=Note.Short(folder,40)+"-"+id[..6];
        var p = new Project(id,name,folder);
        WriteProjects(Projects.Append(p));
        Projects.Add(p);
        return p;
    }
    public string Suggest(string cwd,Settings settings)
    {
        if(string.IsNullOrWhiteSpace(cwd)) return "收件箱";
        if(Paths(settings).TryGetValue(MappingKey(cwd),out var mapped)&& Projects.Any(p=>p.Id==mapped))
            return ProjectName(mapped);
        if(Regex.IsMatch(cwd,@"[\\/]Documents[\\/]Codex[\\/]\d{4}-\d\d-\d\d[\\/]",RegexOptions.IgnoreCase))return "收件箱";
        var basename=Path.GetFileName(cwd.TrimEnd('\\','/'));
        return string.IsNullOrWhiteSpace(basename)?"收件箱":Note.Short(basename,48);
    }
    public void Rename(string id,string name)
    {
        name=name.Trim();
        if(id=="inbox"||name.Length is <1 or >60 || Projects.Any(p=>p.Id!=id&&p.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))throw new IOException("请填写未占用的项目名（1–60 个字符）。");
        int i=Projects.FindIndex(p=>p.Id==id);
        var copy=Projects.ToList(); copy[i]=Projects[i] with {Name=name};
        WriteProjects(copy);
        Projects[i]=copy[i];
    }
    public void Save(Note n)
    {
        if(Remote==null){WriteLocal(()=>SaveCore(n));return;}
        SaveCore(n);
    }
    void SaveCore(Note n)
    {
        n.Revision=Guid.NewGuid().ToString("N");
        var proj=Projects.Find(p=>p.Id==n.ProjectId)??Projects[0];
        string name=n.FileName!=""?Path.GetFileName(n.FileName):$"{n.Created:yyyy-MM-dd}-{Safe(Note.Short(n.Title,24))}-{n.Id[..10]}.md";
        if(Remote!=null)
        {
            StageNote(n,(n.Deleted?"回收站":proj.Folder)+"/"+name);
            return;
        }
        var folder=Path.Combine(Root,n.Deleted ? "回收站" : proj.Folder);
        Directory.CreateDirectory(folder);
        if(File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("目标目录为链接，未写入。");
        if(n.FileName!="" && (!File.Exists(n.FileName)||File.GetLastWriteTimeUtc(n.FileName)!=n.WriteTime))
            throw new IOException("这条摘录在外部有变动。请重新打开资料库再编辑，以保留外部修改。");
        string next=Path.Combine(folder,name);
        bool moving=!string.Equals(n.FileName,next,StringComparison.OrdinalIgnoreCase);
        if(moving && File.Exists(next)) throw new IOException("同名文件已存在，已保留原文件。");
        WriteWithTurn(n,()=>
        {
            Put(next,Format(n));
            if(moving && n.FileName!="")
            {
                try { File.Delete(n.FileName); }
                catch { File.Delete(next); throw; }
            }
        });
        n.FileName=next; n.WriteTime=File.GetLastWriteTimeUtc(next);
        int i=Notes.FindIndex(x=>x.Id==n.Id);
        if(i<0) Notes.Add(n); else Notes[i]=n;
        Search.Upsert(n);
    }
    public void ToggleLink(Note a, Note b)
    {
        if(a.Id==b.Id)return;
        bool linked=a.Links.Contains(b.Id)||b.Links.Contains(a.Id);
        var left=a.Copy(); var right=b.Copy();
        if(linked){left.Links.Remove(b.Id);right.Links.Remove(a.Id);}
        else{left.Links.Add(b.Id);right.Links.Add(a.Id);}
        Save(left);
        try { Save(right); }
        catch { a.WriteTime=left.WriteTime; Save(a); throw; }
    }
    private static readonly string[] Sections=["摘录原文","我的想法","AI 整理的背景","核心启发","原始问题","附近原文"];
    private static string Format(Note n)
    {
        // Older clients must skip v3 notes, or a save could discard their offsets.
        var doc=new StringBuilder(n.FullTurn?"---\nshiju: 3\n":n.ContextRef==""?"---\nshiju: 1\n":"---\nshiju: 2\n");
        var metadata=n;
        if(n.FullTurn&&n.Title==Note.Short(n.Quote)){metadata=n.Copy();metadata.Title="";}
        foreach(var p in JsonSerializer.SerializeToElement(metadata,Json).EnumerateObject())
            doc.Append(p.Name).Append(": ").Append(p.Value.GetRawText()).Append('\n');
        doc.Append("---\n\n# ").Append(metadata.Title==""?"本轮摘录":Note.Short(metadata.Title,120)).Append("\n\n");
        var parts=new[]{n.FullTurn?"":n.Quote,n.Thought,n.Background,n.Insight,n.KeepContext&&!n.SharedQuestion&&!n.FullTurn?n.Question:"",
            n.KeepContext&&n.ContextRef==""?n.Context:""};
        for(int i=0;i<parts.Length;i++)
        {
            var s=parts[i].Replace("\r\n","\n").Replace("\r","\n").Replace("<!-- shiju:","<!-- shiju-escape:");
            if(i==0) s="> "+s.Replace("\n","\n> ");
            doc.Append("<!-- shiju:").Append(i).Append(" -->\n## ").Append(Sections[i]).Append("\n\n").Append(s).Append("\n\n");
        }
        doc.Append("<!-- shiju:end -->\n## 来源\n\n").Append(n.Created.ToString("yyyy-MM-dd HH:mm zzz"));
        if(n.FullTurn)doc.Append($" · 本轮回复 [{n.QuoteStart}, {n.QuoteStart+n.QuoteLength})");
        if(n.Link!="") doc.Append(" · [打开原聊天](").Append(n.Link).Append(")");
        if(n.ContextRef!="")doc.Append(" · [查看本轮上下文](../").Append(TurnContexts.Key(n.ContextRef)).Append(")");
        return doc.Append('\n').ToString();
    }
    private static Note Read(string path)
    {
        var note=Parse(File.ReadAllText(path),path);
        note.WriteTime=File.GetLastWriteTimeUtc(path);
        return note;
    }
    private static Note Parse(string text,string path)
    {
        string doc=text.Replace("\r\n","\n");
        int end=doc.IndexOf("\n---\n",StringComparison.Ordinal);
        bool full=doc.StartsWith("---\nshiju: 3\n",StringComparison.Ordinal);
        bool shared=full||doc.StartsWith("---\nshiju: 2\n",StringComparison.Ordinal);
        if(end<0||!shared&&!doc.StartsWith("---\nshiju: 1\n",StringComparison.Ordinal)) throw new InvalidDataException();
        var meta=doc[4..end].Split('\n').Select(l=>l.Split(": ",2)).Where(p=>p.Length==2);
        var n=JsonSerializer.Deserialize<Note>("{"+string.Join(',',meta.Select(p=>JsonSerializer.Serialize(p[0])+":"+p[1]))+"}")!;
        if(full!=n.FullTurn||n.ContextRef==null||n.ContextPart==null||shared&&n.ContextRef=="")throw new InvalidDataException("缺少共享上下文编号。");
        if(!Guid.TryParseExact(n.Id,"N",out _)||n.Imports==null||n.Imports.Any(k=>k.Value==null)||n.Links==null||n.Tags==null||n.Title==null) throw new InvalidDataException();
        string[] parts=new string[Sections.Length];
        for(int i=0;i<parts.Length;i++)
        {
            var marker=$"<!-- shiju:{i} -->\n## {Sections[i]}\n\n";
            int start=doc.IndexOf(marker,end,StringComparison.Ordinal);
            if(start<0)throw new InvalidDataException();
            start+=marker.Length;
            end=doc.IndexOf("\n\n<!-- shiju:",start,StringComparison.Ordinal);
            if(end<0)throw new InvalidDataException();
            parts[i]=doc[start..end].Replace("<!-- shiju-escape:","<!-- shiju:");
        }
        n.Quote=Regex.Replace(parts[0],@"(?m)^> ",""); n.Thought=parts[1]; n.Background=parts[2];
        n.Insight=parts[3]; n.Question=parts[4]; n.Context=parts[5];
        n.FileName=path;
        return n;
    }
    public void Export(string zip)
    {
        if(Notes.Any(n=>n.ContextUnavailable))throw new IOException(BadTurn);
        if(Remote==null&&(File.GetLastWriteTimeUtc(Catalog)!=catalogTime||
            Notes.Any(n=>File.GetLastWriteTimeUtc(n.FileName)!=n.WriteTime)))
            throw new IOException("导出前资料库有变动，请重新打开资料库后再试。");
        var shared=Notes.Where(n=>n.ContextRef!="").GroupBy(TurnContexts.CheckedKey).ToArray();
        foreach(var group in shared)
        {
            if(!turns.TryGetValue(group.Key,out var prior))throw new IOException(BadTurn);
            CheckTurn(group.Key,prior);
        }
        using var archive=new ZipArchive(new FileStream(zip,FileMode.CreateNew,FileAccess.Write),ZipArchiveMode.Create);
        foreach(var group in shared)
        {
            using var output=archive.CreateEntry(group.Key).Open();
            output.Write(Encoding.UTF8.GetBytes(TurnContexts.ForBackup(turns[group.Key].Data,group)));
        }
        if(Remote!=null)
        {
            foreach(var (name,file) in remoteFiles)
            {
                if(TurnContexts.IsKey(name))continue;
                using var entry=archive.CreateEntry(name).Open();
                entry.Write(Encoding.UTF8.GetBytes(file.Text));
            }
            return;
        }
        foreach(var path in Notes.Select(n=>n.FileName).Prepend(Catalog))
            archive.CreateEntryFromFile(path,Path.GetRelativePath(Root,path).Replace('\\','/'));
    }
    public static string Import(string zip,string parent)
    {
        string target=Path.GetFullPath(Path.Combine(parent,"拾句资料库-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")));
        if(Directory.Exists(target))throw new IOException("目标文件夹已存在。");
        using var archive=ZipFile.OpenRead(zip);
        if(archive.GetEntry(".shiju/projects.json")==null)throw new InvalidDataException("未找到拾句资料库目录。");
        // Do not publish an incomplete library when a sidecar is absent from the ZIP.
        string staging=target+".import-"+Guid.NewGuid().ToString("N");
        if(Directory.Exists(staging))throw new IOException("临时导入目录已存在。");
        try
        {
            ExtractArchive(archive,staging);
            Directory.Move(staging,target);
            return target;
        }
        finally
        {
            if(Path.GetDirectoryName(staging)==Path.GetDirectoryName(target)&&Directory.Exists(staging)&&
                !File.GetAttributes(staging).HasFlag(FileAttributes.ReparsePoint))Directory.Delete(staging,true);
        }
    }
    static void ExtractArchive(ZipArchive archive,string folder)
    {
        var references=new List<Note>();
        foreach(var e in archive.Entries)
        {
            if(e.FullName!=".shiju/projects.json"&&!e.FullName.EndsWith(".md",StringComparison.OrdinalIgnoreCase))continue;
            string[] parts=e.FullName.Split('/');
            if(parts.Length!=2 || parts.Any(p=>p is "" or "." or ".." || p.IndexOfAny(Path.GetInvalidFileNameChars())>=0))throw new InvalidDataException();
            string dest=Path.GetFullPath(Path.Combine(folder,parts[0],parts[1]));
            if(!dest.StartsWith(folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            e.ExtractToFile(dest,false);
            if(e.FullName.EndsWith(".md",StringComparison.OrdinalIgnoreCase))
            {
                var text=File.ReadAllText(dest);
                if(text.Contains("\nContextRef: ",StringComparison.Ordinal)||text.StartsWith("---\nshiju: 2\n",StringComparison.Ordinal)||text.StartsWith("---\nshiju: 3\n",StringComparison.Ordinal))
                {
                    var note=Parse(text,dest);
                    if(note.ContextRef!=""||note.SharedQuestion||note.ContextPart!="")references.Add(note);
                }
            }
        }
        foreach(var group in references.GroupBy(TurnContexts.CheckedKey))
        {
            var entry=archive.GetEntry(group.Key)??throw new InvalidDataException(BadTurn);
            using var reader=new StreamReader(entry.Open());
            var doc=TurnContexts.Decode(reader.ReadToEnd(),group.First());
            foreach(var note in group)TurnContexts.Restore(note,doc);
            Put(Path.Combine(folder,group.Key),TurnContexts.ForBackup(doc,group));
        }
    }
    public void Dispose(){pipe?.Dispose();Search.Dispose();}
}
