using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using TextEditor=Microsoft.Maui.Controls.Editor;

namespace Shiju;

internal sealed partial class NotebookPage : ContentPage
{
    static Color Ink=Color.FromArgb("#192C2A"), Faint=Color.FromArgb("#627671"), Side=Color.FromArgb("#F1F5F3"),
        Main=Color.FromArgb("#086D5F"), Linen=Color.FromArgb("#F6F8F7"), Mint=Color.FromArgb("#DCEFE9"),
        Line=Color.FromArgb("#E2E8E5"), Rust=Color.FromArgb("#AA4936"), Gold=Color.FromArgb("#AC6617"),
        Paper=Colors.White, OnMain=Colors.White, Conflict=Color.FromArgb("#FFF7E8");
    internal static void UseDarkPalette()
    {
        Ink=Color.FromArgb("#E3EDEC"); Faint=Color.FromArgb("#A1B5B1"); Side=Color.FromArgb("#171D20");
        Main=Color.FromArgb("#79D8C6"); Linen=Color.FromArgb("#293134"); Mint=Color.FromArgb("#203F3D");
        Line=Color.FromArgb("#354144"); Rust=Color.FromArgb("#FFAB98"); Gold=Color.FromArgb("#F4BF7A");
        Paper=Color.FromArgb("#1F2528"); OnMain=Color.FromArgb("#102C23"); Conflict=Color.FromArgb("#382E22");
    }
    readonly CancellationTokenSource stop=new();
    readonly Grid host=new();
    readonly ContentView surface=new();
    readonly Label status=Text("正在读取本机偏好…",12,Faint);
    readonly Picker library=Pick("选择要查看的资料库");
    readonly Button[] tabs=new Button[4];
    readonly List<Shelf> shelves=[];
    Settings cfg=null!;
    Vault? current;
    Shelf? viewing;
    bool busy,initialized;
    Grid? browser;
    View? composer;
    string selected="";
    readonly Grid toolbar;
    readonly BoxView topRule=new(){Color=Line,HeightRequest=1};

    internal NotebookPage()
    {
        BackgroundColor=host.BackgroundColor=Paper;
        Title="拾句";
        var brand=Text("拾句",27,Main,true);
        var nav=Row(7);
        string[] captions=["资料库","新摘录","存储与同步","设置"];
        for(int i=0;i<captions.Length;i++)
        {
            int slot=i;
            tabs[i]=Act(captions[i],()=>Show(slot));
            nav.Children.Add(tabs[i]);
        }
        library.WidthRequest=245;
#if WINDOWS
        // WinUI renders Picker.Title as a second label above the control.
        library.Title="";
        SemanticProperties.SetDescription(library,"选择要查看的资料库");
#endif
        library.ItemDisplayBinding=new Binding(nameof(Shelf.Label));
        toolbar=Split(Row(22,brand,nav),Row(7,library,Run("打开",async()=>await OpenForReading())),GridLength.Star,GridLength.Auto);
        toolbar.Padding=new Thickness(22,14);
        status.Margin=new Thickness(24,8);
        AddRow(host,toolbar,GridLength.Auto);
        AddRow(host,topRule,GridLength.Auto);
        AddRow(host,surface,GridLength.Star);
        AddRow(host,new BoxView{Color=Line,HeightRequest=1},GridLength.Auto);
        AddRow(host,status,GridLength.Auto);
        Content=host;
        Loaded+=async(_,_)=>{
            if(initialized)return;
            initialized=true;
#if SHIJU_DESKTOP_CHECK
            await RunDesktopChecks();
#else
            if(!TryOwnInstance()){Application.Current?.Quit();return;}
            await Guard(async()=>{
                cfg=Settings.Load();
                PlanLogin.Load();
                StartIntegration();
                RebuildShelves();
                SetupBrowser();
                composer=Compose();
                Show(0);
                var start=cfg.Unified??(cfg.UseRemote&&cfg.LastRemote is {} last?new Shelf("",last):new Shelf(cfg.VaultPath));
                try{await Inspect(start,cfg.Unified==null&&start.Remote==null);}
                catch(IOException e){SetStatus("首选资料库不可用。"+e.Message,true);Show(2);return;}
                if(!cfg.HideGuide)Show(4);
                if(!shortcutActive)SetStatus("未注册全局快捷键。可在「设置」中修改，或手动粘贴。",true);
            });
#endif
        };
    }

