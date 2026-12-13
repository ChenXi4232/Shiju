using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using static Shiju.Ui;

namespace Shiju;

internal sealed class StorageWindow : Window
{
    readonly Program app;
    readonly ObservableCollection<Shelf> shelves=[];
    readonly ComboBox destination=Combo([],""),source=Combo([],"");
    readonly TextBlock mode=Txt("",16,Teal,true),hint=Txt("",12,Sub),status=Txt("",13,Sub);
    readonly TextBox route=Selectable("",13),direction=Selectable("",13);
    readonly Button follow,designate,migrate,sync;
    bool working;
    public bool ChangedView {get;private set;}

    public StorageWindow(Program app,Shelf? example=null)
    {
        this.app=app;
        Ui.Window(this,"拾句 · 保存位置与同步",700,750);
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        MinWidth=Math.Min(Width,500);MinHeight=Math.Min(Height,430);
        var cfg=app.Config;
        Add(new(cfg.VaultPath));
        foreach(var profile in cfg.Servers)Add(new("",profile));
        if(cfg.LastRemote is {} last)Add(new("",last));
        var current=Add(example??Shelf.Of(app.Data));
        var chosen=cfg.Unified==null?current:Add(cfg.Unified);
        foreach(var picker in new[]{destination,source})
        {
            picker.DisplayMemberPath=nameof(Shelf.Label);
            picker.ItemsSource=shelves;
        }
        destination.SelectedItem=chosen;
        source.SelectedItem=current!=chosen?current:shelves.FirstOrDefault(x=>x!=chosen);
        follow=Btn("恢复跟随来源",()=>SaveRoute(null));
        designate=Btn("设为统一库",RunAsync(()=>Run("正在检查并打开资料库…",Designate)),true);
        var browse=Btn("仅切换浏览",RunAsync(()=>Run("正在切换资料库…",Browse)));
        browse.ToolTip="切换后将关闭设置页。请先保存尚未生效的偏好。";
        migrate=Btn("预览安全迁移",RunAsync(()=>Run("正在读取两边的资料库…",()=>Preview(true))));
        sync=Btn("预览单向同步",RunAsync(()=>Run("正在读取两边的资料库…",()=>Preview(false))),true);
        var close=Btn("完成",Close);close.IsCancel=true;
        var body=Col(
            Box(Col(Pair(mode,follow),route.M(0,5),
                Txt("跟随来源时，本机 Codex 和直接摘录存本机，远程 Codex 存对应 SSH 服务器。",13,Sub).M(0,6)),Active,15,11),
            Txt("选择资料库",16,Ink,true).M(0,18,0,8),
            Picker(destination),Row(designate,browse.M(8)).M(0,10),
            Txt("设为统一库后，所有新摘录都保存在这里。可在空目录建库。已有摘录仍在原库，切换浏览不会更改保存位置。",13,Sub).M(0,9),
            Txt("要添加 SSH 资料库，请返回设置连接服务器。",12,Sub).M(0,4),
            Rule().M(0,18,0,14),
            Txt("从其他资料库复制到统一库",16,Ink,true),
            Txt("选择来源",13,Sub,true).M(0,10,0,5),Picker(source),
            direction.M(0,10),hint.M(0,5),
            Box(Col(Txt("安全迁移包含回收站。单向同步只处理有效摘录，不传播删除。",13,Ink),
                Txt("两种方式均保留源库。先预览项目归属和冲突，确认后才写入目标。目录映射留在各自的库中。",13,Sub).M(0,5),
                Row(migrate,sync.M(8)).M(0,12)),Soft,14,10,Edge).M(0,12));
        Content=Frame(Col(Txt("保存位置与同步",21,Ink,true),
            One("正在浏览  ·  "+current.Label,12,Sub)).M(24,16,24,12),
            Scroll(body.M(24,0,24,16)),Col(Rule(),Pair(status.M(0,0,10),close).M(24,12,24,12)));
        destination.SelectionChanged+=(_,_)=>Refresh();
        source.SelectionChanged+=(_,_)=>Refresh();
        Closing+=(_,e)=>{if(working)e.Cancel=true;};
        Refresh();
    }

