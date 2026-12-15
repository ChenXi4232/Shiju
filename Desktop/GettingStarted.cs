using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Shiju;

internal sealed partial class NotebookPage
{
    View Guide()=>Guide(0);

    View Guide(int firstStep)
    {
        const string first="平均分会把相反的变化藏起来。";
        const string second="先看每个人的变化。";
        const string thought="下次做实验时，把每个人的前后得分画在同一张图上。";
        const string context="训练前后平均分相同，但还没看过个人分数。有人进步、有人退步时，两者可能相互抵消。";

        string[] topics=["快速摘录","找回原文","整理背景","存储与同步"];
        var steps=new Button[topics.Length];
        var navigationBar=new Grid{ColumnSpacing=8};
        var content=new ContentView();
        var position=Text("",13,Faint);
        int selectedStep=-1;
        Button back=null!,next=null!;
        back=Act("上一步",()=>Choose(selectedStep-1));
        next=Act("下一步  →",()=>{
            if(selectedStep==topics.Length-1)Show(0);
            else Choose(selectedStep+1);
        },true);
        next.AutomationId="GuideNext";
        next.WidthRequest=112;
        for(int i=0;i<topics.Length;i++)
        {
            int index=i;
            var button=Act($"{i+1:00}    {topics[i]}",()=>Choose(index));
            button.AutomationId=$"GuideStep{i+1}";
            navigationBar.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Star});
            Grid.SetColumn(button,i);
            navigationBar.Children.Add(button);
            steps[i]=button;
        }

        // The toolbar and the global shortcut can both leave this page directly.
        // Persist the checkbox independently of the path used to exit the guide.
        var hide=Check(cfg.HideGuide);
        hide.AutomationId="GuideHide";
        const string optOut="启动时不再显示";
        SemanticProperties.SetDescription(hide,optOut);
        hide.CheckedChanged+=async(_,e)=>{
            if(e.Value==cfg.HideGuide)return;
            if(busy||savingResult){hide.IsChecked=cfg.HideGuide;return;}
            await Guard(()=>{
                bool prior=cfg.HideGuide;
                cfg.HideGuide=e.Value;
                try{cfg.Save();}
                catch{cfg.HideGuide=prior;hide.IsChecked=prior;throw;}
                return Task.CompletedTask;
            });
        };
        var caption=Text(optOut,14);
        var toggle=new TapGestureRecognizer();
        toggle.Tapped+=(_,_)=>hide.IsChecked=!hide.IsChecked;
        caption.GestureRecognizers.Add(toggle);

        var top=Split(Row(14,Text("欢迎使用拾句",24,Ink,true),position),
            SmallButton("返回资料库",()=>Show(0)),GridLength.Star,GridLength.Auto);
        var bottom=Split(Row(6,hide,caption,Text("可从「设置」重新打开新手指引",12,Faint)),
            Row(8,back,next),GridLength.Star,GridLength.Auto);
        var frame=new Grid{RowSpacing=17,Padding=new Thickness(28,22,28,18),MaximumWidthRequest=1024};
        AddRow(frame,top,GridLength.Auto);
        AddRow(frame,navigationBar,GridLength.Auto);
        AddRow(frame,content,GridLength.Star);
        AddRow(frame,Rule(),GridLength.Auto);
        AddRow(frame,bottom,GridLength.Auto);
        Choose(Math.Clamp(firstStep,0,topics.Length-1));
        return frame;

        void Choose(int step)
        {
            if(step==selectedStep||step<0||step>=topics.Length)return;
            selectedStep=step;
            position.Text=$"新手指引    {step+1} / {topics.Length}";
            for(int i=0;i<topics.Length;i++)
            {
                bool active=step==i;
                steps[i].BackgroundColor=active?Mint:Linen;
                steps[i].TextColor=active?Main:Faint;
                steps[i].FontAttributes=active?FontAttributes.Bold:FontAttributes.None;
            }
            back.IsVisible=step>0;
            next.Text=step==topics.Length-1?"开始使用":"下一步  →";
            content.Content=new ScrollView{Content=step switch{
                0=>CaptureStep(),1=>SourceStep(),2=>BackgroundStep(),_=>StorageStep()
            }};
        }

        static BoxView Rule()=>new(){HeightRequest=1,Color=Line};
        static View Detail(string title,string text)=>Column(5,Text(title,14,Ink,true),Text(text,14,Faint));
        static View Jump(string title,Action action)
        {
            var button=Act(title,action);
            button.HorizontalOptions=LayoutOptions.Start;
            return button;
        }
        static View PageBody(View explanation,View example)
        {
            var panel=Box(example,Linen,22);
            panel.VerticalOptions=LayoutOptions.Start;
            var page=Split(explanation,panel,new GridLength(46,GridUnitType.Star),new GridLength(54,GridUnitType.Star),34);
            page.Padding=new Thickness(2,18,6,22);
            return page;
        }
        static Border Quote(string sentence)
        {
            var box=Box(Text(sentence,18,Ink,true),Mint,15);
            box.StrokeThickness=0;
            return box;
        }

        View CaptureStep()
        {
            var keys=Row(7);
            foreach(string key in ShortcutLabel(cfg.Hotkey).Split('+'))
            {
                if(keys.Children.Count>0)keys.Children.Add(Text("+",15,Faint));
                keys.Children.Add(Box(Text(key.Trim(),15,Main,true),Linen,10));
            }
            var help=OperatingSystem.IsWindows()?
                "也可以先复制，再从系统托盘选择「从剪贴板摘录」。":
                "自动读取选区需要给菜单栏助手辅助功能权限。也可以先复制，再从菜单栏摘录。";
            var start=Column(15,Text("先留住那句话",24,Ink,true),
                Text("在 Codex、ChatGPT 或 Antigravity 中选中文字，按下全局快捷键。",15),keys,
                Text(shortcutActive?help:"快捷键尚未启用，可在「设置」中更换组合。"+help,13,shortcutActive?Faint:Gold),
                Detail("写下当时的想法",OperatingSystem.IsWindows()?
                    "核对来源、项目和保存位置，按 Ctrl + Enter 保存。想法和背景都可以稍后再补。":
                    "核对来源、项目和保存位置，点击「保存摘录」。想法和背景都可以稍后再补。"),
                Jump(HasDraft?"继续编辑草稿":"打开新摘录  →",()=>Show(1)));
            var demo=Column(13,Row(8,Icon("all",Main),Text("示例摘录   ·   实验笔记",13,Main,true)),
                Quote(second),Detail("我的想法",thought),Rule(),Detail("AI 整理的背景",context),
                Text("示例仅供预览，不会写入资料库。",12,Faint));
            return PageBody(start,demo);
        }

        View SourceStep()
        {
            var instructions=Column(15,Text("把原句放回对话里",23,Ink,true),
                Detail("本机或 SSH Codex","填入对话链接或会话 ID，勾选保存本轮问答。匹配原句后，同一轮的多条摘录共用完整提问和可见回复。"),
                Detail("ChatGPT 与 Antigravity","直接摘录，或选择「追加上下文」分次粘贴问答。ChatGPT 链接仅用于归组和返回聊天。"),
                Detail("Antigravity 本机问答","在直接摘录时点「匹配本机问答」，核对选中的提问和回复。没有日志时仍可直接保存。"),
                Detail("回看同轮摘录","在详情的「来源与上下文」里点「展开本轮问答」。绿色标记当前摘录，黄色标记同轮其他摘录。"));

            // Demonstration only. Switching the highlighted excerpt must never
            // select an actual library note or overwrite a capture draft.
            bool showFirst=false;
            var a=Text(first,15,Ink,true);
            var b=Text(second,15,Ink,true);
            var note=Text("",14,Ink);
            var count=Text("",13,Main,true);
            var swap=SmallButton("切换摘录",()=>{showFirst=!showFirst;Paint();},true);
            swap.AutomationId="GuideExample";
            void Paint()
            {
                Label active=showFirst?a:b,other=showFirst?b:a;
                active.BackgroundColor=Main;active.TextColor=OnMain;
                other.BackgroundColor=OtherHighlight;other.TextColor=Color.FromArgb("#30200A");
                count.Text=showFirst?"当前摘录  1 / 2":"当前摘录  2 / 2";
                note.Text=showFirst?"均值相同的两组数据，分布可能相差很大。":thought;
            }
            foreach(var line in new[]{a,b}){line.Padding=new Thickness(5,2);line.HorizontalOptions=LayoutOptions.Start;}
            Paint();
            var demo=Column(12,Row(8,Icon("all",Main),Text("本轮问答   ·   示例",13,Main,true)),
                Detail("用户","平均分没变，能说训练对每个人都没用吗？"),
                Column(6,Text("助手",14,Ink,true),a,b),Rule(),
                Split(count,swap,GridLength.Star,GridLength.Auto),Column(5,Text("我的想法",13,Faint),note));
            return PageBody(instructions,demo);
        }

        View BackgroundStep()
        {
            var instructions=Column(15,Text("想起这句话的由来",23,Ink,true),
                Detail("选择整理服务","在「设置」中登录 ChatGPT OAuth，或使用本机 Codex CLI。也可以关闭 AI，手动填写背景。"),
                Detail("先看材料，再决定是否生成","点击详情中的「预览新背景」，核对发送内容。可为这一次调整回溯轮数、提示词和是否参考个人想法。读取材料不调用模型。"),
                Detail("保留修改权","生成预览会使用模型额度。可以修改结果，再点「仅替换背景」。取消预览会保留原笔记。"),
                Jump("打开 AI 整理设置  →",()=>SelectSettingsSection(1)));
            var demo=Column(14,Row(8,Icon("pending",Main),Text("预览新背景   ·   示例",13,Main,true)),
                Quote(second),Detail("原背景","正在分析训练效果。"),Rule(),Detail("新背景",context),
                Text("仅替换背景会保留原句、我的想法、核心启发和标签。",13,Main));
            return PageBody(instructions,demo);
        }

        View StorageStep()
        {
            var instructions=Column(15,Text("确认摘录会存在哪里",23,Ink,true),
                Detail("连接远程 Codex","先在「存储与同步」添加能免交互登录的 SSH 别名和远程目录。摘录时选择「SSH Codex」，选中运行对话的服务器。"),
                Detail("集中整理已有笔记","指定资料库后，新摘录统一写到该库。旧笔记可通过「单向同步」或「迁移副本」复制过去。先预览差异，核对冲突后再确认。"),
                Detail("备份时带上共享问答","建议使用内置 ZIP 备份。手动复制时请带上隐藏的 .shiju 目录，否则按位置保存的摘录会缺少原文。"),
                Jump("打开存储与同步  →",()=>Show(2)));
            var demo=Column(14,Row(8,Icon("folder",Main),Text("新摘录的保存规则",13,Main,true)),
                Quote(cfg.Unified==null?"当前跟随对话来源":"当前已指定统一资料库"),
                Detail("默认跟随来源","ChatGPT、Antigravity 和本机 Codex 保存在本机。SSH Codex 保存在对应服务器。"),
                Rule(),Detail("指定资料库后","所有来源都存入指定库。对话仍从原来的位置读取。"),
                Text("切换上方正在浏览的资料库，不会改变保存规则。",13,Main));
            return PageBody(instructions,demo);
        }
    }
}
