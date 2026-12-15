using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Shiju;

internal sealed partial class NotebookPage
{
    // The main page's Guard already owns this operation. The modal has its
    // own controls and cancellation, independent of the disabled library.
#if SHIJU_DESKTOP_CHECK
    Task<bool> CheckBackgroundPreview(Note edit,Func<ContentPage,Task> inspect)=>PreviewBackground(edit,inspect);
    async Task<bool> PreviewBackground(Note edit,Func<ContentPage,Task>? inspect=null)
#else
    async Task<bool> PreviewBackground(Note edit)
#endif
    {
        var book=current??throw new IOException("请先打开资料库。");
        var expected=book.VersionOf(edit);
        var prefs=BackgroundPolicy.From(cfg);
        var account=PlanLogin.ActiveKey;
        var settings=Settings.Parse(JsonSerializer.Serialize(cfg));
        var input=edit.Copy();
        input.Limit=settings.Limit;
        input.Model=settings.ActiveModel;
        input.Effort=settings.ActiveEffort;
        bool direct=input.ManualContext;
        bool history=input.SourceKind=="codex"&&input.KeepContext;
        bool hasThought=!string.IsNullOrWhiteSpace(input.Thought);
        string service=Ai.Name(settings.Service);
        string unavailable=settings.Service==Ai.Off?"AI 整理已关闭。请在设置中选择整理服务。":
            settings.Service==Ai.Chat&&account==""?"请先在设置中登录 ChatGPT，或选择 Codex CLI。":"";

        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        var ct=lifetime.Token;
        var done=new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sheet=new ContentPage{Title="预览新背景",BackgroundColor=Paper};
        Evidence? material=null,usedMaterial=null;
        BackgroundPolicy? usedPolicy=null;
#if !SHIJU_DESKTOP_CHECK
        SourceHit? cached=null;
#endif
        Note? result=null;
        bool working=false;
        int loadedRounds=-1;

        var rounds=LabeledPicker("问答范围",Enumerable.Range(0,BackgroundPolicy.MaxRounds+1)
            .Select(i=>i==0?"仅所在轮":$"向前 {i} 轮").ToArray());
        rounds.SelectedIndex=prefs.Rounds;
        rounds.AutomationId="PreviewRounds";
        var thought=Check(hasThought&&prefs.UseThought);
        thought.IsEnabled=hasThought;thought.AutomationId="PreviewThought";
        SemanticProperties.SetDescription(thought,"参考我的想法");
        var prompt=Area("留空时使用内置提示词",168,prefs.Instruction);
        prompt.AutomationId="PreviewPrompt";
        prompt.FontSize=14;
        var payload=Area("",-1);
        payload.IsReadOnly=true;payload.FontSize=13;payload.IsVisible=false;
        payload.AutomationId="PreviewPayload";
        var output=Area("生成后可在这里修改，满意再替换原背景。",156);
        output.IsReadOnly=true;output.AutomationId="PreviewResult";
        var feedback=Text("",13,Main);
        var context=Text("",13,Faint);
        var resultHint=Text("尚未生成",12,Faint);
        var reader=Act("读取材料",()=>{});
        var generate=Act("生成预览",()=>{},true);
        var cancel=Act("取消",()=>done.TrySetResult(null));
        var apply=Act("仅替换背景",()=>{if(CanApply())done.TrySetResult(output.Text?.Trim());},true);
        reader.AutomationId="PreviewRead";generate.AutomationId="PreviewGenerate";
        cancel.AutomationId="PreviewCancel";apply.AutomationId="PreviewApply";
        async Task SetInstruction(bool restore)
        {
            string next=restore?prefs.Instruction:BackgroundPolicy.ContextPrompt;
            string value=(prompt.Text??"").ReplaceLineEndings();
            if(value!=prefs.Instruction.ReplaceLineEndings()&&value!=BackgroundPolicy.ContextPrompt.ReplaceLineEndings()&&
                !await sheet.DisplayAlertAsync("替换本次提示词？","手动修改的提示词将被替换，设置中的偏好保持不变。","替换","取消"))return;
            if(done.Task.IsCompleted)return;
            if(restore)
            {
                rounds.SelectedIndex=prefs.Rounds;
                thought.IsChecked=hasThought&&prefs.UseThought;
            }
            prompt.Text=next;
            prompt.CursorPosition=0;
        }
        var reset=SmallButton("还原我的偏好",async()=>await SetInstruction(true));
        var recommend=SmallButton("试用推荐词",async()=>await SetInstruction(false),true);
        reset.AutomationId="PreviewRestore";recommend.AutomationId="PreviewRecommend";
        var heading=Split(Text("本次整理",18,Ink,true),reset,GridLength.Star,GridLength.Auto);
        View scope=history?
            Split(Text("从摘录所在轮向前回溯",14,Ink,true),rounds,GridLength.Star,new GridLength(142)):
            Text(direct?"直接摘录仅使用原句和手动追加的上下文。":input.IsAntigravity&&input.KeepContext?
                "仅使用已保存的 Antigravity 本轮问答，不会回读本机日志。":"这条摘录未保留上下文，将只使用原句和允许的个人想法。",13,Faint);
        var promptHeader=Split(Text("背景整理提示词",14,Ink,true),recommend,GridLength.Star,GridLength.Auto);
        var options=Column(10,heading,scope,
            Row(4,thought,Text(hasThought?"参考我的想法，帮助选择重点":"这条摘录没有个人想法",13,hasThought?Ink:Faint)),
            new BoxView{HeightRequest=1,Color=Line},
            Column(6,promptHeader,prompt,Text("仅用于本次预览，不会更改设置中的默认值。",12,Faint)));
        var optionsBox=Box(options,Paper,18);
        optionsBox.VerticalOptions=LayoutOptions.Start;
        var adjust=new ScrollView{Content=optionsBox};
        var toggle=SmallButton("查看发送内容",()=>{},true);
        toggle.AutomationId="PreviewInspect";
        var requestTitle=Text("整理材料",15,Main,true);
        void ShowMaterial(bool visible)
        {
            adjust.IsVisible=!visible;
            payload.IsVisible=visible;
            toggle.Text=visible?"返回调整":"查看发送内容";
            requestTitle.Text=visible?"实际发送的提示词和摘录资料":"整理材料";
            if(visible)payload.CursorPosition=0;
        }
        toggle.Clicked+=(_,_)=>ShowMaterial(!payload.IsVisible);
        var request=Split(Column(4,requestTitle,context),toggle,GridLength.Star,GridLength.Auto);
        var left=new Grid{Padding=new Thickness(4,3,8,15),RowSpacing=14};
        AddRow(left,adjust,GridLength.Star);
        left.Children.Add(payload);
        AddRow(left,request,GridLength.Auto);

        View Excerpt(string value,bool quote)
        {
            if(value.Length<170&&value.Count(ch=>ch=='\n')<5)return ReadingText(value,quote?16:15,quote);
            var field=ReadOnly(value);
            field.MaximumHeightRequest=134;
            return field;
        }
        var quoteBox=Box(Column(7,Text("摘录原句",13,Main,true),Excerpt(input.Quote,true)),Mint,16);
        quoteBox.StrokeThickness=0;
        var previous=Column(8,Text("原背景",15,Main,true),
            string.IsNullOrWhiteSpace(input.Background)?Text("暂时没有背景",14,Faint):Excerpt(input.Background,false));
        var comparison=Column(18,quoteBox,previous,
            new BoxView{HeightRequest=1,Color=Line},
            Column(9,Split(Text("新背景",16,Main,true),resultHint,GridLength.Star,GridLength.Auto),output,
                Text("只更新整理背景，原句、个人想法、核心启发和标签都会保留。",12,Faint)));
        comparison.Padding=new Thickness(8,3,8,18);

        var rightScroll=new ScrollView{Content=comparison};
        var panes=Split(left,rightScroll,new GridLength(45,GridUnitType.Star),new GridLength(55,GridUnitType.Star),20);
        panes.Margin=new Thickness(24,18,22,0);
        string model=input.Model==""?Ai.Default(settings.Service):input.Model;
        var badge=Box(One(service+(model==""?"":"   ·   "+Note.Short(model,36)),13,Main,true),Linen,10);
        badge.VerticalOptions=LayoutOptions.Center;badge.StrokeThickness=0;
        var top=Split(Column(4,Text("预览新背景",24,Ink,true),
            One(input.Title==""?input.Quote:input.Title,13,Faint)),badge,GridLength.Star,GridLength.Auto);
        top.Padding=new Thickness(28,19,28,16);
        var buttons=Split(Row(8,reader,generate),Row(8,cancel,apply),GridLength.Star,GridLength.Auto);
        var foot=Column(10,feedback,buttons);
        foot.Padding=new Thickness(28,11,28,16);
        var layout=new Grid{MaximumWidthRequest=1160,HorizontalOptions=LayoutOptions.Fill,BackgroundColor=Paper};
        AddRow(layout,top,GridLength.Auto);
        AddRow(layout,new BoxView{HeightRequest=1,Color=Line},GridLength.Auto);
        AddRow(layout,panes,GridLength.Star);
        AddRow(layout,new BoxView{HeightRequest=1,Color=Line},GridLength.Auto);
        AddRow(layout,foot,GridLength.Auto);
        sheet.Content=layout;

        BackgroundPolicy Policy()=>new(history?Math.Max(0,rounds.SelectedIndex):0,
            (string.IsNullOrWhiteSpace(prompt.Text)?BackgroundPolicy.DefaultPrompt:prompt.Text.Trim()).ReplaceLineEndings("\n"),
            hasThought&&thought.IsChecked,prefs.Compact);
        bool Ready()=>material!=null&&loadedRounds==Policy().Rounds;
        bool CurrentResult()=>result!=null&&material==usedMaterial&&usedPolicy==Policy();
        bool CanApply()=>!working&&Ready()&&CurrentResult()&&!string.IsNullOrWhiteSpace(output.Text);
        void Status(string text,bool warning=false)
        {
            feedback.Text=text;feedback.TextColor=warning?Rust:Main;
        }
        void UpdateControls()
        {
            options.IsEnabled=reader.IsEnabled=!working;
            toggle.IsEnabled=Ready()&&!string.IsNullOrEmpty(payload.Text);
            generate.IsEnabled=!working&&Ready()&&unavailable=="";
            apply.IsEnabled=CanApply();
            output.IsReadOnly=working||result==null;
            if(result!=null)
            {
                resultHint.Text=CurrentResult()?"可编辑"+(settings.ShowTokens?"   ·   "+Ai.Usage(result.LastTokens):""):
                    "上次预览，需重新生成";
                resultHint.TextColor=CurrentResult()?Main:Gold;
            }
        }
        void UpdateMaterial()
        {
            // A prompt or thought change never requires another SSH read.
            // Keep an edited draft visible but bind applying it to its exact inputs.
            if(working)return;
            var policy=Policy();
            if(material!=null&&loadedRounds==policy.Rounds)
            {
                string source=history&&!material.Snapshot&&material.History.Length==0&&material.Characters>0?
                    "仅摘录所在轮":material.Status;
                context.Text=source+(material.Characters>0?$"   ·   {material.Characters:N0} 字符":"")+
                    (policy.UseThought?"   ·   含个人想法":"");
                context.TextColor=material.Snapshot?Gold:Faint;
                payload.Text=Shiju.Background.Prompt(input,material,policy,true);
                if(unavailable!="")Status(unavailable,true);
                else if(CurrentResult())Status("新背景尚未保存。确认后点击「仅替换背景」。");
                else Status("读取材料不会调用模型。生成预览会使用模型额度。");
            }
            else
            {
                payload.Text="";
                context.Text="请读取本次整理材料。";
                Status("问答范围已变化，请点击「读取材料」。");
            }
            UpdateControls();
        }
        async Task ReadMaterial()
        {
            if(working||done.Task.IsCompleted)return;
            ShowMaterial(false);
            Status("正在核对材料，不会调用模型…");
            context.Text="正在读取…";payload.Text="";
            working=true;UpdateControls();
            var policy=Policy();
            try
            {
#if SHIJU_DESKTOP_CHECK
                await Task.CompletedTask;
                material=Shiju.Background.Build(input,policy,null);
#else
                material=await Shiju.Background.Resolve(input,policy,Shelf.Verified(settings,input.Origin),cached,h=>cached=h);
#endif
                if(ct.IsCancellationRequested)return;
                loadedRounds=policy.Rounds;
                working=false;UpdateMaterial();
            }
            catch(Exception ex) when(!ct.IsCancellationRequested)
            {
                material=null;working=false;UpdateControls();
                context.Text="材料暂不可用。";
                Status(ex is IOException?ex.Message:"未能读取材料，请重试。原笔记保持不变。",true);
            }
            catch when(ct.IsCancellationRequested){}
        }
        async Task GeneratePreview()
        {
            if(working||!Ready()||unavailable!=""||done.Task.IsCompleted)return;
            var evidence=material!;
            var policy=Policy();
            var draft=input.Copy();
            working=true;UpdateControls();
            bool generated=false;
            try
            {
                if(result!=null&&output.Text!=result.Background&&
                    !await sheet.DisplayAlertAsync("重新生成？","成功后将替换手动编辑的预览。原笔记不会改变。","生成预览","取消"))return;
                if(ct.IsCancellationRequested)return;
                if(settings.Service==Ai.Chat&&account!=PlanLogin.ActiveKey)
                    throw new IOException("账户已变化，请关闭预览并重新打开。");
                Status("正在通过 "+service+" 生成背景，原笔记尚未改动…");
                var summary=await Task.Run(()=>Ai.Summarize(settings,draft,evidence,policy,ct,true),ct);
                if(ct.IsCancellationRequested||done.Task.IsCompleted)return;
                draft.Background=summary.Background;draft.LastTokens=summary.Tokens;
                result=draft;usedPolicy=policy;usedMaterial=evidence;
                output.Text=draft.Background;
                Status("新背景尚未保存。修改满意后点击「仅替换背景」。");
                generated=true;
            }
            catch(Exception ex) when(!ct.IsCancellationRequested)
            {
                Status(ex is IOException?ex.Message:"生成未完成，原笔记保持不变。请检查模型或连接后重试。",true);
            }
            catch when(ct.IsCancellationRequested){}
            finally{if(!ct.IsCancellationRequested){working=false;UpdateControls();}}
            // WinUI can skip ViewChanged when the editor is already visible.
            // Applying a result must never depend on a scroll animation.
            if(generated&&!ct.IsCancellationRequested&&rightScroll.ContentSize.Height>rightScroll.Height)
                await rightScroll.ScrollToAsync(output,ScrollToPosition.MakeVisible,false);
        }

        reader.Clicked+=async(_,_)=>await ReadMaterial();
        generate.Clicked+=async(_,_)=>await GeneratePreview();
        rounds.SelectedIndexChanged+=(_,_)=>UpdateMaterial();
        thought.CheckedChanged+=(_,_)=>UpdateMaterial();
        prompt.TextChanged+=(_,_)=>UpdateMaterial();
        output.TextChanged+=(_,_)=>apply.IsEnabled=CanApply();
        sheet.Disappearing+=(_,_)=>done.TrySetResult(null);
        using var quit=ct.Register(()=>done.TrySetResult(null));
        UpdateControls();
        await Navigation.PushModalAsync(sheet,false);
        string? accepted;
        try
        {
            var reading=ReadMaterial();
#if SHIJU_DESKTOP_CHECK
            if(inspect!=null)
            {
                await reading;
                await inspect(sheet);
                done.TrySetResult(null);
            }
#endif
            accepted=await done.Task;
        }
        finally
        {
            lifetime.Cancel();
            if(!stop.IsCancellationRequested&&Navigation.ModalStack.LastOrDefault()==sheet)
                await Navigation.PopModalAsync(false);
        }
        if(string.IsNullOrEmpty(accepted)||stop.IsCancellationRequested||result==null||usedMaterial==null)return false;
        EnsureEditable(edit);
        var now=book.Notes.Find(x=>x.Id==edit.Id);
        if(current!=book||now==null||now.Deleted||book.VersionOf(now)!=expected)
            throw new IOException("预览期间原笔记或资料库已变化，请重新打开核对。");
        edit.Background=accepted;
        edit.BackgroundHistoryCount=usedMaterial.History.Length;
        edit.BackgroundFromSnapshot=usedMaterial.Snapshot;
        edit.LastService=settings.Service;edit.LastTokens=result.LastTokens;
        edit.Model=result.Model;edit.Effort=result.Effort;
        return true;
    }
}
