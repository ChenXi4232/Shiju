using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using static Shiju.Ui;

namespace Shiju;

internal sealed class Library : Window
{
    readonly Program app;
    Vault Data=>app.Data;
    StackPanel nav=null!,cards=null!,detail=null!;
    ScrollViewer middle=null!,reader=null!;
    TextBox search=null!;
    TextBlock count=null!,heading=null!,connection=null!;
    string selected="",filter="all",label="全部摘录";
    bool notified;
    public Library(Program app)
    {
        this.app=app;
        Ui.Window(this,"拾句  ·  灵感摘录库",1220,805);
        MinWidth=930;MinHeight=510;
        Build();
        Closing+=(_,e)=>{if(!app.Quitting){e.Cancel=true;Hide();if(!notified){app.Notify();notified=true;}}};
        PreviewKeyDown+=(_,e)=>{
            if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.F){search.Focus();search.SelectAll();e.Handled=true;}
            if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.N){app.ShowEditor(new("","",IntPtr.Zero));e.Handled=true;}
        };
    }
    public void Build()
    {
        Foreground=Ink; Background=Paper;
        Title=Data.Remote is RemoteProfile target?"拾句  ·  SSH  /  "+target.Alias:"拾句  ·  本机资料库";
        nav=Col();cards=Col();detail=Col();
        middle=Scroll(cards);reader=Scroll(detail);
        connection=One("",11,Sub);
        heading=One(label,18,Ink,true);count=One("",12,Sub);
        search=Entry();search.BorderThickness=new(0);search.ToolTip="按原文、标签、想法或问题搜索。空格分隔多个词。";
        search.TextChanged+=(_,_)=>{Refresh();middle.ScrollToTop();};
        var hint=One("搜索摘录、标签或想法",13,Sub).M(10);
        hint.IsHitTestVisible=false;
        var searchBox=new Grid{Children={search,hint}};
        search.TextChanged+=(_,_)=>hint.Visibility=search.Text==""?Visibility.Visible:Visibility.Collapsed;
        var find=Box(Pair(searchBox,Symbol("\uE721",Sub,15).M(10),Dock.Left),Soft,0,8,Edge);
        var header=Row(new Image{Source=Logo,Width=36,Height=36},Txt("拾句",23,Ink,true).M(10)).M(19,23,0,23);
        var add=Btn(Row(Symbol("\uE710",Brushes.White,15),Txt("新建摘录",14,Brushes.White,true).M(9)),
            ()=>app.ShowEditor(new("","",IntPtr.Zero)),true);add.Height=41;
        var paste=LinkButton("从剪贴板摘录",app.Paste);
        var settings=Btn(Row(Symbol("\uE713",Sub),Txt("设置与迁移",13,Sub).M(8)),Preferences,false,true);
        settings.HorizontalContentAlignment=HorizontalAlignment.Left;
        var footer=Col(Rule(),settings.M(0,7,0,4),connection.M(11,2,2,10)).M(11,0,11,9);
        if(Data.Remote is RemoteProfile remote)
        {
            var refresh=LinkButton("刷新远程库",RunAsync(async()=>{
                connection.Text="正在刷新…";
                try{await app.SwitchRemote(remote,false);}finally{Status();}
            }));
            footer.Children.Insert(1,refresh.M(0,4));
        }
        var left=Box(Frame(Col(header,add.M(16,0,16),paste.M(0,4,0,8)),Scroll(nav.M(10,0,10,18)),footer),Side,0,0);
        var mid=Box(Frame(Col(Pair(heading,count).M(18,23,18,14),find.M(16,0,16,17),Rule()),middle),Paper,0,0);
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(194)});
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(0.35,GridUnitType.Star),MinWidth=257,MaxWidth=400});
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(1)});
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(0.65,GridUnitType.Star)});
        var columns=new UIElement[]{left,mid,new Border{Background=Edge},reader};
        for(int i=0;i<columns.Length;i++){Grid.SetColumn(columns[i],i);grid.Children.Add(columns[i]);}
        Content=grid;
        Status();Refresh();
    }
    public void Status()
    {
        connection.Text=!app.Registered?"快捷键被占用 · 请修改":Ai.Ready(app.Config.Service)?"●  "+Ai.Name(app.Config.Service):app.Config.Service==Ai.Off?"○  AI 已关闭":"○  本地摘录可用";
        connection.Foreground=app.Registered&&Ai.Ready(app.Config.Service)?Teal:Gold;
        connection.ToolTip=Ai.Status(app.Config.Service)+"\n"+app.Config.Hotkey+"\n"+(Data.Search.Indexed?"SQLite FTS5":"本地搜索");
        if(Data.Remote!=null)
        {
            connection.Text=Data.Disconnected?"连接中断 · 请刷新":!app.Registered?"快捷键被占用 · 请修改":"SSH · "+Data.Remote.Alias;
            connection.Foreground=Data.Disconnected||!app.Registered?Gold:Teal;
            connection.ToolTip=Data.Root+"\n"+connection.ToolTip;
        }
        if(Data.Skipped>0){connection.Text=$"已跳过 {Data.Skipped} 个异常文件";connection.Foreground=Gold;}
    }
    void Filter(string key,string name)
    {
        label=name;filter=key;selected="";
        search.Clear();Refresh();middle.ScrollToTop();reader.ScrollToTop();
    }
    public void Select(string id)
    {
        selected=id;label="全部摘录";filter="all";search.Clear();Refresh();middle.ScrollToTop();reader.ScrollToTop();
        if(id!="")foreach(FrameworkElement b in cards.Children)if(b.Tag as string==id)b.BringIntoView();
    }
    void Nav(string code,string key,string name,int total)
    {
        bool active=filter==key;
        var light=active?Teal:Sub;
        var block=Pair(Pair(One(name,13,active?Teal:Ink,active),Symbol(code,light,15).M(0,0,10),Dock.Left),One(total.ToString(),11,light).M(5));
        var btn=Btn(block,()=>Filter(key,name),false,true);
        btn.Background=active?Active:Brushes.Transparent;
        btn.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        btn.Padding=new Thickness(12,8,10,8);btn.ToolTip=name;
        nav.Children.Add(btn.M(0,1));
    }
    public void Refresh()
    {
        var all=Data.Notes.Where(n=>!n.Deleted).OrderByDescending(n=>n.Created).ToList();
        bool Pending(Note n)=>n.State is "待整理" or "整理中";
        bool Missing(Note n)=>n.SourceKind!="chatgpt"&&n.ItemId=="";
        nav.Children.Clear();
        Nav("\uE8F1","all","全部摘录",all.Count);
        Nav("\uE823","recent","最近七天",all.Count(n=>n.Created>DateTimeOffset.Now.AddDays(-7)));
        Nav("\uE734","star","星标收藏",all.Count(n=>n.Starred));
        Nav("\uE895","pending","待整理",all.Count(Pending));
        Nav("\uE71B","missing","待补来源",all.Count(Missing));
        Nav("\uE74D","trash","回收站",Data.Notes.Count(n=>n.Deleted));
        nav.Children.Add(Pair(Txt("我的项目",12,Sub,true),LinkButton(Symbol("\uE710",Teal,14),RunAsync(async()=>{
            if(Ask("新项目名称","",this) is {Length:>0} name){Project? p=null;await app.Write(v=>p=v.GetOrCreate(name));Filter("p:"+p!.Id,p.Name);}
        }))).M(11,12,5,3));
        foreach(var p in Data.Projects)Nav(p.Id=="inbox"?"\uE896":"\uE8B7","p:"+p.Id,p.Name,all.Count(n=>n.ProjectId==p.Id));
        var tags=all.SelectMany(n=>n.Tags).GroupBy(t=>t).OrderByDescending(g=>g.Count()).ToArray();
        if(tags.Length>0)nav.Children.Add(Txt("标签",12,Sub,true).M(11,18,0,6));
        foreach(var g in tags)Nav("\uE8EC","t:"+g.Key,g.Key,g.Count());
        IEnumerable<Note> found=filter switch{
            "star"=>all.Where(n=>n.Starred),"recent"=>all.Where(n=>n.Created>DateTimeOffset.Now.AddDays(-7)),
            "pending"=>all.Where(Pending),"missing"=>all.Where(Missing),"trash"=>Data.Notes.Where(n=>n.Deleted).OrderByDescending(n=>n.Created),
            _ when filter.StartsWith("p:")=>all.Where(n=>n.ProjectId==filter[2..]),
            _ when filter.StartsWith("t:")=>all.Where(n=>n.Tags.Contains(filter[2..])),_=>all
        };
        if(!string.IsNullOrWhiteSpace(search.Text))
        {
            var ids=Data.Search.Find(search.Text);
            found=found.Where(n=>n.Deleted?(n.Title+n.Quote+n.Thought).Contains(search.Text,StringComparison.OrdinalIgnoreCase):ids.Contains(n.Id));
        }
        var list=found.ToList();cards.Children.Clear();heading.Text=label;count.Text=list.Count+" 条";
        var current=list.FirstOrDefault(n=>n.Id==selected)??list.FirstOrDefault();
        selected=current?.Id??"";
        foreach(var note in list)
        {
            bool active=note.Id==selected;
            var t=One(note.Title,15,active?Teal:Ink,true);
            var subline=One(Note.Short(note.Thought!=""?note.Thought:note.Quote,80),13,Sub);
            var meta=Pair(One(Data.ProjectName(note.ProjectId)+(Pending(note)?" · "+note.State:""),11,Pending(note)?Gold:Sub),
                One(note.Created.ToString("MM/dd  HH:mm"),11,Sub));
            var body=Col(Pair(t,note.Starred?Symbol("\uE735",Gold,14):new Border()),subline.M(0,6,0,10),meta);
            var item=Btn(body,()=>{selected=note.Id;Refresh();reader.ScrollToTop();},false,true);
            item.Tag=note.Id;
            item.HorizontalContentAlignment=HorizontalAlignment.Stretch; item.Padding=new Thickness(13,14,13,14);
            item.Background=active?Active:Brushes.Transparent;
            item.ToolTip=note.Title;cards.Children.Add(item.M(8,5,8));
        }
        if(list.Count==0)
        {
            cards.Children.Add(Txt(all.Count==0&&filter=="all"?"保存第一条摘录后，它会出现在这里。":"当前条件下没有摘录。",13,Sub).M(21,26,21));
            if(filter!="all"||search.Text!="")cards.Children.Add(LinkButton("查看全部",()=>Select("")).M(16,10,16));
        }
        detail.Children.Clear();
        if(current!=null)ShowNote(current);else Empty();
        Status();
    }
    void Empty()
    {
        var content=Col();content.MaxWidth=510;
        content.Children.Add(Box(Symbol("\uE8F2",Teal,28),Active,14,14).W(58));
        var title=Txt("把这一句，留给以后的自己",23,Ink,true).M(0,21,0,9);title.TextAlignment=TextAlignment.Center;
        content.Children.Add(title);
        var description=Txt("在 Codex 里选中一段回复，按下快捷键，\n就可以写下当时的想法。",14,Sub);
        description.TextAlignment=TextAlignment.Center;content.Children.Add(description);
        var keys=Row();keys.HorizontalAlignment=HorizontalAlignment.Center;
        foreach(var k in app.Config.Hotkey.Split('+'))
        {
            if(keys.Children.Count>0)keys.Children.Add(Txt("+",14,Sub).M(8));
            keys.Children.Add(Box(Txt(k,14,Teal,true),Soft,10,7,Edge).M(7,0,0,0));
        }
        content.Children.Add(keys.M(0,23,0,25));
        if(!app.Registered)content.Children.Add(Btn("快捷键被占用，点击修改",Preferences).M(0,0,0,10));
        var guide=Col(Txt("找回当时的思路",14,Teal,true),Txt("保存后，拾句会尝试从原对话补齐问题与附近段落。AI 整理可在保存前关闭。",13,Sub).M(0,5),
            Rule().M(0,13,0,12),Txt("没有自动识别到原文？",14,Ink,true),Txt("先复制，再点左侧「从剪贴板摘录」。也能用聊天链接补充来源。",13,Sub).M(0,5));
        content.Children.Add(Box(guide,Soft,20,12));
        if(Data.Remote!=null)content.Children.Add(Txt("保存位置    "+Data.Root,13,Teal,true).M(0,18));
        else content.Children.Add(LinkButton("连接 SSH 远程资料库  →",Preferences).M(0,18));
        detail.Children.Add(content.M(38,62,38,30));
    }
    void ShowNote(Note n)
    {
        var body=Col().M(30,25,30,34);detail.Children.Add(body);
        var actions=Row();
        if(!n.Deleted)
        {
            actions.Children.Add(Btn(Symbol(n.Starred?"\uE735":"\uE734",n.Starred?Gold:Sub),RunAsync(async()=>{var m=n.Copy();m.Starred=!m.Starred;await app.Write(v=>v.Save(m));Refresh();}),false,true));
            var edit=Btn("编辑",()=>app.ShowEditor(new("","",IntPtr.Zero),n));edit.IsEnabled=n.State!="整理中";actions.Children.Add(edit.M(3));
        }
        var trash=Btn(n.Deleted?"恢复":"移入回收站",RunAsync(async()=>{
            var m=n.Copy();m.Deleted=!m.Deleted;await app.Write(v=>v.Save(m));Refresh();
        }),false,true);trash.IsEnabled=n.State!="整理中";actions.Children.Add(trash.M(3));
        body.Children.Add(Pair(One(Data.ProjectName(n.ProjectId),13,Teal,true),actions));
        body.Children.Add(Selectable(n.Title,24,Ink,true).M(0,13,0,8));
        body.Children.Add(Selectable(n.Created.ToString("yyyy 年 M 月 d 日  HH:mm")+"    ·    "+n.State,12,Sub));
        var tags=new WrapPanel();
        foreach(string tag in n.Tags)tags.Children.Add(Box(LinkButton("# "+tag,()=>Filter("t:"+tag,tag)),Soft,0,6).M(0,8,5));
        body.Children.Add(tags);
        var quote=Col(Selectable(n.Quote,17,Ink,true),Pair(Txt("摘录原文",12,Sub),LinkButton("复制",()=>Clipboard.SetText(n.Quote))).M(0,10));
        body.Children.Add(Box(quote,Active,18,11).M(0,19));
        void Block(string name,string text)
        {
            if(string.IsNullOrWhiteSpace(text))return;
            body.Children.Add(Txt(name,13,Teal,true).M(0,20,0,6));body.Children.Add(Selectable(text,15,Ink));
        }
        Block("我的想法",n.Thought);Block("AI 整理的背景",n.Background);Block("核心启发",n.Insight);
        if(n.LastService!=""&&app.Config.ShowTokens)
            body.Children.Add(Selectable("最近整理  ·  "+Ai.Name(n.LastService)+"  ·  "+Ai.Usage(n.LastTokens),12,Sub).M(0,10));
        if(!n.Deleted&&n.State!="整理中")
        {
            if(n.Error!="")body.Children.Add(Txt(n.Error,13,Red).M(0,12));
            var btn=LinkButton(n.State=="已整理"?"重新整理":"用 AI 整理",RunAsync(async()=>{
                string scope=n.SourceKind=="chatgpt"?(n.KeepContext&&n.Context!=""?"仅原句和手动追加的上下文":"仅摘录原句"):n.KeepContext?$"摘录所在轮和之前最多 {app.Config.HistoryRounds} 轮":"仅摘录原句";
                if(MessageBox.Show($"将通过 {Ai.Name(app.Config.Service)} 整理一次，使用订阅共享额度。问答范围为{scope}，{(app.Config.UseThought?"参考个人想法":"不发送个人想法")}。已有背景和核心启发会更新。","整理这条摘录",MessageBoxButton.OKCancel)==MessageBoxResult.OK)await app.Retry(n);
            }));
            bool setup=app.Config.Service==Ai.Off||app.Config.Service==Ai.Chat&&PlanLogin.ActiveKey=="";
            btn.IsEnabled=!setup;
            var change=Btn("预览新背景",()=>new BackgroundPreview(app,n){Owner=this}.ShowDialog());
            change.ToolTip="查看将发送的内容，确认后仅替换背景";
            body.Children.Add(Row(change,setup?LinkButton("设置 AI 服务",Preferences).M(10):btn.M(10)).M(0,12));
            if(n.BackgroundHistoryCount!=null)
                body.Children.Add(Txt(n.SourceKind=="chatgpt"?(n.KeepContext&&n.Context!=""?"整理依据 · 原句与手动追加的上下文":"整理依据 · 直接摘录"):!n.KeepContext?"未使用对话背景":n.BackgroundFromSnapshot?"使用已保存片段，未回读原聊天":$"整理依据 · 摘录所在轮 + 前 {n.BackgroundHistoryCount} 轮",12,Sub).M(0,6));
        }
        body.Children.Add(Rule().M(0,18,0,18));
        body.Children.Add(Txt("来源与上下文",15,Ink,true));
        if(n.Origin!="")body.Children.Add(Selectable("SSH  ·  "+n.Origin,12,Teal).M(0,5));
        var chat=Col(Selectable(n.ChatTitle==""?"来源待补充":n.ChatTitle,14,Ink,true),
            Selectable(n.ReplyTime is DateTimeOffset t?"原始回复  "+t.ToString("yyyy-MM-dd HH:mm"):"原始回复时间未知",12,Sub).M(0,4));
        var open=n.Link!=""?LinkButton("打开对话  ↗",()=>Open(n.Link)):LinkButton(n.SourceKind=="chatgpt"?"追加上下文":"补充来源",()=>app.ShowEditor(new("","",IntPtr.Zero),n));
        if(n.Link==""&&(n.Deleted||n.State=="整理中"))open.IsEnabled=false;
        body.Children.Add(Box(Pair(chat,open.M(8)),Soft,13).M(0,10));
        if(n.Question!=""||n.Context!="")
        {
            var original=n.SourceKind=="chatgpt"?Col(Selectable(n.Context,14)):Col(Selectable(ConversationText.Question(n.Question),13,Sub),Selectable(ConversationText.Answer(n.Context),14).M(0,10));
            body.Children.Add(new Expander{Header=n.SourceKind=="chatgpt"?"手动追加的上下文":"查看原始问答片段",Content=original.M(4,9,4),Foreground=Teal}.M(0,12));
        }
        if(!n.Deleted)
        {
            var key=ChatLinks.ThreadKey(n);
            if(key!="")
            {
                var group=Col();
                foreach(var other in Data.Notes.Where(x=>x.Id!=n.Id&&!x.Deleted&&ChatLinks.ThreadKey(x)==key).OrderByDescending(x=>x.Created))
                    group.Children.Add(LinkButton(One(Note.Short(other.Title,32)+" · "+Data.ProjectName(other.ProjectId),13,Teal),()=>Select(other.Id)));
                if(group.Children.Count>0)body.Children.Add(new Expander{Header=$"同一对话的其他摘录 · {group.Children.Count}",Content=group.M(4,9),Foreground=Teal}.M(0,12));
            }
            body.Children.Add(Pair(Txt("相关灵感",15,Ink,true),LinkButton("手动关联",()=>LinkDialog(n))).M(0,21));
            var linked=Data.Notes.Where(x=>!x.Deleted&&(n.Links.Contains(x.Id)||x.Links.Contains(n.Id))).ToList();
            foreach(var it in linked) Relation(it,"已关联",true);
            var recs=Data.Search.Related(n,Data.Notes);
            foreach(var r in recs) Relation(r.Item,r.Reason,false);
            if(linked.Count+recs.Count==0)body.Children.Add(Txt("有相似的摘录时，会在这里推荐。",13,Sub).M(0,9));
        }
        void Relation(Note target,string why,bool linked)
        {
            var go=LinkButton(One(target.Title,14,Teal,true),()=>Select(target.Id));go.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var toggle=Btn(linked?"取消关联":"关联",RunAsync(async()=>{await app.Write(v=>v.ToggleLink(n,target));Refresh();}));
            body.Children.Add(Pair(Col(go,Txt(why,12,Sub).M(6)),toggle.M(8,4)).M(0,8));
        }
    }
    void LinkDialog(Note note)
    {
        var w=new Window{Owner=this};Ui.Window(w,"关联其他摘录",500,470);w.WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var q=Entry();var results=Col();
        void List()
        {
            results.Children.Clear();var ids=Data.Search.Find(q.Text);
            foreach(var n in Data.Notes.Where(i=>!i.Deleted&&i.Id!=note.Id&&!note.Links.Contains(i.Id)&&(q.Text.Trim()==""||ids.Contains(i.Id))).OrderByDescending(i=>i.Created))
                results.Children.Add(Btn(Txt(n.Title),RunAsync(async()=>{await app.Write(v=>v.ToggleLink(note,n));w.Close();Refresh();})).M(0,6));
            if(results.Children.Count==0)results.Children.Add(Txt("没有可关联的摘录。",13,Sub).M(0,12));
        }
        q.TextChanged+=(_,_)=>List();List();w.Content=Box(Frame(Col(Txt("搜索后点击一条摘录建立双向关联",13,Sub),q.M(0,8,0,12)),Scroll(results)),Paper,20);
        w.Loaded+=(_,_)=>q.Focus();w.ShowDialog();
    }
    public void Preferences()
    {
        new Preferences(app){Owner=this}.ShowDialog();
        if(!app.Quitting)Refresh();
    }
}
