using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using TextEditor=Microsoft.Maui.Controls.Editor;

namespace Shiju;

internal sealed partial class NotebookPage
{
    const int AntigravityIndex=3;
    bool IsAgDraft=>origin.SelectedIndex==AntigravityIndex;
    readonly Picker origin=LabeledPicker("来源","普通 ChatGPT","本机 Codex","SSH Codex","Antigravity");
    readonly Picker connection=LabeledPicker("选择保存过的 SSH 位置");
    readonly Entry link=Input("可选，粘贴当前对话链接");
    readonly Entry project=Input("留空时，优先沿用同一对话已有的项目");
    readonly TextEditor excerpt=Area("粘贴值得留住的一句话",122);
    readonly TextEditor idea=Area("当时为什么停下来？",80);
    readonly TextEditor supplement=Area("追加原问题、上文或相关回复",108);
    readonly Label destination=Text("",15,Main,true);
    readonly Label captureHint=Text("",13,Faint);
    readonly CheckBox keep=Check();
    readonly CheckBox organize=Check();
    readonly Label serviceCaption=Text("",13,Main,true);
    readonly Label disclosure=Text("",12,Faint);
    readonly Picker style=LabeledPicker("上下文","直接摘录","追加上下文");
    VerticalStackLayout more=null!,sshSource=null!,chatContext=null!,linkField=null!;
    HorizontalStackLayout keepRow=null!;
    string? draftId;