    internal void Release()
    {
        stop.Cancel();
        ReleaseIntegration();
        current?.Dispose();
        current=null;
    }

    // Only the user-selected library is used for reading. Capture resolves its own destination.
    void RebuildShelves()
    {
        shelves.Clear();
        void Include(Shelf? s){if(s!=null&&!shelves.Contains(s))shelves.Add(s);}
        Include(new Shelf(cfg.VaultPath));
        foreach(var shelf in additional)Include(shelf);
        foreach(var remote in cfg.Servers)Include(new Shelf("",remote));
        if(cfg.LastRemote!=null)Include(new Shelf("",cfg.LastRemote));
        Include(cfg.Unified);
        Include(viewing);
        library.ItemsSource=shelves.ToArray();
        library.SelectedItem=viewing??cfg.Unified??shelves[0];
    }
    async Task OpenForReading()
    {
        if(library.SelectedItem is not Shelf picked)return;
        try{await Inspect(picked,false);}
        catch{library.SelectedItem=viewing;throw;}
        Show(0);
    }
    async Task Inspect(Shelf shelf,bool create)
    {
        SetStatus("正在打开 "+shelf.Label+" …");
        var next=await shelf.Open(create);
        if(stop.IsCancellationRequested){next.Dispose();return;}
        Adopt(next,shelf);
    }
    void Adopt(Vault vault,Shelf shelf)
    {
        if(vault!=current){current?.Dispose();current=vault;}
        if(viewing!=shelf){ResetFilter();detailEditing="";}
        viewing=shelf;
        RebuildShelves();
        if(activeTab==0)RefreshCards();
        SetStatus("正在查看  "+shelf.Label+(vault.Skipped==0?"":$"  ·  跳过 {vault.Skipped} 个异常文件"),vault.Skipped>0);
    }
    void Show(int index)
    {
        if(cfg==null)return;
        activeTab=index;
        toolbar.IsVisible=topRule.IsVisible=index!=0;
        for(int i=0;i<tabs.Length;i++)
        {
            tabs[i].BackgroundColor=i==index?Main:Linen;
            tabs[i].TextColor=i==index?OnMain:Main;
        }
        if(index==0)RefreshCards();
        if(index==1)UpdateDestination();
        surface.Content=index switch{0=>browser,1=>composer,2=>Storage(),3=>PreferencesPane(),_=>Guide()};
    }
    void SetStatus(string message,bool warning=false){status.Text=message;status.TextColor=warning?Rust:Faint;}
    async Task Guard(Func<Task> action)
    {
        if(busy||stop.IsCancellationRequested||savingResult)return;
        busy=true;host.IsEnabled=false;
        try{await action();}
        catch(Exception ex) when(!stop.IsCancellationRequested)
        {
            var message=ex is IOException or InvalidDataException or UnauthorizedAccessException?ex.Message:"操作未完成，请检查资料库、系统权限和连接。";
            SetStatus(message,true);
            await DisplayAlertAsync("拾句",message,"知道了");
        }
        catch when(stop.IsCancellationRequested){}
        finally{busy=false;host.IsEnabled=true;}
    }

