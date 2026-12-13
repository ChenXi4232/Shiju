using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Dispatching;

namespace Shiju;

// The MAUI window already has a message loop. Attach to it only for this window's lifetime.
internal sealed class DesktopIntegration : IDisposable
{
    readonly Action<DesktopCommand> dispatch;
    readonly Microsoft.UI.Xaml.Window native;
    readonly nint hwnd;
    readonly SubclassProc callback;
    readonly uint explorerRestarted;
    readonly bool attached;
    bool disposed, ownsIcon, modernTray;
    nint icon;
    int binding;
    uint modifiers,key;
    const int FirstId=0x43D1, TrayId=0x43D3;
    const uint TrayMessage=0x8000+0x21D;
    const uint WmHotKey=0x0312, NIN_SELECT=0x400, NIN_KEYSELECT=0x401;
    public bool TrayAvailable {get;private set;}
    public string Hint {get;private set;}="";

    public DesktopIntegration(Microsoft.Maui.Controls.Window window,Action<DesktopCommand> dispatch)
    {
        this.dispatch=dispatch;
        native=window.Handler?.PlatformView as Microsoft.UI.Xaml.Window??throw new InvalidOperationException("请先打开拾句窗口。");
        hwnd=WinRT.Interop.WindowNative.GetWindowHandle(native);
        callback=Message;
        explorerRestarted=RegisterWindowMessage("TaskbarCreated");
        attached=SetWindowSubclass(hwnd,callback,TrayId,0);
        if(!attached){Hint="系统未能连接窗口快捷键和托盘。可从新摘录中粘贴。";return;}
        if(Environment.ProcessPath is string exe)
        {
            ExtractIconEx(exe,0,0,out icon,1);
            ownsIcon=icon!=0;
        }
        if(!ownsIcon)icon=LoadIcon(0,32512);
        AddTray();
        native.AppWindow.Closing+=Closing;
        Hint=TrayHint();
    }

    string TrayHint()=>TrayAvailable?"关闭窗口后继续在托盘运行。右键托盘图标可退出。":"托盘不可用，关闭窗口将退出拾句。";

    void Closing(AppWindow sender,AppWindowClosingEventArgs e)
    {
        if(!disposed&&TrayAvailable){e.Cancel=true;Hide();}
    }
    public void Show()
    {
        if(disposed)return;
        ShowWindow(hwnd,IsIconic(hwnd)?9:5);
        native.Activate();
        SetForegroundWindow(hwnd);
    }
    public void Hide()
    {
        if(!disposed&&TrayAvailable)ShowWindow(hwnd,0);
    }

    public bool Register(string shortcut)
    {
        if(disposed||!attached)return false;
        var fields=(shortcut??"").ToUpperInvariant().Split('+',StringSplitOptions.TrimEntries);
        bool Invalid(){Hint="请使用 Ctrl 或 Alt，可再加 Shift，最后加一个英文字母。请避开复制和会话链接快捷键。";return false;}
        if(fields.Length<2||fields[^1].Length!=1||fields[^1][0] is <'A' or >'Z')return Invalid();
        uint mods=0,vk=fields[^1][0];
        foreach(var field in fields[..^1])
        {
            uint bit=field switch{"CTRL"=>2u,"ALT"=>1u,"SHIFT"=>4u,_=>0u};
            if(bit==0||(mods&bit)!=0)return Invalid();
            mods|=bit;
        }
        if((mods&3)==0||mods==2&&vk is 'C' or 'V' or 'X'||mods==3&&vk=='L')return Invalid();
        if(binding!=0&&mods==modifiers&&vk==key){Hint=TrayHint();return true;}
        // Keep the previous working shortcut until the new registration succeeds.
        int next=binding==FirstId?FirstId+1:FirstId;
        if(!RegisterHotKey(hwnd,next,mods|0x4000,vk))
        {
            Hint="该快捷键已被占用或无法注册。请检查旧版拾句是否仍在运行，或换一组按键。";
            return false;
        }
        if(binding!=0)UnregisterHotKey(hwnd,binding);
        binding=next;modifiers=mods;key=vk;
        Hint=TrayHint();
        return true;
    }

    public Task<DesktopSelection> ReadSelectionAsync()=>disposed?Task.FromResult(new DesktopSelection("")):WindowsSelection.ReadAsync(hwnd);

