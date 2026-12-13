using System.Windows;
using System.Windows.Controls;
using static Shiju.Ui;

namespace Shiju;
internal sealed class Preferences:Window
{
    readonly Program app;
    readonly ServiceFields services;
    readonly CheckBox dark,keep;
    readonly TextBox shortcut;
    readonly BackgroundFields fields;
    readonly ComboBox limit;
    readonly ComboBox host;
    readonly TextBox folder;
    readonly TextBlock remoteStatus;
    bool connecting;
    readonly StackPanel mappings=Col();
    public Preferences(Program app)
    {
        this.app=app;Ui.Window(this,"拾句设置",620,805);WindowStartupLocation=WindowStartupLocation.CenterOwner;
        MinWidth=510;MinHeight=435;
        var cfg=app.Config;
        services=new ServiceFields(this,app);
        var body=Col();
        void Section(string text)=>body.Children.Add(Txt(text,17,Ink,true).M(0,20,0,7));
        string Route()=>cfg.Unified is {} unified?"统一库  ·  "+unified.Label:
            "跟随来源  ·  本机与直接摘录存本机，远程 Codex 存对应服务器。";
        var route=Selectable(Route(),13);
        body.Children.Add(Box(Col(Txt("新摘录的保存位置",16,Teal,true),route.M(0,6),
            Btn("保存位置、迁移与单向同步",()=>{
                if(services.Busy||connecting)throw new IOException("请先完成登录或连接。");
                var storage=new StorageWindow(app){Owner=this};
                storage.ShowDialog();
                if(storage.ChangedView){Close();return;}
                route.Text=Route();MapRows();
            },true).M(0,10)),Soft,16,12,Edge).M(0,12));
        var names=RemoteProfile.Names();
        var last=cfg.LastRemote;
        host=Combo(names,last?.Alias??names.FirstOrDefault()??"",true);
        folder=Entry(last?.Folder??RemoteProfile.DefaultFolder);
        remoteStatus=Txt(app.Data.Remote==null?"当前使用本机库。切换后不会迁移或删除已有笔记。":"当前远程库  ·  "+app.Data.Root,12,Sub);
        var connectRemote=Btn("连接并浏览",RunAsync(()=>Connect(false)),true);
        var checkRemote=Btn("测试连接",RunAsync(()=>Connect(true)));
        var actions=Row(checkRemote,connectRemote.M(8));
        if(app.Data.Remote!=null)actions.Children.Add(Btn("切回本机",()=>{app.Switch(cfg.VaultPath);Close();}).M(8));
        body.Children.Add(Box(Col(Txt("SSH 远程资料库",16,Teal,true),remoteStatus.M(0,6),
            Pair(Field("SSH 主机别名",host),Field("Linux 资料库目录",folder.W(260)).M(10)),
            Txt("使用 Windows SSH 配置。连接会记住该主机的资料库目录，保留现有保存规则。",12,Sub).M(0,10),
            actions.M(0,12)),Soft,16,12,Edge).M(0,12));

        Section("摘录偏好");
        shortcut=Entry(cfg.Hotkey);
        body.Children.Add(Pair(Txt("全局快捷键",14),shortcut.W(190)));
        body.Children.Add(Txt("组合 Ctrl、Alt 或 Shift 与一个英文字母。至少含 Ctrl 或 Alt。",12,Sub).M(0,5));
        dark=Check("深色界面",cfg.Dark);keep=Check("保留问题与附近原文",cfg.Keep);
        body.Children.Add(Row(dark,keep.M(18)).M(0,14,0,6));
        Section("AI 整理");
        body.Children.Add(services.Panel);
        Closing+=(_,e)=>{if(connecting||services.Busy)e.Cancel=true;};
        limit=Combo(["1500","3000","6000","12000"],cfg.Limit.ToString());
        body.Children.Add(Pair(Txt("全部问答片段的总字符上限",13,Sub),limit.W(120)).M(0,12));
        body.Children.Add(Txt("各轮共享字符上限，关闭精简后仍会截断超长内容。原句和想法单独计入。",12,Sub).M(0,10));
        fields=new BackgroundFields(cfg);
        body.Children.Add(fields.Panel.M(0,16));
        Section("当前资料库与备份");
        body.Children.Add(Box(Selectable(app.Data.Root,13,Sub),Soft,11));
        if(app.Data.Remote==null)
        {
            body.Children.Add(new WrapPanel{Children={
                Btn("打开目录",()=>Open(app.Data.Root)),Btn("更改本机默认库",Switch).M(6),Btn("导出 ZIP",Export).M(6),Btn("导入 ZIP",Import).M(6)}}.M(0,10));
            body.Children.Add(Txt("ZIP 含原文、个人想法和已保存的背景，采用明文。导入会新建独立资料库并设为本机默认库，不覆盖已有笔记。",12,Sub).M(0,9));
        }
        else
        {
            body.Children.Add(Btn("将当前远程快照导出到本机 ZIP",Export).M(0,10));
            body.Children.Add(Txt("导出为明文，含目录映射。其他电脑有更新时，请先刷新远程库。",12,Sub).M(0,9));
        }
        Section("项目与目录");
        body.Children.Add(Txt(app.Data.Remote==null?"可将多个研究目录指向同一项目。映射仅保存在这台电脑上。项目改名不改变原文件夹。":"映射存储在远程库，Linux 目录区分大小写。可将多个工作目录指向同一项目。",12,Sub).M(0,0,0,7));
        body.Children.Add(mappings);MapRows();
        body.Children.Add(LinkButton("＋  添加目录映射",RunAsync(AddMapping)).M(0,6));
        body.Children.Add(Rule().M(0,14,0,9));
        body.Children.Add(LinkButton("开源协议与第三方许可",ShowLicenses));
        body.Children.Add(Pair(Txt("拾句  1.4.0    ·    "+(app.Data.Remote==null?"本机":"SSH"),12,Sub),LinkButton("退出拾句",()=>{Close();app.QuitApp();})));
        var cancel=Btn("关闭",Close);cancel.IsCancel=true;
        var footer=Pair(Txt("账户与资料库操作即时生效",12,Sub),Row(cancel,Btn("保存偏好",Save,true).M(8)));
        var view=Scroll(body.M(24,0,24,20));
        var jump=LinkButton("AI 整理",()=>{view.ScrollToVerticalOffset(services.Panel.TranslatePoint(new Point(0,0),body).Y-40);});
        var guide=LinkButton("新手指引",()=>app.ShowGuide(this));
        Content=Frame(Pair(Txt("设置与迁移",21,Ink,true),Row(jump,guide)).M(24,14,24,0),view,Col(Rule(),footer.M(24,12,24,12)));
    }
    void ShowLicenses()
    {
        var w=new Window{Owner=this};
        Ui.Window(w,"拾句 · 开源协议与第三方许可",730,570);
        w.WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var assembly=typeof(Preferences).Assembly;
        const string prefix="Shiju.Licenses.";
        var names=assembly.GetManifestResourceNames().Where(n=>n.StartsWith(prefix)).Select(n=>n[prefix.Length..]).ToList();
        var list=Combo(names,"MIT.txt");
        var view=Selectable("",13);
        view.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        void LoadText()
        {
            using var stream=assembly.GetManifestResourceStream(prefix+list.SelectedItem)!;
            using var r=new StreamReader(stream);view.Text=r.ReadToEnd();view.ScrollToHome();
        }
        list.SelectionChanged+=(_,_)=>LoadText();LoadText();
        w.Content=Frame(list.M(20,18,20,10),view.M(22,8,22,16));
        w.ShowDialog();
    }
    async Task Connect(bool check)
    {
        if(services.Busy)throw new IOException("请先完成或取消登录。");
        var target=new RemoteProfile(host.Text.Trim(),folder.Text.Trim());
        if(!RemoteProfile.ValidAlias(target.Alias))throw new IOException("请填写 SSH 主机别名。");
        if(!check&&!(target.Folder.StartsWith("~/")||target.Folder.StartsWith('/')))throw new IOException("请填写 Linux 绝对路径或 ~/ 开头的路径。");
        bool done=false;
        connecting=true;IsEnabled=false;
        remoteStatus.Text=check?"正在验证 SSH 和远程 Codex…":"正在打开远程库…";
        try
        {
            if(check)
            {
                bool any=await Task.Run(()=>RemoteSource.Probe(target.Alias));
                remoteStatus.Text=any?"SSH 和远程 Codex 可用，已发现会话。":"SSH 已连接，远程 Codex 暂未列出会话。";
                remoteStatus.Foreground=Teal;
            }
            else
            {
                await app.SwitchRemote(target,true);
                done=true;
            }
        }
        catch{remoteStatus.Text="连接未完成，未切换资料库。";remoteStatus.Foreground=Red;throw;}
        finally{connecting=false;IsEnabled=true;}
        if(done)Close();
    }
    void MapRows()
    {
        mappings.Children.Clear();
        foreach(var p in app.Data.Projects.Where(p=>p.Id!="inbox"))
            mappings.Children.Add(Pair(One(p.Name,13,Ink,true),LinkButton("改名",RunAsync(async()=>{
                var name=Ask("项目名称",p.Name,this);if(name==null)return;
                await app.Write(v=>v.Rename(p.Id,name));MapRows();app.MainView.Select("");
            }))));
        foreach(var (path,id) in app.Data.Paths(app.Config).ToArray())
        {
            var label=One(path,12,Sub);label.ToolTip=path;
            mappings.Children.Add(Pair(label,Row(One(Note.Short(app.Data.ProjectName(id),10),13,Teal),LinkButton("移除",RunAsync(async()=>{
                await app.Write(v=>v.SetMapping(app.Config,path,null));MapRows();
            })))));
        }
    }
    async Task AddMapping()
    {
        string path;
        if(app.Data.Remote!=null)
        {
            path=Ask("Linux 项目绝对路径","/",this)??"";
            if(path=="")return;
            if(!path.StartsWith('/'))throw new IOException("请输入远程 Linux 绝对路径。");
        }
        else
        {
            var dialog=new Microsoft.Win32.OpenFolderDialog{Title="选择项目工作目录"};
            if(dialog.ShowDialog(this)!=true)return;
            path=dialog.FolderName;
        }
        var name=Ask("输入项目名称，可与已有项目同名",app.Data.Suggest(path,app.Config),this);
        if(string.IsNullOrEmpty(name))return;
        await app.Write(v=>v.SetMapping(app.Config,path,v.GetOrCreate(name).Id));MapRows();app.MainView.Refresh();
    }
    void Switch()
    {
        var dlg=new Microsoft.Win32.OpenFolderDialog{Title="更改本机默认库，选择资料库根目录或空文件夹"};
        if(dlg.ShowDialog(this)!=true)return;
        app.Switch(dlg.FolderName);Close();
    }
    void Export()
    {
        var dlg=new Microsoft.Win32.SaveFileDialog{Title="导出可迁移资料库",FileName="拾句-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip",Filter="ZIP 压缩文件|*.zip"};
        if(dlg.ShowDialog(this)!=true)return;
        if(File.Exists(dlg.FileName))throw new IOException("请使用新的文件名，已有备份将被保留。");
        app.Data.Export(dlg.FileName);Warn("已导出 "+app.Data.Notes.Count+" 条摘录，含回收站。");
    }
    void Import()
    {
        if(app.Busy)throw new IOException("请等待后台整理结束再导入。");
        var dlg=new Microsoft.Win32.OpenFileDialog{Title="导入拾句备份",Filter="ZIP 压缩文件|*.zip"};
        if(dlg.ShowDialog(this)!=true)return;
        var dest=new Microsoft.Win32.OpenFolderDialog{Title="选择存放新资料库的位置"};
        if(dest.ShowDialog(this)!=true)return;
        app.Switch(Vault.Import(dlg.FileName,dest.FolderName));Close();
    }
    void Save()
    {
        services.Validate();
        var hotkey=shortcut.Text.Trim();
        if(!app.Hotkeys.Register(hotkey))throw new IOException("快捷键格式无效或已被占用。可尝试 Ctrl+Alt+J。");
        app.Registered=true;
        var cfg=app.Config;cfg.Hotkey=hotkey;cfg.Keep=keep.IsChecked==true;services.Save(cfg);
        cfg.Dark=dark.IsChecked==true;cfg.Limit=int.Parse(limit.Text);
        var policy=fields.Value;cfg.HistoryRounds=policy.Rounds;cfg.UseThought=policy.UseThought;cfg.BackgroundPrompt=policy.Instruction;
        cfg.Save();Dark=cfg.Dark;app.MainView.Build();Close();
        if(!Ai.Ready(cfg.Service))_=app.RefreshModels();
    }
}
