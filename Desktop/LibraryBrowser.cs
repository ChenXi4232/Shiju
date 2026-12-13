using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace Shiju;

internal sealed partial class NotebookPage
{
    readonly VerticalStackLayout navigation=Column(2),cards=Column(5);
    readonly ScrollView reader=new(),cardScroll=new();
    readonly Label heading=One("全部摘录",18,Ink,true),counter=One("",12,Faint);
    readonly Label shelfName=One("本机资料库",12,Main);
    readonly Entry search=Input("搜索摘录、标签或想法");
    string filterKey="all";
    bool changingFilter;
    int pageSize=60;
    const int Page=60;

    static Label One(string text,double size,Color color,bool bold=false)
    {
        var label=Text(text,size,color,bold);
        label.MaxLines=1;label.LineBreakMode=LineBreakMode.TailTruncation;
        return label;
    }

    // Small line icons shared by WinUI and Mac Catalyst. No platform-specific icon font.
    static View Icon(string name,Color color)
    {
        var shape=name switch{
            "all"=>"M1,2 L4,2 4,14 1,14 Z M6,2 L8,2 8,14 6,14 Z M10,3 L12,2 15,13 13,14 Z",
            "recent"=>"M8,1 A7,7 0 1 0 8.01,1 M8,4 L8,8 11,9",
            "star"=>"M8,1 L10,5.5 15,6 11.3,9.5 12.3,14.5 8,12 3.7,14.5 4.7,9.5 1,6 6,5.5 Z",
            "pending"=>"M1,8 C1,1 10,-1 14,5 L14,1 M14,5 L10,5 M15,8 C15,15 6,17 2,11 L2,15 M2,11 L6,11",
            "missing"=>"M6,5 L4,5 A3,3 0 0 0 4,11 L6,11 M10,5 L12,5 A3,3 0 0 1 12,11 L10,11 M5,8 L11,8",
            "trash"=>"M1,4 L15,4 M5,4 L5,2 11,2 11,4 M3,4 L4,15 12,15 13,4 M6,6 L6,12 M10,6 L10,12",
            "inbox"=>"M8,1 L8,12 M3,7 L8,12 13,7 M2,15 L14,15",
            "tag"=>"M1,9 L9,1 15,1 15,7 7,15 Z M11,5 L12,4",
            "search"=>"M7,1 A6,6 0 1 0 7.01,1 M11,11 L15,15",
            _=>"M1,4 L1,2 6,2 8,4 15,4 15,14 1,14 Z M1,6 L15,6"
        };
        return new Microsoft.Maui.Controls.Shapes.Path{
            Data=(Geometry)new PathGeometryConverter().ConvertFromInvariantString(shape)!,
            Stroke=new SolidColorBrush(color),StrokeThickness=1.1,StrokeLineJoin=PenLineJoin.Round,
            WidthRequest=17,HeightRequest=17,VerticalOptions=LayoutOptions.Center};
    }

    static Border Clickable(View content,string name,Action select,bool active,Thickness pad,double radius=7)
    {
        // A real button keeps keyboard focus and accessibility actions on the whole row.
        var hit=SmallButton("",select);
        hit.HeightRequest=-1;hit.Padding=0;hit.VerticalOptions=LayoutOptions.Fill;
        SemanticProperties.SetDescription(hit,name);
        var layer=new Grid{Children={hit}};
        content.InputTransparent=true;content.Margin=pad;
        layer.Children.Add(content);
        return new Border{StrokeThickness=0,BackgroundColor=active?Mint:Colors.Transparent,
            StrokeShape=new RoundRectangle{CornerRadius=radius},Content=layer};
    }

