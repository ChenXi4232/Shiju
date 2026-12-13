using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Shiju;

internal sealed partial class NotebookPage
{
    readonly List<Shelf> additional=[];
    View Guide()
    {
        var hide=new CheckBox{IsChecked=cfg.HideGuide,Color=Main};
        var content=Column(18,Text("从一句话开始",27,Main,true),
            Text("保存原句和当时的想法，之后再补背景、按项目整理。",15,Faint),
            Box(Column(8,Text("01    直接摘录或追加上下文",17,Main,true),
                Text("选中文字后按 "+ShortcutLabel(cfg.Hotkey)+"，或在「新摘录」中粘贴。普通 ChatGPT 的背景由你追加，可分次粘贴前面的提问和回答。填入同一私人对话链接，方便以后归组。")),Mint),
            Box(Column(8,Text("02    选择对话所在的位置",17,Main,true),
                Text("本机对话默认存本机。远程 Codex 请先到「存储与同步」添加 SSH 位置，再选择对应服务器。保存前可以看到实际目标。")),Linen),
            Box(Column(8,Text("03    需要集中整理时再指定资料库",17,Main,true),
                Text("指定库只改变新摘录的去向。迁移或单向同步旧笔记要另行预览和确认。同步不调用 AI。整理服务与自动整理请在「设置」中单独选择。")),Linen),
            Row(7,hide,Text("不再自动显示，可在「设置」中重新打开",13,Faint)),
            Run("开始使用",()=>{
                if(hide.IsChecked!=cfg.HideGuide){cfg.HideGuide=hide.IsChecked;cfg.Save();}
                Show(0);return Task.CompletedTask;
            },true));
        content.Padding=30;content.MaximumWidthRequest=800;
        return new ScrollView{Content=content};
    }
    View ContextStorage(Vault book)
    {
        var groups=book.Notes.Where(TurnContexts.Eligible).GroupBy(n=>(n.Origin,n.ThreadId,n.TurnId))
            .Where(g=>g.Count()>1).ToArray();
        var legacy=groups.SelectMany(g=>g).Where(n=>n.ContextRef=="").ToArray();
        var panel=Column(9,Text("同轮上下文",17,Ink,true),
            Text($"当前库有 {groups.Length} 个对话轮次包含多条摘录，{legacy.Length} 条旧摘录仍内嵌原文。计数包含回收站。",14,Main),
            Text("新摘录可按位置共享完整的 Codex 问答。在已有摘录的「来源与上下文」中点「补全本轮问答」可回读原对话。下方合并旧片段只整理库内已有内容。",13,Faint));
        if(legacy.Length!=0)
        {
            var expected=book.SnapshotKey();
            panel.Children.Add(Run("预览合并旧上下文",async()=>{
                RequireIdleLibrary();
                if(book!=current||book.SnapshotKey()!=expected)throw new IOException("资料库有变化，请重新进入「存储与同步」。");
                if(book.Skipped!=0)throw new IOException("请先修复未能读取的文件，并重新打开资料库。");
                var sample=string.Join("\n",legacy.Take(4).Select(n=>"·  "+book.ProjectName(n.ProjectId)+"  /  "+Note.Short(n.Title,28)));
                if(!await DisplayAlertAsync("合并当前资料库的旧上下文？",
                    viewing!.Label+"\n\n"+sample+(legacy.Length>4?"\n…":"")+
                    $"\n\n将改写 {legacy.Length} 个 Markdown 文件，改为引用本库 .shiju 里的共享上下文。不会重新请求 AI。"+
                    "请先让其他设备升级到 1.6.0 或更高版本。旧版无法读取新引用。可先在下方导出 ZIP 备份。","确认合并","取消"))return;
                await book.ApplyTransfer(legacy.Select(n=>(n.Copy(),book.ProjectName(n.ProjectId))).ToArray(),expected);
                Show(2);SetStatus($"已为 {legacy.Length} 条旧摘录改用同轮上下文。");
            }));
        }
        return Box(panel);
    }

