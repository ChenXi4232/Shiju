#if MACCATALYST
using System.ComponentModel;
using Foundation;
using Microsoft.Maui.Dispatching;
using MauiWindow = Microsoft.Maui.Controls.Window;

namespace Shiju;

// The menu helper is launched from the signed app, with no network endpoint
// or temporary clipboard file. Only the event pump ever reads its stdout.
internal sealed class DesktopIntegration : IDisposable
{
    readonly MauiWindow window;
    readonly IDispatcher ui;
    readonly Action<DesktopCommand> dispatch;
    readonly Process? helper;
    volatile bool disposed,ready,tray,trusted;
    volatile string problem="";
    int sequence;
    sealed record Binding(int Number,TaskCompletionSource<bool> Result);
    Binding? waiting;
    DesktopSelection? pending;

    public bool TrayAvailable=>tray&&!disposed;
    public string Hint=>problem!=""?problem:!ready?"正在启动拾句菜单栏…":
        !trusted?"Mac 的 Ctrl 和 Alt 对应 Control 和 Option。可在菜单栏「拾句 → 允许读取选区」授权，或手动粘贴。":
        "Mac 的 Ctrl 和 Alt 对应 Control 和 Option。可读取 Codex、ChatGPT 或 Antigravity 当前选区。读不到时请手动粘贴。";

    public DesktopIntegration(MauiWindow window,Action<DesktopCommand> dispatch)
    {
        this.window=window;
        ui=window.Dispatcher;
        this.dispatch=dispatch;
        try
        {
            var file=Path.Combine(NSBundle.MainBundle.BundlePath,"Contents","Helpers","ShijuMenu.app","Contents","MacOS","ShijuMenu");
            if(!File.Exists(file))throw new FileNotFoundException();
            var info=new ProcessStartInfo(file){
                UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,
                StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=new UTF8Encoding(false)
            };
            helper=Process.Start(info)??throw new IOException();
            _=Task.Run(Pump);
        }
        catch(Exception ex) when(ex is IOException or Win32Exception or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            problem="未能启动 ShijuMenu。请检查 Mac 应用签名与权限。仍可手动粘贴。";
        }
    }
    bool Send(string message)
    {
        if(helper==null||disposed)return false;
        try
        {
            helper.StandardInput.WriteLine(message);
            helper.StandardInput.Flush();
            return true;
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or Win32Exception)
        {
            tray=ready=false;
            problem="菜单栏助手已停止。请重新启动拾句或手动粘贴。";
            return false;
        }
    }
    public bool Register(string shortcut)
    {
        if(helper==null||disposed)return false;
        var parts=(shortcut??"").ToUpperInvariant().Split('+',StringSplitOptions.TrimEntries);
        if(parts.Length<2||parts[^1].Length!=1||parts[^1][0] is <'A' or >'Z')return false;
        int flags=0;
        foreach(var part in parts[..^1])
        {
            int flag=part switch{"CTRL"=>1,"ALT"=>2,"SHIFT"=>4,_=>0};
            if(flag==0||(flags&flag)!=0)return false;
            flags|=flag;
        }
        if((flags&3)==0)return false;
        var request=new Binding(Interlocked.Increment(ref sequence),new(TaskCreationOptions.RunContinuationsAsynchronously));
        if(Interlocked.CompareExchange(ref waiting,request,null)!=null)return false;
        try
        {
            if(!Send(FormattableString.Invariant($"bind {request.Number} {flags} {(int)parts[^1][0]}")))return false;
            // Response is handled on the worker, never dispatched through the blocked UI.
            if(!request.Result.Task.Wait(ready?1300:3300))
            {
                problem="菜单栏助手响应超时。请在设置中重试快捷键。";
                return false;
            }
            var ok=request.Result.Task.Result;
            if(ok)problem="";
            else if(ready)problem="快捷键未注册，请检查系统占用或改用其他组合。";
            return ok;
        }
        finally{Interlocked.CompareExchange(ref waiting,null,request);}
    }
    async Task Pump()
    {
        try
        {
            var input=helper!.StandardOutput;
            while(!disposed&&await input.ReadLineAsync().ConfigureAwait(false) is string line)
            {
                var fields=line.Split(' ',4);
                switch(fields[0])
                {
                    case "ready" when fields.Length==3:
                        tray=fields[1]=="1";trusted=fields[2]=="1";ready=true;break;
                    case "access" when fields.Length==2:
                        trusted=fields[1]=="1";break;
                    case "bound" when fields.Length==3:
                        var current=Volatile.Read(ref waiting);
                        if(current!=null&&int.TryParse(fields[1],out int id)&&current.Number==id)
                            current.Result.TrySetResult(fields[2]=="1");
                        break;
                    case "capture" when fields.Length==4:
                        trusted=fields[2]=="1";
                        Post(DesktopCommand.Capture,DecodeCapture(fields[1],fields[3]));
                        break;
                    case "show":Post(DesktopCommand.Show);break;
                    case "paste":Post(DesktopCommand.Paste);break;
                    case "settings":Post(DesktopCommand.Settings);break;
                    case "quit":Post(DesktopCommand.Quit);break;
                }
            }
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or Win32Exception){}
        finally
        {
            tray=ready=false;
            if(!disposed)problem="菜单栏助手已退出。请检查应用签名并重启拾句。";
            Volatile.Read(ref waiting)?.Result.TrySetResult(false);
        }
    }
    internal static DesktopSelection DecodeCapture(string source,string encoded)
    {
        string text="";
        if(encoded.Length<=1_400_000)
            try{text=Encoding.UTF8.GetString(Convert.FromBase64String(encoded));}catch(FormatException){}
        return new(text,IsCodex:source=="1",IsAntigravity:source=="2");
    }
    void Post(DesktopCommand command,DesktopSelection? value=null)
    {
        ui.Dispatch(()=>{
            if(disposed)return;
            if(value!=null)pending=value;
            dispatch(command);
            // If capture was rejected (e.g. during a save), release unconsumed text.
            if(value!=null&&ReferenceEquals(value,pending))
                ui.DispatchDelayed(TimeSpan.FromSeconds(3),()=>{
                    if(ReferenceEquals(pending,value))pending=null;
                });
        });
    }
    public Task<DesktopSelection> ReadSelectionAsync()=>
        Task.FromResult(Interlocked.Exchange(ref pending,null)??new DesktopSelection(""));
    public void Show()
    {
        if(disposed)return;
        Send("show");
        if(window.Handler?.PlatformView is UIKit.UIWindow native)
        {
            native.Hidden=false;
            native.MakeKeyAndVisible();
        }
    }
    public void Hide(){if(TrayAvailable)Send("hide");}
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        pending=null;
        Volatile.Read(ref waiting)?.Result.TrySetResult(false);
        if(helper==null)return;
        try
        {
            helper.StandardInput.Close();
            if(!helper.WaitForExit(650))helper.Kill();
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or Win32Exception or NotSupportedException){}
        finally{helper.Dispose();}
    }
}
#endif