    void SetupBrowser()
    {
        var logo=new Grid{WidthRequest=36,HeightRequest=36,VerticalOptions=LayoutOptions.Center};
        foreach(int x in new[]{0,12})
        {
            var mark=new Microsoft.Maui.Controls.Shapes.Path{
                Data=(Geometry)new PathGeometryConverter().ConvertFromInvariantString("M1,1 L10,1 10,10 5,16 1,16 5,10 1,10 Z")!,
                Fill=new SolidColorBrush(x==0?Colors.White:Color.FromArgb("#FFCC7B")),
                WidthRequest=11,HeightRequest=17,HorizontalOptions=LayoutOptions.Start,VerticalOptions=LayoutOptions.Center,
                Margin=new Thickness(7+x,0,0,0)};
            logo.Children.Add(mark);
        }
        var badge=new Border{Content=logo,StrokeThickness=0,StrokeShape=new RoundRectangle{CornerRadius=9},
            BackgroundColor=Color.FromArgb("#116B5C")};
        var brand=Row(10,badge,Text("拾句",23,Ink,true));
        brand.Margin=new Thickness(3,22,0,19);
        var add=Act("＋  新建摘录",()=>Show(1),true);
        add.FontAttributes=FontAttributes.Bold;
        var header=Column(3,brand,add,SmallButton("从剪贴板摘录",()=>Dispatch(DesktopCommand.Paste)));
        header.Padding=new Thickness(16,0,16,8);
        var footer=Column(2,new BoxView{Color=Line,HeightRequest=1},
            Split(SmallButton("设置",()=>Show(3)),SmallButton("存储与同步",()=>Show(2)),GridLength.Star,GridLength.Auto,2),
            Clickable(Split(shelfName,Text("⌄",14,Main),GridLength.Star,GridLength.Auto),
                "切换或刷新资料库",async()=>await Guard(PickShelf),false,new Thickness(9,3)));
        footer.Padding=new Thickness(11,0,11,8);
        var side=new Grid{BackgroundColor=Side};
        navigation.Padding=new Thickness(10,1,10,15);
        AddRow(side,header,GridLength.Auto);
        AddRow(side,new ScrollView{Content=navigation},GridLength.Star);
        AddRow(side,footer,GridLength.Auto);

        search.BackgroundColor=Colors.Transparent;search.FontSize=13;search.MinimumHeightRequest=35;
        var find=Box(Split(Icon("search",Faint),search,new GridLength(17),GridLength.Star,5),Linen,0);
        find.Padding=new Thickness(10,0,2,0);find.StrokeShape=new RoundRectangle{CornerRadius=8};
        var head=Column(13,Split(heading,counter,GridLength.Star,GridLength.Auto),find);
        head.Padding=new Thickness(16,22,16,16);
        cards.Padding=new Thickness(8,5,8,14);
        var middle=new Grid{BackgroundColor=Paper};
        AddRow(middle,head,GridLength.Auto);
        AddRow(middle,new BoxView{Color=Line,HeightRequest=1},GridLength.Auto);
        cardScroll.Content=cards;AddRow(middle,cardScroll,GridLength.Star);
        var details=Split(new BoxView{Color=Line},reader,new GridLength(1),GridLength.Star,0);
        var main=Split(middle,details,new GridLength(35,GridUnitType.Star),new GridLength(65,GridUnitType.Star),0);
        browser=Split(side,main,new GridLength(194),GridLength.Star,0);
        search.TextChanged+=(_,_)=>{if(!changingFilter){pageSize=Page;selected="";RefreshCards();_=cardScroll.ScrollToAsync(0,0,false);}};
#if WINDOWS
        search.HandlerChanged+=(_,_)=>{
            if(search.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBox box)
            {
                box.BorderThickness=new Microsoft.UI.Xaml.Thickness(0);
                box.Padding=new Microsoft.UI.Xaml.Thickness(4,5,4,5);
            }
        };
        browser.HandlerChanged+=(_,_)=>{
            if(browser.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native)return;
            void Shortcut(Windows.System.VirtualKey key,Action action)
            {
                var accelerator=new Microsoft.UI.Xaml.Input.KeyboardAccelerator{
                    Key=key,Modifiers=Windows.System.VirtualKeyModifiers.Control};
                accelerator.Invoked+=(_,args)=>{if(!busy&&activeTab==0){args.Handled=true;action();}};
                native.KeyboardAccelerators.Add(accelerator);
            }
            Shortcut(Windows.System.VirtualKey.F,()=>{search.Focus();search.CursorPosition=0;search.SelectionLength=search.Text?.Length??0;});
            Shortcut(Windows.System.VirtualKey.N,()=>Show(1));
        };
#endif
    }

    async Task PickShelf()
    {
        var options=shelves.Select((s,i)=>(i+1)+"  "+s.Label).ToArray();
        var name=await DisplayActionSheetAsync("切换资料库或重新读取当前库","取消",null,options);
        int i=Array.IndexOf(options,name);
        if(i<0)return;
        library.SelectedItem=shelves[i];await OpenForReading();
    }

