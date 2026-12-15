using System.Runtime.InteropServices;
using System.Drawing;

namespace Shiju;

// A single user-triggered read. Never subscribe to clipboard or keyboard activity.
internal static class WindowsSelection
{
    const int MaxChars=500_000;
    static readonly int[] ModifierKeys=[0x10,0x11,0x12,0x5B,0x5C];
    static bool Held()=>ModifierKeys.Any(k=>GetAsyncKeyState(k)<0);

    internal static bool IsAntigravityProcess(string processName)=>
        processName.Equals("Antigravity",StringComparison.OrdinalIgnoreCase)||
        processName.Equals("Antigravity IDE",StringComparison.OrdinalIgnoreCase);

    internal static async Task<DesktopSelection> ReadAsync(nint owner)
    {
        string quote="",link="";
        bool isCodex=false,isAntigravity=false;
        var source=GetForegroundWindow();
        if(source==0||source==owner)return new("");
        GetWindowThreadProcessId(source,out int pid);
        try
        {
            using var process=Process.GetProcessById(pid);
            string name=process.ProcessName;
            isCodex=name.Equals("Codex",StringComparison.OrdinalIgnoreCase);
            isAntigravity=IsAntigravityProcess(name);
            if(!isCodex&&!isAntigravity&&!name.Equals("ChatGPT",StringComparison.OrdinalIgnoreCase))return new("");
            var read=Task.Run(()=>Inspect(pid,isAntigravity));
            if(await Task.WhenAny(read,Task.Delay(isAntigravity?900:460))!=read)
                return new("",IsCodex:isCodex,IsAntigravity:isAntigravity);
            var result=await read;
            // Antigravity's editor can copy the entire line with no selection.
            if(isAntigravity)return new(GetForegroundWindow()==source?result.Text:"",IsAntigravity:true);
            quote=result.Text;
            if(!result.CanCopy||GetForegroundWindow()!=source)return new(quote,IsCodex:isCodex);
            for(int i=0;i<45&&Held();i++)await Task.Delay(14);
            if(Held()||GetForegroundWindow()!=source)return new(quote,IsCodex:isCodex);
            using var backup=Backup.Create(owner);
            if(backup==null)return new(quote,IsCodex:isCodex);
            async Task<string> Copy(bool url)
            {
                uint before=GetClipboardSequenceNumber();
                if(before!=backup.Expected||GetForegroundWindow()!=source||Held())return "";
                if(url)Keys(0x11,0x12,0x4C);
                else Keys(0x11,0x43);
                for(int i=0;i<25;i++)
                {
                    await Task.Delay(14);
                    if(GetClipboardSequenceNumber()==before||!OpenClipboard(owner))continue;
                    try
                    {
                        if(GetClipboardSequenceNumber()==before)continue;
                        GetWindowThreadProcessId(GetClipboardOwner(),out int writer);
                        if(pid!=writer)return ""; // A different app owns this copy. Do not read or restore it.
                        var handle=GetClipboardData(13);
                        backup.AcceptChange();
                        if(handle==0||GetForegroundWindow()!=source)return "";
                        var size=GlobalSize(handle);
                        if(size<2||size>(MaxChars+1)*2)return "";
                        var data=GlobalLock(handle);
                        if(data==0)return "";
                        try
                        {
                            string raw=Marshal.PtrToStringUni(data,(int)size/2);
                            int zero=raw.IndexOf('\0');
                            return zero<0?raw:raw[..zero];
                        }
                        finally{GlobalUnlock(handle);}
                    }
                    finally{CloseClipboard();}
                }
                return "";
            }
            if(string.IsNullOrWhiteSpace(quote))quote=await Copy(false);
            if(!string.IsNullOrWhiteSpace(quote))
            {
                string raw=(await Copy(true)).Trim();
                if(ChatLinks.Web(raw))link=ChatLinks.CleanWeb(raw);
                else if(ChatLinks.IsChatLink(raw)&&ChatLinks.ThreadFrom(raw)!=""&&
                    (!raw.StartsWith("chatgpt://conversations/",StringComparison.OrdinalIgnoreCase)||ChatLinks.RemoteHint(raw)))
                    link=raw;
            }
            await backup.RestoreAsync();
        }
        catch(Exception) { /* No stale clipboard text as a substitute for the selected quote. */ }
        return new(quote,link,isCodex,isAntigravity);
    }