    NotifyIconData TrayData()=>new()
    {
        size=(uint)Marshal.SizeOf<NotifyIconData>(),window=hwnd,id=TrayId,
        flags=1|2|4|0x80,message=TrayMessage,icon=icon,tip="拾句 · 灵感摘录",version=4,info="",infoTitle=""
    };
    void AddTray()
    {
        var data=TrayData();
        TrayAvailable=icon!=0&&Shell_NotifyIcon(0,ref data);
        modernTray=TrayAvailable&&Shell_NotifyIcon(4,ref data);
    }
    void Post(DesktopCommand command)=>native.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal,()=>{
        if(!disposed)dispatch(command);
    });
    void TrayMenu()
    {
        if(!GetCursorPos(out var pt))return;
        var menu=CreatePopupMenu();
        if(menu==0)return;
        var items=new[]{DesktopCommand.Show,DesktopCommand.Paste,DesktopCommand.Settings,DesktopCommand.Quit};
        try
        {
            AppendMenu(menu,0,1,"打开拾句");
            AppendMenu(menu,0,2,"从剪贴板摘录");
            AppendMenu(menu,0,3,"设置");
            AppendMenu(menu,0x800,0,null);
            AppendMenu(menu,0,4,"退出拾句");
            SetForegroundWindow(hwnd);
            uint id=TrackPopupMenu(menu,0x182,pt.X,pt.Y,0,hwnd,0);
            PostMessage(hwnd,0,0,0);
            if(id>0&&id<=items.Length)Post(items[id-1]);
        }
        finally{DestroyMenu(menu);}
    }
    nint Message(nint window,uint message,nuint w,nint l,nuint id,nuint data)
    {
        // Exceptions must not escape a native window procedure.
        try
        {
            if(!disposed)
            {
                if(message==WmHotKey&&binding!=0&&w==(nuint)binding){Post(DesktopCommand.Capture);return 0;}
                if(message==TrayMessage)
                {
                    uint evt=(uint)l&0xFFFF;
                    if(modernTray?evt is NIN_SELECT or NIN_KEYSELECT:evt==0x0202)Post(DesktopCommand.Show);
                    else if(evt==(modernTray?0x007B:0x0205))TrayMenu();
                    return 0;
                }
                if(explorerRestarted!=0&&message==explorerRestarted)
                {
                    AddTray();Hint=TrayHint();
                    if(!TrayAvailable)Post(DesktopCommand.Show);
                }
                if(message==0x0082)Dispose();
            }
        }
        catch(Exception){Hint="托盘操作未完成。请重新打开拾句。";}
        return DefSubclassProc(window,message,w,l);
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        if(!attached)return;
        native.AppWindow.Closing-=Closing;
        if(binding!=0)UnregisterHotKey(hwnd,binding);
        if(TrayAvailable){var data=TrayData();Shell_NotifyIcon(2,ref data);TrayAvailable=false;}
        RemoveWindowSubclass(hwnd,callback,TrayId);
        if(ownsIcon)DestroyIcon(icon);
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct NotifyIconData
    {
        public uint size;
        public nint window;
        public uint id,flags,message;
        public nint icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string tip;
        public uint state,stateMask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string info;
        public uint version;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string infoTitle;
        public uint infoFlags;
        public Guid guid;
        public nint balloonIcon;
    }
    delegate nint SubclassProc(nint hwnd,uint message,nuint w,nint l,nuint id,nuint data);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(nint hwnd,SubclassProc proc,nuint id,nuint data);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(nint hwnd,SubclassProc proc,nuint id);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint hwnd,uint message,nuint w,nint l);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd,int id,uint mods,uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd,int id);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint hwnd,int cmd);
    [DllImport("user32.dll")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool PostMessage(nint hwnd,uint message,nuint w,nint l);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool AppendMenu(nint menu,uint flags,nuint id,string? name);
    [DllImport("user32.dll")] static extern uint TrackPopupMenu(nint menu,uint flags,int x,int y,int reserved,nint hwnd,nint rect);
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out System.Drawing.Point point);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint LoadIcon(nint instance,nint id);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern uint ExtractIconEx(string file,int index,nint big,out nint small,uint count);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint operation,ref NotifyIconData data);
}