    void ResetFilter()
    {
        changingFilter=true;
        try{filterKey="all";search.Text="";pageSize=Page;}
        finally{changingFilter=false;}
    }
    void SelectNote(string id)
    {
        ResetFilter();selected=id;RefreshCards();
        if(id=="")_=cardScroll.ScrollToAsync(0,0,false);
    }
    void Filter(string key)
    {
        ResetFilter();filterKey=key;selected="";RefreshCards();
        _=cardScroll.ScrollToAsync(0,0,false);
    }
    async Task CreateProject()
    {
        RequireIdleLibrary();
        var book=current;if(book==null)return;
        var name=await DisplayPromptAsync("新建项目","为当前资料库添加一个项目文件夹。","创建","取消",maxLength:60);
        if(string.IsNullOrWhiteSpace(name))return;
        Project? created=null;
        await book.Write(v=>created=v.GetOrCreate(name));
        Filter("p:"+created!.Id);
    }

    static bool Pending(Note n)=>n.State is "待整理" or "整理中";
    static bool MissingSource(Note n)=>n.SourceKind!="chatgpt"&&n.ItemId=="";
    static IEnumerable<Note> Matches(IEnumerable<Note> notes,string key,DateTimeOffset since)
    {
        if(key=="trash")return notes.Where(n=>n.Deleted);
        var live=notes.Where(n=>!n.Deleted);
        return key switch{
            "star"=>live.Where(n=>n.Starred),
            "recent"=>live.Where(n=>n.Created>since),
            "pending"=>live.Where(Pending),
            "missing"=>live.Where(MissingSource),
            _ when key.StartsWith("p:",StringComparison.Ordinal)=>live.Where(n=>n.ProjectId==key[2..]),
            _ when key.StartsWith("t:",StringComparison.Ordinal)=>live.Where(n=>n.Tags.Contains(key[2..])),
            _=>live
        };
    }

    void BuildNavigation(Vault book,DateTimeOffset since)
    {
        navigation.Children.Clear();
        shelfName.Text=book.Remote!=null?"SSH · "+book.Remote.Alias:
            Shelf.SameFolder(book.Root,cfg.VaultPath)?"本机资料库":"本机 · "+new DirectoryInfo(book.Root).Name;
        var live=book.Notes.Where(n=>!n.Deleted).ToArray();
        var counts=live.GroupBy(n=>n.ProjectId).ToDictionary(g=>g.Key,g=>g.Count());
        var labels=live.SelectMany(n=>n.Tags.Distinct()).GroupBy(t=>t).OrderByDescending(g=>g.Count()).ToArray();
        if(filterKey.StartsWith("p:")&&!book.Projects.Any(p=>p.Id==filterKey[2..])||
           filterKey.StartsWith("t:")&&!labels.Any(g=>g.Key==filterKey[2..]))filterKey="all";
        void Add(string key,string title,string icon,int? total=null)
        {
            bool active=key==filterKey;
            if(active)heading.Text=title;
            var color=active?Main:Faint;
            int count=total??Matches(book.Notes,key,since).Count();
            var name=Split(Icon(icon,color),One(title,13,active?Main:Ink,active),new GridLength(17),GridLength.Star,9);
            var row=Split(name,One(count.ToString(),11,color),GridLength.Star,GridLength.Auto,5);
            row.HeightRequest=20;
            navigation.Children.Add(Clickable(row,title+" "+count,()=>Filter(key),active,new Thickness(11,8)));
        }
        Add("all","全部摘录","all",live.Length);
        Add("recent","最近七天","recent");
        Add("star","星标收藏","star");
        Add("pending","待整理","pending");
        Add("missing","待补来源","missing");
        Add("trash","回收站","trash");
        var plus=SmallRun("＋",CreateProject);
        SemanticProperties.SetDescription(plus,"新建项目");
        var projects=Split(Text("我的项目",12,Faint,true),plus,GridLength.Star,GridLength.Auto);
        projects.Margin=new Thickness(11,12,3,2);
        navigation.Children.Add(projects);
        foreach(var p in book.Projects)
            Add("p:"+p.Id,p.Name,p.Id=="inbox"?"inbox":"folder",counts.GetValueOrDefault(p.Id));
        if(labels.Length>0)
        {
            var title=Text("标签",12,Faint,true);title.Margin=new Thickness(11,18,0,6);navigation.Children.Add(title);
            foreach(var g in labels)Add("t:"+g.Key,g.Key,"tag",g.Count());
        }
    }

