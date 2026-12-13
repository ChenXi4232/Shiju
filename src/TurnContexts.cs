using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Shiju;

internal static class TurnContexts
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Fragment(string Id,string Text);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Document(int Version,string Origin,string ThreadId,string TurnId,string Question,Fragment[] Fragments);

    static bool Bound(Note n)=>n.SourceKind=="codex"&&n.KeepContext&&!n.ContextUnavailable&&n.Origin!=null&&
        !string.IsNullOrWhiteSpace(n.ThreadId)&&!string.IsNullOrWhiteSpace(n.TurnId)&&!string.IsNullOrWhiteSpace(n.ItemId);
    internal static bool Eligible(Note n)=>Bound(n)&&(!string.IsNullOrWhiteSpace(n.Question)||!string.IsNullOrWhiteSpace(n.Context));
    internal static bool SameTurn(Note a,Note b)=>Eligible(a)&&Eligible(b)&&a.Origin==b.Origin&&a.ThreadId==b.ThreadId&&a.TurnId==b.TurnId;

    // UUID v5 over a fixed namespace and the three identity fields, never the transcript.
    internal static string Id(Note n)
    {
        var identity=JsonSerializer.SerializeToUtf8Bytes(new[]{n.Origin,n.ThreadId,n.TurnId},Vault.Json);
        byte[] digest=SHA1.HashData(Convert.FromHexString("b9979dd72cc44bdbbc6bee7971e04d55").Concat(identity).ToArray());
        digest[6]=(byte)((digest[6]&15)|0x50);digest[8]=(byte)((digest[8]&63)|0x80);
        return Convert.ToHexStringLower(digest.AsSpan(0,16));
    }
    internal static bool IsKey(string name)=>Regex.IsMatch(name,@"\A\.shiju/turn-[0-9a-f]{32}\.json\z");
    internal static string Key(string id)=>id is {Length:32}&&Regex.IsMatch(id,@"\A[0-9a-f]{32}\z")
        ?".shiju/turn-"+id+".json":throw new InvalidDataException("共享上下文编号无效。");
    internal static string CheckedKey(Note n)
    {
        if(!Bound(n)||Id(n)!=n.ContextRef)throw new InvalidDataException("卡片与共享上下文的来源不匹配。");
        return Key(n.ContextRef);
    }
    internal static Document Decode(string raw,Note n)
    {
        var doc=JsonSerializer.Deserialize<Document>(raw);
        if(doc==null||doc.Version!=1||doc.Origin!=n.Origin||doc.ThreadId!=n.ThreadId||doc.TurnId!=n.TurnId||
           doc.Question==null||doc.Fragments==null||doc.Fragments.Any(f=>f==null||f.Text==null||!Guid.TryParseExact(f.Id,"N",out _))||
           doc.Fragments.Select(f=>f.Id).Distinct().Count()!=doc.Fragments.Length)
            throw new InvalidDataException("共享上下文损坏或来源不一致。");
        return doc;
    }
    internal static Document Bind(Note n,Document? previous)
    {
        var doc=previous??new Document(1,n.Origin,n.ThreadId,n.TurnId,n.Question,[]);
        if(doc.Question==""&&n.Question!="")doc=doc with{Question=n.Question};
        // Legacy captures may have clipped the question differently. Keep that variant
        // inline on its own card instead of changing another card's original question.
        n.SharedQuestion=n.Question!=""&&n.Question==doc.Question;
        if(n.Context!="")
        {
            var part=doc.Fragments.FirstOrDefault(x=>x.Text==n.Context);
            if(part==null)
            {
                part=new Fragment(Guid.NewGuid().ToString("N"),n.Context);
                doc=doc with{Fragments=[..doc.Fragments,part]};
            }
            n.ContextPart=part.Id;
        }
        return doc;
    }
    internal static void Restore(Note n,Document doc)
    {
        var question=n.SharedQuestion?doc.Question:n.Question;
        var body=n.ContextPart==""?"":doc.Fragments.FirstOrDefault(p=>p.Id==n.ContextPart)?.Text;
        if(doc.Origin!=n.Origin||doc.ThreadId!=n.ThreadId||doc.TurnId!=n.TurnId||body==null||n.ContextPart!=""&&body==""||
            n.SharedQuestion&&question==""||n.Question!=""&&question!=n.Question||n.Context!=""&&body!=n.Context||
            string.IsNullOrWhiteSpace(body)&&string.IsNullOrWhiteSpace(question))
            throw new InvalidDataException("卡片引用的上下文缺失或与原文冲突。");
        n.Question=question;n.Context=body;
    }
    internal static string ForBackup(Document doc,IEnumerable<Note> notes)
    {
        var keep=notes.Select(n=>n.ContextPart).ToHashSet(StringComparer.Ordinal);
        return JsonSerializer.Serialize(doc with{
            Question=notes.Any(n=>n.SharedQuestion)?doc.Question:"",
            Fragments=doc.Fragments.Where(f=>keep.Contains(f.Id)).ToArray()
        },Vault.Json);
    }
}