    static (string Text,bool CanCopy) Inspect(int pid,bool isAntigravity)
    {
        try
        {
            var type=Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"),true)!;
            var automation=(IAutomation)Activator.CreateInstance(type)!;
            var walker=automation.ControlViewWalker();
            bool document=false,allowKeys=true;
            foreach(bool atCursor in new[]{false,true})
            {
                string selected="";
                bool inspectSelection=true;
                var current=atCursor&&GetCursorPos(out var pt)?automation.AtPoint(pt):automation.Focused();
                if(!atCursor&&current==null)allowKeys=false;
                for(int depth=0;current!=null&&depth<12;depth++,current=walker.Parent(current))
                {
                    if(current.Property(30002) is not int process||process!=pid)
                    {
                        if(!atCursor&&depth==0)allowKeys=false;
                        break;
                    }
                    int kind=current.Property(30003) is int control?control:0;
                    if(current.Property(30019) is true||
                        current.Property(30012) is string cls&&cls.Contains("xterm",StringComparison.OrdinalIgnoreCase))
                        return ("",false);
                    // Chromium can leave keyboard focus in its composer while a reply is selected.
                    // Only inspect the document under the pointer in that case, without key events.
                    if(kind==50004)
                    {
                        allowKeys=false;
                        if(!isAntigravity)break;
                        inspectSelection=false;
                    }
                    if(!atCursor&&kind==50030)document=true;
                    if(!inspectSelection||selected.Length>0)continue;
                    if(current.Property(30040) is not true)continue;
                    if(current.Pattern(10014) is not ITextPattern pattern)continue;
                    var ranges=pattern.GetSelection();
                    int count=ranges.Length();
                    if(count is <1 or >32)continue;
                    var text=new StringBuilder();
                    for(int i=0;i<count;i++)
                    {
                        if(i>0)text.AppendLine();
                        text.Append(ranges.At(i).GetText(MaxChars+1));
                        if(text.Length>MaxChars)return ("",false);
                    }
                    var quote=text.ToString();
                    if(string.IsNullOrWhiteSpace(quote))continue;
                    if(!isAntigravity)return (quote,allowKeys);
                    // The xterm marker may belong to an ancestor of the selection provider.
                    selected=quote;
                }
                if(selected.Length>0)return (selected,false);
            }
            return ("",document&&allowKeys);
        }
        catch(Exception){return ("",false);}
    }

    // A clipboard may contain live objects, files or non-HGLOBAL handles. In those cases
    // keep the UI Automation result and do not issue any keyboard commands.
    sealed class Backup(nint owner):IDisposable
    {
        readonly List<(uint Format,nint Memory)> saved=[];
        public uint Expected {get;private set;}
        bool changed;
        public void AcceptChange(){Expected=GetClipboardSequenceNumber();changed=true;}
        public static Backup? Create(nint window)
        {
            if(!OpenClipboard(window))return null;
            var copy=new Backup(window);
            bool ok=false;
            try
            {
                int count=CountClipboardFormats();
                if(count<0||count>48)return null;
                uint format=0;
                long total=0;
                for(int i=0;i<count;i++)
                {
                    format=EnumClipboardFormats(format);
                    if(format>=0xC000)
                    {
                        var name=new StringBuilder(256);
                        if(GetClipboardFormatName(format,name,name.Capacity)==0)return null;
                        string label=name.ToString();
                        // OLE bookkeeping points at the old owner. Save the materialized data only.
                        if(label is "DataObject" or "Ole Private Data" or "Ole Clipboard Persist On Flush")continue;
                        if(label is not ("HTML Format" or "Rich Text Format" or "UTF8_STRING" or "Text" or "UnicodeText"
                            or "CanIncludeInClipboardHistory" or "CanUploadToCloudClipboard" or "ExcludeClipboardContentFromMonitorProcessing"))
                            return null;
                    }
                    else if(format is not (1 or 7 or 13 or 16))return null;
                    var handle=GetClipboardData(format);
                    if(handle==0)return null;
                    nuint bytes=GlobalSize(handle);
                    if(bytes==0||bytes>8*1024*1024||(total+=(long)bytes)>8*1024*1024)return null;
                    var dest=GlobalAlloc(2,bytes);
                    if(dest==0)return null;
                    copy.saved.Add((format,dest));
                    var from=GlobalLock(handle);
                    var to=GlobalLock(dest);
                    try
                    {
                        if(from==0||to==0)return null;
                        var buffer=new byte[(int)bytes];
                        Marshal.Copy(from,buffer,0,buffer.Length);Marshal.Copy(buffer,0,to,buffer.Length);
                    }
                    finally
                    {
                        if(from!=0)GlobalUnlock(handle);
                        if(to!=0)GlobalUnlock(dest);
                    }
                }
                if(count>0&&copy.saved.Count==0)return null;
                copy.Expected=GetClipboardSequenceNumber();
                ok=true;
                return copy;
            }
            finally{CloseClipboard();if(!ok)copy.Dispose();}
        }
        bool Restore()
        {
            if(!changed||Expected!=GetClipboardSequenceNumber())return true;
            if(!OpenClipboard(owner))return false;
            try
            {
                if(Expected!=GetClipboardSequenceNumber())return true;
                if(!EmptyClipboard())return false;
                changed=false;
                for(int i=0;i<saved.Count;i++)
                {
                    var entry=saved[i];
                    if(SetClipboardData(entry.Format,entry.Memory)!=0)saved[i]=(entry.Format,0);
                }
                return true;
            }
            finally{CloseClipboard();}
        }
        public async Task RestoreAsync()
        {
            for(int i=0;i<8&&!Restore();i++)await Task.Delay(14);
        }
        public void Dispose()
        {
            Restore();
            foreach(var entry in saved)if(entry.Memory!=0)GlobalFree(entry.Memory);
        }
    }

