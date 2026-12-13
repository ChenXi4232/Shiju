using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;

namespace Shiju;

internal static class Ui
{
    public static bool Dark;
    public static SolidColorBrush Color(string light,string dark)
    {
        var b=(SolidColorBrush)new BrushConverter().ConvertFromString(Dark?dark:light)!;
        b.Freeze();return b;
    }
    public static Brush Paper=>Color("#FFFFFF","#1F2528");
    public static Brush Side=>Color("#F1F5F3","#171D20");
    public static Brush Soft=>Color("#F6F8F7","#293134");
    public static Brush Edge=>Color("#E2E8E5","#354144");
    public static Brush Ink=>Color("#192C2A","#E3EDEC");
    public static Brush Sub=>Color("#627671","#A1B5B1");
    public static Brush Teal=>Color("#086D5F","#79D8C6");
    public static Brush Active=>Color("#DCEFE9","#203F3D");
    public static Brush Gold=>Color("#AC6617","#F4BF7A");
    public static Brush Solid=>Color("#116B5C","#135F53");
    public static Brush Warm=>Color("#FFF7E8","#382E22");
    public static Brush Red=>Color("#AA4936","#FFAB98");
    public static readonly FontFamily Font=new("Microsoft YaHei UI");
    public static BitmapFrame Logo=>BitmapFrame.Create(new Uri("pack://application:,,,/Shiju.ico"));
    public static void Window(Window w,string name,double width,double height)
    {
        w.Title=name;w.Icon=Logo;w.FontFamily=Font;w.FontSize=14;w.Background=Paper;w.Foreground=Ink;
        w.Width=Math.Min(SystemParameters.WorkArea.Width-20,width);
        w.Height=Math.Min(SystemParameters.WorkArea.Height-20,height);
        w.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        w.UseLayoutRounding=true;w.SnapsToDevicePixels=true;
    }
    public static T M<T>(this T e,double l=0,double t=0,double r=0,double b=0) where T:FrameworkElement
    {e.Margin=new Thickness(l,t,r,b);return e;}
    public static T W<T>(this T e,double w) where T:FrameworkElement {e.Width=w;return e;}
    public static TextBlock Txt(string s,double size=14,Brush? brush=null,bool bold=false)
        =>new(){Text=s,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,Foreground=brush??Ink,TextWrapping=TextWrapping.Wrap,LineHeight=size*1.6,VerticalAlignment=VerticalAlignment.Center};
    public static TextBox Selectable(string text,double size=14,Brush? color=null,bool bold=false)
    {
        var box=new TextBox{Text=text,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            Foreground=color??Ink,Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),
            IsReadOnly=true,IsTabStop=false,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            SelectionBrush=Teal,CaretBrush=Teal,Cursor=Cursors.IBeam};
        var menu=new ContextMenu();
        var copy=new MenuItem{Header="复制"};copy.Click+=(_,_)=>{if(box.SelectionLength>0)Try(box.Copy);else if(box.Text.Length>0)Try(()=>Clipboard.SetText(box.Text));};
        var select=new MenuItem{Header="全选"};select.Click+=(_,_)=>{box.Focus();box.SelectAll();};
        menu.Items.Add(copy);menu.Items.Add(select);box.ContextMenu=menu;
        return box;
    }
    public static TextBlock One(string s,double size=14,Brush? brush=null,bool bold=false)
    {
        var t=Txt(s,size,brush,bold);t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;return t;
    }
    public static TextBlock Symbol(string code,Brush? color=null,double size=16)
    {
        var x=Txt(code,size,color);x.FontFamily=new("Segoe Fluent Icons, Segoe MDL2 Assets");x.LineHeight=double.NaN;return x;
    }
    public static Border Box(UIElement child, Brush? bg=null,double padding=0,double radius=8,Brush? border=null)
        =>new(){Child=child,Background=bg,Padding=new Thickness(padding),CornerRadius=new CornerRadius(radius),BorderBrush=border,BorderThickness=new Thickness(border==null?0:1)};
    public static StackPanel Row(params UIElement[] elements)=>Group(Orientation.Horizontal,elements);
    public static StackPanel Col(params UIElement[] elements)=>Group(Orientation.Vertical,elements);
    static StackPanel Group(Orientation o,UIElement[] elements)
    {var panel=new StackPanel{Orientation=o};foreach(var el in elements)panel.Children.Add(el);return panel;}
    public static DockPanel Pair(UIElement fill,UIElement edge,Dock side=Dock.Right)
    {
        var d=new DockPanel();DockPanel.SetDock(edge,side);d.Children.Add(edge);d.Children.Add(fill);return d;
    }
    public static UIElement Frame(UIElement top,UIElement body,UIElement? bottom=null)
    {
        var d=new DockPanel();DockPanel.SetDock(top,Dock.Top);d.Children.Add(top);
        if(bottom!=null){DockPanel.SetDock(bottom,Dock.Bottom);d.Children.Add(bottom);}d.Children.Add(body);return d;
    }
    static ControlTemplate? scrollTemplate;
    public static ScrollViewer Scroll(UIElement body)
    {
        scrollTemplate??=(ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ScrollBar">
          <Grid Background="Transparent">
            <Track x:Name="PART_Track" IsDirectionReversed="True" Orientation="Vertical">
              <Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand" Opacity="0"/></Track.DecreaseRepeatButton>
              <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb">
                <Border Background="#687F918B" CornerRadius="3" Width="5" Margin="0,3"/>
              </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
              <Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand" Opacity="0"/></Track.IncreaseRepeatButton>
            </Track>
          </Grid>
        </ControlTemplate>
        """);
        var view=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false};
        var type=typeof(System.Windows.Controls.Primitives.ScrollBar);
        view.Resources.Add(type,new Style(type){Setters={new Setter(FrameworkElement.WidthProperty,8d),new Setter(Control.TemplateProperty,scrollTemplate)}});
        return view;
    }
    public static Border Rule()=>new Border{Background=Edge,Height=1};
    static ControlTemplate? buttonTemplate;
    public static Button Btn(object text,Action handler,bool primary=false,bool quiet=false)
    {
        buttonTemplate??=(ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
          <Grid>
            <Border CornerRadius="7" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}"/>
            <Border x:Name="hover" CornerRadius="7" Background="#1C479989" Opacity="0"/>
            <ContentPresenter Margin="{TemplateBinding Padding}" VerticalAlignment="Center" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" RecognizesAccessKey="False"/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="hover" Property="Opacity" Value="1"/></Trigger>
            <Trigger Property="IsPressed" Value="True"><Setter TargetName="hover" Property="Background" Value="#42479989"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.52"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);
        var b=new Button{Content=text,Template=buttonTemplate,Background=primary?Solid:quiet?Brushes.Transparent:Soft,
            Foreground=primary?Brushes.White:Ink,Cursor=Cursors.Hand,Padding=new Thickness(13,8,13,8),FontSize=13,
            BorderThickness=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Center,MinHeight=32};
        b.Click+=(_,_)=>Try(handler);return b;
    }
    public static Button LinkButton(object text,Action action)
    {var b=Btn(text,action,false,true);b.Foreground=Teal;b.Padding=new(6,4,6,4);return b;}
    public static void Try(Action action){try{action();}catch(Exception ex){Warn(ex.Message);}}
    public static Action RunAsync(Func<Task> action)
    {
        bool active=false;
        return async ()=>{
            if(active)return;
            active=true;
            try{await action();}catch(Exception ex){Warn(ex.Message);}finally{active=false;}
        };
    }
    public static void Warn(string text)=>MessageBox.Show(text,"拾句",MessageBoxButton.OK,MessageBoxImage.Information);
    public static TextBox Entry(string text="",int height=36,bool multi=false)
    {
        var t=new TextBox{Text=text,Height=height,Padding=new Thickness(10,6,10,6),Foreground=Ink,Background=Soft,BorderBrush=Edge,
            SelectionBrush=Teal,CaretBrush=Teal,BorderThickness=new(1),TextWrapping=multi?TextWrapping.Wrap:TextWrapping.NoWrap,AcceptsReturn=multi,
            VerticalContentAlignment=multi?VerticalAlignment.Top:VerticalAlignment.Center,VerticalScrollBarVisibility=multi?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden};
        t.Resources.Add(typeof(Border),new Style(typeof(Border)){ Setters={new Setter(Border.CornerRadiusProperty,new CornerRadius(6))}});
        return t;
    }
    public static ComboBox Combo(IEnumerable<string> choices,string selected,bool edit=false)
    {
        var c=new ComboBox{ItemsSource=choices.ToArray(),IsEditable=edit,Padding=new(8,5,8,5),MinHeight=34,VerticalContentAlignment=VerticalAlignment.Center,Foreground=Brushes.Black};
        if(edit)c.Text=selected; else {c.SelectedItem=selected;if(c.SelectedIndex==-1)c.SelectedIndex=0;}
        return c;
    }
    public static CheckBox Check(string label,bool value)=>new(){Content=label,IsChecked=value,Foreground=Ink,VerticalContentAlignment=VerticalAlignment.Center,FontSize=13};
    public static StackPanel Field(string caption,UIElement item)=>Col(Txt(caption,13,Sub,true).M(0,12,0,5),item);
    public static string? Ask(string title,string initial,Window owner)
    {
        var w=new Window{Owner=owner,ResizeMode=ResizeMode.NoResize};
        Window(w,title,420,191); w.WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var val=Entry(initial);var ok=Btn("确定",()=>w.DialogResult=true,true);ok.IsDefault=true;
        var cancel=Btn("取消",w.Close);cancel.IsCancel=true;
        w.Content=Col(Txt(title,15,Ink,true),val.M(0,8,0,12),Row(cancel.M(0,0,8),ok)).M(20,15,20);
        w.Loaded+=(_,_)=>{val.Focus();val.SelectAll();};
        return w.ShowDialog()==true?val.Text.Trim():null;
    }
    public static void Open(string path)=>Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
}

internal sealed class ModelPicker
{
    public readonly ComboBox Models=Ui.Combo([],"");
    public readonly ComboBox Efforts=Ui.Combo([],"");
    readonly string service;
    public string Model=>(Models.SelectedItem as ModelInfo)?.Id??"";
    public string Effort=>Model==""?DesiredEffort:Efforts.SelectedItem as string??DesiredEffort;
    public string DesiredModel,DesiredEffort;
    public ModelPicker(string model,string effort,string service=Ai.Cli)
    {
        this.service=service;DesiredModel=model;DesiredEffort=effort;
        Models.DisplayMemberPath=nameof(ModelInfo.Caption);
        Models.SelectionChanged+=(_,_)=>SetEfforts();Refresh();
    }
    public void Refresh()
    {
        string model=Model!=""?Model:DesiredModel!=""?DesiredModel:Ai.Default(service);
        if(Efforts.SelectedItem is string chosen&&Model!="")DesiredEffort=chosen;
        var list=Ai.Models(service).ToList();
        if(model!=""&&list.Count==0)list.Add(new(model,[DesiredEffort]));
        if(list.Count==0&&service==Ai.Chat)list.Add(new("",["默认"],"授权后显示可用模型"));
        Models.IsEnabled=Efforts.IsEnabled=list.Any(x=>x.Id!="");
        Models.ItemsSource=list;
        Models.SelectedItem=list.FirstOrDefault(m=>m.Id==model)??list.FirstOrDefault(m=>m.Id==Ai.Default(service));
        Models.ToolTip=Model;
        SetEfforts();
    }
    void SetEfforts()
    {
        Models.ToolTip=Model;
        var items=(Models.SelectedItem as ModelInfo)?.Efforts??new[]{DesiredEffort};
        Efforts.ItemsSource=items;Efforts.SelectedItem=items.Contains(DesiredEffort)?DesiredEffort:items.Contains("low")?"low":items.FirstOrDefault();
    }
    public UIElement View()
    {
        var view=Ui.Pair(Ui.Field("整理模型",Models),Ui.Field("推理强度",Efforts.W(120)).M(12));
        if(service==Ai.Off)view.Visibility=Visibility.Collapsed;
        return view;
    }
}
