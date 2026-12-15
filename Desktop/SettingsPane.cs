using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Path=System.IO.Path;

namespace Shiju;

internal sealed partial class NotebookPage
{
    int settingsSection;

    // Keep the four editors alive for the lifetime of this settings visit.
    // Moving between sections must not rebuild the pickers or discard a draft.
    sealed class SettingsLayout : Grid
    {
        public Action<int> Open {get;set;}=null!;
    }

    void SelectSettingsSection(int section)
    {
        settingsSection=section;
        if(surface.Content is SettingsLayout pane)pane.Open(section);
        else Show(3);
    }

    View PreferencesPane()
    {
        if(surface.Content is SettingsLayout active){active.Open(settingsSection);return active;}
        var pane=new SettingsLayout();
        pane.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(216)});
        pane.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1)});
        pane.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Star});
        var side=new Grid{BackgroundColor=Side,Padding=new Thickness(16,24,16,16)};
        var divider=new BoxView{Color=Line};
        var content=new Grid{BackgroundColor=Paper};
        pane.Children.Add(side);
        pane.Children.Add(divider);Grid.SetColumn(divider,1);
        pane.Children.Add(content);Grid.SetColumn(content,2);

        var label=Text("设置",23,Ink,true);
        label.Margin=new Thickness(10,0,0,20);
        AddRow(side,label,GridLength.Auto);
        var menu=Column(5);
        AddRow(side,new ScrollView{Content=menu},GridLength.Star);
        var help=new BrowserRow(Row(11,SettingIcon(4,Main),Text("新手指引",14,Main)),
            "新手指引",()=>Show(4),new Thickness(12,11));
        AddRow(side,Column(8,SettingRule(),help.Frame),GridLength.Auto);

        string[] names=["通用","AI 整理","背景与上下文","关于拾句"];
        Func<View>[] builders=[GeneralSettings,ServicePane,ContextSettings,AboutSettings];
        var pages=new View?[names.Length];
        var items=new List<(BrowserRow Row,Label Name,Microsoft.Maui.Controls.Shapes.Path Icon)>();
        for(int i=0;i<names.Length;i++)
        {
            int section=i;
            var icon=SettingIcon(i,Faint);
            var name=Text(names[i],14,Ink);
            var item=new BrowserRow(Row(11,icon,name),names[i],()=>SelectSettingsSection(section),new Thickness(12,12));
            items.Add((item,name,icon));
            menu.Children.Add(item.Frame);
        }
        pane.Open=index=>{
            if(pages[index]==null)
            {
                var page=builders[index]();
                pages[index]=page;
                content.Children.Add(page);
            }
            for(int i=0;i<items.Count;i++)
            {
                bool selected=i==index;
                if(pages[i] is {} page)page.IsVisible=selected;
                var item=items[i];
                item.Row.Select(selected);
                item.Name.TextColor=selected?Main:Ink;
                item.Name.FontAttributes=selected?FontAttributes.Bold:FontAttributes.None;
                item.Icon.Stroke=new SolidColorBrush(selected?Main:Faint);
            }
        };
        pane.Open(settingsSection);
        return pane;
    }

    static Microsoft.Maui.Controls.Shapes.Path SettingIcon(int section,Color color)
    {
        var path=section switch{
            0=>"M1,4 H4 M8,4 H15 M1,12 H8 M12,12 H15 M6,2 A2,2 0 1 1 5.99,2 M10,10 A2,2 0 1 1 9.99,10",
            1=>"M6.5,1 L8.1,5.9 13,7.5 8.1,9.1 6.5,14 4.9,9.1 0,7.5 4.9,5.9 Z M13,0 V4 M11,2 H15 M13,11 V15 M11,13 H15",
            2=>"M1,1 H15 V11 H7 L3,15 V11 H1 Z M4,4.5 H12 M4,7.5 H10",
            3=>"M8,1 A7,7 0 1 1 7.99,1 M8,7 V11 M8,4 V5",
            _=>"M8,3 C6,1 3,1 1,1 V13 Q5,13 8,15 Q11,13 15,13 V1 Q11,1 8,3 V15"
        };
        return new Microsoft.Maui.Controls.Shapes.Path{
            Data=(Geometry)new PathGeometryConverter().ConvertFromInvariantString(path)!,
            Stroke=new SolidColorBrush(color),StrokeThickness=1.2,StrokeLineJoin=PenLineJoin.Round,
            WidthRequest=18,HeightRequest=18,VerticalOptions=LayoutOptions.Center};
    }

    static BoxView SettingRule()=>new(){HeightRequest=1,Color=Line};

    static Grid SettingRow(string name,string caption,View control)
    {
        var labels=Column(4,Text(name,14,Ink,true));
        if(caption!="")labels.Children.Add(Text(caption,13,Faint));
        labels.VerticalOptions=control.VerticalOptions=LayoutOptions.Center;
        if(control is CheckBox or Picker)SemanticProperties.SetDescription(control,name);
        return Split(labels,control,GridLength.Star,GridLength.Auto,20);
    }

    static Grid SettingsPage(string title,string caption,View body,Button? save=null,string hint="")
    {
        var page=new Grid{Padding=new Thickness(34,24,34,20),MaximumWidthRequest=878};
        AddRow(page,Column(6,Text(title,23,Ink,true),Text(caption,13,Faint)),GridLength.Auto);
        var scroll=new ScrollView{Content=body,Margin=new Thickness(0,20,0,0)};
        body.Margin=new Thickness(0,0,8,14);
        AddRow(page,scroll,GridLength.Star);
        if(save!=null)
            AddRow(page,Column(12,SettingRule(),Split(Text(hint,12,Faint),save,GridLength.Star,GridLength.Auto)),GridLength.Auto);
        return page;
    }

    View ContextSettings()
    {
        var choices=Enumerable.Range(0,BackgroundPolicy.MaxRounds+1)
            .Select(i=>i==0?"仅所在轮":$"向前 {i} 轮").ToArray();
        var rounds=LabeledPicker("回溯",choices);
        rounds.SelectedIndex=Math.Clamp(cfg.HistoryRounds,0,BackgroundPolicy.MaxRounds);
        var limit=LabeledPicker("上下文长度","1500","3000","6000","12000");
        limit.SelectedIndex=Math.Max(0,Array.IndexOf(new[]{1500,3000,6000,12000},cfg.Limit));
        var thought=Check(cfg.UseThought);
        var compact=Check(cfg.Compact);
        var keepDefault=Check(cfg.Keep);
        var prompt=Area("背景整理提示词",165,cfg.BackgroundPrompt);
        SemanticProperties.SetDescription(prompt,"背景提示词");
        async Task ReplacePrompt(string value)
        {
            if(prompt.Text==value)return;
            if(!string.IsNullOrWhiteSpace(prompt.Text)&&prompt.Text!=cfg.BackgroundPrompt&&
                prompt.Text!=BackgroundPolicy.DefaultPrompt&&prompt.Text!=BackgroundPolicy.ContextPrompt&&
                !await DisplayAlertAsync("替换未保存的提示词？","当前输入的内容将被替换。已保存的偏好不会改变。","替换","取消"))return;
            prompt.Text=value;
            SetStatus("提示词已填入，点击「保存整理偏好」后生效。");
        }
        var promptActions=Row(2,
            SmallRun("试用推荐词",()=>ReplacePrompt(BackgroundPolicy.ContextPrompt),true),
            SmallRun("恢复默认",()=>ReplacePrompt(BackgroundPolicy.DefaultPrompt)),
            SmallRun("还原已保存",()=>ReplacePrompt(cfg.BackgroundPrompt)));
        var promptTitle=Split(Text("背景提示词",15,Ink,true),promptActions,GridLength.Star,GridLength.Auto);
        var limits=Split(Field("Codex 问答范围",rounds),Field("上下文字符上限",limit),GridLength.Star,GridLength.Star,16);
        var material=Box(Column(12,limits,
            Text("回溯轮数仅用于 Codex。ChatGPT 可手动追加上下文，Antigravity 也可选用已匹配的本轮问答。",12,Faint),
            SettingRule(),SettingRow("参考我的想法","允许发送个人想法，帮助选择背景重点。",thought),
            SettingRule(),SettingRow("精简长问答","整理前省略表格和多余空白。",compact)),Paper,20);
        var writing=Column(8,promptTitle,prompt);
        var original=Box(SettingRow("新摘录默认保存本轮问答",
            "将匹配到的 Codex 提问和可见回复保存到资料库。同轮摘录共享原文，与 AI 字符上限无关。",keepDefault),Paper,20);
        var save=Run("保存整理偏好",()=>{
            var previous=(cfg.Limit,cfg.Keep,cfg.HistoryRounds,cfg.BackgroundPrompt,cfg.UseThought,cfg.Compact);
            cfg.Limit=int.Parse((string)limit.SelectedItem!);
            cfg.Keep=keepDefault.IsChecked;
            cfg.HistoryRounds=Math.Max(0,rounds.SelectedIndex);
            cfg.BackgroundPrompt=string.IsNullOrWhiteSpace(prompt.Text)?BackgroundPolicy.DefaultPrompt:prompt.Text;
            cfg.UseThought=thought.IsChecked;cfg.Compact=compact.IsChecked;
            try{cfg.Save();}
            catch
            {
                (cfg.Limit,cfg.Keep,cfg.HistoryRounds,cfg.BackgroundPrompt,cfg.UseThought,cfg.Compact)=previous;
                throw;
            }
            if(!HasDraft)keep.IsChecked=cfg.Keep;
            prompt.Text=cfg.BackgroundPrompt;
            ExplainService();
            SetStatus("已保存整理偏好。");
            return Task.CompletedTask;
        },true);
        return SettingsPage("背景与上下文","设置 AI 可以参考的材料，以及背景的写法。",
            Column(16,material,writing,original),save,"保存后用于新摘录和手动整理，已有背景保持不变。");
    }

    View AboutSettings()
    {
        var version=typeof(NotebookPage).Assembly.GetName().Version?.ToString(3);
        var about=Box(Column(9,Text("拾句   "+version,21,Main,true),
            Text("从 Codex、ChatGPT 和 Antigravity 里摘下值得重读的话。",14,Ink),
            Text("MIT License   ·   "+(OperatingSystem.IsWindows()?"Windows":"macOS"),12,Faint)),Mint,20);
        var actions=Column(12,SettingRow("新手指引","了解摘录、问答高亮与背景预览。",Act("打开指引",()=>Show(4))));
#if WINDOWS
        var appDir=new DirectoryInfo(AppContext.BaseDirectory);
        if(appDir.Name.Equals("app",StringComparison.OrdinalIgnoreCase)&&appDir.Parent is DirectoryInfo folder)
        {
            bool installed=File.Exists(Path.Combine(folder.FullName,".shiju-install.json"));
            string tool=installed?Path.Combine(folder.FullName,"Uninstall.exe"):Path.Combine(appDir.FullName,"移除便携版.exe");
            if(File.Exists(tool))
            {
                var locate=Run(installed?"定位卸载程序":"定位便携版移除工具",()=>{
                    var explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
                    using var window=Process.Start(new ProcessStartInfo(explorer,"/select,\""+tool+"\""){UseShellExecute=true});
                    return Task.CompletedTask;
                });
                actions.Children.Add(SettingRule());
                actions.Children.Add(SettingRow(installed?"卸载拾句":"移除便携版",
                    "打开所在文件夹后，先从托盘退出拾句，再双击选中的程序。资料库、登录信息和设置会保留。",locate));
            }
        }
#endif
        var quit=Act("退出拾句",()=>Dispatch(DesktopCommand.Quit));
        quit.TextColor=Rust;
        actions.Children.Add(SettingRule());
        actions.Children.Add(SettingRow("退出应用","退出后，全局摘录快捷键会暂时停用。",quit));
        return SettingsPage("关于拾句","查看应用信息与管理工具。",Column(18,about,Box(actions,Paper,20)));
    }
}
