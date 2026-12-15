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
    readonly Dictionary<string,Geometry> iconShapes=new(StringComparer.Ordinal);
    readonly Dictionary<string,NavigationRow> navRows=new(StringComparer.Ordinal);
    readonly List<CardRow> cardRows=[];
    Vault? displayedVault;
    long displayedRevision=-1;
    Project[] displayedProjects=[];
    Note[] ordered=[],filtered=[];
    string previousFilter="",previousSearch="",defaultFolder="";
    DateTimeOffset nextExpiry=DateTimeOffset.MinValue;
    CardRow? activeCard;
    NavigationRow? activeNavigation;
    Note? displayedNote;
    string displayedEdit="",displayedNoteRevision="";
    int detailsVersion,readerRequest;
    readonly LinkedList<(Note Note,VerticalStackLayout Body)> recentReaders=new();
    readonly HashSet<VerticalStackLayout> relatedReady=[];

    // The data revision comes from the existing search index. Selecting a different card
    // doesn't invalidate the underlying sort order, counts or recommendations.
    sealed record NavigationRow(BrowserRow Row,Label Title,Label Count,Microsoft.Maui.Controls.Shapes.Path Icon);
    sealed class CardRow
    {
        public required BrowserRow Row;
        public required Label Title,Excerpt,Meta,Date,Star;
        public Note? Note;
        public string Project="",Revision="";
    }

    static Label One(string text,double size,Color color,bool bold=false)
    {
        var label=Text(text,size,color,bold);
        label.MaxLines=1;label.LineBreakMode=LineBreakMode.TailTruncation;
        return label;
    }

    // Small line icons shared by WinUI and Mac Catalyst. No platform-specific icon font.
    Microsoft.Maui.Controls.Shapes.Path Icon(string name,Color color)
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
        if(!iconShapes.TryGetValue(name,out var geometry))
            iconShapes.Add(name,geometry=(Geometry)new PathGeometryConverter().ConvertFromInvariantString(shape)!);
        return new Microsoft.Maui.Controls.Shapes.Path{
            Data=geometry,
            Stroke=new SolidColorBrush(color),StrokeThickness=1.1,StrokeLineJoin=PenLineJoin.Round,
            WidthRequest=17,HeightRequest=17,VerticalOptions=LayoutOptions.Center};
    }

    sealed class BrowserRow
    {
        public readonly Border Frame;
        public readonly Button Hit;
        bool active,hover,down,focus;
        static readonly Color LightHover=Color.FromArgb("#E5EFEB"),LightActive=Color.FromArgb("#C7E6DB"),LightPress=Color.FromArgb("#B6DCCF");
        static readonly Color DarkHover=Color.FromArgb("#293C3D"),DarkActive=Color.FromArgb("#2C514C"),DarkPress=Color.FromArgb("#3A635B");

        public BrowserRow(View content,string name,Action select,Thickness pad)
        {
            // The topmost child owns the full hit rectangle and keyboard activation. An
            // almost invisible native button avoids its opaque rollover theme obscuring the
            // label on WinUI, while staying above UIKit's hit-test alpha threshold.
            // The frame already paints hover, pressed, focus and selection states.
            Hit=new Button{BackgroundColor=Colors.Transparent,BorderWidth=0,MinimumWidthRequest=0,
                MinimumHeightRequest=0,Padding=0,Opacity=.025,ZIndex=1};
            Hit.Clicked+=(_,_)=>select();
            Hit.VerticalOptions=Hit.HorizontalOptions=LayoutOptions.Fill;
            SemanticProperties.SetDescription(Hit,name);
            content.InputTransparent=true;
            content.Margin=new Thickness(pad.Left-1,pad.Top-1,pad.Right-1,pad.Bottom-1);
            var layer=new Grid{Children={content,Hit}};
            Frame=new Border{StrokeThickness=1,Stroke=Brush.Transparent,BackgroundColor=Colors.Transparent,
                StrokeShape=new RoundRectangle{CornerRadius=7},Content=layer};
            Hit.Pressed+=(_,_)=>{down=true;Paint();};
            Hit.Released+=(_,_)=>{down=false;Paint();};
            Hit.Focused+=(_,_)=>{focus=true;Paint();};
            Hit.Unfocused+=(_,_)=>{focus=down=false;Paint();};
            Hit.Unloaded+=(_,_)=>{hover=down=focus=false;Paint();};
#if WINDOWS
            Hit.HandlerChanged+=(_,_)=>{
                if(Hit.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.Button b)return;
                b.HorizontalAlignment=Microsoft.UI.Xaml.HorizontalAlignment.Stretch;
                b.VerticalAlignment=Microsoft.UI.Xaml.VerticalAlignment.Stretch;
                b.MinWidth=b.MinHeight=0;
                b.PointerEntered+=Enter;b.PointerExited+=Leave;b.PointerCanceled+=Leave;
            };
            Hit.HandlerChanging+=(_,e)=>{
                if(e.OldHandler?.PlatformView is not Microsoft.UI.Xaml.Controls.Button b)return;
                b.PointerEntered-=Enter;b.PointerExited-=Leave;b.PointerCanceled-=Leave;
            };
            void Enter(object sender,Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e){hover=true;Paint();}
            void Leave(object sender,Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e){hover=down=false;Paint();}
#else
            var pointer=new PointerGestureRecognizer();
            pointer.PointerEntered+=(_,_)=>{hover=true;Paint();};
            pointer.PointerExited+=(_,_)=>{hover=down=false;Paint();};
            layer.GestureRecognizers.Add(pointer);
#endif
        }

        public void Select(bool value){if(active==value)return;active=value;Paint();}
        void Paint()
        {
            bool dark=Ink.Red>.5;
            Frame.BackgroundColor=down?(dark?DarkPress:LightPress):
                hover?(active?(dark?DarkActive:LightActive):(dark?DarkHover:LightHover)):
                active?Mint:Colors.Transparent;
            Frame.Stroke=focus?new SolidColorBrush(Main):Brush.Transparent;
        }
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
            new BrowserRow(Split(shelfName,Text("⌄",14,Main),GridLength.Star,GridLength.Auto),
                "切换或刷新资料库",async()=>await Guard(PickShelf),new Thickness(9,5)).Frame);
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
        search.TextChanged+=(_,_)=>{
            if(changingFilter)return;
            pageSize=Page;selected="";RefreshCards();ScrollTop(cardScroll);
        };
        void FocusSearch(){search.Focus();search.CursorPosition=0;search.SelectionLength=search.Text?.Length??0;}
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
            // WinUI otherwise synthesizes a tooltip for the entire accelerator owner.
            native.KeyboardAcceleratorPlacementMode=Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden;
            void Shortcut(Windows.System.VirtualKey key,Action action)
            {
                var accelerator=new Microsoft.UI.Xaml.Input.KeyboardAccelerator{
                    Key=key,Modifiers=Windows.System.VirtualKeyModifiers.Control};
                accelerator.Invoked+=(_,args)=>{if(!busy&&activeTab==0){args.Handled=true;action();}};
                native.KeyboardAccelerators.Add(accelerator);
            }
            Shortcut(Windows.System.VirtualKey.F,FocusSearch);
            Shortcut(Windows.System.VirtualKey.N,()=>Show(1));
        };
