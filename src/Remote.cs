using System.Reflection;
using System.Text.RegularExpressions;

namespace Shiju;

internal sealed record RemoteProfile(string Alias,string Folder)
{
    public const string DefaultFolder="~/.local/share/shiju";
    public override string ToString()=>Alias+"  ·  "+Folder;
    public static bool ValidAlias(string alias)=>Regex.IsMatch(alias,@"\A[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,126}\z");
    public static string[] Names()
    {
        try
        {
            var file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".ssh","config");
            return File.ReadLines(file).Select(line=>line.Split('#')[0].Trim()).Where(line=>Regex.IsMatch(line,@"^Host\s+",RegexOptions.IgnoreCase))
                .SelectMany(line=>Regex.Split(line,@"\s+").Skip(1)).Where(ValidAlias).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch{return [];}
    }
}

internal sealed record RemoteThread(string Id,string Title,string Cwd);
internal sealed record RemoteEntry(string Text,string Version);
internal sealed record RemoteChange(string? text,string version);

/// <summary>One private, line-oriented pipe. Only the SSH alias is user supplied on the command line.</summary>
internal sealed class SshPipe : IDisposable
{
    static readonly Lazy<string> Script=new(()=>
    {
        string Read(string name)
        {
            using var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Shiju."+name+".py")!;
            using var reader=new StreamReader(s);return reader.ReadToEnd();
        }
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(Read("remote_source")+"\n"+Read("remote_store")));
    });
    internal static readonly JsonSerializerOptions Options=new(){PropertyNameCaseInsensitive=true};
    readonly Process ssh;
    bool disposed;
    string failure="SSH 已断开。请检查网络与主机别名，再刷新资料库。";
    public SshPipe(string alias)
    {
        if(!RemoteProfile.ValidAlias(alias))throw new IOException("请填写 SSH 配置里的单个 Host 别名。");
        var exe=OperatingSystem.IsWindows()?Path.Combine(Environment.SystemDirectory,"OpenSSH","ssh.exe"):"/usr/bin/ssh";
        if(!File.Exists(exe))throw new IOException("未找到系统 OpenSSH 客户端。");
        var utf8=new UTF8Encoding(false);
        var si=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardInputEncoding=utf8,StandardOutputEncoding=utf8,StandardErrorEncoding=utf8};
        const string command="exec \"$SHELL\" -lc 'exec python3 -u -c \"import sys,base64;exec(base64.b64decode(sys.stdin.buffer.readline()))\"'";
        foreach(string arg in new[]{"-T","-o","BatchMode=yes","-o","StrictHostKeyChecking=yes","-o","ClearAllForwardings=yes",
            "-o","ForwardAgent=no","-o","ForwardX11=no","-o","ConnectTimeout=8","-o","ServerAliveInterval=15",
            "-o","ServerAliveCountMax=2","--",alias,command})si.ArgumentList.Add(arg);
        ssh=Process.Start(si)??throw new IOException("无法启动系统 SSH。");
        ssh.ErrorDataReceived+=(_,e)=>{
            var s=e.Data??"";
            if(s.Contains("Permission denied"))failure="SSH 认证失败。请确认该别名可通过密钥或 ssh-agent 免交互登录。";
            if(s.Contains("Host key verification failed"))failure="无法验证 SSH 主机密钥，请先在终端核实并建立可信连接。";
            if(s.Contains("python3:"))failure="登录环境中未找到 Python 3。";
        };
        ssh.BeginErrorReadLine();
    }
    bool started;
    public async Task<JsonElement> Call(object request,int seconds=18)
    {
        if(disposed)throw new IOException("连接已失效，请刷新远程资料库。");
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        using var cancel=deadline.Token.Register(()=>{try{ssh.Kill(true);}catch{}});
        JsonElement response;
        try
        {
            if(!started){await ssh.StandardInput.WriteLineAsync(Script.Value).ConfigureAwait(false);started=true;}
            await ssh.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request)).ConfigureAwait(false);
            while(true)
            {
                var line=await ssh.StandardOutput.ReadLineAsync(deadline.Token).ConfigureAwait(false);
                if(line==null)throw new EndOfStreamException();
                if(!line.StartsWith("SHIJU1 ",StringComparison.Ordinal))continue;
                response=JsonSerializer.Deserialize<JsonElement>(line[7..]);break;
            }
        }
        catch(Exception ex) when(ex is IOException or OperationCanceledException or InvalidOperationException or JsonException)
        {
            Dispose();
            throw new IOException(deadline.IsCancellationRequested?"SSH 请求超时。未确认保存结果，请刷新后核对。":failure);
        }
        if(response.TryGetProperty("error",out var err))throw new IOException(err.GetString());
        return response.GetProperty("result");
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        try { ssh.StandardInput.Close(); if(!ssh.WaitForExit(700))ssh.Kill(true); }catch{}
        ssh.Dispose();
    }
}

internal static class RemoteSource
{
    static async Task<JsonElement> Once(string alias,object query)
    {
        using var pipe=new SshPipe(alias);
        return await pipe.Call(query,45).ConfigureAwait(false);
    }
    public static async Task<bool> Probe(string alias)=>
        (await Once(alias,new{op="probe"})).GetProperty("hasThreads").GetBoolean();
    public static async Task<RemoteThread[]> Recent(string alias)=>
        (await Once(alias,new{op="recent"})).GetProperty("threads").Deserialize<RemoteThread[]>(SshPipe.Options)??[];
    public static async Task<Source> Locate(string alias,string thread,string quote,int limit,int pages,ReadWindow? window=null)
    {
        var w=window??new ReadWindow();
        var reply=await Once(alias,new{op="locate",thread,quote,limit,pages,rounds=w.Rounds,compact=w.Compact,turn=w.Turn,item=w.Item,full=w.Full,occurrence=w.Occurrence});
        var fullTurns=new Dictionary<string,(string Question,string Answer)>(StringComparer.Ordinal);
        if(reply.TryGetProperty("fullTurns",out var ft)&&ft.ValueKind==JsonValueKind.Object)
            foreach(var entry in ft.EnumerateObject())
                fullTurns[entry.Name]=(entry.Value.TryGetProperty("question",out var fq)?fq.GetString()??"":"",
                    entry.Value.TryGetProperty("answer",out var fa)?fa.GetString()??"":"");
        var hits=reply.GetProperty("hits").EnumerateArray().Select(h=>
        {
            var turnId=h.GetProperty("turn").GetString()!;
            fullTurns.TryGetValue(turnId,out var full);
            return new SourceHit(turnId,h.GetProperty("item").GetString()!,h.GetProperty("question").GetString()!,
                h.GetProperty("nearby").GetString()!,h.GetProperty("replyMs").ValueKind==JsonValueKind.Number?
                    DateTimeOffset.FromUnixTimeMilliseconds(h.GetProperty("replyMs").GetInt64()).ToLocalTime():null){
                        Requested=w.Rounds,Opening=h.GetProperty("opening").GetString()!,
                        Previous=h.GetProperty("previous").Deserialize<List<PastTurn>>(SshPipe.Options)??[],
                        FullQuestion=full.Question??"",FullAnswer=full.Answer??"",
                        Start=h.TryGetProperty("start",out var start)?start.GetInt32():-1,
                        Length=h.TryGetProperty("length",out var length)?length.GetInt32():0,
                        Occurrence=h.TryGetProperty("occurrence",out var occurrence)?occurrence.GetInt32():0
                    };
        }).ToList();
        return new(reply.GetProperty("title").GetString()!,reply.GetProperty("cwd").GetString()!,hits,reply.GetProperty("more").GetBoolean());
    }
}
