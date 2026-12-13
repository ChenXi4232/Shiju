namespace Shiju;

internal static class Ai
{
    public const string Cli="cli",Chat="chatgpt",Off="off";
    public static string Name(string service)=>service switch{Chat=>"ChatGPT OAuth",Cli=>"Codex CLI",_=>"暂不使用 AI"};
    static ModelInfo[] catalog=[];
    static string owner="";
    static string problem="";
    static readonly SemaphoreSlim fetch=new(1,1);
    public static ModelInfo[] Models(string service)=>service switch{
        Cli=>Codex.Models,Chat when owner!=""&&owner==PlanLogin.ActiveKey=>catalog,_=>[]};
    public static bool Ready(string service)=>service==Cli?Codex.Ready:service==Chat&&Models(Chat).Length>0;
    public static string Default(string service)
    {
        var items=Models(service);
        return items.FirstOrDefault(x=>x.Id.Contains("luna",StringComparison.OrdinalIgnoreCase))?.Id
            ??items.FirstOrDefault(x=>x.Id.Contains("mini",StringComparison.OrdinalIgnoreCase))?.Id??items.FirstOrDefault()?.Id??"";
    }
    public static string Status(string service)=>service switch{
        Cli=>Codex.Status,
        Chat when PlanLogin.Locked=>"无法解锁本机授权。请检查当前系统账户或重新授权。",
        Chat when PlanLogin.ActiveKey==""=>"尚未授权。可先摘录，再从设置登录。",
        Chat when problem!=""=>problem,
        Chat when Models(Chat).Length==0=>"正在读取可用模型…",
        Chat=>"已连接 ChatGPT  ·  "+Models(Chat).Length+" 个可用模型",
        _=>"已停用模型请求，仍可保存和编辑摘录。"};
    public static void Clear(){owner="";catalog=[];problem="";}
    public static async Task Discover(string service,bool force=true)
    {
        if(service==Off)return;
        await fetch.WaitAsync().ConfigureAwait(false);
        try
        {
            if(!force&&Ready(service))return;
            if(service==Cli){await Task.Run(Codex.Discover).ConfigureAwait(false);return;}
            var key=PlanLogin.ActiveKey;
            Clear();
            if(key=="")return;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(22));
            var token=await PlanLogin.Token(key,timeout.Token).ConfigureAwait(false);
            var list=await PlanApi.Models(PlanLogin.Http,token,timeout.Token).ConfigureAwait(false);
            if(key==PlanLogin.ActiveKey){catalog=list;owner=key;}
        }
        catch(IOException e){problem=e.Message;}
        catch(UnauthorizedAccessException){problem="授权已失效，请重新登录 ChatGPT。";}
        catch{problem="未能读取模型，请检查网络或重新登录。";}
        finally{fetch.Release();}
    }

    public static async Task<Summary> Summarize(Settings cfg,Note input,Evidence evidence,BackgroundPolicy policy,
        CancellationToken stop,bool onlyBackground=false)
    {
        string service=cfg.Service;
        if(service is not (Chat or Cli))throw new IOException("AI 整理已关闭。请先在设置中选择服务。");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var ct=timeout.Token;
        var key=PlanLogin.ActiveKey;
        if(!Ready(service))await Discover(service,false).ConfigureAwait(false);
        if(!Ready(service))throw new IOException(Status(service));
        if(input.Model=="")input.Model=cfg.ActiveModel!=""?cfg.ActiveModel:Default(service);
        var model=Models(service).FirstOrDefault(m=>m.Id==input.Model)??throw new IOException("所选模型暂不可用，请在设置中重新选择模型。");
        if(!model.Efforts.Contains(input.Effort))input.Effort=model.Efforts.Contains("low")?"low":model.Efforts.FirstOrDefault()??"默认";
        if(service==Cli)return await Codex.Summarize(input,evidence,policy,ct,onlyBackground).ConfigureAwait(false);
        try
        {
            var token=await PlanLogin.Token(key,ct).ConfigureAwait(false);
            return await PlanApi.Summarize(PlanLogin.Http,token,input,evidence,policy,onlyBackground,ct).ConfigureAwait(false);
        }
        catch(UnauthorizedAccessException){Clear();throw new IOException("ChatGPT 授权已失效，请重新登录。未自动切换到 CLI。");}
    }
    public static void UsePreferences(Note n,Settings cfg)
    {
        // An old note was created with the CLI. Do not carry a model to another backend.
        if((n.LastService==""?Cli:n.LastService)!=cfg.Service||!Models(cfg.Service).Any(m=>m.Id==n.Model))
        {n.Model=cfg.ActiveModel;n.Effort=cfg.ActiveEffort;}
    }
    public static string Usage(long? tokens)=>tokens is long count?$"{count:N0} tokens":"未返回用量";
}