internal sealed partial class Vault
{
    sealed record TurnSnapshot(TurnContexts.Document Data,DateTime Time,long Length);
    readonly Dictionary<string,TurnSnapshot> turns=new(StringComparer.Ordinal);
    const string BadTurn="原卡片的共享上下文缺失或损坏，请恢复原文件并重新打开资料库。";
    string LocalTurnPath(string key)
    {
        if(!TurnContexts.IsKey(key))throw new InvalidDataException("共享上下文路径无效。");
        string path=Path.Combine(Root,".shiju",Path.GetFileName(key));
        if(File.GetAttributes(Path.GetDirectoryName(path)!).HasFlag(FileAttributes.ReparsePoint)||
           new FileInfo(path).LinkTarget!=null||Directory.Exists(path))
            throw new IOException("共享上下文路径包含链接或目录，操作已停止。");
        return path;
    }
    void CheckTurn(string key,TurnSnapshot? prior)
    {
        if(Remote!=null)return;
        var file=new FileInfo(LocalTurnPath(key));
        if(prior==null?file.Exists:!file.Exists||file.LastWriteTimeUtc!=prior.Time||file.Length!=prior.Length)
            throw new IOException("共享上下文已在其他窗口修改，请刷新后重试。");
    }
    TurnSnapshot? LoadTurn(string key,Note n)
    {
        if(turns.TryGetValue(key,out var prior))return prior;
        string raw;DateTime time=default;long length=0;
        if(Remote!=null)
        {
            if(!remoteFiles.TryGetValue(key,out var entry))return null;
            raw=entry.Text;
        }
        else
        {
            var file=new FileInfo(LocalTurnPath(key));
            if(!file.Exists)return null;
            time=file.LastWriteTimeUtc;length=file.Length;
            raw=File.ReadAllText(file.FullName);
        }
        return turns[key]=new(TurnContexts.Decode(raw,n),time,length);
    }
    void RestoreTurn(Note n)
    {
        if(n.ContextRef==""&&n.ContextPart==""&&!n.SharedQuestion)return;
        try
        {
            string key=TurnContexts.CheckedKey(n);
            TurnContexts.Restore(n,LoadTurn(key,n)?.Data??throw new InvalidDataException(BadTurn));
        }
        catch(Exception e) when(e is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            n.ContextUnavailable=true;Skipped++;
        }
    }

    // One batch builds an immutable replacement per turn. Multiple cards in the same
    // transfer see each other's new fragments before any file is published.
    sealed class TurnBatch(Vault book)
    {
        internal readonly Dictionary<string,TurnContexts.Document> Changes=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,string> Reads=new(StringComparer.Ordinal);
        readonly HashSet<string> observed=new(StringComparer.Ordinal);
        void Observe(string key)
        {
            if(!observed.Add(key))return;
            if(book.Remote==null)book.CheckTurn(key,book.turns.GetValueOrDefault(key));
            else if(book.remoteFiles.TryGetValue(key,out var file))Reads[key]=file.Version;
        }
        internal void Prepare(Note n)
        {
            var old=book.Notes.FirstOrDefault(x=>x.Id==n.Id);
            if(n.ContextUnavailable||old?.ContextUnavailable==true)throw new IOException(BadTurn);
            if(old is {ContextRef.Length:>0})Observe(TurnContexts.Key(old.ContextRef));
            n.ContextRef=n.ContextPart="";n.SharedQuestion=false;
            if(!n.KeepContext){n.Question=n.Context="";return;}
            if(!TurnContexts.Eligible(n))return;
            n.ContextRef=TurnContexts.Id(n);
            var key=TurnContexts.Key(n.ContextRef);
            var prior=Changes.GetValueOrDefault(key)??book.LoadTurn(key,n)?.Data;
            if(prior==null&&book.Notes.Any(other=>other.ContextUnavailable&&other.ContextRef==n.ContextRef))
                throw new IOException(BadTurn);
            Observe(key);
            var doc=TurnContexts.Bind(n,prior);
            if(!ReferenceEquals(prior,doc))Changes[key]=doc;
        }
        internal void Verify()
        {
            foreach(var key in observed)book.CheckTurn(key,book.turns.GetValueOrDefault(key));
        }
        internal void Publish()
        {
            foreach(var (key,doc) in Changes)
            {
                if(book.Remote!=null)book.turns[key]=new(doc,default,0);
                else
                {
                    var file=new FileInfo(book.LocalTurnPath(key));
                    book.turns[key]=new(doc,file.LastWriteTimeUtc,file.Length);
                }
            }
        }
    }
    void WriteWithTurn(Note n,Action save)
    {
        var batch=new TurnBatch(this);
        batch.Prepare(n);
        if(batch.Changes.Count==0){save();return;}
        var (key,doc)=batch.Changes.Single();
        var path=LocalTurnPath(key);
        var original=File.Exists(path)?File.ReadAllText(path):null;
        batch.Verify();
        Put(path,JsonSerializer.Serialize(doc,Json));
        try{save();}
        catch
        {
            if(original==null)File.Delete(path);else Put(path,original);
            if(turns.TryGetValue(key,out var prior))turns[key]=prior with{Time=File.GetLastWriteTimeUtc(path)};
            throw;
        }
        batch.Publish();
    }
}
