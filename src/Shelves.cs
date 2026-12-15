using System.Text.RegularExpressions;
using System.Web;
namespace Shiju;

internal static class ChatLinks
{
    public static bool IsChatLink(string? value)=>value is {Length:>0 and <=2048}
        && !value.Any(char.IsControl) && Uri.TryCreate(value,UriKind.Absolute,out var uri)
        && uri.Scheme is "codex" or "chatgpt" && uri.UserInfo==""
        && uri.Host is "threads" or "conversations" or "remote" or "hosts";

    public static string ThreadFrom(string input)
    {
        input=input.Trim();
        if(Guid.TryParseExact(input,"D",out var id))return id.ToString();
        if(!IsChatLink(input))return "";
        var m=Regex.Match(input,@"(?:^|/)(?:threads|conversations)/([0-9a-f-]{36})(?=[/?#]|$)",RegexOptions.IgnoreCase);
        return m.Success&&Guid.TryParseExact(m.Groups[1].Value,"D",out id)?id.ToString():"";
    }
    public static bool Web(string? link)=>link is {Length:>0 and <=2048} && !link.Any(char.IsControl)
        && Uri.TryCreate(link,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.Host=="chatgpt.com"&&u.UserInfo==""&&u.IsDefaultPort
        && Regex.IsMatch(u.AbsolutePath,@"^/(?:g/[a-zA-Z0-9_-]+/)?c/[a-zA-Z0-9_-]+/?$");
    public static string CleanWeb(string link)=>Web(link)?new Uri(link).GetLeftPart(UriPartial.Path):"";
    static string Host(string? link)
    {
        if(!IsChatLink(link))return "";
        var uri=new Uri(link!);
        var fields=HttpUtility.ParseQueryString(uri.Query);
        var value=fields["hostId"]??fields["sshHost"]??fields["host"]??"";
        if(value==""&&uri.Host is "remote" or "hosts")value=Uri.UnescapeDataString(uri.AbsolutePath.Trim('/').Split('/')[0]);
        if(value.StartsWith("ssh:",StringComparison.OrdinalIgnoreCase))value=value[4..].TrimStart('/');
        return value;
    }
    public static bool RemoteHint(string? link)=>IsChatLink(link)&&
        (new Uri(link!).Host is "remote" or "hosts"||Host(link) is not ("" or "local" or "localhost"));
    public static string Alias(string? link)
    {
        if(!RemoteHint(link))return "";
        var proposed=Host(link);
        return RemoteProfile.ValidAlias(proposed)?RemoteProfile.Names().FirstOrDefault(x=>x.Equals(proposed,StringComparison.OrdinalIgnoreCase))??"":"";
    }
    public static string ThreadKey(Note n)
    {
        if(n.SourceKind=="chatgpt")return Web(n.ChatUri)?"chatgpt/"+new Uri(n.ChatUri).AbsolutePath.TrimEnd('/').Split('/').Last():"";
        return n.SourceKind is "codex" or "antigravity"&&Guid.TryParse(n.ThreadId,out var thread)?
            n.SourceKind+"/"+thread.ToString("D"):"";
    }
}

internal sealed record Shelf(string LocalPath,RemoteProfile? Remote=null)
{
    public string Label=>Remote!=null?"SSH · "+Remote:"本机 · "+LocalPath;
    public static Shelf Of(Vault book)=>book.Remote==null?new(book.Root):new("",book.Remote);
    public static RemoteProfile? Verified(Settings cfg,string alias)=>
        cfg.Servers.FirstOrDefault(x=>x.Alias.Equals(alias,StringComparison.OrdinalIgnoreCase))??
        (cfg.LastRemote is {} r&&r.Alias.Equals(alias,StringComparison.OrdinalIgnoreCase)?r:null);
    public static RemoteProfile RemoteFor(Settings cfg,string alias)=>
        cfg.Servers.LastOrDefault(x=>x.Alias.Equals(alias,StringComparison.OrdinalIgnoreCase))??
        (cfg.LastRemote is { } r&&r.Alias.Equals(alias,StringComparison.OrdinalIgnoreCase)?r:new(alias,RemoteProfile.DefaultFolder));
    public static Shelf For(Settings cfg,string origin)=>cfg.Unified??(origin==""?new(cfg.VaultPath):new("",RemoteFor(cfg,origin)));
    public bool Matches(Vault v)=>Remote!=null ? v.Remote!=null&&Remote.Alias.Equals(v.Remote.Alias,StringComparison.OrdinalIgnoreCase)
        &&Remote.Folder.TrimEnd('/')==v.Remote.Folder.TrimEnd('/') :v.Remote==null&&SameFolder(LocalPath,v.Root);
    public static bool SameFolder(string a,string b)=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)).Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
    public async Task<Vault> Open(bool create=false)
    {
        if(Remote!=null)
        {
            if(!RemoteProfile.ValidAlias(Remote.Alias)||!(Remote.Folder.StartsWith("~/")||Remote.Folder.StartsWith('/')))
                throw new IOException("请填写 SSH 别名及有效的服务器资料库路径。");
            return await Vault.OpenRemote(Remote,create);
        }
        if(!Path.IsPathFullyQualified(LocalPath))throw new IOException("请选择本机资料库目录。");
        if(!create&&!File.Exists(Path.Combine(LocalPath,".shiju","projects.json")))throw new IOException("未找到已有资料库。请选择正确的目录。");
        return new Vault(LocalPath,":memory:");
    }
    public static void Remember(Settings cfg,RemoteProfile r)
    {
        cfg.Servers.RemoveAll(x=>x.Alias.Equals(r.Alias,StringComparison.OrdinalIgnoreCase));cfg.Servers.Add(r);
    }
}
