using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Shiju;

// Only formatting differences between a rendered selection and the Markdown source.
// Ordinary selections need no patch and store only a range in the shared answer.
internal sealed record DisplayGap(int At,int Remove,string Insert);

internal static class TurnAnchor
{
    static bool Decoration(char c)=>char.IsWhiteSpace(c)||"*_~#>[]\u0060\u200b".Contains(c);
    static bool Range(string text,int start,int length)=>start>=0&&length>0&&start<=text.Length-length&&
        !char.IsLowSurrogate(text[start])&&!char.IsHighSurrogate(text[start+length-1]);

    public static bool Attach(Note note,string question,string answer,int start,int length,int occurrence)
    {
        if(!note.KeepContext||note.SourceKind is not ("codex" or "antigravity")||note.TurnId==""||note.ItemId==""||note.ThreadId==""||
           occurrence<0||string.IsNullOrWhiteSpace(note.Quote)||!Range(answer,start,length))return false;
        var original=answer.AsSpan(start,length);
        var quote=note.Quote;
        List<DisplayGap>? gaps=null;
        if(!original.SequenceEqual(quote.AsSpan()))
        {
            int i=0,j=0;
            while(i<length||j<quote.Length)
            {
                if(i<length&&j<quote.Length&&original[i]==quote[j]){i++;j++;continue;}
                int a=i,b=j;
                while(i<length&&Decoration(original[i]))i++;
                while(j<quote.Length&&Decoration(quote[j]))j++;
                if(i==a&&j==b)return false;
                (gaps??=[]).Add(new(a,i-a,quote[b..j]));
            }
        }
        note.QuoteFormatting=gaps?.ToArray();
        note.FullTurn=true;note.Question=question;note.Context=answer;
        note.QuoteStart=start;note.QuoteLength=length;note.Occurrence=occurrence;
        return true;
    }

    public static string Read(Note note,string answer)
    {
        if(!Range(answer,note.QuoteStart,note.QuoteLength)||note.Occurrence<0)
            throw new InvalidDataException("原文定位已超出本轮回复。");
        string raw=answer.Substring(note.QuoteStart,note.QuoteLength);
        if(note.QuoteFormatting==null)return raw;
        int written=0;
        var result=new StringBuilder();
        foreach(var gap in note.QuoteFormatting)
        {
            if(gap==null||gap.Insert==null||gap.At<written||gap.Remove<0||gap.At>raw.Length-gap.Remove||
                !raw.Substring(gap.At,gap.Remove).All(Decoration)||!gap.Insert.All(Decoration))
                throw new InvalidDataException("摘录排版定位无效。");
            result.Append(raw,written,gap.At-written).Append(gap.Insert);
            written=gap.At+gap.Remove;
        }
        return result.Append(raw,written,raw.Length-written).ToString();
    }
}

internal static class TurnContexts
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Fragment(string Id,string Text);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record Document(int Version,string Origin,string ThreadId,string TurnId,string Question,Fragment[] Fragments);

    static bool Bound(Note n)=>(n.SourceKind=="codex"||n.IsAntigravity&&n.FullTurn)&&n.KeepContext&&!n.ContextUnavailable&&n.Origin!=null&&
        !string.IsNullOrWhiteSpace(n.ThreadId)&&!string.IsNullOrWhiteSpace(n.TurnId)&&!string.IsNullOrWhiteSpace(n.ItemId);
    internal static bool Eligible(Note n)=>Bound(n)&&(!string.IsNullOrWhiteSpace(n.Question)||!string.IsNullOrWhiteSpace(n.Context));
    internal static bool SameTurn(Note a,Note b)=>Eligible(a)&&Eligible(b)&&a.SourceKind==b.SourceKind&&a.Origin==b.Origin&&a.ThreadId==b.ThreadId&&a.TurnId==b.TurnId;

    // UUID v5 over a fixed namespace and the three identity fields, never the transcript.
    internal static string Id(Note n)
    {
        // Preserve existing Codex keys while keeping other clients in distinct namespaces.
        string[] fields=n.IsAntigravity?[n.SourceKind,n.Origin,n.ThreadId,n.TurnId]:[n.Origin,n.ThreadId,n.TurnId];
        var identity=JsonSerializer.SerializeToUtf8Bytes(fields,Vault.Json);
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
        // The same file can already contain legacy slices. Append new versions,
        // never rebase old offsets onto an edited or still-growing answer.
        string Store(string value)
        {
            var part=doc.Fragments.FirstOrDefault(x=>x.Text==value);
            if(part==null)
            {
                part=new Fragment(Guid.NewGuid().ToString("N"),value);
                doc=doc with{Fragments=[..doc.Fragments,part]};
            }
            return part.Id;
        }
        n.SharedQuestion=n.Question!=""&&n.Question==doc.Question;
        if(n.SharedQuestion)n.Question=doc.Question;
        if(n.FullTurn)
        {
            if(TurnAnchor.Read(n,n.Context)!=n.Quote)throw new InvalidDataException("原句与本轮回复的定位不符，已停止保存。");
            if(!n.SharedQuestion&&n.Question!="")n.QuestionPart=Store(n.Question);
        }
        if(n.Context!="")
        {
            n.ContextPart=Store(n.Context);
            n.Context=doc.Fragments.First(x=>x.Id==n.ContextPart).Text;
        }
        return doc;
    }
    internal static void Restore(Note n,Document doc)
    {
        if(n.QuestionPart!=null&&(!n.FullTurn||n.SharedQuestion)||n.FullTurn&&n.ContextPart=="")
            throw new InvalidDataException("问答引用无效。");
        var question=n.SharedQuestion?doc.Question:n.QuestionPart==null?n.Question:
            doc.Fragments.FirstOrDefault(p=>p.Id==n.QuestionPart)?.Text??throw new InvalidDataException("本轮提问已缺失。");
        var body=n.ContextPart==""?"":doc.Fragments.FirstOrDefault(p=>p.Id==n.ContextPart)?.Text;
        if(doc.Origin!=n.Origin||doc.ThreadId!=n.ThreadId||doc.TurnId!=n.TurnId||body==null||n.ContextPart!=""&&body==""||
            n.SharedQuestion&&question==""||n.Question!=""&&question!=n.Question||n.Context!=""&&body!=n.Context||
            string.IsNullOrWhiteSpace(body)&&string.IsNullOrWhiteSpace(question))
            throw new InvalidDataException("卡片引用的上下文缺失或与原文冲突。");
        if(n.FullTurn)
        {
            string quote=TurnAnchor.Read(n,body);
            if(string.IsNullOrWhiteSpace(quote)||n.Quote!=""&&n.Quote!=quote)
                throw new InvalidDataException("原句与本轮回复不符。");
            n.Quote=quote;
            if(n.Title=="")n.Title=Note.Short(quote);
        }
        n.Question=question;n.Context=body;
    }
    internal static string ForBackup(Document doc,IEnumerable<Note> notes)
    {
        var keep=notes.SelectMany(n=>new[]{n.ContextPart,n.QuestionPart}).ToHashSet(StringComparer.Ordinal);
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
            if(n.Title=="")n.Title="无法读取原句 · 请恢复共享问答";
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
            n.ContextRef=n.ContextPart="";n.SharedQuestion=false;n.QuestionPart=null;
            if(!n.KeepContext)
            {
                n.Question=n.Context="";n.FullTurn=false;n.QuoteStart=-1;n.QuoteLength=0;n.QuoteFormatting=null;
                return;
            }
            if(n.FullTurn&&!TurnContexts.Eligible(n))throw new InvalidDataException("无法写入未绑定的本轮问答。");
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