    static bool Same(Shelf a,Shelf b)=>a.Remote is {} x?
        b.Remote is {} y&&x.Alias.Equals(y.Alias,StringComparison.OrdinalIgnoreCase)&&x.Folder.TrimEnd('/')==y.Folder.TrimEnd('/'):
        b.Remote==null&&Shelf.SameFolder(a.LocalPath,b.LocalPath);
    Shelf Add(Shelf item)
    {
        var existing=shelves.FirstOrDefault(x=>Same(x,item));
        if(existing!=null)return existing;
        shelves.Add(item);return item;
    }
    DockPanel Picker(ComboBox picker)=>Pair(picker,Btn("本机文件夹…",()=>{
        var dialog=new Microsoft.Win32.OpenFolderDialog{Title=picker==source?"选择已有的来源资料库":"选择资料库根目录或空文件夹"};
        if(dialog.ShowDialog(this)==true)picker.SelectedItem=Add(new(dialog.FolderName));
    }).M(8));
    void Refresh()
    {
        var unified=app.Config.Unified;
        mode.Text=unified==null?"新摘录跟随来源":"新摘录存入统一库";
        route.Text=unified?.Label??"本机默认目录  ·  "+app.Config.VaultPath;
        follow.IsEnabled=unified!=null;
        var candidate=destination.SelectedItem as Shelf;
        var from=source.SelectedItem as Shelf;
        destination.ToolTip=candidate?.Label;source.ToolTip=from?.Label;
        bool applied=unified!=null&&candidate!=null&&Same(candidate,unified);
        designate.IsEnabled=candidate!=null&&!applied;
        direction.Text=(from==null?"":"来源  ·  "+from.Label+"\n")+"目标  ·  "+(unified?.Label??"尚未指定统一库");
        hint.Text=unified==null?"请先设定统一库，再选择其他来源。":
            !applied?"上方选择尚未生效。请设为统一库，或重新选中当前统一库。":
            from==null||Same(from,unified)?"请选择与目标不同的来源资料库。":"";
        hint.Visibility=hint.Text==""?Visibility.Collapsed:Visibility.Visible;
        migrate.IsEnabled=sync.IsEnabled=hint.Text=="";
        status.Text="保存位置的更改立即生效。";
    }
    void SaveRoute(Shelf? next)
    {
        if(app.Busy)throw new IOException("请等待正在进行的整理或写入完成。");
        var cfg=app.Config;
        var previous=cfg.Unified;
        cfg.Unified=next;
        try{cfg.Save();}
        catch{cfg.Unified=previous;throw;}
        Refresh();
        status.Text=next==null?"已恢复跟随来源。原统一库中的摘录会保留。":"已设为统一库。已有摘录可在下方手动迁移。";
    }
    async Task Designate()
    {
        var selected=(Shelf)destination.SelectedItem;
        using var test=await selected.Open(true);
        SaveRoute(selected);
        if((source.SelectedItem is not Shelf origin||Same(origin,selected))&&!selected.Matches(app.Data))
        {
            source.SelectedItem=Add(Shelf.Of(app.Data));
            status.Text="已设为统一库。可从正在浏览的资料库迁移已有摘录。";
        }
    }
    async Task Browse()
    {
        await app.ViewShelf((Shelf)destination.SelectedItem);
        ChangedView=true;
    }
    async Task Preview(bool migration)
    {
        var from=(Shelf)source.SelectedItem;
        var to=app.Config.Unified??throw new IOException("请先设定统一库。");
        if(!Same(to,(Shelf)destination.SelectedItem)||Same(from,to))throw new IOException("请核对来源与统一库。");
        // Independent snapshots keep the active library usable if the preview is cancelled.
        using var origin=await from.Open();
        using var target=await to.Open();
        var plan=Transfer.Preview(origin,target,migration);
        if(plan.Items.Count==0){status.Text="来源中没有可传输的摘录。";return;}
        var preview=new TransferWindow(plan,from.Label,to.Label,migration){Owner=this};
        if(preview.ShowDialog()!=true){status.Text="已取消，本次未写入。";return;}
        if(app.Busy||app.Config.Unified!=to)throw new IOException("当前状态已变化，请重新预览。");
        status.Text="正在核对版本并写入统一库，请稍候…";
        var result=await plan.ExecuteAsync();
        status.Text=result;
        if(to.Matches(app.Data)||target.StorageKey==app.Data.StorageKey)
        {
            try{await app.ViewShelf(Shelf.Of(app.Data));}
            catch(Exception ex){Warn(result+"\n当前视图刷新失败，请重新打开资料库。\n"+ex.Message);}
        }
    }
    async Task Run(string message,Func<Task> action)
    {
        if(working||app.Busy||app.Transferring)throw new IOException("请等待正在进行的整理或写入完成。");
        working=app.Transferring=true;
        ((UIElement)Content).IsEnabled=false;
        status.Text=message;
        try{await action();}
        catch{status.Text="操作未完成，请核对提示。";throw;}
        finally{working=app.Transferring=false;((UIElement)Content).IsEnabled=true;}
        if(ChangedView)Close();
    }
}