    static Label Text(string s,double size=14,Color? color=null,bool bold=false)=>new(){
        Text=s,TextColor=color??Ink,FontSize=size,FontAttributes=bold?FontAttributes.Bold:FontAttributes.None,
        VerticalTextAlignment=TextAlignment.Center,LineBreakMode=LineBreakMode.WordWrap};
    static Entry Input(string cue,string value="")=>new(){Placeholder=cue,Text=value,ClearButtonVisibility=ClearButtonVisibility.WhileEditing,
        TextColor=Ink,PlaceholderColor=Faint,BackgroundColor=Linen,MinimumHeightRequest=41,FontSize=14};
    static TextEditor Area(string cue,double height,string value="")=>new(){Placeholder=cue,Text=value,HeightRequest=height,
        TextColor=Ink,PlaceholderColor=Faint,BackgroundColor=Linen,FontSize=15,IsSpellCheckEnabled=false};
    static TextEditor ReadOnly(string text,double size=15)=>new(){Text=text,IsReadOnly=true,TextColor=Ink,BackgroundColor=Colors.Transparent,
        AutoSize=EditorAutoSizeOption.TextChanges,MinimumHeightRequest=44,MaximumHeightRequest=390,FontSize=size};
    static View ReadingText(string value,double size=15,bool bold=false,Color? color=null)
    {
#if WINDOWS
        var label=Text(value,size,color??Ink,bold);
        label.HandlerChanged+=(_,_)=>{
            if(label.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBlock native)
                native.IsTextSelectionEnabled=true;
        };
        return label;
#else
        var editor=ReadOnly(value,size);
        editor.MinimumHeightRequest=24;editor.TextColor=color??Ink;
        if(bold)editor.FontAttributes=FontAttributes.Bold;
        return editor;
#endif
    }
    static Picker Pick(string cue,params string[] choices)=>new(){Title=cue,ItemsSource=choices,SelectedIndex=choices.Length>0?0:-1,
        FontSize=14,TextColor=Ink,TitleColor=Faint,BackgroundColor=Linen,MinimumHeightRequest=40};
    static Picker LabeledPicker(string name,params string[] choices)
    {
        var picker=Pick(name,choices);
#if WINDOWS
        picker.Title="";
#endif
        SemanticProperties.SetDescription(picker,name);
        return picker;
    }
    static CheckBox Check(bool initial=false)
    {
        var check=new CheckBox{Color=Main,IsChecked=initial,VerticalOptions=LayoutOptions.Center};
#if WINDOWS
        // Standalone WinUI checkboxes reserve space for an unused inline caption.
        check.WidthRequest=42;check.MinimumWidthRequest=0;
        check.HandlerChanged+=(_,_)=>{
            if(check.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.CheckBox native)native.MinWidth=0;
        };
#endif
        return check;
    }
    static Button Act(string text,Action action,bool primary=false)
    {
        var b=new ActionButton{Text=text,FontSize=14,CornerRadius=9,Padding=new Thickness(14,8),HeightRequest=40,
            BackgroundColor=primary?Main:Linen,TextColor=primary?OnMain:Main};
        b.BorderColor=Colors.Transparent;b.BorderWidth=0;
        b.Clicked+=(_,_)=>action();
        return b;
    }
    static Button SmallButton(string text,Action action,bool filled=false)
    {
        var b=Act(text,action);
        b.FontSize=13;b.HeightRequest=32;b.MinimumHeightRequest=0;b.MinimumWidthRequest=0;
        b.Padding=new Thickness(9,3);b.CornerRadius=7;
        b.BackgroundColor=filled?Linen:Colors.Transparent;b.TextColor=filled?Ink:Main;
        return b;
    }
    Button SmallRun(string text,Func<Task> task,bool filled=false)=>SmallButton(text,async()=>await Guard(task),filled);
    Button Run(string text,Func<Task> task,bool primary=false)=>Act(text,async()=>await Guard(task),primary);
    static VerticalStackLayout Column(double spacing,params View[] views)
    {
        var pane=new VerticalStackLayout{Spacing=spacing};
        foreach(var item in views)pane.Children.Add(item);
        return pane;
    }
    static HorizontalStackLayout Row(double spacing,params View[] views)
    {
        var pane=new HorizontalStackLayout{Spacing=spacing,VerticalOptions=LayoutOptions.Center};
        foreach(var item in views)pane.Children.Add(item);
        return pane;
    }
    static Border Box(View child,Color? color=null,double pad=17)=>new(){Content=child,Stroke=new SolidColorBrush(Line),
        StrokeShape=new Microsoft.Maui.Controls.Shapes.RoundRectangle{CornerRadius=new CornerRadius(12)},Padding=new Thickness(pad),BackgroundColor=color??Paper};
    static VerticalStackLayout Field(string title,View view)=>Column(6,Text(title,13,Faint,true),view);
    static Grid Split(View left,View right,GridLength a,GridLength b,double gap=12)
    {
        var g=new Grid{ColumnSpacing=gap};
        g.ColumnDefinitions.Add(new ColumnDefinition{Width=a});
        g.ColumnDefinitions.Add(new ColumnDefinition{Width=b});
        g.Children.Add(left);Grid.SetColumn(right,1);g.Children.Add(right);return g;
    }
    static void AddRow(Grid g,View view,GridLength span)
    {
        Grid.SetRow(view,g.RowDefinitions.Count);
        g.RowDefinitions.Add(new RowDefinition{Height=span});
        g.Children.Add(view);
    }
}
