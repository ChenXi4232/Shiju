using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Web;
#if SHIJU_DESKTOP
using Microsoft.Maui.ApplicationModel;
#endif

namespace Shiju;

// A public native client. Only an interactive sign-in opens this temporary IPv4 listener.
internal sealed class Authorization
{
    internal const string Issuer="https://auth.openai.com", Resource="https://api.openai.com/v1";
    internal const string Initial="dynamic_agent_client", Permission="chatgpt.tokens.use.direct";
    internal const string Endpoint=Issuer+"/api/accounts/oauth/token";
    static string RandomValue()=>B64(RandomNumberGenerator.GetBytes(32));
    internal static string B64(byte[] data)=>Convert.ToBase64String(data).TrimEnd('=').Replace('+','-').Replace('/','_');
    static byte[] Decode(string part)=>Convert.FromBase64String(part.Replace('-','+').Replace('_','/').PadRight((part.Length+3)/4*4,'='));
    internal readonly string State=RandomValue(), Nonce=RandomValue(), Verifier=RandomValue();
    readonly string hostId;
    readonly PlanAccount? previous;
    internal Authorization(string host,PlanAccount? account){hostId=host;previous=account;}
    internal string Address(string redirect)
    {
        var p=new Dictionary<string,string>{
            ["client_id"]=previous?.Client??Initial,["ext_agent_host_id"]=hostId,
            ["scope"]="openid profile email offline_access resource.invoke "+Permission,
            ["resource"]=Resource,["response_type"]="code",["redirect_uri"]=redirect,
            ["code_challenge_method"]="S256",["code_challenge"]=B64(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier))),
            ["nonce"]=Nonce,["state"]=State
        };
        if(previous==null)p["agent_name_hint"]="Shiju";
        else if(previous.IdentityToken!="")p["id_token_hint"]=previous.IdentityToken;
        return Issuer+"/api/accounts/authorize?"+string.Join('&',p.Select(kv=>kv.Key+"="+Uri.EscapeDataString(kv.Value)));
    }

    internal (string Client,string Code)? Callback(Uri uri)
    {
        if(uri.AbsolutePath!="/auth/callback")return null;
        var p=HttpUtility.ParseQueryString(uri.Query);
        if(p["state"]!=State)return null;
        if(p["error"]!=null)throw new IOException("此次未完成授权。需要允许拾句使用 ChatGPT 订阅才能整理。");
        var id=p["client_id"]??previous?.Client;
        if(string.IsNullOrWhiteSpace(id)||id==Initial||id.Contains(',')||(previous!=null&&previous.Client!=id)
            ||string.IsNullOrWhiteSpace(p["code"])||p["code"]!.Contains(','))
            throw new IOException("登录回调与当前授权不符，请重新登录。");
        return (id,p["code"]!);
    }

    internal async Task<(string Client,string Code,string Redirect)> Browser(CancellationToken ct,Action<string>? launch=null)
    {
        using var listener=new TcpListener(IPAddress.Loopback,0){ExclusiveAddressUse=true};
        listener.Start(4);
        var root="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port;
        var redirect=root+"/auth/callback";
        try
        {
            var address=Address(redirect);
            if(launch!=null)launch(address);
#if SHIJU_DESKTOP
            else if(!await Microsoft.Maui.ApplicationModel.MainThread.InvokeOnMainThreadAsync(
                ()=>Microsoft.Maui.ApplicationModel.Browser.Default.OpenAsync(new Uri(address),
                    Microsoft.Maui.ApplicationModel.BrowserLaunchMode.External)))
                throw new IOException();
#else
            else Ui.Open(address);
#endif
        }
        catch{throw new IOException("无法打开系统浏览器，请检查默认浏览器设置。");}
        while(true)
        {
            using var socket=await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            using var time=CancellationTokenSource.CreateLinkedTokenSource(ct);
            time.CancelAfter(TimeSpan.FromSeconds(4));
            using var net=socket.GetStream();
            (string Client,string Code)? result=null;
            IOException? denied=null;
            try
            {
                var request=new byte[16384];
                int size=0;
                while(size<request.Length)
                {
                    int n=await net.ReadAsync(request.AsMemory(size),time.Token).ConfigureAwait(false);
                    if(n==0)break;
                    size+=n;
                    if(request.AsSpan(0,size).IndexOf("\r\n\r\n"u8)>=0)break;
                }
                string[] lines=Encoding.ASCII.GetString(request,0,size).Split("\r\n");
                var first=lines[0].Split(' ');
                if(first.Length==3&&first[0]=="GET"&&first[1].StartsWith("/auth/callback?",StringComparison.Ordinal)
                    &&lines.Any(l=>string.Equals(l,"Host: "+root[7..],StringComparison.OrdinalIgnoreCase))
                    &&Uri.TryCreate(root+first[1],UriKind.Absolute,out var uri))
                {
                    try{result=Callback(uri);}catch(IOException e){denied=e;}
                }
                string message=denied!=null?"未完成授权，请返回拾句。":result.HasValue?"已收到登录结果。请返回拾句确认账户，可以关闭此页。":"此请求无效。";
                var html=Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>拾句</title><h2>拾句 · Shiju</h2><p>"+message+"</p>");
                var header=Encoding.ASCII.GetBytes("HTTP/1.1 "+(result.HasValue?"200 OK":"400 Bad Request")+
                    "\r\nContent-Type: text/html; charset=utf-8\r\nConnection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'\r\nContent-Length: "+html.Length+"\r\n\r\n");
                await net.WriteAsync(header,time.Token).ConfigureAwait(false);
                await net.WriteAsync(html,time.Token).ConfigureAwait(false);
            }
            catch(IOException){}
            catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
            if(denied!=null)throw denied;
            if(result is { } got)return(got.Client,got.Code,redirect);
        }
    }

    internal static string Str(JsonElement obj,string key)=>obj.ValueKind==JsonValueKind.Object&&obj.TryGetProperty(key,out var v)
        &&v.ValueKind==JsonValueKind.String?v.GetString()!:"";
    // Only keys from the fixed OpenAI JWKS endpoint are trusted. Ignore token-supplied key URLs.
    internal (string Subject,string Label) Verify(string jwt,string client,JsonElement jwks)
    {
        const string invalid="登录身份校验未通过，请检查系统时间并重新授权。";
        try
        {
            var parts=jwt.Split('.');
            if(parts.Length!=3)throw new IOException(invalid);
            using var header=JsonDocument.Parse(Decode(parts[0]));
            var kid=Str(header.RootElement,"kid");
            if(Str(header.RootElement,"alg")!="RS256"||kid=="")throw new IOException(invalid);
            var key=jwks.GetProperty("keys").EnumerateArray().Single(k=>Str(k,"kid")==kid&&Str(k,"kty")=="RSA"&&
                Str(k,"use") is "" or "sig"&&Str(k,"alg") is "" or "RS256");
            using var rsa=RSA.Create();
            rsa.ImportParameters(new RSAParameters{Exponent=Decode(Str(key,"e")),Modulus=Decode(Str(key,"n"))});
            if(!rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0]+"."+parts[1]),Decode(parts[2]),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
                throw new IOException(invalid);
            using var claims=JsonDocument.Parse(Decode(parts[1]));
            var c=claims.RootElement;
            var aud=c.GetProperty("aud");
            var subjects=aud.ValueKind==JsonValueKind.Array?aud.EnumerateArray().Select(a=>a.GetString()).ToArray():[aud.GetString()];
            var sub=Str(c,"sub");var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if(Str(c,"iss")!=Issuer||!subjects.Contains(client)||Str(c,"nonce")!=Nonce||sub==""||
                (subjects.Length>1||c.TryGetProperty("azp",out _))&&Str(c,"azp")!=client||
                c.GetProperty("exp").GetInt64()<=now||c.TryGetProperty("nbf",out var nbf)&&nbf.GetInt64()>now+30||
                previous!=null&&(client!=previous.Client||sub!=previous.Subject))
                throw new IOException(invalid);
            string label=Str(c,"email");if(label=="")label=Str(c,"name");
            return(sub,label==""?"ChatGPT":Note.Short(label,62));
        }
        catch(Exception e) when(e is not IOException){throw new IOException(invalid);}
    }
}