    View Compose()
    {
        keep.IsChecked=cfg.Keep;
        connection.ItemDisplayBinding=new Binding(nameof(RemoteProfile.Alias));
        more=Column(7,supplement,Run("从剪贴板追加一段",()=>Paste(supplement,true)));
        chatContext=Column(8,Field("背景材料",style),more);
        linkField=Field("来源链接  ·  选填",link);
        var antigravity=AntigravityControls();
        keepRow=Row(6,keep,Text("在资料库保存本轮完整提问和回复，按位置标记摘录",13,Faint));
        sshSource=Column(6,Split(Field("实际运行对话的服务器",connection),Run("选择远程对话",ChooseRemoteThread),GridLength.Star,GridLength.Auto),
            Text("新服务器可在「存储与同步」中添加。读取对话与保存位置分别确定。",12,Faint));
        var body=Column(13,Text("新摘录",24,Ink,true),
            Split(Field("对话来源",origin),Field("项目",project),new GridLength(212),GridLength.Star),
            sshSource,
            Column(6,Split(Text("摘录原句",14,Ink,true),Run("从剪贴板粘贴",()=>Paste(excerpt,false)),GridLength.Star,GridLength.Auto),excerpt),
            Field("我的想法  ·  选填",idea),chatContext,
            antigravity,linkField,keepRow,captureHint);
        var commit=Run("保存摘录",CommitCapture,true);
#if WINDOWS
        commit.HandlerChanged+=(_,_)=>{
            if(commit.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.Button button)return;
            var accelerator=new Microsoft.UI.Xaml.Input.KeyboardAccelerator{
                Key=Windows.System.VirtualKey.Enter,Modifiers=Windows.System.VirtualKeyModifiers.Control};
            accelerator.Invoked+=async(_,e)=>{e.Handled=true;if(activeTab==1)await Guard(CommitCapture);};
            button.KeyboardAccelerators.Add(accelerator);
        };
        commit.Text="保存  Ctrl + Enter";
#endif
        var footer=Column(3,Split(Column(2,destination,Row(6,organize,serviceCaption)),Row(8,Run("清空",ClearDraft),commit),GridLength.Star,GridLength.Auto),disclosure);
        footer.Padding=new Thickness(24,10,24,12);footer.BackgroundColor=Mint;
        organize.CheckedChanged+=(_,_)=>ExplainService();
        RefreshService();
        body.Padding=new Thickness(30,24,30,36);
        body.MaximumWidthRequest=820;
        body.HorizontalOptions=LayoutOptions.Fill;
        origin.SelectedIndexChanged+=(_,_)=>{agMatch=null;UpdateDestination();};
        connection.SelectedIndexChanged+=(_,_)=>UpdateDestination();
        style.SelectedIndexChanged+=(_,_)=>UpdateDestination();
        ReloadConnections();
        UpdateDestination();
        var frame=new Grid();
        AddRow(frame,new ScrollView{Content=body},GridLength.Star);
        AddRow(frame,footer,GridLength.Auto);
        return frame;
    }
    void ReloadConnections()
    {
        var prior=connection.SelectedItem as RemoteProfile;
        var choices=shelves.Select(s=>s.Remote).OfType<RemoteProfile>().DistinctBy(p=>p.Alias).ToList();
        connection.ItemsSource=choices;
        if(prior!=null&&choices.Contains(prior))connection.SelectedItem=prior;
        else connection.SelectedIndex=choices.Count==1?0:-1;
    }
    string OriginAlias()=>origin.SelectedIndex==2&&connection.SelectedItem is RemoteProfile p?p.Alias:"";
    void UpdateDestination()
    {
        bool chat=origin.SelectedIndex==0||IsAgDraft;
        UpdateAntigravityControls();
        sshSource.IsVisible=origin.SelectedIndex==2;
        chatContext.IsVisible=chat&&agMatch==null;
        linkField.IsVisible=!IsAgDraft;
        keepRow.IsVisible=!chat;
        more.IsVisible=chat&&style.SelectedIndex==1;
        link.Placeholder=chat?"可选，https://chatgpt.com/c/…":"可选，Codex 对话链接或会话 ID";
        captureHint.Text=IsAgDraft?agMatch!=null?"保存时将保留选中的问答，同轮摘录共用原文。AI 整理只参考这一轮和允许的个人想法。":
            style.SelectedIndex==1?"只保存你提供的材料。切回直接摘录可从本机匹配问答。":
            "对话 ID 用于归组。点「匹配本机问答」才会读取本机日志，留空时查找近期对话。整理服务沿用当前设置。":
            chat?"普通聊天只会保存你提供的内容。链接用于返回原会话，不会读取云端历史。":
            "填写对话链接可定位原句。保留完整问答会在目标库写入本轮可见文字，AI 整理仍按设置截取。省略链接可直接保存。";
        string alias=OriginAlias();
        if(sshSource.IsVisible&&alias==""){destination.Text="请先选择来源服务器。";return;}
        try{destination.Text=(cfg.Unified==null?"跟随来源  ·  ":"指定资料库  ·  ")+Shelf.For(cfg,alias).Label;}
        catch(IOException ex){destination.Text=ex.Message;}
    }
    static async Task Paste(TextEditor target,bool append)
    {
        var value=await Clipboard.Default.GetTextAsync();
        if(string.IsNullOrWhiteSpace(value))throw new IOException("剪贴板中没有文字。");
        target.Text=append&&!string.IsNullOrWhiteSpace(target.Text)?target.Text.TrimEnd()+"\n\n"+value:value;
    }
    async Task ChooseRemoteThread()
    {
        var alias=OriginAlias();
        if(alias=="")throw new IOException("请先选定服务器。");
        SetStatus("正在读取 "+alias+" 的近期 Codex 对话…");
        var threads=await RemoteSource.Recent(alias);
        if(threads.Length==0)throw new IOException("未找到近期远程对话。可粘贴具体会话 ID。");
        var names=threads.Select((t,i)=>$"{i+1}  {Note.Short(t.Title,36)}  ·  {Note.Short(t.Cwd,48)}").ToArray();
        var chosen=await DisplayActionSheetAsync("选择原句所在对话","取消",null,names);
        int index=Array.IndexOf(names,chosen);
        if(index<0||alias!=OriginAlias()){SetStatus("未更改来源。");return;}
        link.Text=threads[index].Id;SetStatus("已选择 "+threads[index].Title+"。保存时会核对原句。");
    }
    async Task ClearDraft()
    {
        if(await DisplayAlertAsync("清空这条草稿？","未保存的文字将丢失。","清空","取消"))ResetDraft();
    }
    void ResetDraft()
    {
        agMatch=null;agId.Text="";
        excerpt.Text=idea.Text=supplement.Text=link.Text=project.Text="";
        style.SelectedIndex=0;draftId=null;keep.IsChecked=cfg.Keep;
        RefreshService();UpdateDestination();
    }
    async Task<(bool Continue,string Path)> LocateSource(Note note,string url,bool requireMatch)
    {
        string alias=note.Origin;
        if(alias!=""&&Shelf.Verified(cfg,alias)==null)throw new IOException("请先在「存储与同步」核对并添加当前摘录的 SSH 来源。");
        note.ThreadId=ChatLinks.ThreadFrom(url);
        if(note.ThreadId=="")throw new IOException("请填写可识别的 Codex 链接或会话 ID。");
        if(ChatLinks.RemoteHint(url))
        {
            var linkedHost=ChatLinks.Alias(url);
            if(alias==""||linkedHost!=""&&!string.Equals(alias,linkedHost,StringComparison.OrdinalIgnoreCase))
                throw new IOException("此链接指向远程会话，请先选择 SSH Codex 并核对来源服务器。");
            if(linkedHost==""&&!await DisplayAlertAsync("核实来源主机","无法从对话链接核对 SSH 别名。仅当确认来源为 "+alias+" 时再继续。","确认来源","取消"))return (false,"");
        }
        if(!Guid.TryParse(url,out _))note.ChatUri=url;
        SetStatus("正在定位原句…");
        Source? found=null;
        try
        {
            var window=new ReadWindow(Compact:cfg.Compact,Full:note.KeepContext);
            found=await Task.Run(()=>alias==""?Codex.Locate(note.ThreadId,note.Quote,note.Limit,5,window):
                RemoteSource.Locate(alias,note.ThreadId,note.Quote,note.Limit,5,window));
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or PlatformNotSupportedException or System.ComponentModel.Win32Exception or OperationCanceledException)
        { /* Leave the input intact until the user decides whether to save it unbound. */ }
        if(found is {Hits.Count:>0})
        {
            int index=0;
            if(found.Hits.Count>1||found.More)
            {
                var choices=found.Hits.Select((h,i)=>{
                    string sample=h.Start>=0?Codex.Slice(h.FullAnswer,h.Start,68):h.Nearby;
                    return $"{i+1}  {h.Reply:MM-dd HH:mm}  ·  {Note.Short(h.Question,26)}  ·  第 {h.Occurrence+1} 处  ·  {Note.Short(sample,68)}";
                }).ToArray();
                var picked=await DisplayActionSheetAsync("原句出现多次，请核对对应问题","取消",null,choices);
                index=Array.IndexOf(choices,picked);
                if(index<0){SetStatus("已保留草稿，请核对对话。");return (false,"");}
            }
            var hit=found.Hits[index];
            note.ChatTitle=found.Title;note.TurnId=hit.Turn;note.ItemId=hit.Item;note.ReplyTime=hit.Reply;
            note.Occurrence=hit.Occurrence;
            if(note.KeepContext&&!TurnAnchor.Attach(note,hit.FullQuestion,hit.FullAnswer,hit.Start,hit.Length,hit.Occurrence))
            {
                if(!await DisplayAlertAsync("无法可靠标记完整问答","可以保存原句和匹配到的附近片段，之后从详情补全。","保留片段","返回"))return (false,"");
                note.Question=hit.Question;note.Context=hit.Nearby;
            }
            return (true,found.Cwd);
        }
        if(requireMatch)throw new IOException("未能定位到原句，保留原来源。请核对会话和服务器。");
        if(!await DisplayAlertAsync("未能定位原句","可仅保留原句、想法和对话链接，或返回核对来源。","只保存摘录","返回"))return (false,"");
        return (true,"");
    }
    async Task CommitCapture()
    {
        if(string.IsNullOrWhiteSpace(excerpt.Text))throw new IOException("请先输入原句。");
        var chat=origin.SelectedIndex==0;
        string alias=OriginAlias();
        if(origin.SelectedIndex==2&&alias=="")throw new IOException("请先在「存储与同步」添加 SSH 资料库。");
        var shelf=Shelf.For(cfg,alias);
        string url=(link.Text??"").Trim();
        var note=new Note{Id=draftId??=Guid.NewGuid().ToString("N"),Quote=excerpt.Text.Trim(),Thought=idea.Text??"",
            Title=Note.Short(excerpt.Text),SourceKind=IsAgDraft?"antigravity":chat?"chatgpt":"codex",Origin=alias,KeepContext=keep.IsChecked,
            Limit=cfg.Limit,Model=cfg.ActiveModel,Effort=cfg.ActiveEffort};
        // Guard temporarily disables the entire page while saving. Use the explicit choice, not the visual enable state.
        bool auto=organize.IsChecked;
        if(auto)RequireService();
        string path="";
        if(note.ManualContext)
        {
            if(note.IsAntigravity)
            {
                note.ThreadId=AntigravityTranscript.ConversationId(agId.Text);
                note.ChatTitle="Antigravity";
                agMatch?.Attach(note);
            }
            else
            {
                if(url!=""&&!ChatLinks.Web(url))throw new IOException("请使用 ChatGPT 私人对话链接，或留空。");
                note.ChatUri=ChatLinks.CleanWeb(url);
                note.ChatTitle="ChatGPT";
            }
            if(!note.FullTurn)
            {
                note.Context=style.SelectedIndex==1?(supplement.Text??"").Trim():"";
                note.KeepContext=note.Context!="";
                if(style.SelectedIndex==1&&!note.KeepContext)throw new IOException("请补充上下文，或选择直接摘录。");
            }
        }
        else if(url!="")
        {
            var located=await LocateSource(note,url,false);
            if(!located.Continue)return;
            path=located.Path;
        }
        if(auto)note.State="整理中";
        SetStatus("正在保存到 "+shelf.Label+" …");
        var target=current!=null&&shelf.Matches(current)&&!current.Disconnected?current:await shelf.Open(cfg.Unified==null&&alias=="");
        try
        {
            if(target.Notes.Any(n=>n.Id==note.Id))throw new IOException("此草稿可能已保存，请刷新目标库核对后再操作。");
            var name=(project.Text??"").Trim();
            bool samePlace=alias==""?shelf.Remote==null&&Shelf.SameFolder(shelf.LocalPath,cfg.VaultPath):shelf.Remote?.Alias==alias;
            bool map=samePlace&&path!=""&&name!="";
            if(name=="")
            {
                var suggested=samePlace&&path!=""?target.Suggest(path,cfg):"收件箱";
                name=Transfer.SuggestProject(target,note,suggested);
            }
            await target.Write(v=>{
                note.ProjectId=v.GetOrCreate(name).Id;v.Save(note);
                if(map)v.SetMapping(cfg,path,note.ProjectId);
            });
        }
        catch{if(target!=current)target.Dispose();throw;}
        ResetFilter();selected=note.Id;
        ResetDraft();Adopt(target,shelf);Show(0);
        SetStatus("已保存到 "+shelf.Label);
        if(auto)QueueOrganization(target,shelf,note.Id);
    }
}
