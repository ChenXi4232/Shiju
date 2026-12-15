namespace Shiju;

// A read-only, user-requested snapshot. No agent APIs, background watcher or hooks.
internal sealed record AntigravityMatch(string Conversation,string Surface,int Step,string Question,string Reply,
    DateTimeOffset? Time,int Start,int Length,int Occurrence)
{
    internal void Attach(Note note)
    {
        if(!note.IsAntigravity||note.ThreadId!=Conversation)
            throw new IOException("对话已更改，请重新匹配本机问答。");
        note.KeepContext=true;
        note.TurnId=Surface+":"+Step;
        note.ItemId="answer";
        note.ReplyTime=Time;
        note.ChatTitle=Note.Short(Question,66);
        if(!TurnAnchor.Attach(note,Question,Reply,Start,Length,Occurrence))
            throw new IOException("原句与已选问答不一致，请重新匹配或改为直接摘录。");
    }
}

internal static class AntigravityTranscript
{
    const int FileBytes=4*1024*1024, MaxText=250_000, MaxChoices=12;
    internal static string ConversationId(string? input)
    {
        if(string.IsNullOrWhiteSpace(input))return "";
        if(Guid.TryParseExact(input.Trim(),"D",out var value)&&value!=Guid.Empty)return value.ToString("D");
        throw new IOException("请输入 Antigravity 的 UUID 格式对话 ID，或将此项留空。");
    }

