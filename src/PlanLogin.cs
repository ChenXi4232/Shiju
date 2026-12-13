using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using static Shiju.Authorization;

namespace Shiju;

internal sealed record PlanAccount
{
    public string Key {get;init;}=Guid.NewGuid().ToString("N");
    public string Client {get;init;}="";
    public string Subject {get;init;}="";
    public string Label {get;init;}="";
    public string IdentityToken {get;init;}="";
    public string Access {get;init;}="";
    public string Refresh {get;init;}="";
    public string Scope {get;init;}="";
    public long Expires {get;init;}
    public long Earliest {get;init;}
    [JsonIgnore] public bool Authorized=>Access!=""&&Scope.Split(' ').Contains(Permission);
    [JsonIgnore] public string Caption=>Label+"  ·  "+Key[..6]+(Authorized?"":"  ·  已退出");
    public override string ToString()=>Caption;
    internal PlanAccount Clear()=>this with{IdentityToken="",Access="",Refresh="",Scope="",Expires=0,Earliest=0};
    internal PlanAccount Renew(JsonElement data,bool refresh)
    {
        string scope=Str(data,"scope"),access=Str(data,"access_token"),next=Str(data,"refresh_token");
        if(refresh&&scope==""&&!data.TryGetProperty("scope",out _))scope=Scope;
        if(!scope.Split(' ').Contains(Permission))throw new IOException("未授予使用 ChatGPT 订阅的权限，请在设置中重新授权。");
        if(access==""||next==""||!data.TryGetProperty("expires_in",out var expiry)||!expiry.TryGetInt64(out var seconds)
            ||seconds<=0||seconds>604800||!string.Equals(Str(data,"token_type"),"bearer",StringComparison.OrdinalIgnoreCase))
            throw new IOException("登录凭据不完整，请重新授权。");
        long earliest=0;
        if(data.TryGetProperty("earliest_refresh_at",out var at))
        {
            if(at.ValueKind==JsonValueKind.Number)at.TryGetInt64(out earliest);
            else if(DateTimeOffset.TryParse(Str(data,"earliest_refresh_at"),out var d))earliest=d.ToUnixTimeSeconds();
        }
        return this with{Scope=scope,Access=access,Refresh=next,Expires=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+seconds,Earliest=earliest};
    }
}

// Private to this installation. Registration and rotating tokens are replaced atomically.
internal sealed record PlanAccounts(string Host,string Selected,PlanAccount[] Items,bool Welcomed=false)
{
    internal static PlanAccounts Empty()=>new("urn:uuid:"+Guid.NewGuid(),"",[]);
    internal PlanAccount? Current=>Items.FirstOrDefault(x=>x.Key==Selected);
    internal PlanAccounts Replace(PlanAccount a)=>this with{Selected=a.Key,Items=Items.Where(v=>v.Key!=a.Key).Append(a).ToArray()};
    internal static PlanAccounts Read(string file)
    {
        if(!File.Exists(file))return Empty();
        byte[] clear=CredentialStorage.Unprotect(Convert.FromBase64String(File.ReadAllText(file)));
        try
        {
            var set=JsonSerializer.Deserialize<PlanAccounts>(clear);
            if(set?.Items==null||string.IsNullOrEmpty(set.Host)||set.Items.Any(i=>i.Key.Length<6||i.Client==""||i.Subject==""))
                throw new InvalidDataException();
            return set;
        }
        finally{CryptographicOperations.ZeroMemory(clear);}
    }
    internal void Save(string file)
    {
        var clear=JsonSerializer.SerializeToUtf8Bytes(this);
        try{Vault.Put(file,Convert.ToBase64String(CredentialStorage.Protect(clear)));}
        finally{CryptographicOperations.ZeroMemory(clear);}
    }
}

internal static class PlanLogin
{
#if SHIJU_DESKTOP_CHECK
    internal static HttpClient Http {get;private set;}=null!;
    internal static void UseFixture(PlanAccounts accounts,HttpClient stub){saved=accounts;Http=stub;Locked=false;}
#else
    internal static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(90)};
