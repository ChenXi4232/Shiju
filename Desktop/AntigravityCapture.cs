using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace Shiju;

internal sealed partial class NotebookPage
{
    readonly Entry agId=Input("Antigravity 对话 ID（UUID，可留空）");
    AntigravityMatch? agMatch;
    VerticalStackLayout agPanel=null!;
    Grid agSelection=null!,agLookup=null!;
    readonly Label agSummary=Text("",14,Main,true);
    Button agSearch=null!;

    View AntigravityControls()
    {
        agSearch=Run("匹配本机问答",FindAntigravity);
        agSearch.AutomationId="MatchAntigravity";
        agLookup=Split(agId,agSearch,GridLength.Star,GridLength.Auto);
        agSelection=Split(agSummary,SmallButton("取消匹配",()=>{agMatch=null;UpdateDestination();}),
            GridLength.Star,GridLength.Auto);
        agPanel=Column(6,Text("Antigravity 本机对话  ·  选填",13,Faint,true),agLookup,agSelection);
        void InvalidateMatch()
        {
            if(agMatch==null)return;
            agMatch=null;UpdateDestination();
            SetStatus("原句或对话 ID 已更改，已解除匹配。可重新匹配或直接保存。");
        }
        excerpt.TextChanged+=(_,_)=>InvalidateMatch();
        agId.TextChanged+=(_,_)=>InvalidateMatch();
        return agPanel;
    }
    void UpdateAntigravityControls()
    {
        agPanel.IsVisible=IsAgDraft;
        agSearch.IsVisible=style.SelectedIndex==0;
        agLookup.IsVisible=agMatch==null;
        agSelection.IsVisible=agMatch!=null;
        agSummary.Text=agMatch==null?"":"已匹配   ·   "+Note.Short(agMatch.Question,42);
    }
    void SelectAntigravity(AntigravityMatch match)
    {
        agId.Text=match.Conversation;
        agMatch=match;
        UpdateDestination();
        SetStatus("本轮问答已加入草稿。保存前可取消匹配。");
    }

    async Task FindAntigravity()
    {
        if(!IsAgDraft||style.SelectedIndex!=0)return;
        string quote=excerpt.Text?.Trim()??"";
        string id=AntigravityTranscript.ConversationId(agId.Text);
        string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if(!Path.IsPathFullyQualified(home))throw new IOException("无法定位本机用户目录，请手动追加上下文。");
        SetStatus("在本机 Antigravity 日志中匹配原句，不会调用模型…");
        var options=await Task.Run(()=>AntigravityTranscript.Find(Path.Combine(home,".gemini"),id,quote,stop.Token),stop.Token);
        if(stop.IsCancellationRequested)return;
        if(options.Count==0)
        {
            await DisplayAlertAsync("没有匹配的本机问答",
                "仅检查本机可读取的已完成问答。日志缺失、格式不同或句子不在近期记录时，可填写对话 ID 重试、直接保存或手动追加上下文。","知道了");
            SetStatus("未匹配到本机问答，草稿已保留。");
            return;
        }
        var chosen=await ReviewAntigravity(options);
        if(stop.IsCancellationRequested)return;
        if(chosen==null){SetStatus("已取消匹配，原草稿保持不变。");return;}
        if(!IsAgDraft||quote!=excerpt.Text?.Trim()||id!=AntigravityTranscript.ConversationId(agId.Text))
            throw new IOException("草稿已更改，请重新匹配。");
        SelectAntigravity(chosen);
    }

    async Task<AntigravityMatch?> ReviewAntigravity(IReadOnlyList<AntigravityMatch> hits)
    {
        var done=new TaskCompletionSource<AntigravityMatch?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sheet=new ContentPage{Title="核对本机问答",BackgroundColor=Paper};
        var page=new Grid{Padding=new Thickness(32,24),MaximumWidthRequest=900,RowSpacing=16,BackgroundColor=Paper};
        var selector=LabeledPicker("匹配的问答",hits.Select((h,i)=>
            $"{i+1} / {hits.Count}    {h.Time?.ToString("MM-dd HH:mm")??"时间未知"}    {Note.Short(h.Question,42)}    ·    第 {h.Occurrence+1} 处").ToArray());
        var view=new ContentView();
        var adopt=Act("采用本轮问答",()=>{
            if(selector.SelectedIndex>=0)done.TrySetResult(hits[selector.SelectedIndex]);
        },true);
        var cancel=Act("取消",()=>done.TrySetResult(null));
        adopt.AutomationId="UseAntigravityTurn";
        cancel.AutomationId="CancelAntigravityTurn";
        void DisplayMatch()
        {
            int index=selector.SelectedIndex;
            adopt.IsEnabled=index>=0;
            if(index<0)return;
            var hit=hits[index];
            var sample=new Note{Id="sample",Quote=hit.Reply.Substring(hit.Start,hit.Length),Context=hit.Reply,
                FullTurn=true,QuoteStart=hit.Start,QuoteLength=hit.Length,SourceKind="antigravity"};
            var body=Column(14,
                Text((hit.Surface=="antigravity"?"Antigravity":"Antigravity IDE")+"   ·   "+hit.Conversation,12,Faint),
                Box(Column(7,Text("提问",14,Main,true),ReadingText(hit.Question)),Linen,16),
                Text("回复  ·  绿色标出摘录位置",14,Main,true),
                TurnReply(hit.Reply,BuildTurnHighlights(hit.Reply,sample,[sample])));
            body.Padding=new Thickness(0,0,12,16);
            view.Content=new ScrollView{Content=body};
        }
        selector.SelectedIndexChanged+=(_,_)=>DisplayMatch();
        AddRow(page,Column(5,Text("核对本机问答",24,Ink,true),
            Text("请确认原句所在的提问和回复。若找到多处匹配，可在下方切换。",13,Faint)),GridLength.Auto);
        AddRow(page,selector,GridLength.Auto);
        AddRow(page,view,GridLength.Star);
        AddRow(page,new BoxView{HeightRequest=1,Color=Line},GridLength.Auto);
        AddRow(page,Split(Text("采用后先加入草稿。保存时写入资料库，启用 AI 整理后会发送允许的内容。",13,Faint),
            Row(8,cancel,adopt),GridLength.Star,GridLength.Auto),GridLength.Auto);
        DisplayMatch();
        sheet.Content=page;
        sheet.Disappearing+=(_,_)=>done.TrySetResult(null);
        using var quit=stop.Token.Register(()=>done.TrySetResult(null));
        await Navigation.PushModalAsync(sheet,false);
        try{return await done.Task;}
        finally
        {
            if(!stop.IsCancellationRequested&&Navigation.ModalStack.LastOrDefault()==sheet)
                await Navigation.PopModalAsync(false);
        }
    }
}