    internal static List<AntigravityMatch> Find(string gemini,string id,string quote,CancellationToken ct)
    {
        id=ConversationId(id);
        if(string.IsNullOrWhiteSpace(quote))throw new IOException("请先选中或粘贴摘录原句。");
        var result=new List<AntigravityMatch>();
        // Only the known transcript names, never the conversation database, artifacts, or arbitrary paths.
        var files=new List<(FileInfo File,string Surface,string Id)>();
        foreach(string surface in new[]{"antigravity","antigravity-ide"})
        {
            try
            {
                if(!PlainDirectory(gemini)||!PlainDirectory(Path.Combine(gemini,surface)))continue;
                var brain=Path.Combine(gemini,surface,"brain");
                if(!PlainDirectory(brain))continue;
                IEnumerable<string> dirs=id!=""?[Path.Combine(brain,id)]:Directory.EnumerateDirectories(brain);
                foreach(string dir in dirs)
                {
                    ct.ThrowIfCancellationRequested();
                    if(!Guid.TryParseExact(Path.GetFileName(dir),"D",out var key)||key==Guid.Empty)continue;
                    string generated=Path.Combine(dir,".system_generated"),logs=Path.Combine(generated,"logs");
                    if(!PlainDirectory(dir)||!PlainDirectory(generated)||!PlainDirectory(logs))continue;
                    foreach(string name in new[]{"transcript_full.jsonl","transcript.jsonl"})
                    {
                        var file=new FileInfo(Path.Combine(logs,name));
                        if(!file.Exists||file.Attributes.HasFlag(FileAttributes.ReparsePoint)||file.Length==0)continue;
                        files.Add((file,surface,key.ToString("D")));
                        break;
                    }
                }
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){ }
        }
        foreach(var item in files.OrderByDescending(f=>f.File.LastWriteTimeUtc).Take(12))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // Read a bounded suffix even for a long-running conversation. A partial first
                // record cannot start a turn. Ignore an incomplete final write.
                using var file=new FileStream(item.File.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                int length=(int)Math.Min(file.Length,FileBytes);
                file.Position=file.Length-length;
                bool cut=file.Position>0;
                byte[] bytes=new byte[length];
                file.ReadExactly(bytes);
                int start=cut?Array.IndexOf(bytes,(byte)'\n')+1:0;
                if(cut&&start==0)continue;
                string rows=Encoding.UTF8.GetString(bytes,start,length-start).TrimStart('\uFEFF');
                var hits=Parse(rows,item.Id,item.Surface,quote,ct);
                result.AddRange(hits.Take(MaxChoices-result.Count));
                if(result.Count>=MaxChoices)break;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){ }
        }
        return result;
    }

    static bool PlainDirectory(string path)
    {
        var folder=new DirectoryInfo(path);
        return folder.Exists&&!folder.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    // The JSONL schema may change. Accept only completed explicit prompts and model text.
    // In particular, never stringify an event or import thinking, tool arguments, or results.
    static string Text(JsonElement row,string field)=>
        row.TryGetProperty(field,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()!:"";
    static string Prompt(string content)
    {
        const string open="<USER_REQUEST>",close="</USER_REQUEST>";
        int begin=content.IndexOf(open,StringComparison.Ordinal);
        if(begin>=0)
        {
            int end=content.IndexOf(close,begin+open.Length,StringComparison.Ordinal);
            return end<0?"":content[(begin+open.Length)..end].Trim();
        }
        int marker=content.IndexOf("<ADDITIONAL_METADATA>",StringComparison.Ordinal);
        return (marker<0?content:content[..marker]).Trim();
    }

    static List<AntigravityMatch> Parse(string rows,string id,string surface,string quote,CancellationToken ct)
    {
        var results=new List<AntigravityMatch>();
        var answer=new StringBuilder();
        string question="";
        int step=-1;
        var segments=new List<(int End,DateTimeOffset? Time)>();
        void Finish()
        {
            if(question!=""&&answer.Length>0)
            {
                string reply=answer.ToString();
                int occurrence=0;
                foreach(var range in Codex.QuoteRanges(reply,quote).Take(MaxChoices))
                {
                    var time=segments.FirstOrDefault(s=>s.End>range.Start).Time;
                    results.Add(new(id,surface,step,question,reply,time,range.Start,range.Length,occurrence++));
                }
                if(results.Count>MaxChoices)results.RemoveRange(0,results.Count-MaxChoices);
            }
            question="";answer.Clear();segments.Clear();
        }
        using var reader=new StringReader(rows);
        while(reader.ReadLine() is string line)
        {
            ct.ThrowIfCancellationRequested();
            if(string.IsNullOrWhiteSpace(line))continue;
            try
            {
                using var doc=JsonDocument.Parse(line);
                var row=doc.RootElement;
                if(row.ValueKind!=JsonValueKind.Object){Finish();continue;}
                string type=Text(row,"type"),source=Text(row,"source");
                if(type=="USER_INPUT"||type=="CHECKPOINT"||type=="")Finish();
                if(type is not ("USER_INPUT" or "PLANNER_RESPONSE")||Text(row,"status")!="DONE")continue;
                if(row.TryGetProperty("truncated_fields",out var truncated)&&truncated.ValueKind!=JsonValueKind.Null&&
                    (truncated.ValueKind!=JsonValueKind.Array||truncated.GetArrayLength()>0))continue;
                if(type=="USER_INPUT")
                {
                    if(source!="USER_EXPLICIT"||!row.TryGetProperty("step_index",out var number)||
                        number.ValueKind!=JsonValueKind.Number||!number.TryGetInt32(out step)||step<0)continue;
                    question=Prompt(Text(row,"content"));
                    if(question.Length>MaxText)question="";
                    continue;
                }
                if(question==""||source!="MODEL")continue;
                string text=Text(row,"content").Trim();
                if(text==""||text.Contains("<think>",StringComparison.OrdinalIgnoreCase)||
                    text.Contains("<thinking>",StringComparison.OrdinalIgnoreCase))continue;
                if(answer.Length+text.Length+2>MaxText){question="";answer.Clear();continue;}
                if(answer.Length>0)answer.Append("\n\n");
                answer.Append(text);
                segments.Add((answer.Length,DateTimeOffset.TryParse(Text(row,"created_at"),out var created)?created.ToLocalTime():null));
            }
            catch(JsonException){Finish();}
        }
        Finish();
        return results.OrderByDescending(x=>x.Step).ToList();
    }
}