    View Storage()
    {
        var layout=Column(17);
        layout.Padding=new Thickness(28,22,28,36);
        layout.MaximumWidthRequest=920;
        layout.Children.Add(Split(Text("存储与同步",24,Ink,true),Act("新手指引",()=>Show(4)),GridLength.Star,GridLength.Auto));
        layout.Children.Add(Text("上方资料库只决定浏览位置。默认本机对话保存在本机，SSH 对话保存在对应服务器。",14,Faint));

        Picker Locations()
        {
            var p=Pick("资料库");p.ItemDisplayBinding=new Binding(nameof(Shelf.Label));
            p.ItemsSource=shelves.ToArray();
            return p;
        }
        var location=Locations();
        location.SelectedItem=cfg.Unified??viewing??shelves[0];
        var currentMode=Text(cfg.Unified==null?"当前设置  ·  跟随对话来源":"指定资料库  ·  "+cfg.Unified.Label,15,Main,true);
        async Task ChooseLocation(bool unified)
        {
            Shelf? dest=unified?location.SelectedItem as Shelf:null;
            if(unified&&dest==null)throw new IOException("请选择目标库。");
            if(dest!=null)
            {
                if(!await DisplayAlertAsync("将新摘录统一保存到这里？",dest.Label+"\n只改变后续保存位置，旧笔记需另行迁移或同步。","指定","取消"))return;
                using var check=await dest.Open(false);
            }
            var previous=cfg.Unified;
            cfg.Unified=dest;
            try{cfg.Save();}catch{cfg.Unified=previous;throw;}
            RebuildShelves();ReloadConnections();
            Show(2);
            SetStatus("已更新保存规则，原有笔记没有移动。");
        }
        layout.Children.Add(Box(Column(10,currentMode,location,
            Row(8,Run("指定此库",()=>ChooseLocation(true),true),Run("恢复跟随来源",()=>ChooseLocation(false)))),
            Mint));
        if(cfg.Unified!=null)
        {
            var source=Locations();
            source.SelectedItem=shelves.FirstOrDefault(s=>s!=cfg.Unified);
            var mode=Pick("操作类型","单向同步","迁移副本");
            var preview=Run("预览差异",async()=>{
                if(source.SelectedItem is not Shelf from||cfg.Unified is not Shelf to)throw new IOException("先添加并选择一个来源库。");
                await Review(from,to,mode.SelectedIndex==1);
            },true);
            layout.Children.Add(Box(Column(9,Text("其他资料库 → 指定库",17,Ink,true),
                Split(Field("来源库",source),Field("操作",mode),GridLength.Star,new GridLength(182)),
                Text("目标  ·  "+cfg.Unified.Label,13,Main),
                Text("单向同步只传活动笔记。迁移还包括回收站。两种操作均保留来源数据，必须确认预览才会写入。",13,Faint),preview)));
        }
        else layout.Children.Add(Box(Text("如需迁移旧数据或向一个资料库单向同步，请先明确指定目标库。",13,Faint),Linen));

        var kind=Pick("位置类型","SSH 服务器","本机目录");
        var alias=Input("例如 ResearchBox",cfg.LastRemote?.Alias??"");
        var folder=Input("Linux 上的资料库路径",cfg.LastRemote?.Folder??RemoteProfile.DefaultFolder);
        var local=Input("输入绝对路径",cfg.VaultPath);
        var ssh=Split(Field("SSH 别名",alias),Field("Linux 资料库",folder),new GridLength(186),GridLength.Star);
        var localField=Field("本机资料库路径",local);localField.IsVisible=false;
        var aliases=RemoteProfile.Names();
        var available=Pick("从本机 SSH 配置选择",aliases);
        available.SelectedIndex=-1;
        available.SelectedIndexChanged+=(_,_)=>{
            if(available.SelectedItem is string value){alias.Text=value;folder.Text=Shelf.RemoteFor(cfg,value).Folder;}
        };
        available.IsVisible=aliases.Length>0;
        kind.SelectedIndexChanged+=(_,_)=>{
            ssh.IsVisible=kind.SelectedIndex==0;
            available.IsVisible=ssh.IsVisible&&aliases.Length>0;
            localField.IsVisible=!ssh.IsVisible;
        };
        async Task Register()
        {
            var shelf=kind.SelectedIndex==0?new Shelf("",new RemoteProfile((alias.Text??"").Trim(),(folder.Text??"").Trim())):
                new Shelf((local.Text??"").Trim());
            if(!await DisplayAlertAsync("打开或创建资料库？",shelf.Label+"\n空目录会初始化为新资料库。该操作不改变统一保存位置。","继续","取消"))return;
            var opened=await shelf.Open(true);
            try
            {
                if(shelf.Remote is RemoteProfile sshProfile)
                {
                    var prior=cfg.Servers.ToList();
                    Shelf.Remember(cfg,sshProfile);
                    try{cfg.Save();}catch{cfg.Servers=prior;throw;}
                }
                else if(!additional.Contains(shelf))additional.Add(shelf);
            }
            catch{opened.Dispose();throw;}
            Adopt(opened,shelf);ReloadConnections();Show(2);
        }
        layout.Children.Add(Box(Column(10,Text("添加位置",17,Ink,true),kind,available,ssh,localField,
            Text("SSH 需要本机已经信任的别名及免交互登录。添加同名别名会更新该服务器默认路径。临时打开的本机目录仅在本次运行中列出。",12,Faint),
            Run("打开或创建",Register))));
        if(current!=null)layout.Children.Add(ContextStorage(current));
        layout.Children.Add(BackupPane());
        return new ScrollView{Content=layout};
    }