    void RefreshCards(bool keepReader=false)
    {
        if(browser==null)return;
        cards.Children.Clear();
        if(current==null)
        {
            counter.Text="未打开";
            reader.Content=Empty("请从左下角切换资料库，或到「存储与同步」添加位置。");
            return;
        }
        var book=current;
        var since=DateTimeOffset.Now.AddDays(-7);
        BuildNavigation(book,since);
        string term=(search.Text??"").Trim();
        var found=Matches(book.Notes,filterKey,since);
        if(term!="")
        {
            if(filterKey=="trash")found=found.Where(n=>
                string.Join("\n",n.Title,n.Quote,n.Thought,string.Join(" ",n.Tags)).Contains(term,StringComparison.OrdinalIgnoreCase));
            else{var ids=book.Search.Find(term);found=found.Where(n=>ids.Contains(n.Id));}
        }
        var list=found.OrderByDescending(n=>n.Created).ToArray();
        counter.Text=list.Length+" 条";
        int focusIndex=Array.FindIndex(list,n=>n.Id==selected);
        var focus=focusIndex<0?list.FirstOrDefault():list[focusIndex];
        if(focusIndex<0)keepReader=false;
        bool scrollToFocus=focusIndex>=pageSize;
        if(scrollToFocus)pageSize=(focusIndex/Page+1)*Page;
        selected=focus?.Id??"";
        foreach(var n in list.Take(pageSize))
        {
            var title=One(n.Title,15,n==focus?Main:Ink,true);
            var excerpt=One(Note.Short(n.Thought!=""?n.Thought:n.Quote,100),13,Faint);
            var meta=One(book.ProjectName(n.ProjectId)+(Pending(n)?" · "+n.State:""),11,Pending(n)?Gold:Faint);
            var line=Split(meta,One(n.Created.ToString("MM/dd  HH:mm"),11,Faint),GridLength.Star,GridLength.Auto,4);
            line.Margin=new Thickness(0,4,0,0);
            var content=Column(7,n.Starred?Split(title,Text("★",15,Gold),GridLength.Star,GridLength.Auto):title,excerpt,line);
            var card=Clickable(content,n.Title,()=>{
                if(busy||selected==n.Id)return;
                selected=n.Id;RefreshCards();
            },n==focus,new Thickness(13,14));
            cards.Children.Add(card);
            if(scrollToFocus&&n==focus)card.Loaded+=(_,_)=>_=cardScroll.ScrollToAsync(card,ScrollToPosition.MakeVisible,false);
        }
        if(list.Length>pageSize)cards.Children.Add(Act("加载更多",()=>{pageSize+=Page;RefreshCards(true);}));
        if(focus==null)
        {
            var message=One(filterKey=="all"&&term==""?"保存第一条摘录后，它会出现在这里。":"当前条件下没有摘录。",13,Faint);
            message.Margin=new Thickness(12,20,8,0);cards.Children.Add(message);
            if(filterKey!="all"||term!="")cards.Children.Add(SmallButton("查看全部",()=>SelectNote("")));
        }
        if(keepReader)return;
        if(detailEditing!=selected)detailEditing="";
        reader.Content=focus==null?Empty(filterKey=="all"&&term==""?"":heading.Text+"中没有符合条件的摘录。"):Details(focus);
        _=reader.ScrollToAsync(0,0,false);
    }

    View Empty(string message)
    {
        var title=Text("把这一句，留给以后的自己",23,Ink,true);
        title.HorizontalTextAlignment=TextAlignment.Center;
        var hint=Text(message!=""?message:"在 Codex 或 ChatGPT 里选中一段回复，按下快捷键，\n就可以写下当时的想法。",14,Faint);
        hint.HorizontalTextAlignment=TextAlignment.Center;
        var keys=Row(8);keys.HorizontalOptions=LayoutOptions.Center;
        foreach(string key in ShortcutLabel(cfg.Hotkey).Split('+'))
        {
            if(keys.Children.Count>0)keys.Children.Add(Text("+",14,Faint));
            keys.Children.Add(Box(Text(key,14,Main,true),Linen,10));
        }
        var guide=Column(9,Text("找回当时的思路",14,Main,true),
            Text("匹配到 Codex 对话时，可以保留原问题和附近的回复。普通聊天可以手动追加上下文。",13,Faint),
            new BoxView{HeightRequest=1,Color=Line},Text("没有自动识别到原文？",14,Ink,true),
            Text("先复制，再点左侧「从剪贴板摘录」。也能用聊天链接补充来源。",13,Faint));
        var stack=Column(18,title,hint,keys,Box(guide,Linen,20),SmallButton("管理资料库和 SSH 连接  →",()=>Show(2)));
        stack.MaximumWidthRequest=520;stack.Padding=new Thickness(32,65,32,24);
        stack.HorizontalOptions=LayoutOptions.Center;
        return stack;
    }
}