    static void Keys(params ushort[] keys)
    {
        var events=keys.Select(k=>new Input{Type=1,Key=k}).Concat(keys.Reverse().Select(k=>new Input{Type=1,Key=k,Flags=2})).ToArray();
        int size=Marshal.SizeOf<Input>();
        if(SendInput((uint)events.Length,events,size)!=events.Length)
        {
            SendInput((uint)keys.Length,events[keys.Length..],size);
            throw new IOException("无法读取选区，请手动粘贴。");
        }
    }
    [StructLayout(LayoutKind.Explicit,Size=40)] struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
    }
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd,out int process);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point pt);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] inputs,int size);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern nint GetClipboardOwner();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern int CountClipboardFormats();
    [DllImport("user32.dll")] static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClipboardFormatName(uint format,StringBuilder text,int count);
    [DllImport("user32.dll")] static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] static extern nint SetClipboardData(uint format,nint memory);
    [DllImport("kernel32.dll")] static extern nint GlobalAlloc(uint flags,nuint bytes);
    [DllImport("kernel32.dll")] static extern nint GlobalFree(nint memory);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32.dll")] static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint memory);

    // Minimal IUnknown bindings, in the exact slot order in Windows SDK UIAutomationClient.h.
    // Unused slots are placeholders. No WindowsDesktop framework dependency.
    [ComImport,Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAutomation
    {
        void Slot1();void Slot2();void Slot3();void Slot4();
        IElement? AtPoint(Point point);
        IElement? Focused();
        void Slot7();void Slot8();void Slot9();void Slot10();void Slot11();
        IWalker ControlViewWalker();
    }
    [ComImport,Guid("4042c624-389c-4afc-a630-9df854a541fc"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IWalker {IElement? Parent(IElement current);}
    [ComImport,Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IElement
    {
        void Slot1();void Slot2();void Slot3();void Slot4();void Slot5();void Slot6();void Slot7();
        [return:MarshalAs(UnmanagedType.Struct)] object Property(int property);
        void Slot9();void Slot10();void Slot11();void Slot12();void Slot13();
        [return:MarshalAs(UnmanagedType.IUnknown)] object? Pattern(int id);
    }
    [ComImport,Guid("32eba289-3583-42c9-9c59-3b6d9a1e9b6a"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITextPattern {void Slot1();void Slot2();IRanges GetSelection();}
    [ComImport,Guid("ce4ae76a-e717-4c98-81ea-47371d028eb6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRanges {int Length();ITextRange At(int index);}
    [ComImport,Guid("a543cc6a-f4ae-494b-8239-c814481187a8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITextRange
    {
        void Slot1();void Slot2();void Slot3();void Slot4();void Slot5();void Slot6();void Slot7();void Slot8();void Slot9();
        [return:MarshalAs(UnmanagedType.BStr)] string GetText(int limit);
    }
}
