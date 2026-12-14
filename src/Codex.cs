using System.Text.RegularExpressions;
using System.Reflection;
using Microsoft.Win32;

namespace Shiju;

internal record ModelInfo(string Id,string[] Efforts,string Display="")
{
    public string Caption=>Display==""?Id:Display;
}
internal record SourceHit(string Turn,string Item,string Question,string Nearby,DateTimeOffset? Reply)
{
    public List<PastTurn> Previous {get;init;}=[];
    public string Opening {get;init;}="";
    public int Requested {get;init;}
    public string FullQuestion {get;init;}="";
    public string FullAnswer {get;init;}="";
    public int Start {get;init;}=-1;
    public int Length {get;init;}
    public int Occurrence {get;init;}
}
internal record Source(string Title,string Cwd,List<SourceHit> Hits,bool More);
internal record Summary(string Title,string Background,string Insight,string[] Tags)
{
    public long? Tokens {get;init;}
}

internal static class Codex
{
    public static ModelInfo[] Models = [];
    public static string Status = "正在连接本机 Codex…";
    public static bool Ready;
    public static string DefaultModel => Models.FirstOrDefault(m=>m.Id.EndsWith("-luna"))?.Id ?? Models.FirstOrDefault()?.Id ?? "";
    public static string PathToCli()
    {
        if(!OperatingSystem.IsWindows())
        {
            var candidates=(Environment.GetEnvironmentVariable("PATH")??"").Split(':',StringSplitOptions.RemoveEmptyEntries)
                .Concat(["/opt/homebrew/bin","/usr/local/bin","/Applications/Codex.app/Contents/Resources","/Applications/ChatGPT.app/Contents/Resources"]);
            return candidates.Where(Path.IsPathFullyQualified).Select(p=>Path.Combine(p,"codex")).FirstOrDefault(File.Exists)
                ??throw new IOException("未找到本机 Codex CLI，可先手动摘录。");
        }
        // Desktop installs register a protocol handler even when their CLI isn't on Explorer's PATH.
        var options=new List<string>();
        foreach(var p in Process.GetProcessesByName("ChatGPT").Concat(Process.GetProcessesByName("Codex")))
        {
            try { if(p.MainModule?.FileName is string file)options.Add(Path.Combine(Path.GetDirectoryName(file)!,"resources","codex.exe")); }
            catch { }
            finally { p.Dispose(); }
        }
        try
        {
            string command = Registry.GetValue(@"HKEY_CLASSES_ROOT\codex\shell\open\command","","") as string ?? "";
            var match=Regex.Match(command,"^\"?(.+?\\.exe)\"?",RegexOptions.IgnoreCase);
            if(match.Success)options.Add(Path.Combine(Path.GetDirectoryName(match.Groups[1].Value)!,"resources","codex.exe"));
        }
        catch {}
        foreach(string p in (Environment.GetEnvironmentVariable("PATH")??"").Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
            if(Path.IsPathFullyQualified(p))options.Add(Path.Combine(p.Trim('"'),"codex.exe"));
        return options.FirstOrDefault(File.Exists)??throw new IOException("未找到 Codex CLI。请启动 Codex Desktop 后重试。");
    }
    private static Process Start(IEnumerable<string> args,string cwd)
    {
        Directory.CreateDirectory(cwd);
        var utf8=new UTF8Encoding(false);
        ProcessStartInfo si = new(PathToCli())
        {
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardError=true,
            RedirectStandardOutput=true,StandardInputEncoding=utf8,StandardOutputEncoding=utf8,StandardErrorEncoding=utf8,WorkingDirectory=cwd
        };
        if(!OperatingSystem.IsWindows())
            si.Environment["PATH"]=(si.Environment.TryGetValue("PATH",out var path)&&!string.IsNullOrWhiteSpace(path)?path:"/usr/bin:/bin")+
                ":/opt/homebrew/bin:/usr/local/bin";
        foreach(string a in args)si.ArgumentList.Add(a);
        foreach(string key in new[]{"OPENAI_API_KEY","CODEX_API_KEY","CODEX_ACCESS_TOKEN","OPENAI_BASE_URL","CODEX_THREAD_ID","CODEX_INTERNAL_ORIGINATOR_OVERRIDE"}) si.Environment.Remove(key);
        return Process.Start(si)??throw new IOException("无法启动 Codex。");
    }
    internal sealed class Server : IDisposable
    {
        private readonly Process process;
        private int id;
        private readonly CancellationTokenSource stop=new(TimeSpan.FromSeconds(35));
        public Server()
        {
            process=Start(["app-server","--listen","stdio://"],Path.Combine(Settings.Home,"runner"));
            process.ErrorDataReceived+=(_,_)=>{};process.BeginErrorReadLine();
        }
        public async Task Init()
        {
            await Call("initialize",new {clientInfo=new{name="shiju_local",title="Shiju",version="1.6.1"}});
            await process.StandardInput.WriteLineAsync("{\"method\":\"initialized\"}");
        }
        public async Task<JsonElement> Call(string method,object args)
        {
            var json=JsonSerializer.Serialize(new {id=++id,method,@params=args});
            await process.StandardInput.WriteLineAsync(json);
            while(await process.StandardOutput.ReadLineAsync(stop.Token) is string line)
            {
                using var d=JsonDocument.Parse(line);var r=d.RootElement;
                if(!r.TryGetProperty("id",out var i)||i.ValueKind!=JsonValueKind.Number||i.GetInt32()!=id)continue;
                if(r.TryGetProperty("error",out _))throw new IOException("Codex 无法读取请求的数据。请检查聊天是否仍在本机。");
                return r.GetProperty("result").Clone();
            }
            throw new IOException("Codex 服务已断开。");
        }
        public void Dispose()
        {
            stop.Dispose();
            try {process.StandardInput.Close();if(!process.WaitForExit(350))process.Kill(true);}catch{}
            process.Dispose();
        }
    }
    static string Text(JsonElement e,string name)=>e.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()??"":"";
    static DateTimeOffset? Time(JsonElement item)
    {
        foreach(var prop in new[]{"completedAtMs","startedAtMs"})
            if(item.TryGetProperty(prop,out var t)&&t.ValueKind==JsonValueKind.Number && t.TryGetInt64(out long ms))
                return DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
        return null;
    }
    public static async Task Discover()
    {
        try
        {
            using var server=new Server();
            await server.Init();
            var account=await server.Call("account/read",new {refreshToken=false});
            Ready=account.TryGetProperty("account",out var a)&&a.ValueKind==JsonValueKind.Object&&Text(a,"type")=="chatgpt";
            var models=await server.Call("model/list",new{limit=80,includeHidden=false});
            Models=models.GetProperty("data").EnumerateArray().Select(m=>new ModelInfo(Text(m,"model"),
                m.GetProperty("supportedReasoningEfforts").EnumerateArray().Select(e=>Text(e,"reasoningEffort")).Where(s=>s!="").ToArray()))
                .Where(m=>m.Id!=""&&m.Efforts.Length>0).ToArray();
            Status=Ready?"已连接 ChatGPT · 使用 Codex 额度":"请先在 Codex CLI 使用 ChatGPT 登录";
        }catch {Ready=false;Status="未连接 Codex · 可继续本地摘录";}
    }
    internal static void ReadTurn(JsonElement turn,List<SourceHit> hits,ReadWindow request,string quote,int limit)
    {
        string turnId=Text(turn,"id"),question="",final="",priorQuestion="";
        var userParts=new List<string>();
        var answerParts=new List<(string Item,string Raw,DateTimeOffset? Reply)>();
        foreach(var item in turn.GetProperty("items").EnumerateArray())
        {
            var type=Text(item,"type");
            if(type=="userMessage")
            {
                var raw=string.Join("\n",item.GetProperty("content").EnumerateArray().Where(c=>Text(c,"type")=="text").Select(c=>Text(c,"text")));
                var cleaned=ConversationText.Question(raw);
                if(cleaned!="")userParts.Add(cleaned);
            }
            else if(type is "agentMessage" or "plan")
            {
                var phase=Text(item,"phase");var raw=Text(item,"text");
                if(raw!=""&&(type=="plan"||phase is "final_answer" or "commentary" or ""))
                    answerParts.Add((Text(item,"id"),raw,Time(item)));
            }
        }
        string fullQuestion=string.Join("\n\n",userParts);
        var cleanedParts=answerParts.Select(p=>(p.Item,Text:ConversationText.Answer(p.Raw).Trim(),p.Reply)).Where(p=>p.Text!="").ToList();
        string fullAnswer=string.Join("\n\n",cleanedParts.Select(p=>p.Text));
        var segmentOffsets=new Dictionary<string,int>(StringComparer.Ordinal);
        int offset=0;
        foreach(var part in cleanedParts)
        {
            if(!segmentOffsets.ContainsKey(part.Item))segmentOffsets[part.Item]=offset;
            offset+=part.Text.Length+2;
        }
        int existing=hits.Count;
        foreach(var item in turn.GetProperty("items").EnumerateArray())
        {
            string type=Text(item,"type");
            if(type=="userMessage")
            {
                var rawQuestion=string.Join("\n",item.GetProperty("content").EnumerateArray().Where(c=>Text(c,"type")=="text").Select(c=>Text(c,"text")));
                question=ConversationText.Question(rawQuestion);
                continue;
            }
            if(type is not ("agentMessage" or "plan"))continue;
            var raw=Text(item,"text");if(raw=="")continue;
            if(type!="plan"&&Text(item,"phase") is not ("final_answer" or "commentary" or ""))continue;
            if(type!="plan"&&(Text(item,"phase") is "final_answer" or ""))
            {final=raw;priorQuestion=question;}
            string itemId=Text(item,"id");
            if(hits.Count>=12||!request.Includes(turnId,itemId))continue;
            int occurrence=0;
            var itemAnswer=ConversationText.Answer(raw).Trim();
            int itemOffset=segmentOffsets.TryGetValue(itemId,out var foundOffset)?foundOffset:-1;
            var itemRanges=QuoteRanges(itemAnswer,quote).ToArray();
            foreach(var range in itemRanges)
            {
                int currentOccurrence=occurrence++;
                if(request.Anchored&&currentOccurrence!=request.Occurrence)continue;
                string q=Background.Clip(question,limit/3);
                var nearby=Slice(itemAnswer,range.Start,limit-q.Length);
                int fullStart=itemOffset<0?-1:itemOffset+range.Start;
                hits.Add(new SourceHit(turnId,itemId,q,nearby,Time(item)){
                    Opening=Background.Clip(itemAnswer,Math.Min(560,limit/4)),Requested=request.Rounds,
                    FullQuestion=request.Full?fullQuestion:"",FullAnswer=request.Full?fullAnswer:"",
                    Start=request.Full?fullStart:-1,Length=request.Full?range.Length:0,Occurrence=currentOccurrence});
                if(hits.Count>=12||request.Anchored)break;
            }
        }
        if(request.Rounds==0||existing==0||priorQuestion==""||final==""||Text(turn,"status") is "failed" or "interrupted" or "inProgress")return;
        var pair=Background.Pair(priorQuestion,final,limit*2/5/request.Rounds,request.Compact);
        foreach(var h in hits.Take(existing))
            if(h.Turn!=turnId&&h.Previous.Count<request.Rounds)h.Previous.Add(pair);
    }
    public static async Task<Source> Locate(string threadId,string quote,int limit,int maxPages=5,ReadWindow? window=null)
    {
        var request=window??new ReadWindow();
        if(!Guid.TryParse(threadId,out _)||string.IsNullOrWhiteSpace(quote))throw new IOException("请填写有效的聊天链接和原句。");
        using var server=new Server();
        await server.Init();
        var read=await server.Call("thread/read",new{threadId,includeTurns=false});
        var t=read.GetProperty("thread");
        var title=Text(t,"name");
        if(title=="") title=Note.Short(Text(t,"preview"),44);
        if(title=="") title="Codex 对话";
        var hits=new List<SourceHit>(); string? cursor=null;
        for(int i=0;i<maxPages;i++)
        {
            var page=await server.Call("thread/turns/list",new{threadId,cursor,sortDirection="desc",limit=8,itemsView="full"});
            foreach(var turn in page.GetProperty("data").EnumerateArray())ReadTurn(turn,hits,request,quote,limit);
            cursor=Text(page,"nextCursor");
            if(cursor==""||hits.Count>=12||request.Anchored&&hits.Any(h=>h.Previous.Count>=request.Rounds))break;
        }
        return new(title,Text(t,"cwd"),hits,!string.IsNullOrEmpty(cursor));
    }
    internal static IEnumerable<(int Start,int Length)> QuoteRanges(string text,string quote)
    {
        static (string,List<int>) Normalize(string s)
        {
            var b=new StringBuilder();var map=new List<int>();
            for(int i=0;i<s.Length;i++)
            {
                char c=s[i]; if(char.IsWhiteSpace(c)||c is '*' or '_' or '~' or '#' or '>' or '[' or ']' or '\u0060' or '\u200b')continue;
                b.Append(c);map.Add(i);
            }
            return (b.ToString(),map);
        }
        var (norm,map)=Normalize(text);var (key,_)=Normalize(quote);
        if(key.Length==0)yield break;
        int at=0;
        while((at=norm.IndexOf(key,at,StringComparison.Ordinal))>=0)
        {int start=map[at],end=map[at+key.Length-1]+1;yield return(start,end-start);at+=key.Length;}
    }
    internal static IEnumerable<int> Positions(string text,string needle)=>QuoteRanges(text,needle).Select(r=>r.Start);
    internal static string Slice(string text,int pos,int max,double fraction=1.0/3)
    {
        if(max<=0)return "";
        if(text.Length<=max)return text;
        int begin=Math.Min(Math.Max(0,pos-(int)(max*fraction)),text.Length-max);
        int end=begin+max;
        if(char.IsLowSurrogate(text[begin]))begin++;
        if(end<text.Length&&char.IsLowSurrogate(text[end]))end--;
        return text[begin..end];
    }
    public static async Task<Summary> Summarize(Note n,Evidence evidence,BackgroundPolicy policy,CancellationToken stop,bool onlyBackground=false)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var ct=timeout.Token;
        if(!Ready||Models.Length==0)await Discover();
        if(!Ready)throw new IOException("请确认 Codex 已用 ChatGPT 账户登录，未使用 API Key。");
        string model=n.Model!=""?n.Model:DefaultModel;
        var info=Models.FirstOrDefault(m=>m.Id==model)??throw new IOException("当前模型不可用，请在设置中重新选择。");
        var effort=info.Efforts.Contains(n.Effort)?n.Effort:info.Efforts[0];
        string dir=Path.Combine(Settings.Home,"runner");
        Directory.CreateDirectory(dir);
        string schema=Path.Combine(dir,onlyBackground?"background.schema.json":"summary.schema.json");
        if(onlyBackground)Vault.Put(schema,"""{"type":"object","properties":{"background":{"type":"string"}},"required":["background"],"additionalProperties":false}""");
        else
        {
            using var rs=Assembly.GetExecutingAssembly().GetManifestResourceStream("Shiju.summary.schema.json")!;
            using var input=new StreamReader(rs);Vault.Put(schema,input.ReadToEnd());
        }
        // No inherited API keys. Verify the exact CLI login just before starting a paid turn.
        using(var login=Start(["login","status"],dir))
        {
            var o=login.StandardOutput.ReadToEndAsync(ct);var e=login.StandardError.ReadToEndAsync(ct);
            await login.WaitForExitAsync(ct);
            if(login.ExitCode!=0||!(await o+await e).Contains("Logged in using ChatGPT",StringComparison.OrdinalIgnoreCase))
                throw new IOException("需要使用 ChatGPT 登录 Codex CLI。");
        }
        using var p=Start(["exec","--json","--ephemeral","--ignore-user-config","--skip-git-repo-check","--sandbox","read-only",
            "--disable","shell_tool","--disable","apps","--disable","plugins","-c","web_search=\"disabled\"",
            "-c","model_reasoning_effort=\""+effort+"\"","-m",model,"--output-schema",schema,"-"],dir);
        using var reg=ct.Register(()=>{try{p.Kill(true);}catch{}});
        var output=p.StandardOutput.ReadToEndAsync(ct);
        var err=p.StandardError.ReadToEndAsync(ct);
        var prompt=Background.Prompt(n,evidence,policy,onlyBackground);
        await p.StandardInput.WriteLineAsync(prompt);
        p.StandardInput.Close();
        await p.WaitForExitAsync(ct);
        if(p.ExitCode!=0)
        {
            var diagnostic=await err;
            throw new IOException(Regex.IsMatch(diagnostic,"usage limit|quota|rate.limit",RegexOptions.IgnoreCase)?
                "当前额度不足，请稍后手动重试。":"整理未完成，请检查网络、账户或模型设置后重试。");
        }
        var (text,tokens)=CliResult(await output);
        if(onlyBackground)
        {
            var bg=Text(JsonSerializer.Deserialize<JsonElement>(text),"background").Trim();
            if(bg=="")throw new InvalidDataException("没有生成有效背景。原卡片已保留。");
            return new(n.Title,bg,n.Insight,[..n.Tags]){Tokens=tokens};
        }
        var result=JsonSerializer.Deserialize<Summary>(text,new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
        if(result==null||string.IsNullOrWhiteSpace(result.Title)||result.Tags==null||result.Background==null||result.Insight==null)
            throw new InvalidDataException("AI 未返回完整的整理结果。");
        return result with{Tokens=tokens};
    }
    internal static (string Text,long? Tokens) CliResult(string stream)
    {
        string answer="";long? tokens=null;
        using var lines=new StringReader(stream);
        while(lines.ReadLine() is string line)
        {
            if(string.IsNullOrWhiteSpace(line))continue;
            using var document=JsonDocument.Parse(line);
            var evt=document.RootElement;
            if(Text(evt,"type")=="item.completed"&&evt.TryGetProperty("item",out var item)&&Text(item,"type")=="agent_message")
                answer=Text(item,"text");
            if(Text(evt,"type")=="turn.completed"&&evt.TryGetProperty("usage",out var usage)&&usage.ValueKind==JsonValueKind.Object)
            {
                if(usage.TryGetProperty("total_tokens",out var total)&&total.TryGetInt64(out var count))tokens=count;
                else if(usage.TryGetProperty("input_tokens",out var input)&&usage.TryGetProperty("output_tokens",out var output)
                    &&input.TryGetInt64(out var i)&&output.TryGetInt64(out var o))tokens=i+o;
            }
        }
        if(answer=="")throw new IOException("CLI 未返回有效的最终答复，请检查版本。");
        return (answer,tokens);
    }
}