#elif MACCATALYST
        var menu=new MenuBarItem{Text="拾句资料库"};
        void Shortcut(string title,string key,Action action)
        {
            var item=new MenuFlyoutItem{Text=title};
            item.KeyboardAccelerators.Add(new KeyboardAccelerator{Key=key,Modifiers=KeyboardAcceleratorModifiers.Ctrl});
            item.Clicked+=(_,_)=>{if(!busy&&activeTab==0)action();};
            menu.Add(item);
        }
        Shortcut("搜索摘录","F",FocusSearch);
        Shortcut("新建摘录","N",()=>Show(1));
        MenuBarItems.Add(menu);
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
        var visible=id!=""&&current!=null&&ReferenceEquals(displayedVault,current)&&
            displayedRevision==current.Search.Revision&&filtered.Any(n=>n.Id==id);
        if(!visible)ResetFilter();
        selected=id;RefreshCards();
        if(id=="")ScrollTop(cardScroll);
        else if(activeCard is {} card&&card.Row.Frame.IsLoaded)
            _=cardScroll.ScrollToAsync(card.Row.Frame,ScrollToPosition.MakeVisible,false);
    }
    void Filter(string key)
    {
        ResetFilter();filterKey=key;selected="";RefreshCards();
        ScrollTop(cardScroll);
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
    static bool MissingSource(Note n)=>n.SourceKind=="codex"&&n.ItemId=="";
    static IEnumerable<Note> Matches(IEnumerable<Note> notes,string key,DateTimeOffset since)
    {
        if(key=="trash")return notes.Where(n=>n.Deleted);
        var live=notes.Where(n=>!n.Deleted);
        if(key.Length>2&&key[1]==':')
        {
            var value=key[2..];
            if(key[0]=='p')return live.Where(n=>n.ProjectId==value);
            if(key[0]=='t')return live.Where(n=>n.Tags.Contains(value));
        }
        return key switch{
            "star"=>live.Where(n=>n.Starred),
            "recent"=>live.Where(n=>n.Created>since),
            "pending"=>live.Where(Pending),
            "missing"=>live.Where(MissingSource),
            _=>live
        };
    }

    static void ScrollTop(ScrollView view)
    {
        if(view.ScrollY>0)_=view.ScrollToAsync(0,0,false);
    }

    Grid? projectHeader;
    Label? tagHeader;
    void BuildNavigation(Vault book,DateTimeOffset since)
    {
        shelfName.Text=book.Remote!=null?"SSH · "+book.Remote.Alias:
            Shelf.SameFolder(book.Root,cfg.VaultPath)?"本机资料库":"本机 · "+new DirectoryInfo(book.Root).Name;
        ordered=book.Notes.OrderByDescending(n=>n.Created).ToArray();
        var live=book.Notes.Where(n=>!n.Deleted).ToArray();
        var counts=live.GroupBy(n=>n.ProjectId).ToDictionary(g=>g.Key,g=>g.Count());
        var labels=live.SelectMany(n=>n.Tags.Distinct()).GroupBy(t=>t).OrderByDescending(g=>g.Count()).ToArray();
        nextExpiry=live.Where(n=>n.Created>since).Select(n=>n.Created).DefaultIfEmpty(DateTimeOffset.MaxValue).Min();
        var keep=new HashSet<string>(StringComparer.Ordinal);
        var controls=new List<View>();
        void Add(string key,string title,string icon,int? total=null)
        {
            string count=(total??Matches(book.Notes,key,since).Count()).ToString();
            if(!navRows.TryGetValue(key,out var item))
            {
                var glyph=Icon(icon,Faint);
                var caption=One(title,13,Ink);
                var amount=One(count,11,Faint);
                var name=Split(glyph,caption,new GridLength(17),GridLength.Star,9);
                var content=Split(name,amount,GridLength.Star,GridLength.Auto,5);
                content.HeightRequest=20;
                var row=new BrowserRow(content,title+" "+count,()=>{if(!busy)Filter(key);},new Thickness(11,8));
                navRows.Add(key,item=new NavigationRow(row,caption,amount,glyph));
            }
            else if(item.Title.Text!=title||item.Count.Text!=count)
            {
                item.Title.Text=title;item.Count.Text=count;
                SemanticProperties.SetDescription(item.Row.Hit,title+" "+count);
            }
            keep.Add(key);controls.Add(item.Row.Frame);
        }
        Add("all","全部摘录","all",live.Length);
        Add("recent","最近七天","recent");
        Add("star","星标收藏","star");
        Add("pending","待整理","pending");
        Add("missing","待补来源","missing");
        Add("trash","回收站","trash",book.Notes.Count-live.Length);
        if(projectHeader==null)
        {
            var plus=SmallRun("＋",CreateProject);
            SemanticProperties.SetDescription(plus,"新建项目");
            projectHeader=Split(Text("我的项目",12,Faint,true),plus,GridLength.Star,GridLength.Auto);
            projectHeader.Margin=new Thickness(11,12,3,2);
        }
        controls.Add(projectHeader);
        foreach(var p in book.Projects)
            Add("p:"+p.Id,p.Name,p.Id=="inbox"?"inbox":"folder",counts.GetValueOrDefault(p.Id));
        if(labels.Length>0)
        {
            if(tagHeader==null){tagHeader=Text("标签",12,Faint,true);tagHeader.Margin=new Thickness(11,18,0,6);}
            controls.Add(tagHeader);
            foreach(var g in labels)Add("t:"+g.Key,g.Key,"tag",g.Count());
        }
        foreach(var old in navRows.Keys.Where(k=>!keep.Contains(k)).ToArray())navRows.Remove(old);
        // Reconcile just inserted, removed or reordered rows, keeping keyboard focus and scroll.
        var children=navigation.Children;
        for(int i=0;i<controls.Count;i++)
        {
            if(i==children.Count){children.Add(controls[i]);continue;}
            if(ReferenceEquals(children[i],controls[i]))continue;
            children.Remove(controls[i]);children.Insert(i,controls[i]);
        }
        while(children.Count>controls.Count)children.RemoveAt(children.Count-1);
    }

    void HighlightNavigation()
    {
        if(!navRows.TryGetValue(filterKey,out var next))next=navRows[filterKey="all"];
        heading.Text=next.Title.Text;
        if(ReferenceEquals(next,activeNavigation))return;
        static void Mark(NavigationRow row,bool active)
        {
            row.Row.Select(active);
            row.Title.TextColor=active?Main:Ink;
            row.Title.FontAttributes=active?FontAttributes.Bold:FontAttributes.None;
            row.Count.TextColor=active?Main:Faint;
            row.Icon.Stroke=new SolidColorBrush(active?Main:Faint);
        }
        if(activeNavigation!=null)Mark(activeNavigation,false);
        activeNavigation=next;Mark(next,true);
    }

    CardRow CreateCard()
    {
        var title=One("",15,Ink,true);
        var star=Text("★",15,Gold);
        var excerpt=One("",13,Faint);
        var meta=One("",11,Faint);
        var date=One("",11,Faint);
        var line=Split(meta,date,GridLength.Star,GridLength.Auto,4);
        line.Margin=new Thickness(0,4,0,0);
        var content=Column(7,Split(title,star,GridLength.Star,GridLength.Auto),excerpt,line);
        CardRow? card=null;
        var hit=new BrowserRow(content,"摘录",()=>{
            if(busy||card?.Note is not {} note||selected==note.Id||current==null)return;
            if(!ReferenceEquals(current,displayedVault)||current.Search.Revision!=displayedRevision){RefreshCards();return;}
            selected=note.Id;
            HighlightCard(card);
            RenderReader(note,false);
        },new Thickness(13,14));
        return card=new CardRow{Row=hit,Title=title,Star=star,Excerpt=excerpt,Meta=meta,Date=date};
    }

    void HighlightCard(CardRow? next)
    {
        if(ReferenceEquals(activeCard,next))return;
        if(activeCard!=null){activeCard.Row.Select(false);activeCard.Title.TextColor=Ink;}
        activeCard=next;
        if(next!=null){next.Row.Select(true);next.Title.TextColor=Main;}
    }

    Button? loadMore;
    void BindCards(Vault book,int focusIndex)
    {
        int count=Math.Min(pageSize,filtered.Length);
        // A filter or page change can move the footer to a different index. Detach it
        // before reattaching at the new position so it never has two native parents.
        if(loadMore!=null&&cards.Children.Count>0&&ReferenceEquals(cards.Children[cards.Children.Count-1],loadMore)&&
            (count!=cards.Children.Count-1||filtered.Length<=pageSize))
            cards.Children.RemoveAt(cards.Children.Count-1);
        if(count==0)
        {
            HighlightCard(null);
            cards.Children.Clear();
            var message=One(filterKey=="all"&&previousSearch==""?"保存第一条摘录后，它会出现在这里。":"当前条件下没有摘录。",13,Faint);
            message.Margin=new Thickness(12,20,8,0);cards.Children.Add(message);
            if(filterKey!="all"||previousSearch!="")cards.Children.Add(SmallButton("查看全部",()=>SelectNote("")));
            return;
        }
        for(int i=0;i<count;i++)
        {
            if(i==cardRows.Count)cardRows.Add(CreateCard());
            var row=cardRows[i];var n=filtered[i];
            var project=book.ProjectName(n.ProjectId);
            if(!ReferenceEquals(row.Note,n)||row.Revision!=n.Revision||row.Project!=project)
            {
                row.Note=n;row.Revision=n.Revision;row.Project=project;
                row.Title.Text=n.Title;
                row.Star.IsVisible=n.Starred;
                row.Excerpt.Text=Note.Short(n.Thought!=""?n.Thought:n.Quote,100);
                row.Meta.Text=project+(Pending(n)?" · "+n.State:"");
                row.Meta.TextColor=Pending(n)?Gold:Faint;
                row.Date.Text=n.Created.ToString("MM/dd  HH:mm");
                SemanticProperties.SetDescription(row.Row.Hit,n.Title);
            }
            row.Row.Frame.IsVisible=true;
            if(i==cards.Children.Count)cards.Children.Add(row.Row.Frame);
            else if(!ReferenceEquals(cards.Children[i],row.Row.Frame))cards.Children[i]=row.Row.Frame;
        }
        if(filtered.Length>pageSize)
        {
            loadMore??=Act("加载更多",()=>{pageSize+=Page;RefreshCards(true);});
            if(count==cards.Children.Count)cards.Children.Add(loadMore);
            else if(!ReferenceEquals(cards.Children[count],loadMore))cards.Children[count]=loadMore;
            count++;
        }
        // Keep one page mounted when switching between small and large filters.
        // Rebuilding dozens of native controls cost more than applying the filter.
        int retained=Math.Min(Page,cardRows.Count);
        while(cards.Children.Count>Math.Max(retained,count))cards.Children.RemoveAt(cards.Children.Count-1);
        for(int i=count;i<retained;i++)cardRows[i].Row.Frame.IsVisible=false;
        HighlightCard(cardRows[focusIndex]);
        // Retain a page of spare rows, never a complete detached copy of a large library.
        int keep=Math.Max(Page,count);
        if(cardRows.Count>keep)cardRows.RemoveRange(keep,cardRows.Count-keep);
    }

    void RefreshCards(bool keepReader=false)
    {
        if(browser==null)return;
        if(current==null)
        {
            counter.Text="未打开";
            reader.Content=Empty("请从左下角切换资料库，或到「存储与同步」添加位置。");
            return;
        }
        var book=current;
        bool newVault=!ReferenceEquals(book,displayedVault);
        var since=DateTimeOffset.Now.AddDays(-7);
        bool changed=newVault||displayedRevision!=book.Search.Revision||since>=nextExpiry||
            !book.Projects.SequenceEqual(displayedProjects)||defaultFolder!=cfg.VaultPath;
        if(changed)
        {
            recentReaders.Clear();relatedReady.Clear();
            if(newVault){cardRows.Clear();HighlightCard(null);cards.Children.Clear();}
            displayedVault=book;displayedRevision=book.Search.Revision;
            displayedProjects=book.Projects.ToArray();defaultFolder=cfg.VaultPath;
            BuildNavigation(book,since);
        }
        HighlightNavigation();
        string term=(search.Text??"").Trim();
        bool criteriaChanged=previousFilter!=filterKey||previousSearch!=term;
        if(changed||criteriaChanged)
        {
            var found=Matches(ordered,filterKey,since);
            if(term!="")
            {
                if(filterKey=="trash")found=found.Where(n=>
                    string.Join("\n",n.Title,n.Quote,n.Thought,string.Join(" ",n.Tags)).Contains(term,StringComparison.OrdinalIgnoreCase));
                else{var ids=book.Search.Find(term);found=found.Where(n=>ids.Contains(n.Id));}
            }
            filtered=found.ToArray();
            previousFilter=filterKey;previousSearch=term;
            counter.Text=filtered.Length+" 条";
        }
        int focusIndex=Array.FindIndex(filtered,n=>n.Id==selected);
        if(focusIndex<0){focusIndex=0;keepReader=false;}
        bool scrollToFocus=focusIndex>=pageSize;
        if(scrollToFocus)pageSize=(focusIndex/Page+1)*Page;
        selected=filtered.Length==0?"":filtered[focusIndex].Id;
        BindCards(book,focusIndex);
        if(scrollToFocus&&activeCard is {} card)
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(24),()=>{
                if(ReferenceEquals(activeCard,card)&&card.Row.Frame.IsLoaded)
                    _=cardScroll.ScrollToAsync(card.Row.Frame,ScrollToPosition.MakeVisible,false);
            });
        if(filtered.Length==0)
        {
            displayedNote=null;detailEditing="";detailsVersion++;readerRequest++;reader.IsEnabled=true;
            if(changed||criteriaChanged||reader.Content==null)
                reader.Content=Empty(filterKey=="all"&&term==""?"":heading.Text+"中没有符合条件的摘录。");
            ScrollTop(reader);
            return;
        }
        var focus=filtered[focusIndex];
        if(keepReader&&ReferenceEquals(displayedNote,focus)&&displayedNoteRevision==focus.Revision)return;
        RenderReader(focus,changed);
    }

    void RenderReader(Note focus,bool changed)
    {
        if(detailEditing!=focus.Id)detailEditing="";
        bool same=ReferenceEquals(displayedNote,focus)&&displayedNoteRevision==focus.Revision;
        int request=++readerRequest;
        reader.IsEnabled=true;
        if(!changed&&same&&displayedEdit==detailEditing)return;
        if(detailEditing!=""){recentReaders.Clear();relatedReady.Clear();}
        var cached=recentReaders.FirstOrDefault(x=>ReferenceEquals(x.Note,focus)).Body;
        if(cached==null&&!changed&&!same&&displayedNote!=null&&activeTab==0&&detailEditing=="")
        {
            // Let the new sidebar and list selection paint before creating a cold detail page.
            // A quick second click cancels the obsolete page.
            reader.IsEnabled=false;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(16),()=>{
                if(request!=readerRequest||stop.IsCancellationRequested)return;
                reader.IsEnabled=true;
                if(activeTab==0&&selected==focus.Id)PresentReader(focus,null);
            });
            return;
        }
        PresentReader(focus,cached);
    }

    void PresentReader(Note focus,VerticalStackLayout? cached)
    {
        bool reset=displayedNote?.Id!=focus.Id||displayedEdit!=detailEditing;
        detailsVersion++;
        displayedNote=focus;displayedNoteRevision=focus.Revision;displayedEdit=detailEditing;
        if(cached!=null)
        {
            reader.Content=cached;
            if(!relatedReady.Contains(cached))DeferredRelated(focus,cached);
        }
        else
        {
            var body=(VerticalStackLayout)Details(focus);
            reader.Content=body;
            if(detailEditing==""&&!focus.Deleted)
            {
                recentReaders.AddFirst((focus,body));
                if(recentReaders.Count>3)
                {
                    relatedReady.Remove(recentReaders.Last!.Value.Body);
                    recentReaders.RemoveLast();
                }
            }
        }
        if(reset)ScrollTop(reader);
    }

    void DeferredRelated(Note n,VerticalStackLayout body)
    {
        // Restoring from trash is a primary action. Recommendations live below the fold
        // and can wait until the user stops stepping through results.
        if(n.Deleted){RelatedAndTrash(n,body);return;}
        int version=detailsVersion;
        var book=current;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(85),()=>{
            if(stop.IsCancellationRequested||detailsVersion!=version||!ReferenceEquals(current,book)||
                !ReferenceEquals(reader.Content,body))return;
            if(relatedReady.Add(body))RelatedAndTrash(n,body);
        });
    }

    View Empty(string message)
    {
        var title=Text("把这一句，留给以后的自己",23,Ink,true);
        title.HorizontalTextAlignment=TextAlignment.Center;
        var hint=Text(message!=""?message:"在 Codex、ChatGPT 或 Antigravity 里选中文字，\n按下快捷键，写下当时的想法。",14,Faint);
        hint.HorizontalTextAlignment=TextAlignment.Center;
        var keys=Row(8);keys.HorizontalOptions=LayoutOptions.Center;
        foreach(string key in ShortcutLabel(cfg.Hotkey).Split('+'))
        {
            if(keys.Children.Count>0)keys.Children.Add(Text("+",14,Faint));
            keys.Children.Add(Box(Text(key,14,Main,true),Linen,10));
        }
        var guide=Column(9,Text("找回当时的思路",14,Main,true),
            Text("匹配到 Codex 对话时，可以保存本轮完整问答和摘录位置。普通聊天可以手动追加上下文。",13,Faint),
            new BoxView{HeightRequest=1,Color=Line},Text("没有自动识别到原文？",14,Ink,true),
            Text("先复制，再点左侧「从剪贴板摘录」。也能用聊天链接补充来源。",13,Faint));
        var stack=Column(18,title,hint,keys,Box(guide,Linen,20),SmallButton("管理资料库和 SSH 连接  →",()=>Show(2)));
        stack.MaximumWidthRequest=520;stack.Padding=new Thickness(32,65,32,24);
        stack.HorizontalOptions=LayoutOptions.Center;
        return stack;
    }
}