#endif
    static string FilePath=>Path.Combine(Settings.Home,CredentialStorage.FileName);
    static readonly SemaphoreSlim gate=new(1,1);
    static volatile PlanAccounts saved=PlanAccounts.Empty();
    public static PlanAccount? Active=>saved.Current;
    public static string ActiveKey=>Active is {Authorized:true} a?a.Key:"";
    public static IReadOnlyList<PlanAccount> Accounts=>saved.Items;
    public static bool Locked{get;private set;}
    public static void Load()
    {
        try{saved=PlanAccounts.Read(FilePath);Locked=false;}
        catch{Locked=true;}
    }
    static void Commit(PlanAccounts updated)
    {
        if(Locked)throw new IOException("无法解密本机授权文件，请使用原系统用户，或在设置中重置本机授权。");
        try{updated.Save(FilePath);saved=updated;}
        catch{throw new IOException("无法安全保存登录信息，请检查系统凭据存储和用户目录权限。");}
    }
    public static void ResetLocked()
    {
        if(!Locked)return;
        File.Move(FilePath,FilePath+"."+Guid.NewGuid().ToString("N")+".bak");
        saved=PlanAccounts.Empty();Locked=false;
    }
    internal static async Task<JsonElement> Json(HttpClient http,string url,CancellationToken ct,Dictionary<string,string>? form=null)
    {
        using var request=new HttpRequestMessage(form==null?HttpMethod.Get:HttpMethod.Post,url);
        if(form!=null)request.Content=new FormUrlEncodedContent(form);
        using var response=await http.SendAsync(request,ct).ConfigureAwait(false);
        if(!response.IsSuccessStatusCode)
        {
            if((int)response.StatusCode is 400 or 401 or 403)
                throw new IOException("ChatGPT 未接受授权，请重新登录，核对账户及工作区权限。");
            throw new IOException("暂时无法连接 ChatGPT 授权服务，请稍后重试。");
        }
        return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
    }

    // Keep the last working registration intact until the whole new login has been verified.
    public static async Task<bool> Login(PlanAccount? account,CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Commit(saved);
            var request=new Authorization(saved.Host,account);
            var callback=await request.Browser(ct).ConfigureAwait(false);
            var data=await Json(Http,Endpoint,ct,new(){
                ["grant_type"]="authorization_code",["code"]=callback.Code,["client_id"]=callback.Client,
                ["redirect_uri"]=callback.Redirect,["code_verifier"]=request.Verifier,["resource"]=Resource
            }).ConfigureAwait(false);
            var jwt=Str(data,"id_token");
            var keys=await Json(Http,Issuer+"/.well-known/jwks.json",ct).ConfigureAwait(false);
            var identity=request.Verify(jwt,callback.Client,keys);
            var existing=saved.Items.FirstOrDefault(i=>i.Client==callback.Client);
            if(existing!=null&&existing.Subject!=identity.Subject)throw new IOException("账户不匹配，保留原登录。");
            var a=(existing??new PlanAccount()) with{Label=identity.Label,Client=callback.Client,Subject=identity.Subject,IdentityToken=jwt};
            a=a.Renew(data,false);
            ct.ThrowIfCancellationRequested();
            bool welcome=!saved.Welcomed;
            Commit(saved.Replace(a) with{Welcomed=true});
            return welcome;
        }
        catch(Exception e) when(e is not (IOException or OperationCanceledException))
        {throw new IOException("无法验证 ChatGPT 授权，请检查网络、浏览器和系统时间。");}
        finally{gate.Release();}
    }
    public static async Task Select(string key,CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if(!saved.Items.Any(i=>i.Key==key))throw new IOException("请重新选择账户。");
            Commit(saved with{Selected=key});
        }
        finally{gate.Release();}
    }
    public static async Task<string> Token(string accountKey,CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if(Active is not {Authorized:true} a||a.Key!=accountKey)
                throw new IOException("请在设置中确认 ChatGPT 授权账户。");
            var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if(a.Expires>now+150||now<a.Earliest&&now<a.Expires)return a.Access;
            var data=await Json(Http,Endpoint,ct,new(){
                ["grant_type"]="refresh_token",["refresh_token"]=a.Refresh,["client_id"]=a.Client,["resource"]=Resource
            }).ConfigureAwait(false);
            var updated=a.Renew(data,true);
            Commit(saved.Replace(updated));
            return updated.Access;
        }
        catch(Exception e) when(e is not (IOException or OperationCanceledException))
        {throw new IOException("无法更新 ChatGPT 授权，请检查网络或重新登录。");}
        finally{gate.Release();}
    }
    // Never send a refresh token to a different host, even if a redirect is returned.
    public static async Task<bool> Logout(CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if(Active is not { } a)return true;
            bool confirmed=false;
            for(int i=0;i<2&&!confirmed;i++)
            {
                try
                {
                    if(i==1)await Task.Delay(1100,ct).ConfigureAwait(false);
                    var meta=await Json(Http,Issuer+"/.well-known/openid-configuration",ct).ConfigureAwait(false);
                    var endpoint=Str(meta,"revocation_endpoint");
                    if(Str(meta,"issuer")!=Issuer||!endpoint.StartsWith(Issuer+"/",StringComparison.Ordinal))break;
                    using var form=new FormUrlEncodedContent(new Dictionary<string,string>{
                        ["client_id"]=a.Client,["token"]=a.Refresh,["token_type_hint"]="refresh_token"});
                    using var reply=await Http.PostAsync(endpoint,form,ct).ConfigureAwait(false);
                    confirmed=reply.StatusCode==HttpStatusCode.OK;
                    if((int)reply.StatusCode<500)break;
                }
                catch when(!ct.IsCancellationRequested){ }
                catch(OperationCanceledException){break;}
            }
            Commit(saved.Replace(a.Clear()));
            return confirmed;
        }
        finally{gate.Release();}
    }
}
