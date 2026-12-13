using System.Windows;
using System.Windows.Controls;
using System.ComponentModel;
using System.Windows.Input;
using static Shiju.Ui;

namespace Shiju;

internal sealed class Editor : Window
{
    const string DirectLabel="ChatGPT / 直接摘录",LocalLabel="本机 Codex",RemoteLabel="远程 Codex";
    readonly Program app;
    readonly Note? prior;
    readonly TextBox quote,thought,link,title,tags,background,insight,extra,web;
    readonly TextBlock info=Txt("",12,Sub),target=One("",12,Teal,true),keepHint=Txt("",12,Sub);
    readonly ComboBox project,limit,kind,host;
    readonly CheckBox auto,keep,map;
    readonly Button reconnect,save;
    readonly ModelPicker picker;
    readonly StackPanel candidates=Col(),preview=Col(),manual,codex;
    readonly DockPanel server;
    readonly Expander details,contextPanel;
    string cwd="",suggestion="收件箱";
    Task<Source>? lookup;
    Source? source;
    SourceHit? chosen;
    bool invalidated,saving;
    readonly string draftId=Guid.NewGuid().ToString("N");

    public Editor(Program app,Selection selection,Note? existing)
    {
        this.app=app;prior=existing;
        var settings=app.Config;
        Ui.Window(this,existing==null?"摘录到拾句":"编辑摘录",592,existing==null?735:796);
        MinWidth=472;MinHeight=394;
        quote=Entry(existing?.Quote??selection.Quote,92,true);
        quote.IsReadOnly=existing!=null;
        quote.FontSize=15;quote.Background=Active;quote.BorderThickness=new(0);
        thought=Entry(existing?.Thought??"",83,true);
        title=Entry(existing?.Title??""); tags=Entry(string.Join("，",existing?.Tags??[]));
        background=Entry(existing?.Background??"",80,true);insight=Entry(existing?.Insight??"",80,true);

        string uri=existing?.ChatUri??selection.ChatUri;
        string threadId=existing?.ThreadId??selection.Thread;
        string alias=existing?.Origin??ChatLinks.Alias(uri);
        bool direct=existing!=null?existing.SourceKind=="chatgpt":
            ChatLinks.Web(uri)||(threadId==""&&!ChatLinks.RemoteHint(uri));
        bool remote=alias!=""||ChatLinks.RemoteHint(uri);
        kind=Combo([DirectLabel,LocalLabel,RemoteLabel],direct?DirectLabel:remote?RemoteLabel:LocalLabel);
        var names=RemoteProfile.Names().Concat(settings.Servers.Select(s=>s.Alias))
            .Append(settings.LastRemote?.Alias??"").Append(alias).Where(RemoteProfile.ValidAlias).Distinct(StringComparer.OrdinalIgnoreCase);
        host=Combo(names,alias,true);
        host.ToolTip="请确认对话所在的 SSH 别名。不会根据最近一次连接猜测。";
        link=Entry(direct?"":uri!=""?uri:threadId!=""?"codex://threads/"+threadId:"");
        web=Entry(direct&&ChatLinks.Web(uri)?uri:"");
        extra=Entry(direct?existing?.Context??"":"",92,true);
        if(existing!=null)suggestion=app.Data.ProjectName(existing.ProjectId);
        project=Combo([],suggestion,true);
        keep=Check("保留问题和附近原文",existing?.KeepContext??settings.Keep);
        auto=Check("保存后 AI 整理",existing==null&&settings.Automatic);
        map=Check("记住此目录的项目",existing==null);map.Visibility=Visibility.Collapsed;
        var priorModel=existing?.Copy();
        if(priorModel!=null)Ai.UsePreferences(priorModel,settings);
        auto.IsEnabled=settings.Service!=Ai.Off&&(settings.Service!=Ai.Chat||PlanLogin.ActiveKey!="");
        picker=new ModelPicker(priorModel?.Model??settings.ActiveModel,priorModel?.Effort??settings.ActiveEffort,settings.Service);
        limit=Combo(new[]{"1500","3000","6000","12000"},(existing?.Limit??settings.Limit).ToString());

        var inner=Col();
        var top=Row(new Image{Source=Logo,Width=27,Height=27},Txt(existing==null?"新摘录":"编辑摘录",20,Ink,true).M(10));
        inner.Children.Add(Pair(top,kind.W(203)).M(0,0,0,10));
        server=Pair(Pair(host,Txt("SSH 别名",13,Sub,true).M(0,0,9),Dock.Left),
            LinkButton("选择远程对话",RunAsync(ChooseThread)).M(8)).M(0,0,0,11);
        inner.Children.Add(server);
        if(existing!=null)inner.Children.Add(Field("标题",title).M(0,0,0,12));
        inner.Children.Add(quote);
        inner.Children.Add(info.M(1,6));
        reconnect=LinkButton("保留当前输入并重新连接",RunAsync(RefreshDraft));
        reconnect.Visibility=Visibility.Collapsed;
        inner.Children.Add(reconnect);
        inner.Children.Add(candidates);
        inner.Children.Add(Field("我的想法  ·  选填",thought));

        var append=Btn("追加剪贴板",()=>{
            string text=Clipboard.GetText().Trim();
            if(text==""){Warn("请先复制要补充的对话片段。");return;}
            extra.AppendText((extra.Text.Length==0?"":"\n\n")+text);
            extra.CaretIndex=extra.Text.Length;extra.ScrollToEnd();extra.Focus();
        });
        var clear=LinkButton("清空",()=>extra.Clear());
        var contextFields=Col(Pair(Txt("可粘贴当轮提问或此前的回答。",12,Sub),Row(append,clear.M(6))).M(0,7),extra.M(0,6));
        void ToggleExtra()
        {
            contextFields.IsEnabled=keep.IsChecked==true;
            keepHint.Text=keep.IsChecked==true?"追加的内容会保存在卡片中，并在 AI 整理时作为参考。":"已关闭保留。追加内容不会保存或发送给 AI。";
            keepHint.Foreground=keep.IsChecked==true?Sub:Gold;
        }
        keep.Click+=(_,_)=>ToggleExtra();ToggleExtra();
        contextPanel=new Expander{Header="追加上下文  ·  选填",Foreground=Teal,IsExpanded=extra.Text!="",
            Content=Col(contextFields,keepHint.M(0,6),Field("ChatGPT 私有对话链接  ·  可不填",web))};
        manual=Col(contextPanel.M(0,10));
        inner.Children.Add(manual);
        inner.Children.Add(Field("项目  ·  可输入新名称",project));
        inner.Children.Add(map.M(0,8));
        if(existing!=null)
        {
            inner.Children.Add(Field("标签  ·  用逗号分隔",tags));
            inner.Children.Add(Field("整理背景",background));
            inner.Children.Add(Field("核心启发",insight));
        }
        inner.Children.Add(new WrapPanel{Children={auto,keep.M(15)}}.M(1,16,0,5));
        inner.Children.Add(Txt(Ai.Name(settings.Service)+(settings.Service==Ai.Off?"，仅保存摘录。":!auto.IsEnabled?"  ·  可先保存，再前往设置授权。":"  ·  勾选整理会使用订阅的共享额度。"),12,Sub));
        codex=Col(Field("Codex 聊天链接或 ID  ·  在原对话按 Ctrl + Alt + L 复制",Pair(link,Btn("定位",()=>Locate(true)).M(8))),preview,
            Txt($"默认参考摘录所在轮和之前 {settings.HistoryRounds} 轮。关闭保留后不发送问答背景。",12,Sub).M(0,10));
        var sourceTools=Col(codex,Pair(Txt("背景长度上限（字符）",13,Sub),limit.W(110)).M(0,12),picker.View(),
            Txt(settings.UseThought?"个人想法仅供选取重点。":"不发送个人想法。",12,Sub).M(0,10));
        details=new Expander{Foreground=Teal,Content=sourceTools};
        inner.Children.Add(details.M(0,10,0,14));
        var cancel=Btn("取消",Close);cancel.IsCancel=true;
        save=Btn("保存摘录",RunAsync(Save),true);
        var foot=Pair(Col(target,Txt("Ctrl + Enter  快速保存",11,Sub).M(0,3)),Row(cancel,save.M(8)));
        Content=Frame(new Border{Height=5,Background=Solid},Scroll(inner.M(25,16,25)),Col(Rule(),foot.M(24,11,24,12)));
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;RunAsync(Save)();}};
        Closing+=(_,e)=>{if(saving)e.Cancel=true;};
        UpdateSource(false);
        if(existing!=null&&existing.ItemId!=""&&!Direct)
        {
            chosen=new(existing.TurnId,existing.ItemId,existing.Question,existing.Context,existing.ReplyTime);
            info.Text=existing.ChatTitle;ShowPreview();
        }
        kind.SelectionChanged+=(_,_)=>UpdateSource(true);
        var hostText=DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty,typeof(ComboBox))!;
        EventHandler onHostChanged=(_,_)=>{if(Remote)UpdateSource(true);};
        hostText.AddValueChanged(host,onHostChanged);
        Closed+=(_,_)=>hostText.RemoveValueChanged(host,onHostChanged);
        link.TextChanged+=(_,_)=>{
            InvalidateSource();
            if(ChatLinks.RemoteHint(link.Text.Trim()))
            {
                var named=ChatLinks.Alias(link.Text.Trim());
                if(named!=Alias)host.Text=named;
                kind.SelectedItem=RemoteLabel;
                UpdateSource(true);
            }
        };
        quote.TextChanged+=(_,_)=>{if(!Direct)InvalidateSource();};
        limit.SelectionChanged+=(_,_)=>{if(Thread!=""&&quote.Text.Trim()!="")Locate(false);};
        Loaded+=(_,_)=>{
            if(quote.Text=="")quote.Focus();else thought.Focus();
            Activate();
            if(Thread!=""&&chosen==null&&quote.Text.Trim()!=""&&(!Remote||Shelf.Verified(settings,Alias)!=null||ChatLinks.Alias(uri)!=""))Locate(false);
        };
        if(existing==null&&selection.Source!=IntPtr.Zero)
        {
            WindowStartupLocation=WindowStartupLocation.Manual;
            SourceInitialized+=(_,_)=>{
                var cursor=System.Windows.Forms.Cursor.Position;
                var bounds=System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;
                var device=PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice;
                if(device!=null)
                {
                    var min=device.Value.Transform(new Point(bounds.Left,bounds.Top));
                    var max=device.Value.Transform(new Point(bounds.Right,bounds.Bottom));
                    var pt=device.Value.Transform(new Point(cursor.X,cursor.Y));
                    Width=Math.Min(Width,max.X-min.X);Height=Math.Min(Height,max.Y-min.Y);
                    Left=Math.Clamp(pt.X+14,min.X,Math.Max(min.X,max.X-Width));
                    Top=Math.Clamp(pt.Y-95,min.Y,Math.Max(min.Y,max.Y-Height));
                }
            };
        }
    }
    bool Direct=>kind.SelectedIndex==0;
    bool Remote=>kind.SelectedIndex==2;
    string Alias=>Remote?host.Text.Trim():"";
    string Thread=>Direct?"":ChatLinks.ThreadFrom(link.Text);
    RemoteProfile? ReadHost=>Remote?Shelf.RemoteFor(app.Config,Alias):null;
    bool CanMap=>!Direct&&(Remote?string.Equals((prior==null?Shelf.For(app.Config,Alias).Remote:app.Data.Remote)?.Alias,
        Alias,StringComparison.OrdinalIgnoreCase):(prior==null?Shelf.For(app.Config,"").Remote:app.Data.Remote)==null);
    bool ValidSource(bool focus=false)
    {
        if(Direct)return true;
        string uri=link.Text.Trim();
        if(!Remote&&ChatLinks.RemoteHint(uri))
        {
            info.Text="该链接指向远程对话。请选择远程 Codex 或清空链接。";
            info.Foreground=Gold;return false;
        }
        if(!Remote)return true;
        var named=ChatLinks.Alias(uri);
        if(!RemoteProfile.ValidAlias(Alias)||named!=""&&!Alias.Equals(named,StringComparison.OrdinalIgnoreCase))
        {
            info.Text=named==""?"请先选择或输入对话所在的 SSH 别名。":"链接对应 SSH 别名 "+named+"，请先核对来源。";
            info.Foreground=Gold;if(focus)host.Focus();return false;
        }
        return true;
    }
    void UpdateSource(bool reset)
    {
        if(reset)InvalidateSource();
        server.Visibility=Remote?Visibility.Visible:Visibility.Collapsed;
        manual.Visibility=Direct?Visibility.Visible:Visibility.Collapsed;
        codex.Visibility=Direct?Visibility.Collapsed:Visibility.Visible;
        details.Header=Direct?"整理模型与长度":"来源、原文预览与模型";
        details.IsExpanded=!Direct&&Thread=="";
        keep.Content=Direct?"保留追加的上下文":"保留问题和附近原文";
        info.Foreground=Sub;
        info.Text=Direct?"直接保存所选原句。可手动追加背景，不读取 ChatGPT 聊天记录。":
            Thread==""?"可直接保存，也可在下方补充 Codex 聊天链接。":"可在下方核对聊天来源。";
        bool valid=ValidSource();
        string label;
        bool here,ssh;
        if(prior!=null){label="原资料库 · "+app.Data.Root;here=true;ssh=app.Data.Remote!=null;}
        else if(Remote&&!valid){label="待确认 SSH 来源";here=ssh=false;}
        else
        {
            var shelf=Shelf.For(app.Config,Alias);
            label=(app.Config.Unified!=null?"统一库 · ":"保存到 · ")+shelf.Label;
            here=shelf.Matches(app.Data);ssh=shelf.Remote!=null;
        }
        target.Text=label;target.ToolTip=label;target.Foreground=valid?Teal:Gold;
        save.Content=ssh?"保存到服务器":"保存摘录";
        string current=project.Text;
        if(prior==null&&current==suggestion)current=suggestion="收件箱";
        project.ItemsSource=here?app.Data.Projects.Select(p=>p.Name).ToArray():new[]{"收件箱"};
        project.Text=current;
    }
    async Task RefreshDraft()
    {
        if(saving||app.Data.Remote==null||prior!=null||!ValidSource(true)||!Shelf.For(app.Config,Alias).Matches(app.Data))return;
        string current=project.Text;
        saving=true;IsEnabled=false;
        try
        {
            await app.SwitchRemote(app.Data.Remote,false,true);
            project.ItemsSource=app.Data.Projects.Select(p=>p.Name).ToArray();project.Text=current;
            var existing=app.Data.Notes.FirstOrDefault(n=>n.Id==draftId);
            info.Text=existing==null?"已重新连接。请核对当前输入后点击保存。":"这条摘录已在服务器上。关闭窗口后可在资料库继续编辑。";
            if(existing!=null)app.MainView.Select(existing.Id);
            reconnect.Visibility=Visibility.Collapsed;info.Foreground=Teal;
        }
        finally{saving=false;IsEnabled=true;}
    }
    async Task ChooseThread()
    {
        if(!Remote||!RemoteProfile.ValidAlias(Alias)){info.Text="请先选择对话所在的 SSH 别名。";host.Focus();return;}
        string alias=Alias;
        info.Text="正在读取远程最近会话…";
        var list=await Task.Run(()=>RemoteSource.Recent(alias));
        if(!IsVisible||!Remote||Alias!=alias||saving)return;
        if(list.Length==0){info.Text="远程未列出最近会话，可粘贴聊天链接或 ID。";return;}
        info.Text="选择包含原句的对话后，将在服务器核对原文。";
        var w=new Window{Owner=this};
        Ui.Window(w,"最近的远程对话 · "+alias,550,520);w.WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var items=Col();
        foreach(var row in list)
        {
            var b=Btn(Col(One(row.Title,14,Ink,true),One(Note.Short(row.Cwd,55),12,Sub)),()=>{
                link.Text="codex://threads/"+row.Id;w.Close();Locate(false);
            });
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.ToolTip=row.Cwd;
            items.Children.Add(b.M(0,5));
        }
        w.Content=Box(Scroll(items),Paper,16);w.ShowDialog();
    }
    int Limit=>int.TryParse(limit.SelectedItem as string,out var size)?size:3000;
    public void RefreshModels()=>picker.Refresh();
    void InvalidateSource()
    {
        invalidated=true;chosen=null;source=null;lookup=null;cwd="";preview.Children.Clear();candidates.Children.Clear();
        reconnect.Visibility=map.Visibility=Visibility.Collapsed;
        info.Foreground=Sub;info.Text="来源尚未确认，可展开下方选项定位。";
    }
    async void Locate(bool extended)
    {
        if(Direct)return;
        InvalidateSource();
        if(!ValidSource(true))return;
        if(Thread==""||string.IsNullOrWhiteSpace(quote.Text)){info.Text="请填写原句和 Codex 聊天链接。";return;}
        string id=Thread,q=quote.Text;int cap=Limit;
        var remote=ReadHost;
        info.Text=remote==null?"正在当前聊天中定位原句…":"正在 "+remote.Alias+" 上定位原句…";
        var window=new ReadWindow(keep.IsChecked==true&&auto.IsChecked==true?BackgroundPolicy.From(app.Config).Rounds:0,Compact:app.Config.Compact);
        var pending=lookup=Task.Run(()=>remote==null?Codex.Locate(id,q,cap,extended?40:5,window):RemoteSource.Locate(remote.Alias,id,q,cap,extended?40:5,window));
        try
        {
            var found=await pending;
            if(pending!=lookup||!IsVisible||saving)return;
            lookup=null;source=found;cwd=CanMap?found.Cwd:"";
            if(cwd!="")
            {
                map.Visibility=Visibility.Visible;map.ToolTip=cwd;
                if(prior==null&&project.Text==suggestion&&Shelf.For(app.Config,Alias).Matches(app.Data))
                    project.Text=suggestion=app.Data.Suggest(cwd,app.Config);
            }
            if(found.Hits.Count==1&&!found.More)Choose(found.Hits[0]);
            else if(found.Hits.Count>0)
            {
                info.Text="请核对原句所在的回复。";
                foreach(var hit in found.Hits)
                {
                    var c=Btn(Col(One(Note.Short(hit.Question,48),13,Teal,true),One(Note.Short(hit.Nearby,55),12,Sub)),()=>Choose(hit));
                    c.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    candidates.Children.Add(c.M(0,5));
                }
            }
            else {info.Text="未找到原句，可先保存。"+(found.More?" 展开后点“定位”可向前查找。":" 请检查来源。");}
        }
        catch{if(pending==lookup){lookup=null;info.Text=remote==null?"读取聊天失败，仍可保存原句。":"远程来源未确认，点“选择远程对话”重选，或只保存原句。";}}
    }
    void Choose(SourceHit hit)
    {
        chosen=hit;candidates.Children.Clear();info.Text="已定位 · "+Note.Short(source!.Title,38);info.Foreground=Teal;
        ShowPreview();
    }
    void ShowPreview()
    {
        preview.Children.Clear();if(chosen==null)return;
        preview.Children.Add(Selectable(chosen.Question==""?"原问题未保留":ConversationText.Question(chosen.Question),12,Sub).M(0,10));
        preview.Children.Add(Selectable(ConversationText.Answer(chosen.Nearby),12,Sub).M(0,6));
    }
    async Task Save()
    {
        if(saving)return;
        if(string.IsNullOrWhiteSpace(quote.Text)){quote.Focus();info.Text="请先粘贴要保存的文字。";return;}
        if(!ValidSource(true))return;
        if(Direct&&web.Text.Trim()!=""&&!ChatLinks.Web(web.Text.Trim()))
        {
            contextPanel.IsExpanded=true;
            web.Focus();Warn("请填写 https://chatgpt.com/c/ 开头的私有对话链接，也可留空。");return;
        }
        if(!Direct&&!string.IsNullOrWhiteSpace(link.Text)&&Thread==""){details.IsExpanded=true;link.Focus();info.Text="请使用 Codex 聊天链接或 ID，也可留空。";return;}
        if(source?.Hits.Count>0&&chosen==null){Warn("请先选择原句所在位置，或清空聊天链接后只保存原句。");return;}
        var n=prior?.Copy()??new Note{Id=draftId};
        n.Origin=Alias;
        n.SourceKind=Direct?"chatgpt":"codex";
        n.ChatUri=Direct?ChatLinks.CleanWeb(web.Text.Trim()):Capture.IsChatLink(link.Text.Trim())?link.Text.Trim():"";
        n.Quote=quote.Text;n.Thought=thought.Text;n.ThreadId=Thread;
        n.Title=string.IsNullOrWhiteSpace(title.Text)?Note.Short(n.Quote):title.Text.Trim();
        n.Limit=Limit;
        if(prior==null||auto.IsChecked==true){n.Model=picker.Model;n.Effort=picker.Effort;}
        n.KeepContext=keep.IsChecked==true;
        if(Direct)
        {
            n.TurnId=n.ItemId=n.Question="";n.ReplyTime=null;
            n.Context=n.KeepContext?extra.Text.Trim():"";
            if(prior?.SourceKind!="chatgpt"||prior.ChatUri!=n.ChatUri||n.ChatTitle=="")
                n.ChatTitle=n.ChatUri!=""?"ChatGPT":"直接摘录";
        }
        else if(invalidated)
        {
            n.TurnId=n.ItemId=n.Context=n.Question="";n.ChatTitle=source?.Title??"";n.ReplyTime=null;
        }
        if(!Direct&&chosen!=null&&source!=null)Program.BindSource(n,source,chosen);
        if(prior!=null)
        {
            n.Tags=tags.Text.Split([',','，','、',';','；'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Distinct().ToList();
            n.Background=background.Text;n.Insight=insight.Text;
            if(n.Background!=prior.Background){n.BackgroundHistoryCount=null;n.BackgroundFromSnapshot=false;}
        }
        bool useAI=auto.IsChecked==true;
        if(!Direct&&lookup==null&&source==null&&chosen==null&&Thread!=""&&invalidated)Locate(false);
        bool remember=map.IsChecked==true && (cwd!=""||project.Text=="收件箱") && CanMap;
        saving=true;IsEnabled=false;
        if((prior==null?Shelf.For(app.Config,Alias).Remote:app.Data.Remote)!=null)info.Text="正在等待服务器确认保存…";
        try{await app.SaveNew(n,project.Text,cwd,remember,useAI,lookup,source!=null?chosen:null,project.Text==suggestion);}
        catch
        {
            if(app.Data.Remote!=null&&prior==null&&Shelf.For(app.Config,Alias).Matches(app.Data))reconnect.Visibility=Visibility.Visible;
            info.Text="未确认保存，输入已保留。请核对保存位置或复制内容后刷新。";info.Foreground=Red;throw;
        }
        finally{saving=false;IsEnabled=true;}
        Close();
    }
}
