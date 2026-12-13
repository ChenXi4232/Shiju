using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Shiju;

internal sealed partial class NotebookPage
{
    readonly HashSet<(string Vault,string Id)> jobs=[];
    readonly SemaphoreSlim pipeline=new(1,1);
    bool IsOrganizing=>jobs.Count!=0;
    bool savingResult;
    void RefreshService()
    {
        if(cfg==null)return;
        organize.IsEnabled=cfg.Service==Ai.Cli||cfg.Service==Ai.Chat&&PlanLogin.ActiveKey!="";
        organize.IsChecked=organize.IsEnabled&&cfg.Automatic;
        serviceCaption.Text=organize.IsEnabled?"本次保存后用 "+Ai.Name(cfg.Service)+" 整理":Ai.Name(cfg.Service);
        ExplainService();
    }
    void ExplainService()
    {
        if(cfg==null)return;
        disclosure.Text=organize.IsEnabled&&organize.IsChecked?
            "先保存原句，再提交允许的上下文"+(cfg.UseThought?"和个人想法":"")+"，会使用订阅额度。":
            cfg.Service==Ai.Chat&&PlanLogin.ActiveKey==""?"本次仅保存。可在「设置」中登录 ChatGPT，或选择 Codex CLI。":"本次只保存摘录，不调用模型。";
    }
    void RequireService()
    {
        if(cfg.Service==Ai.Off)throw new IOException("已关闭 AI 整理，请先在设置中选择服务。");
        if(cfg.Service==Ai.Chat&&PlanLogin.ActiveKey=="")throw new IOException("请先在设置中登录 ChatGPT，或手动选择 Codex CLI。");
    }
    void EnsureEditable(Note n)
    {
        if(current==null||current.Notes.Find(x=>x.Id==n.Id)?.Revision!=n.Revision)
            throw new IOException("这条摘录已经更新，请刷新后重试。");
        if(jobs.Contains((current.StorageKey,n.Id)))throw new IOException("这条摘录正在整理，请稍后再修改。");
    }

    // A queued job is bound to the exact saved note, vault, service and account.
    // Closing the app, a failed provider, or a concurrent edit can never remove the original.
    void QueueOrganization(Vault book,Shelf shelf,string id)
    {
        var input=book.Notes.Single(n=>n.Id==id).Copy();
        var key=(book.StorageKey,id);
        if(!jobs.Add(key))return;
        var settings=Settings.Parse(JsonSerializer.Serialize(cfg));
        var account=PlanLogin.ActiveKey;
        var expected=book.VersionOf(input);
        SetStatus("原句已保存，"+Ai.Name(settings.Service)+" 正在整理。");
        _=RunJob();

        async Task RunJob()
        {
            bool entered=false;
            Vault? opened=null;
            var ct=stop.Token;
            try
            {
                await pipeline.WaitAsync(ct);entered=true;
                try
                {
                    if(settings.Service==Ai.Chat&&(account==""||account!=PlanLogin.ActiveKey))
                        throw new IOException("账户已变化，请确认后手动重试。");
                    await Generate(input,settings,false,ct);
                }
                catch(Exception e) when(!ct.IsCancellationRequested)
                {
                    input.State="待整理";input.Error=e is IOException?e.Message:"整理中断或超时。可手动重试。";
                }
                ct.ThrowIfCancellationRequested();
                while(busy)await Task.Delay(120,ct);
                savingResult=true;
                Vault target;
                if(current!=null&&current.StorageKey==key.StorageKey&&!current.Disconnected)target=current;
                else target=opened=await shelf.Open();
                ct.ThrowIfCancellationRequested();
                var now=target.Notes.Find(x=>x.Id==id);
                if(target.StorageKey!=key.StorageKey||now==null||now.Deleted||target.VersionOf(now)!=expected)
                    throw new IOException("整理期间原文或目标库已变化。结果未覆盖新版本，请重新打开核对。");
                input.FileName=now.FileName;input.WriteTime=now.WriteTime;
                await target.Write(v=>v.Save(input));
                if(ct.IsCancellationRequested)return;
                if(current==target&&activeTab==0)RefreshCards(selected!=id);
                SetStatus(input.Error==""?"整理完成  ·  "+Ai.Name(settings.Service)+"  ·  "+Note.Short(input.Title,32):
                    "原句已保留。"+input.Error,input.Error!="");
            }
            catch(Exception e) when(!ct.IsCancellationRequested)
            {
                SetStatus(e is IOException?e.Message:"原句已保留。整理结果未确认，请刷新资料库核对。",true);
            }
            catch when(ct.IsCancellationRequested){}
            finally
            {
                opened?.Dispose();jobs.Remove(key);
                if(entered){savingResult=false;pipeline.Release();}
            }
        }
    }

