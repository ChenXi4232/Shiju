using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Web;

namespace Shiju;

// Offline-only checks for OAuth URL construction, callback validation and JWT verification.
internal static class AuthorizationChecks
{
    static void Check(bool ok,string name)
    {
        if(!ok)throw new Exception("OAuth: "+name);
    }

    static PlanAccount Account(string client="issued-client",string subject="user-1")=>new()
    {
        Key="test-account",Client=client,Subject=subject,IdentityToken="prior-id-token"
    };

    static Dictionary<string,string> Parameters(string url)
    {
        var parsed=HttpUtility.ParseQueryString(new Uri(url).Query);
        return parsed.AllKeys.Where(k=>k!=null).ToDictionary(k=>k!,k=>parsed[k!]!);
    }

    static string Jwt(RSA rsa,string kid,string nonce,string subject,long exp)
    {
        var header=Authorization.B64(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{alg="RS256",typ="JWT",kid})));
        var payload=Authorization.B64(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            iss=Authorization.Issuer,aud="issued-client",sub=subject,nonce,
            exp,name="Offline test"
        })));
        var input=header+"."+payload;
        return input+"."+Authorization.B64(rsa.SignData(Encoding.ASCII.GetBytes(input),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
    }

    static JsonDocument Jwks(RSA rsa,string kid)
    {
        var p=rsa.ExportParameters(false);
        return JsonDocument.Parse(JsonSerializer.Serialize(new{keys=new[]{new
        {
            kty="RSA",use="sig",alg="RS256",kid,
            n=Authorization.B64(p.Modulus!),e=Authorization.B64(p.Exponent!)
        }}}));
    }

    static async Task<string> GetLoopback(Uri uri)
    {
        using var client=new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync(IPAddress.Loopback,uri.Port);
        using var stream=client.GetStream();
        var request=Encoding.ASCII.GetBytes($"GET {uri.PathAndQuery} HTTP/1.1\r\nHost: 127.0.0.1:{uri.Port}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(request);
        using var output=new MemoryStream();
        await stream.CopyToAsync(output);
        return Encoding.UTF8.GetString(output.ToArray());
    }

    public static async Task Run()
    {
        var first=new Authorization("shiju-offline-test",null);
        var firstAddress=Parameters(first.Address("http://127.0.0.1:12345/auth/callback"));
        Check(firstAddress["client_id"]==Authorization.Initial&&firstAddress["agent_name_hint"]=="Shiju","first sign-in registers Shiju");
        Check(firstAddress["state"]==first.State&&firstAddress["nonce"]==first.Nonce&&firstAddress["redirect_uri"]=="http://127.0.0.1:12345/auth/callback","state, nonce and loopback redirect");
        Check(firstAddress["code_challenge_method"]=="S256"&&firstAddress["scope"].Contains(Authorization.Permission),"PKCE and plan permission");

        var account=Account();
        var returning=new Authorization("shiju-offline-test",account);
        var returningAddress=Parameters(returning.Address("http://127.0.0.1:12345/auth/callback"));
        Check(returningAddress["client_id"]==account.Client&&returningAddress["id_token_hint"]==account.IdentityToken&&!returningAddress.ContainsKey("agent_name_hint"),"reuses registered account");
        Check(first.Callback(new Uri("http://127.0.0.1:12345/auth/callback?state=wrong&client_id=issued-client&code=abc"))==null,"rejects incorrect state");
        bool denied=false,wrongClient=false;
        try{first.Callback(new Uri("http://127.0.0.1:12345/auth/callback?state="+first.State+"&error=access_denied"));}catch(IOException){denied=true;}
        try{returning.Callback(new Uri("http://127.0.0.1:12345/auth/callback?state="+returning.State+"&client_id=other-client&code=abc"));}catch(IOException){wrongClient=true;}
        Check(denied&&wrongClient,"rejects consent denial and changed account");

        using var rsa=RSA.Create(2048);
        const string kid="offline-test-key";
        using var jwks=Jwks(rsa,kid);
        var verifier=new Authorization("shiju-offline-test",account);
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var valid=Jwt(rsa,kid,verifier.Nonce,account.Subject,now+300);
        var claims=verifier.Verify(valid,account.Client,jwks.RootElement);
        Check(claims.Subject==account.Subject&&claims.Label=="Offline test","accepts locally signed RS256 identity");
        bool badNonce=false,expired=false,badSignature=false;
        try{verifier.Verify(Jwt(rsa,kid,"wrong-nonce",account.Subject,now+300),account.Client,jwks.RootElement);}catch(IOException){badNonce=true;}
        try{verifier.Verify(Jwt(rsa,kid,verifier.Nonce,account.Subject,now-1),account.Client,jwks.RootElement);}catch(IOException){expired=true;}
        using(var other=RSA.Create(2048))
            try{verifier.Verify(Jwt(other,kid,verifier.Nonce,account.Subject,now+300),account.Client,jwks.RootElement);}catch(IOException){badSignature=true;}
        Check(badNonce&&expired&&badSignature,"rejects wrong nonce, expired token and bad signature");

        Task<string>? callback=null;
        using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            var completed=await verifier.Browser(stop.Token,url=>
            {
                var query=Parameters(url);
                var redirect=Uri.UnescapeDataString(query["redirect_uri"]);
                var target=new UriBuilder(redirect){Query="state="+Uri.EscapeDataString(query["state"])+"&client_id="+Uri.EscapeDataString(account.Client)+"&code=offline-code"}.Uri;
                Check(new Uri(url).Host=="auth.openai.com"&&new Uri(redirect).Host=="127.0.0.1","browser flow uses loopback and authorize URL");
                callback=GetLoopback(target);
            });
            var response=await callback!;
            Check(completed.Client==account.Client&&completed.Code=="offline-code"&&completed.Redirect.StartsWith("http://127.0.0.1:",StringComparison.Ordinal),"accepts simulated local callback");
            Check(response.StartsWith("HTTP/1.1 200 OK",StringComparison.Ordinal),"serves successful callback locally");
        }

        using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            bool cancelled=false;
            try{await first.Browser(stop.Token,_=>stop.Cancel());}catch(OperationCanceledException){cancelled=true;}
            Check(cancelled,"cancels local callback listener without launching a browser");
        }
    }
}
