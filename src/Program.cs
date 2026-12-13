using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Forms=System.Windows.Forms;
using static Shiju.Ui;

namespace Shiju;

internal sealed class Program : Application
{
    internal Settings Config=null!;
    internal Vault Data=null!;
    internal Library MainView=null!;
    internal bool Quitting,Transferring;
    internal bool Busy=>jobs>0||writing>0||switching;
    int writing;
    bool switching;
    internal Capture Hotkeys=null!;
    internal bool Registered;
    private int jobs;
    readonly CancellationTokenSource stop=new();
    readonly SemaphoreSlim single=new(1);
    Forms.NotifyIcon? tray;
    Editor? editor;
    bool reading;
    [STAThread]
    public static void Main()
    {
        using var mutex=new Mutex(true,@"Local\Shiju.Local.Notebook.1",out var first);
        if(!first)
        {
            if(EventWaitHandle.TryOpenExisting(@"Local\Shiju.Show.1",out var signal)){signal.Set();signal.Dispose();}
            foreach(var process in Process.GetProcessesByName("Shiju"))
                using(process)try
                {
                    if(process.Id!=Environment.ProcessId && process.MainModule?.FileVersionInfo.ProductVersion is string version && version!=typeof(Program).Assembly.GetName().Version?.ToString(3))
                    {Warn("拾句 "+version+" 仍在运行。请先右键托盘图标，选择“退出拾句”，然后再打开 1.4。");break;}
                }catch{}
            return;
        }
        using var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Shiju.Show.1");
        try
        {
            var app=new Program{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var listener=ThreadPool.RegisterWaitForSingleObject(show,(_,_)=>app.Dispatcher.InvokeAsync(()=>app.OpenLibrary()),null,-1,false);
            app.Startup+=(_,_)=>app.Begin();
            app.Run();
            listener.Unregister(null);
        }
        catch(Exception ex){Warn("无法启动拾句。\n"+ex.GetBaseException().Message);}
    }
    private async void Begin()
    {
        try
        {
        Config=Settings.Load(); Ui.Dark=Config.Dark;PlanLogin.Load();
        while(Config.UseRemote&&Config.LastRemote is RemoteProfile target)
        {
            try{Data=await Vault.OpenRemote(target);break;}
            catch(Exception ex)
            {
                var choice=MessageBox.Show($"连接 {target.Alias} 失败。{ex.Message}\n\n是　重新连接\n否　明确切回本机库\n取消　退出拾句","拾句 · 远程资料库",MessageBoxButton.YesNoCancel,MessageBoxImage.Warning);
                if(choice==MessageBoxResult.Cancel){Shutdown();return;}
                if(choice==MessageBoxResult.No){Config.UseRemote=false;Config.Save();break;}
            }
        }
        if(Data==null)
        {
        try { Data=new Vault(Config.VaultPath,Settings.Home); }
        catch(Exception ex)
        {
            Warn("资料库暂时不可用，可选择原资料库或空文件夹。\n"+ex.Message);
            var choose=new Microsoft.Win32.OpenFolderDialog{Title="选择拾句资料库"};
            if(choose.ShowDialog()!=true){Shutdown();return;}
            Data=new Vault(choose.FolderName,Settings.Home);Config.VaultPath=Data.Root;Config.Save();
        }
        }
        Hotkeys=new Capture(Trigger);
        Registered=Hotkeys.Register(Config.Hotkey);
        MainView=new Library(this);
        MainWindow=MainView;
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("打开拾句",null,(_,_)=>OpenLibrary());
        menu.Items.Add("从剪贴板摘录",null,(_,_)=>Paste());
        menu.Items.Add("设置",null,(_,_)=>{ OpenLibrary(); if(editor==null&&MainView.IsEnabled&&!switching)MainView.Preferences(); });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出拾句",null,(_,_)=>QuitApp());
        tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),Text="拾句 · 灵感摘录",Visible=true,ContextMenuStrip=menu};
        tray.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left)OpenLibrary();};
        OpenLibrary();
        _=RefreshModels();
        if(!Config.HideGuide)Try(()=>ShowGuide(MainView));
        }
        catch(Exception ex){Warn("拾句启动失败。"+ex.GetBaseException().Message);Shutdown();}
    }
    public void ShowGuide(Window owner)
    {
        var page=new Guide(Config.HideGuide,Config.Hotkey){Owner=owner,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        page.ShowDialog();
        if(page.Hidden!=Config.HideGuide){Config.HideGuide=page.Hidden;Config.Save();}
        if(page.OpenPreferences&&owner==MainView)MainView.Preferences();
    }
    public async Task RefreshModels()
    {
        await Ai.Discover(Config.Service);
        if(Quitting)return;
        MainView.Status(); editor?.RefreshModels();
    }
    public void OpenLibrary()
    {
        if(editor!=null){editor.Activate();return;}
        if(MainView==null)return;
        MainView.Show();if(MainView.WindowState==WindowState.Minimized)MainView.WindowState=WindowState.Normal;
        MainView.Activate();
    }
    public void Notify()=>tray?.ShowBalloonTip(2500,"拾句仍在运行","按 "+Config.Hotkey+" 摘录。右键托盘图标可退出。",Forms.ToolTipIcon.Info);
    public void QuitApp()
    {
        if(editor!=null){editor.Activate();return;}
        if(Transferring){Warn("正在传输资料，请稍后再退出。");return;}
        if(writing>0||switching){Warn("正在等待服务器确认，请稍后再退出。");return;}
        if(Busy&&MessageBox.Show("还有整理任务，退出后可在待整理列表中重试。仍要退出吗？","拾句",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        Quitting=true; stop.Cancel(); tray?.Dispose();Hotkeys.Dispose();Data.Dispose();Shutdown();
    }
    async void Trigger()
    {
        if(reading||switching||editor!=null||!MainView.IsEnabled)return;
        reading=true;
        Selection selection;
        try { selection=await Capture.Read(); }
        catch { selection=new("","",IntPtr.Zero); }
        finally {reading=false;}
        if(!Quitting && editor==null && MainView.IsEnabled) Try(()=>ShowEditor(selection));
    }
    public void Paste()
    {
        string s="";try{s=Clipboard.GetText();}catch{}
        ShowEditor(new(s,"",IntPtr.Zero));
    }
    public void ShowEditor(Selection selection,Note? n=null)
    {
        if(switching||!MainView.IsEnabled)return;
        if(editor!=null){editor.Activate();return;}
        editor=new Editor(this,selection,n);
        try
        {
            if(MainView.IsVisible)editor.Owner=MainView;
            editor.ShowDialog();
        }
        finally
        {
            editor=null;
            if(selection.Source!=IntPtr.Zero) Capture.SetForegroundWindow(selection.Source);
        }
    }
    public static void BindSource(Note n,Source source,SourceHit hit)
    {
        n.ChatTitle=source.Title;n.TurnId=hit.Turn;n.ItemId=hit.Item;
        n.ReplyTime=hit.Reply;n.Question=hit.Question;n.Context=hit.Nearby;
    }
    public async Task Write(Action<Vault> change)
    {
        if(switching)throw new IOException("正在切换资料库，请稍后再试。");
        writing++;
        try{await Data.Write(change);}
        finally{writing--;MainView.Status();}
    }
    public async Task SaveNew(Note n,string project,string cwd,bool remember,bool ai,Task<Source>? pending,SourceHit? hit,bool suggest=true)
    {
        if(n.FileName=="")
        {
            var dest=Shelf.For(Config,n.Origin);
            if(!dest.Matches(Data))await ViewShelf(dest,Config.Unified==null&&n.Origin=="",true);
            if(Data.Notes.Any(x=>x.Id==n.Id))throw new IOException("此草稿可能已经写入。请在目标库核对。");
            if(suggest)
            {
                if(remember&&cwd!="")project=Data.Suggest(cwd,Config);
                project=Transfer.SuggestProject(Data,n,project);
            }
        }
        if(!n.KeepContext){n.Context="";n.Question="";}
        n.State=ai?"整理中":n.Background!=""||n.Insight!=""?"已整理":"本地";n.Error="";
        await Write(v=>{
            n.ProjectId=v.GetOrCreate(project).Id;
            v.Save(n);
            if(remember&&cwd!="")v.SetMapping(Config,cwd,n.ProjectId);
        });
        MainView.Select(n.Id);
        if(ai||pending!=null)_=Finish(n,pending,ai,remember,hit);
    }
    public async Task Retry(Note n)
    {
        var edit=n.Copy();
        edit.State="整理中";edit.Error="";
        Ai.UsePreferences(edit,Config);
        await Write(v=>v.Save(edit));MainView.Refresh();
        _=Finish(edit,null,true,false);
    }
    async Task Finish(Note saved,Task<Source>? pending,bool ai,bool remember,SourceHit? hit=null)
    {
        var policy=BackgroundPolicy.From(Config);
        jobs++;
        try
        {
            if(pending!=null)
            {
                Source? result=null;
                try{result=await pending;}catch{}
                if(Quitting)return;
                var current=Data.Notes.Find(x=>x.Id==saved.Id);
                if(current==null||current.Deleted||current.Quote!=saved.Quote||current.ThreadId!=saved.ThreadId)return;
                if(result!=null&&current.ItemId=="")
                {
                    var update=current.Copy();
                    update.ChatTitle=result.Title;
                    if(result.Hits.Count==1&&!result.More){hit=result.Hits[0];BindSource(update,result,hit);}
                    if(!update.KeepContext){update.Context="";update.Question="";}
                    await Write(v=>{
                        if(remember&&update.ProjectId=="inbox"&&result.Cwd!="" && (v.Remote==null || result.Cwd.StartsWith('/')))
                        {
                            update.ProjectId=v.GetOrCreate(Transfer.SuggestProject(v,update,v.Suggest(result.Cwd,Config))).Id;
                            v.SetMapping(Config,result.Cwd,update.ProjectId);
                        }
                        v.Save(update);
                    });
                    MainView.Refresh();
                }
            }
            if(!ai)return;
            await single.WaitAsync(stop.Token);
            try
            {
                Note? input=Data.Notes.Find(x=>x.Id==saved.Id)?.Copy();
                if(input==null||input.Deleted)return;
                var evidence=await Shiju.Background.Resolve(input,policy,Shelf.Verified(Config,input.Origin),hit);
                if(Quitting)return;
                var result=await Task.Run(()=>Ai.Summarize(Config,input,evidence,policy,stop.Token));
                if(Quitting)return;
                var latest=Data.Notes.Find(x=>x.Id==saved.Id);
                if(latest==null||latest.State!="整理中"||latest.Deleted)return;
                var edited=latest.Copy();
                if(latest.Title==Note.Short(latest.Quote)||string.IsNullOrWhiteSpace(latest.Title))edited.Title=Note.Short(result.Title,64);
                edited.Background=result.Background;edited.Insight=result.Insight;
                edited.BackgroundHistoryCount=evidence.History.Length;edited.BackgroundFromSnapshot=evidence.Snapshot;
                edited.Tags=latest.Tags.Concat(result.Tags.Where(s=>!string.IsNullOrWhiteSpace(s)).Take(5)).Distinct().ToList();
                edited.State="已整理";edited.Error="";edited.Model=input.Model;edited.Effort=input.Effort;
                edited.LastService=Config.Service;edited.LastTokens=result.Tokens;
                await Write(v=>v.Save(edited));
            }
            finally{single.Release();}
        }
        catch(Exception ex)
        {
            if(!Quitting&&Data.Notes.Find(x=>x.Id==saved.Id) is Note latest)
            {
                var failed=latest.Copy(); failed.State="待整理";
                failed.Error=ex is IOException?ex.Message:"整理中断或超时，请手动重试。";
                try{await Write(v=>v.Save(failed));}
                catch(Exception writeError){Warn("原摘录已保存，但后续更新未得到确认。"+writeError.Message);}
            }
        }
        finally{jobs--; if(!Quitting)MainView.Refresh();}
    }
    public async Task ViewShelf(Shelf dest,bool create=false,bool fromEditor=false)
    {
        if(Busy||editor!=null&&!fromEditor)throw new IOException("请先完成编辑或后台整理，再切换资料库。");
        switching=true;
        try
        {
            var next=await dest.Open(create);
            var old=Data;Data=next;old.Dispose();
            MainView.Build();MainView.Select("");
        }
        finally{switching=false;}
    }
    public void Switch(string root)
    {
        if(Busy)throw new IOException("请等待后台整理结束再切换资料库。");
        var next=new Vault(root,Settings.Home);var old=Data;Data=next;old.Dispose();
        if(!Shelf.SameFolder(Config.VaultPath,Data.Root))
        {
            Config.OtherMappings[Path.GetFullPath(Config.VaultPath)]=Config.Mappings;
            Config.Mappings=Config.OtherMappings.Remove(Data.Root,out var known)?known:[];
        }
        Config.VaultPath=Data.Root; Config.UseRemote=false;Config.Save();MainView.Build();MainView.Select("");
    }
    public async Task SwitchRemote(RemoteProfile target,bool create,bool refreshEditor=false)
    {
        if(Busy||editor!=null&&!(refreshEditor&&Data.Remote==target&&!create))throw new IOException("请先完成编辑或后台整理。");
        switching=true;
        try
        {
            var next=await Vault.OpenRemote(target,create);
            var prior=Data;
            var previous=Config.LastRemote;var remote=Config.UseRemote;var servers=Config.Servers.ToList();
            try{Config.LastRemote=target;Config.UseRemote=true;Shelf.Remember(Config,target);Config.Save();}
            catch{next.Dispose();Config.LastRemote=previous;Config.UseRemote=remote;Config.Servers=servers;throw;}
            Data=next;prior.Dispose();MainView.Build();MainView.Select("");
        }
        finally{switching=false;}
    }
}