    static async Task Generate(Note note,Settings settings,bool onlyBackground,CancellationToken ct,Evidence? material=null)
    {
        var policy=BackgroundPolicy.From(settings);
        note.Model=settings.ActiveModel;note.Effort=settings.ActiveEffort;
        var evidence=material??await Shiju.Background.Resolve(note,policy,Shelf.Verified(settings,note.Origin),null);
        ct.ThrowIfCancellationRequested();
        var output=await Task.Run(()=>Ai.Summarize(settings,note,evidence,policy,ct,onlyBackground),ct);
        if(!onlyBackground)
        {
            if(note.Title==Note.Short(note.Quote)||string.IsNullOrWhiteSpace(note.Title))note.Title=Note.Short(output.Title,64);
            note.Insight=output.Insight;
            note.Tags=note.Tags.Concat(output.Tags.Where(x=>!string.IsNullOrWhiteSpace(x)).Take(5)).Distinct().ToList();
        }
        note.Background=output.Background;
        note.LastService=settings.Service;note.LastTokens=output.Tokens;
        note.State="已整理";note.Error="";
        note.BackgroundHistoryCount=evidence.History.Length;note.BackgroundFromSnapshot=evidence.Snapshot;
    }
    async Task<bool> Summarize(Note edit,bool onlyBackground)
    {
        RequireService();
        if(IsOrganizing)throw new IOException("有摘录正在后台整理，请稍后再试。");
        var policy=BackgroundPolicy.From(cfg);
        var who=Ai.Name(cfg.Service)+(cfg.ActiveModel==""?"":"  ·  "+cfg.ActiveModel);
        var scope=edit.SourceKind=="chatgpt"?"直接摘录和允许的追加内容":edit.KeepContext?
            "所在轮及此前最多 "+policy.Rounds+" 轮":"仅摘录原句";
        Evidence? material=null;
        if(onlyBackground)
        {
            SetStatus("正在准备材料，尚未调用模型…");
            material=await Shiju.Background.Resolve(edit,policy,Shelf.Verified(cfg,edit.Origin),null);
            var prompt=Shiju.Background.Prompt(edit,material,policy,true);
            if(await ReviewText("预览整理材料",who+"\n"+material.Status+"  ·  生成一次将消耗订阅额度。",prompt,"生成新背景",false)==null)return false;
        }
        else if(!await DisplayAlertAsync("使用 "+who+" 整理一次？",
            scope+(policy.UseThought?"，参考个人想法。":"，不发送个人想法。")+
            "本次请求会使用订阅额度。成功后将保存编辑并更新背景、启发和标签。","整理一次","取消"))return false;
        SetStatus("正在通过 "+who+" 整理…");
        await Generate(edit,cfg,onlyBackground,stop.Token,material);
        if(onlyBackground)
        {
            var value=await ReviewText("核对新背景",who+"  ·  可修改再应用。取消将保留笔记原状。",edit.Background,"保存编辑与新背景",true);
            if(value==null){SetStatus("已取消应用，原背景保持不变。");return false;}
            edit.Background=value.Trim();
        }
        return true;
    }
    async Task<string?> ReviewText(string title,string subtitle,string value,string action,bool editable)
    {
        var completion=new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor=Area("",350,value);editor.IsReadOnly=!editable;
        var body=Column(15,Text(title,24,Ink,true),Text(subtitle,14,Faint),editor,
            Row(10,Act("取消",()=>completion.TrySetResult(null)),Act(action,()=>completion.TrySetResult(editor.Text),true)));
        body.Padding=30;body.MaximumWidthRequest=860;
        var sheet=new ContentPage{Title=title,BackgroundColor=Paper,Content=new ScrollView{Content=body}};
        sheet.Disappearing+=(_,_)=>completion.TrySetResult(null);
        using var cancel=stop.Token.Register(()=>completion.TrySetResult(null));
        await Navigation.PushModalAsync(sheet);
        var result=await completion.Task;
        if(!stop.IsCancellationRequested&&Navigation.ModalStack.LastOrDefault()==sheet)await Navigation.PopModalAsync();
        return result;
    }
}