    View ContextSettings()
    {
        var rounds=Pick("回溯",Enumerable.Range(0,11).Select(i=>i==0?"仅所在轮":$"向前 {i} 轮").ToArray());
        rounds.SelectedIndex=Math.Clamp(cfg.HistoryRounds,0,10);
        var prompt=Area("背景整理提示词",130,cfg.BackgroundPrompt);
        var thought=new CheckBox{Color=Main,IsChecked=cfg.UseThought};
        var compact=new CheckBox{Color=Main,IsChecked=cfg.Compact};
        var limit=Pick("上下文长度","1500","3000","6000","12000");
        limit.SelectedIndex=Math.Max(0,Array.IndexOf(new[]{1500,3000,6000,12000},cfg.Limit));
        var keepDefault=new CheckBox{Color=Main,IsChecked=cfg.Keep};
        return Box(Column(9,Text("整理偏好",17,Ink,true),Field("Codex 问答范围",rounds),Field("背景提示词",prompt),
            Row(6,thought,Text("参考我的想法"),compact,Text("精简长问答")),
            Row(6,keepDefault,Text("新建时保存完整 Codex 问答"),limit,Text("AI 上下文字数上限",12,Faint)),
            Text("字数及回溯限制仅作用于 AI 整理。保存本轮完整问答不包括工具记录和推理过程。ChatGPT 只保存手动提供的内容。",12,Faint),
            Act("保存整理偏好",async()=>await Guard(()=>{
                cfg.Limit=int.Parse((string)limit.SelectedItem!);cfg.Keep=keepDefault.IsChecked;keep.IsChecked=cfg.Keep;
                cfg.HistoryRounds=Math.Max(0,rounds.SelectedIndex);
                cfg.BackgroundPrompt=string.IsNullOrWhiteSpace(prompt.Text)?BackgroundPolicy.DefaultPrompt:prompt.Text;
                cfg.UseThought=thought.IsChecked;cfg.Compact=compact.IsChecked;cfg.Save();
                SetStatus("已保存整理偏好。");return Task.CompletedTask;
            }))));
    }

