using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;

namespace Shiju;

internal sealed record Selection(string Quote,string Thread,IntPtr Source,string ChatUri="");
internal sealed class Capture : IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int proc);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] inputs,int size);
    [StructLayout(LayoutKind.Explicit,Size=40)] struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
    }
    readonly HwndSource handle;
    readonly Action trigger;
    const int Id=8029;
    string current="";
    public Capture(Action run)
    {
        trigger=run;
        handle=new HwndSource(new HwndSourceParameters("Shiju Hotkey"){ParentWindow=new IntPtr(-3),Width=0,Height=0,WindowStyle=0});
        handle.AddHook(WindowMessage);
    }
    IntPtr WindowMessage(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled)
    {
        if(msg==0x0312 && wParam==(IntPtr)Id){handled=true;trigger();}
        return IntPtr.Zero;
    }
    public bool Register(string shortcut)
    {
        if(current==shortcut && current!="")return true;
        var fields=shortcut.ToUpperInvariant().Split('+',StringSplitOptions.TrimEntries);
        if(fields.Length<2||fields[^1].Length!=1||fields[^1][0] is <'A' or >'Z')return false;
        uint mods=0;
        foreach(var s in fields[..^1])
        {
            var m=s switch {"CTRL"=>2u,"ALT"=>1u,"SHIFT"=>4u,_=>0u};
            if(m==0||(mods&m)!=0)return false;
            mods|=m;
        }
        if((mods&3)==0)return false;
        var old=current;current="";
        UnregisterHotKey(handle.Handle,Id);
        if(RegisterHotKey(handle.Handle,Id,mods|0x4000,fields[^1][0])){current=shortcut;return true;}
        if(old!="")Register(old);
        return false;
    }
    public static string ThreadFrom(string input)=>ChatLinks.ThreadFrom(input);
    public static bool IsChatLink(string? value)=>ChatLinks.IsChatLink(value);
    static (string text,bool document) Inspect(int process)
    {
        try
        {
            var cursor=System.Windows.Forms.Cursor.Position;
            var underMouse=AutomationElement.FromPoint(new Point(cursor.X,cursor.Y));
            bool document=false;
            foreach(var root in new[]{underMouse,AutomationElement.FocusedElement})
            {
            var element=root;
            for(int depth=0;depth<12&&element!=null&&element.Current.ProcessId==process;depth++)
            {
                var type=element.Current.ControlType;
                if(element.Current.IsPassword||element.Current.ClassName.Contains("xterm",StringComparison.OrdinalIgnoreCase))return ("",false);
                if(type==ControlType.Edit)break;
                document|=type==ControlType.Document;
                if(element.TryGetCurrentPattern(TextPattern.Pattern,out var p)&&p is TextPattern tp&&tp.SupportedTextSelection!=SupportedTextSelection.None)
                {
                    var ranges=tp.GetSelection();
                    string text=string.Join("\n",ranges.Select(r=>r.GetText(-1)));
                    if(!string.IsNullOrWhiteSpace(text))return (text,true);
                }
                element=TreeWalker.ControlViewWalker.GetParent(element);
            }
            }
            return ("",document);
        } catch {return ("",false);}
    }
    static void Keys(params ushort[] keys)
    {
        var input=keys.Select(k=>new Input{Type=1,Key=k}).Concat(keys.Reverse().Select(k=>new Input{Type=1,Key=k,Flags=2})).ToArray();
        if(SendInput((uint)input.Length,input,Marshal.SizeOf<Input>())!=input.Length)throw new IOException("无法读取选区，请手动粘贴。");
    }
    public static async Task<Selection> Read()
    {
        IntPtr hwnd=GetForegroundWindow();
        GetWindowThreadProcessId(hwnd,out int pid);
        using var process=Process.GetProcessById(pid);
        if(!new[]{"Codex","ChatGPT"}.Contains(process.ProcessName,StringComparer.OrdinalIgnoreCase))
            return new("","",hwnd);
        var inspect=Task.Run(()=>Inspect(pid));
        var result=await Task.WhenAny(inspect,Task.Delay(260))==inspect?await inspect:("",false);
        string quote=result.Item1,thread="",uri="";
        for(int i=0;i<45 && new[]{0x10,0x11,0x12}.Any(k=>GetAsyncKeyState(k)<0);i++)await Task.Delay(14);
        if(GetForegroundWindow()!=hwnd||new[]{0x10,0x11,0x12}.Any(k=>GetAsyncKeyState(k)<0))return new(quote,thread,hwnd);
        uint initial=GetClipboardSequenceNumber(),ours=0;
        DataObject? snapshot=null;
        try
        {
            var clip=Clipboard.GetDataObject();
            if(clip!=null)
            {
                snapshot=new DataObject();
                foreach(string f in clip.GetFormats(false))
                {
                    if(clip.GetData(f,false) is not object value)return new(quote,thread,hwnd);
                    if(value is MemoryStream ms)value=new MemoryStream(ms.ToArray());
                    snapshot.SetData(f,value,false);
                }
            }
            async Task<string> Copy(bool url)
            {
                var before=GetClipboardSequenceNumber();
                if(GetForegroundWindow()!=hwnd||before!=(ours==0?initial:ours))return "";
                if(url)Keys(0x11,0x12,0x4C);else Keys(0x11,0x43);
                for(int i=0;i<23;i++)
                {
                    await Task.Delay(14);
                    if(GetForegroundWindow()!=hwnd)break;
                    var seq=GetClipboardSequenceNumber();
                    if(seq==before)continue;
                    try
                    {
                        string text=Clipboard.GetText();
                        if(string.IsNullOrWhiteSpace(text))continue;
                        ours=GetClipboardSequenceNumber();
                        if(url&&ThreadFrom(text)==""&&!ChatLinks.Web(text.Trim()))break;
                        return text;
                    }catch(ExternalException){}
                }
                return "";
            }
            if(string.IsNullOrWhiteSpace(quote)&&result.Item2)quote=await Copy(false);
            uri=(await Copy(true)).Trim();
            // ChatGPT's ordinary conversation identifier is not proof of a local Codex thread.
            // A usable web link is saved separately; no history lookup is attempted for it.
            if(uri.StartsWith("chatgpt://conversations/",StringComparison.OrdinalIgnoreCase)&&!ChatLinks.RemoteHint(uri))
                uri="";
            if(!ChatLinks.Web(uri))thread=ThreadFrom(uri);
        }
        catch { /* The dialog always supports explicit paste. */ }
        finally
        {
            if(ours!=0&&GetClipboardSequenceNumber()==ours)
                try{if(snapshot==null)Clipboard.Clear();else Clipboard.SetDataObject(snapshot,true);}catch{}
        }
        return new(quote,thread,hwnd,uri);
    }
    public void Dispose(){UnregisterHotKey(handle.Handle,Id);handle.Dispose();}
}
