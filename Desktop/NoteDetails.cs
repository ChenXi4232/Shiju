using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using TextEditor=Microsoft.Maui.Controls.Editor;

namespace Shiju;

internal sealed partial class NotebookPage
{
    string detailEditing="";

    View Details(Note n)
    {
        var book=current!;
        bool damaged=n.ContextUnavailable;
        bool edit=detailEditing==n.Id&&!damaged&&!n.Deleted;
        var body=Column(12);
        body.Padding=new Thickness(30,23,30,35);

        string source=n.IsAntigravity?"Antigravity":n.SourceKind=="chatgpt"?"ChatGPT":n.Origin!=""?"Codex · SSH  "+n.Origin:"本机 Codex";
        int sameTurnCount=book.Notes.Count(x=>!x.Deleted&&TurnContexts.SameTurn(n,x));
        if(sameTurnCount>1)source+="  ·  同轮 "+sameTurnCount+" 条摘录";
        var project=SmallButton(Note.Short(book.ProjectName(n.ProjectId),20),()=>Filter("p:"+n.ProjectId));
        project.HorizontalOptions=LayoutOptions.Start;
        var star=SmallRun(n.Starred?"★":"☆",async()=>{
            EnsureEditable(n);
            var copy=n.Copy();copy.Starred=!copy.Starred;
            await book.Write(v=>v.Save(copy));
            Adopt(book,viewing!);
        });
        star.WidthRequest=36;star.FontSize=18;star.TextColor=n.Starred?Gold:Faint;
        SemanticProperties.SetDescription(star,n.Starred?"取消收藏":"星标收藏");
        star.IsEnabled=!damaged&&!edit&&n.State!="整理中";
        var tools=Row(4);
        if(!n.Deleted)
        {
            var change=SmallButton(edit?"取消":"编辑",()=>{detailEditing=edit?"":n.Id;RefreshCards();},true);
            change.IsEnabled=!damaged&&n.State!="整理中";
            var remove=SmallRun("移入回收站",()=>DetailTrash(n));
            remove.TextColor=Ink;remove.IsEnabled=!damaged&&!edit&&n.State!="整理中";
            tools.Children.Add(star);tools.Children.Add(change);tools.Children.Add(remove);
        }
        project.Padding=0;project.FontAttributes=FontAttributes.Bold;project.IsEnabled=!edit;
        body.Children.Add(Split(project,tools,GridLength.Star,GridLength.Auto,6));
        var created=ReadingText(n.Created.ToString("yyyy 年 M 月 d 日  HH:mm")+"   ·   "+n.State,12,false,Faint);
        if(damaged)body.Children.Add(Text(n.FullTurn&&n.Quote==""
            ?"共享问答缺失或损坏，无法还原原句。请恢复 .shiju 后重新打开。"
            :"共享上下文缺失或损坏。请恢复资料库的 .shiju 文件夹，再重新打开。原句仍可复制。",13,Rust,true));

        Entry? title=null,tags=null,projectName=null;
        TextEditor? thought=null,context=null,background=null,insight=null;
        Entry? chatLink=null,bind=null;
        if(edit)
        {
            title=Input("摘录标题",n.Title);
            projectName=Input("项目文件夹",book.ProjectName(n.ProjectId));
            tags=Input("用逗号分隔标签",string.Join("，",n.Tags));
            body.Children.Add(created);
            body.Children.Add(Field("标题",title));
            var names=book.Projects.Select(p=>p.Name).ToArray();
            var choose=SmallRun("选择已有项目",async()=>{
                var name=await DisplayActionSheetAsync("项目文件夹","取消",null,names);
                if(Array.IndexOf(names,name)>=0)projectName.Text=name;
            },true);
            body.Children.Add(Field("项目文件夹  ·  也可输入新名称",Split(projectName,choose,GridLength.Star,GridLength.Auto)));
            body.Children.Add(Field("标签",tags));
        }
        else
        {
            body.Children.Add(Column(4,ReadingText(n.Title,24,true),created));
            if(n.Tags.Count>0)
            {
                var chips=new FlexLayout{Wrap=FlexWrap.Wrap,Direction=FlexDirection.Row,AlignItems=FlexAlignItems.Start};
                foreach(var tag in n.Tags)
                {
                    var chip=SmallButton("# "+tag,()=>Filter("t:"+tag));
                    chip.BackgroundColor=Linen;chip.Padding=new Thickness(6,3);chip.Margin=new Thickness(0,0,6,3);chips.Children.Add(chip);
                }
                body.Children.Add(chips);
            }
        }

        if(n.Quote!="")
        {
            var quote=Box(Column(8,ReadingText(n.Quote,17,true),
                Split(Text("摘录原文",12,Faint),SmallRun("复制",()=>Clipboard.Default.SetTextAsync(n.Quote)),GridLength.Star,GridLength.Auto)),Mint,17);
            quote.StrokeThickness=0;body.Children.Add(quote);
        }

        void DetailSection(string label,string text)
        {
            if(string.IsNullOrWhiteSpace(text))return;
            var section=Column(6,Text(label,13,Main,true),ReadingText(text));
            section.Margin=new Thickness(0,5,0,0);body.Children.Add(section);
        }

        if(edit)
        {
            thought=Area("补充自己的想法",92,n.Thought);
            background=Area("整理背景",115,n.Background);insight=Area("核心启发",86,n.Insight);
            body.Children.Add(Field("我的想法",thought));
            body.Children.Add(Field("整理背景",background));body.Children.Add(Field("核心启发",insight));
        }
        else
        {
            DetailSection("我的想法",n.Thought);
            DetailSection("AI 整理的背景",n.Background);
            DetailSection("核心启发",n.Insight);
        }
        if(n.LastService!=""&&cfg.ShowTokens)
            body.Children.Add(Text("最近整理  ·  "+Ai.Name(n.LastService)+(n.Model!=""?" · "+n.Model:"")+
                (n.LastTokens is long tokens?"  ·  "+Ai.Usage(tokens):""),12,Faint));
        if(n.BackgroundHistoryCount is int rounds)
            body.Children.Add(Text(n.ManualContext?(n.KeepContext?"整理依据 · 摘录与手动追加的上下文":"整理依据 · 仅摘录"):
                n.IsAntigravity?"整理依据 · 已保存的本轮问答":
                !n.KeepContext?"整理依据 · 未使用对话背景":n.BackgroundFromSnapshot?"整理依据 · 使用已保存片段":$"整理依据 · 摘录所在轮及前 {rounds} 轮",12,Faint));

        if(edit)
        {
            if(n.ManualContext)
            {
                context=Area("可粘贴相关对话内容",108,n.Context);
                chatLink=n.IsAntigravity?Input("Antigravity 对话 ID（UUID，选填）",n.ThreadId):
                    Input("ChatGPT 对话链接（选填，用于归组）",n.ChatUri);
                body.Children.Add(Field("补充对话上下文",context));
                body.Children.Add(Field(n.IsAntigravity?"Antigravity 对话 ID":"ChatGPT 对话链接",chatLink));
            }
            else if(MissingSource(n))
            {
                bind=Input("粘贴 Codex 对话链接或 ID，留空不修改");
                body.Children.Add(Field("补充来源  ·  保存时在"+source+"中定位原句",bind));
            }
            body.Children.Add(Row(7,
                Run("保存修改",DetailSave,true),
                SmallButton("取消编辑",()=>{detailEditing="";RefreshCards();},true)));

            async Task DetailSave()
            {
                EnsureEditable(n);
                var changed=n.Copy();
                changed.Title=string.IsNullOrWhiteSpace(title!.Text)?Note.Short(n.Quote):title.Text.Trim();
                changed.Tags=(tags!.Text??"").Split([',','，','、',';','；'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Distinct().ToList();
                changed.Thought=thought!.Text??"";
                changed.Background=background!.Text??"";changed.Insight=insight!.Text??"";
                var supplied=bind?.Text?.Trim();
                if(!string.IsNullOrEmpty(supplied))
                {
                    changed.ChatUri="";
                    if(!(await LocateSource(changed,supplied,true)).Continue)return;
                }
                if(n.ManualContext)
                {
                    var uri=(chatLink!.Text??"").Trim();
                    if(n.IsAntigravity)changed.ThreadId=AntigravityTranscript.ConversationId(uri);
                    else
                    {
                        if(uri!=""&&!ChatLinks.Web(uri))throw new IOException("请使用 ChatGPT 私人对话链接，或留空。");
                        changed.ChatUri=ChatLinks.CleanWeb(uri);
                    }
                    changed.Context=context!.Text??"";
                    changed.KeepContext=changed.Context.Trim().Length>0;
                }
                await book.Write(v=>{changed.ProjectId=v.GetOrCreate(projectName!.Text??"").Id;v.Save(changed);});
                detailEditing="";Adopt(book,viewing!);SetStatus("更改已保存到 "+viewing!.Label);
            }
        }
        else if(!n.Deleted&&n.State!="整理中")
        {
            if(n.Error!="")body.Children.Add(Text(n.Error,13,Rust));
            body.Children.Add(Row(7,
                DetailAiButton("预览新背景",()=>DetailSummarize(n,true),damaged),
                DetailAiButton(n.State=="已整理"?"重新整理":"AI 整理",()=>DetailSummarize(n),damaged)));
        }

        body.Children.Add(new BoxView{Color=Line,HeightRequest=1,Margin=new Thickness(0,5)});
        var originText=One(source,12,Main);originText.HorizontalTextAlignment=TextAlignment.End;
        body.Children.Add(Split(Text("来源与上下文",15,Ink,true),originText,GridLength.Auto,GridLength.Star));
        var sourceTitle=Text(n.ChatTitle==""?"来源待补充":n.ChatTitle,14,Ink,true);
        var replyTime=Text(n.ReplyTime is DateTimeOffset timestamp?"原始回复  "+timestamp.ToString("yyyy-MM-dd HH:mm"):"原始回复时间未知",12,Faint);
        var sourceActions=Row(4);
        if(n.Link!="")
        {
            sourceActions.Children.Add(SmallRun("打开对话",async()=>{
                if(!await Launcher.Default.TryOpenAsync(new Uri(n.Link)))throw new IOException("无法打开对话链接。");
            }));
            sourceActions.Children.Add(SmallRun("复制链接",()=>Clipboard.Default.SetTextAsync(n.Link)));
        }
        if(n.IsAntigravity&&n.ThreadId!="")
            sourceActions.Children.Add(SmallRun("复制对话 ID",()=>Clipboard.Default.SetTextAsync(n.ThreadId)));
        if(!edit&&!damaged&&!n.Deleted&&(MissingSource(n)||n.ManualContext&&n.Link==""))
            sourceActions.Children.Add(SmallButton(n.ManualContext?"追加上下文":"补充来源",()=>{detailEditing=n.Id;RefreshCards();}));
        var sourceBox=Box(Split(Column(3,sourceTitle,replyTime),sourceActions,GridLength.Star,GridLength.Auto),Linen,12);
        sourceBox.StrokeThickness=0;body.Children.Add(sourceBox);
        if(n.ManualContext&&edit)
        {
            // The editable context is shown above. Keep its read-only representation
            // folded below for a quick check of the saved version while editing.
            var savedContext=ReadOnly(n.Context,14);savedContext.Margin=new Thickness(4,8);
            body.Children.Add(DetailFold("查看已保存的补充上下文",savedContext));
        }
        else if(n.KeepContext&&n.FullTurn)
        {
            if(!n.ContextUnavailable&&n.Context!="")body.Children.Add(TurnReader(n));
            else if(!n.ContextUnavailable)body.Children.Add(Text("本轮问答为空，请重新补全本轮问答。",13,Rust));
            else if(n.Quote!="")body.Children.Add(Text("共享问答缺失或损坏，无法显示完整上下文。请恢复 .shiju 后重新打开。",13,Rust));
        }
        else if(n.KeepContext&&(n.Question!=""||n.Context!=""))
        {
            View original=n.ManualContext?ReadOnly(n.Context,14):Column(8,
                Text("原问题",12,Faint,true),ReadOnly(ConversationText.Question(n.Question),14),
                Text("附近回复",12,Faint,true),ReadOnly(ConversationText.Answer(n.Context),14));
            original.Margin=new Thickness(4,8);
            body.Children.Add(DetailFold(n.ManualContext?"查看手动追加的上下文":"查看原始问答片段",original));
        }
        if(!edit&&!damaged&&!n.Deleted&&n.State!="整理中"&&n.KeepContext&&n.SourceKind=="codex"&&
            !n.FullTurn&&n.ThreadId!=""&&n.TurnId!=""&&n.ItemId!="")
            body.Children.Add(SmallRun("补全本轮问答",()=>UpgradeTurn(n),true));

        if(!edit)DeferredRelated(n,body);
        return body;
    }

    Button DetailAiButton(string text,Func<Task> action,bool disabled)
    {
        var button=SmallRun(text,action,text=="预览新背景");button.IsEnabled=!disabled;return button;
    }

    View DetailFold(string title,View content)
    {
        content.Margin=new Thickness(4,5,4,8);
        content.IsVisible=false;
        Button? button=null;
        button=SmallButton("⌄  "+title,()=>{
            content.IsVisible=!content.IsVisible;
            button!.Text=(content.IsVisible?"⌃  ":"⌄  ")+title;
        });
        button.HorizontalOptions=LayoutOptions.Start;
        return Column(2,button,content);
    }

    async Task DetailSummarize(Note n,bool onlyBackground=false)
    {
        EnsureEditable(n);
        var changed=n.Copy();
        if(!await Summarize(changed,onlyBackground))return;
        await current!.Write(v=>v.Save(changed));
        Adopt(current,viewing!);SetStatus("整理已保存。");
    }

    async Task DetailTrash(Note n)
    {
        EnsureEditable(n);
        if(!await DisplayAlertAsync("移入回收站？",n.Title+"\n可在回收站中恢复。","移入回收站","取消"))return;
        var changed=n.Copy();changed.Deleted=true;
        await current!.Write(v=>v.Save(changed));detailEditing="";
        RefreshCards();SetStatus("已移入回收站。");
    }

}