    async Task Review(Shelf from,Shelf to,bool migration)
    {
        if(IsOrganizing)throw new IOException("请等整理完成再传输，避免写入未完成的版本。");
        if(from==to)throw new IOException("来源库和目标库必须不同。");
        SetStatus("正在读取两边的最新内容…");
        using var source=await from.Open(false);
        if(to.Matches(source))throw new IOException("两个位置指向同一个资料库。");
        using var target=await to.Open(false);
        var plan=Transfer.Preview(source,target,migration);
        if(plan.Items.Count==0){SetStatus(plan.Summary);return;}
        var result=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var modal=new ContentPage{BackgroundColor=Paper,Title="核对差异"};
        var rows=Column(12);
        var frame=new Grid{Padding=25,RowSpacing=12};
        var heading=Text(migration?"迁移到指定库":"同步到指定库",23,Ink,true);
        var sheet=new ScrollView{Content=rows};
        var items=plan.Items.OrderByDescending(i=>i.Conflict).ToList();
        var sameChat=items.ToLookup(i=>ChatLinks.ThreadKey(i.Source));
        var badge=Text("",13,Faint);
        const int size=16;
        int offset=0;
        void DisplayPage()
        {
            rows.Children.Clear();
            badge.Text=$"{offset+1}–{Math.Min(items.Count,offset+size)} / {items.Count}";
            foreach(var item in items.Skip(offset).Take(size))
            {
                var action=Pick("处理方式",item.Choices.ToArray());
                action.SelectedItem=item.Action;
                action.IsEnabled=item.Choices.Length>1;
                var projectName=Input("写入的项目名称",item.Project);
                projectName.TextChanged+=(_,e)=>item.Project=e.NewTextValue?.Trim()??"";
                var summary=Text("",12,Faint);
                void Explain()
                {
                    projectName.IsEnabled=item.Action is not ("保留目标" or "跳过");
                    summary.Text=item.Action switch
                    {
                        "保留两条"=>"另外保存一份，并记住这份副本供下次更新。",
                        "保留目标"=>"保留目标内容，记录本次对应关系。",
                        "合并"=>"合并想法、标签和星标，保留目标已有的标题和整理结果。",
                        "采用来源" or "恢复并采用来源"=>"将用来源正文替换目标正文。目标独有的想法或背景可能被覆盖。",
                        "暂不处理"=>"跳过这条，下次仍可重新核对。",
                        _=>"来源项目  ·  "+item.SourceProject
                    };
                }
                action.SelectedIndexChanged+=(_,_)=>{if(action.SelectedItem is string s){item.Action=s;Explain();}};
                Explain();
                var detail=Column(7,Text(item.Source.Title,16,Ink,true),Text(item.Reason,13,item.Conflict?Rust:Faint),
                    Split(Field("处理方式",action),Field("目标项目",projectName),new GridLength(206),GridLength.Star));
                detail.Children.Add(summary);
                var key=ChatLinks.ThreadKey(item.Source);
                if(key!=""&&item.Choices.Length>1&&sameChat[key].Skip(1).Any())
                    detail.Children.Add(Act("将项目名用于同一对话的其他可编辑项",()=>{
                        if(string.IsNullOrWhiteSpace(item.Project)||!projectName.IsEnabled)return;
                        foreach(var peer in sameChat[key].Where(x=>x.Action is not ("跳过" or "保留目标")))
                            peer.Project=item.Project;
                        DisplayPage();
                    }));
                if(item.Differences.Length>0)detail.Children.Add(Text("差异  ·  "+string.Join("、",item.Differences),12,Rust));
                string Body(Note n,Vault v)=>v.ProjectName(n.ProjectId)+(n.Deleted?"  ·  回收站":"")+
                    $"\n{n.Title}\n{n.Quote}\n我的想法  {n.Thought}\n标签  {string.Join("、",n.Tags)}\n背景  {n.Background}\n启发  {n.Insight}\n"+
                    $"来源  {n.ChatTitle} {n.Origin}  ·  {n.Created:yyyy-MM-dd HH:mm}"+(n.KeepContext?$"\n{n.Question}\n{n.Context}":"");
                if(item.Target is Note other&&item.Conflict)
                    detail.Children.Add(Split(Field("来源版本",ReadOnly(Body(item.Source,source),13)),
                        Field("已有版本",ReadOnly(Body(other,target),13)),GridLength.Star,GridLength.Star));
                else detail.Children.Add(Text(Note.Short(item.Source.Quote,114),13,Faint));
                rows.Children.Add(Box(detail,item.Conflict?Conflict:Linen));
            }
            _=sheet.ScrollToAsync(0,0,false);
        }
        AddRow(frame,Column(5,heading,Text(from.Label+"   →   "+to.Label,13,Faint),Text(plan.Summary,14,Main,true),
            Text("冲突置顶。核对处理方式和项目后，确认将应用所有页的选择。不会删除来源笔记。",13,Faint)),GridLength.Auto);
        AddRow(frame,sheet,GridLength.Star);
        var pager=Row(8,Act("上一页",()=>{if(offset>0){offset-=size;DisplayPage();}}),badge,
            Act("下一页",()=>{if(offset+size<items.Count){offset+=size;DisplayPage();}}));
        var apply=Act("确认全部页",async()=>{
            int toWrite=items.Count(i=>i.Action is not ("跳过" or "暂不处理"));
            int replace=items.Count(i=>i.Action is "采用来源" or "恢复并采用来源");
            string describe=$"目标为 {to.Label}\n将写入 {toWrite} 条，含 {replace} 条采用来源的替换操作。跳过 {items.Count-toWrite} 条。";
            if(toWrite==0||await modal.DisplayAlertAsync("确认单向写入？",describe,"写入目标库","返回核对"))
                result.TrySetResult(true);
        },true);
        AddRow(frame,Split(pager,Row(8,Act("取消",()=>result.TrySetResult(false)),apply),GridLength.Star,GridLength.Auto),GridLength.Auto);
        modal.Content=frame;
        modal.Disappearing+=(_,_)=>result.TrySetResult(false);
        DisplayPage();
        await Navigation.PushModalAsync(modal);
        using var cancellation=stop.Token.Register(()=>result.TrySetResult(false));
        bool commit=await result.Task;
        if(stop.IsCancellationRequested)return;
        if(Navigation.ModalStack.LastOrDefault()==modal)await Navigation.PopModalAsync();
        if(!commit){SetStatus("已取消，尚未写入。");return;}
        SetStatus("正在写入指定资料库…");
        string info=await plan.ExecuteAsync();
        if(current!=null&&(to.Matches(current)||current.StorageKey==target.StorageKey))
        {
            try{await Inspect(to,false);}catch{info+=" 当前视图刷新失败，请重新打开资料库后核对。";}
        }
        SetStatus(info);
        await DisplayAlertAsync("操作结果",info,"知道了");
    }
}
