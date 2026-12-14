using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.ApplicationModel;

namespace Shiju;

internal sealed partial class NotebookPage
{
    const string AccountNotice =
        "拾句通过系统浏览器登录 ChatGPT。授权只用于模型请求，无法读取你的普通聊天历史。账户标识和凭据保存在本机受保护的存储中，不随 SSH 同步或备份导出。\n\n"+
        "整理时，拾句会把原句、提示词、允许的对话片段和可选的个人想法发送给 OpenAI。请求会使用订阅的共享额度，若账户允许额外点数，也可能消耗点数。\n\n"+
        "登录、退出和切换账户立即生效。自动整理须单独启用。可在 ChatGPT 设置中管理应用用量或断开授权。";

    View ServicePane()
    {
        var provider=LabeledPicker("选择服务",Ai.Name(Ai.Chat),Ai.Name(Ai.Cli),Ai.Name(Ai.Off));
        provider.SelectedIndex=cfg.Service switch{Ai.Chat=>0,Ai.Cli=>1,_=>2};
        string Service()=>provider.SelectedIndex switch{0=>Ai.Chat,1=>Ai.Cli,_=>Ai.Off};
        var account=Text("",14,Main,true);
        var profiles=Pick("账户或工作区");
        var model=LabeledPicker("整理模型");
        var effort=LabeledPicker("推理强度");
        var feedback=Text("",13,Faint);
        var automatic=Check();
        var tokens=Check(cfg.ShowTokens);
        var login=Act("Continue with ChatGPT",()=>{},true);
        var connect=SmallButton("切换账户",()=>{},true);
        var renew=SmallButton("重新授权",()=>{});
        var logout=SmallButton("退出登录",()=>{});
        var reset=Act("重置本机授权",()=>{});
        var refresh=SmallButton("刷新模型",()=>{});
        var usage=SmallRun("查看用量 ↗",async()=>{
            if(!await Launcher.Default.TryOpenAsync(new Uri("https://chatgpt.com/settings/usage")))
                throw new IOException("无法打开浏览器，请在 ChatGPT 设置中查看用量。");
        });
        var privacy=SmallRun("隐私与授权",()=>DisplayAlertAsync("拾句 · 隐私与授权",AccountNotice,"知道了"));
        provider.WidthRequest=230;
        var selector=Split(profiles,connect,GridLength.Star,GridLength.Auto);
        var accounts=Box(Column(8,Split(account,Row(2,usage,privacy),GridLength.Star,GridLength.Auto),
            Text("授权仅用于模型请求，无法读取聊天历史。登录和切换账户立即生效，凭据只留在本机。",13,Faint),
            selector,Row(6,login,renew,logout,reset)),Linen,16);
        var models=Split(Field("整理模型",model),Field("推理强度",effort),GridLength.Star,new GridLength(180),16);
        var modelInfo=Split(feedback,refresh,GridLength.Star,GridLength.Auto);
        var consent=Column(12,
            SettingRow("保存新摘录后自动整理","将原句和允许的材料发送给所选服务，可能消耗订阅额度。",automatic),SettingRule());
        var options=Box(Column(12,consent,SettingRow("显示 Token 用量","在摘录详情中显示最近一次整理的用量。",tokens)),Paper,18);
        SemanticProperties.SetDescription(profiles,"账户或工作区");
        SemanticProperties.SetDescription(model,"整理模型");
        SemanticProperties.SetDescription(effort,"推理强度");

        // Bind display strings only. Account objects can contain live credentials.
        string[] keys=[];
        ModelInfo[] choices=[];
        bool rebuilding=false;
        ModelInfo? ChosenModel()=>model.SelectedIndex>=0&&model.SelectedIndex<choices.Length?choices[model.SelectedIndex]:null;
        string SelectedKey()=>profiles.SelectedIndex>=0&&profiles.SelectedIndex<keys.Length?keys[profiles.SelectedIndex]:"";
        string SavedModel()=>Service()==Ai.Chat?cfg.ChatModel:cfg.Model;
        string SavedEffort()=>Service()==Ai.Chat?cfg.ChatEffort:cfg.Effort;
        void PopulateEfforts(string preferred)
        {
            var levels=ChosenModel()?.Efforts??[];
            effort.ItemsSource=levels;
            effort.SelectedIndex=levels.Length==0?-1:Array.IndexOf(levels,levels.Contains(preferred)?preferred:levels.Contains("low")?"low":levels[0]);
            effort.IsEnabled=levels.Length>1;
        }
        void PopulateModels(string preferred,string level)
        {
            rebuilding=true;
            try
            {
                var service=Service();
                choices=Ai.Models(service);
                if(choices.Length==0&&preferred!="")choices=[new ModelInfo(preferred,[level])];
                model.ItemsSource=choices.Select(m=>m.Caption).ToArray();
                int at=Array.FindIndex(choices,m=>m.Id==preferred);
                if(at<0)at=Array.FindIndex(choices,m=>m.Id==Ai.Default(service));
                model.SelectedIndex=at<0&&choices.Length>0?0:at;
                model.IsEnabled=Ai.Models(service).Length>0;
                PopulateEfforts(level);
            }
            finally{rebuilding=false;}
        }
        void AccountButtons()
        {
            bool selected=SelectedKey()!=""&&SelectedKey()==PlanLogin.Active?.Key;
            connect.IsEnabled=!PlanLogin.Locked&&SelectedKey()!=""&&!selected;
            renew.IsVisible=!PlanLogin.Locked&&selected;
            renew.Text=PlanLogin.ActiveKey==""?"重新登录":"重新授权";
            logout.IsVisible=!PlanLogin.Locked&&selected&&PlanLogin.ActiveKey!="";
        }
        void Update()
        {
            var service=Service();
            bool chat=service==Ai.Chat,enabled=service!=Ai.Off;
            accounts.IsVisible=chat;
            consent.IsVisible=enabled;
            models.IsVisible=enabled&&(!chat||PlanLogin.ActiveKey!=""&&!PlanLogin.Locked);
            refresh.IsVisible=automatic.IsEnabled=enabled&&(!chat||PlanLogin.ActiveKey!=""&&!PlanLogin.Locked);
            automatic.IsChecked=chat?cfg.ChatAuto&&PlanLogin.ActiveKey!=""&&cfg.AutoAccount==PlanLogin.ActiveKey:
                service==Ai.Cli&&cfg.AutoAI;
            account.Text=PlanLogin.Locked?"无法读取本机授权，请检查系统账户及凭据存储权限。":
                PlanLogin.Active is {} a?"当前账户  ·  "+a.Caption:"尚未登录 ChatGPT";
            var list=PlanLogin.Accounts;
            keys=list.Select(p=>p.Key).ToArray();
            profiles.ItemsSource=list.Select(p=>p.Caption).ToArray();
            profiles.SelectedIndex=Array.FindIndex(keys,k=>k==PlanLogin.Active?.Key);
            profiles.IsEnabled=keys.Length>1||keys.Length==1&&profiles.SelectedIndex<0;
            selector.IsVisible=profiles.IsEnabled&&!PlanLogin.Locked;
            reset.IsVisible=PlanLogin.Locked;
            login.IsVisible=!PlanLogin.Locked;
            login.Text=keys.Length==0?"Continue with ChatGPT":"添加账户或工作区";
            AccountButtons();
            PopulateModels(SavedModel(),SavedEffort());
            feedback.Text=refresh.IsVisible&&!Ai.Ready(service)?
                (chat?"点击刷新获取当前账户可用的模型。":"使用本机 Codex 的登录。点击刷新检查 CLI 和模型。"):Ai.Status(service);
        }
        async Task Reload(bool preserve)
        {
            var preferred=preserve?ChosenModel()?.Id??SavedModel():SavedModel();
            var level=preserve?effort.SelectedItem as string??SavedEffort():SavedEffort();
            var service=Service();
            feedback.Text="正在读取模型…";
            await Ai.Discover(service,true);
            if(stop.IsCancellationRequested||service!=Service())return;
            PopulateModels(preferred,level);
            feedback.Text=Ai.Status(service);
        }
        async Task AccountChanged(string previousKey)
        {
            Ai.Clear();
            bool forget=previousKey!=PlanLogin.ActiveKey||PlanLogin.ActiveKey==""||cfg.AutoAccount!=PlanLogin.ActiveKey;
            bool persist=forget&&(cfg.ChatAuto||cfg.AutoAccount!="");
            if(forget){cfg.ChatAuto=false;cfg.AutoAccount="";}
            Update();
            RefreshService();
            if(persist)cfg.Save();
            if(PlanLogin.ActiveKey!="")await Reload(false);
        }
        async Task Authorize(PlanAccount? prior)
        {
            if(!await DisplayAlertAsync("连接 ChatGPT",AccountNotice,"同意并登录","取消"))return;
            string previousKey=PlanLogin.ActiveKey;
            bool welcome;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(4));
            // Guard disables the main page. Keep cancellation available in a separate modal.
            var cancel=Act("取消登录",()=>timeout.Cancel());
            var wait=Column(14,Text("请在浏览器完成授权",22,Main,true),
                Text("完成后将自动返回拾句。若未打开浏览器，请取消后重新登录。",14,Faint),cancel);
            wait.Padding=32;wait.MaximumWidthRequest=580;wait.VerticalOptions=LayoutOptions.Center;
            var page=new ContentPage{Content=wait,BackgroundColor=Paper};
            await Navigation.PushModalAsync(page);
            try{welcome=await PlanLogin.Login(prior,timeout.Token);}
            catch(OperationCanceledException){feedback.Text="授权已取消或超时。";return;}
            finally
            {
                cancel.IsEnabled=false;
                if(!stop.IsCancellationRequested&&Navigation.ModalStack.LastOrDefault()==page)await Navigation.PopModalAsync();
            }
            if(stop.IsCancellationRequested)return;
            await AccountChanged(previousKey);
            if(welcome&&!stop.IsCancellationRequested)
                await DisplayAlertAsync("已连接 ChatGPT","可在 ChatGPT 设置中管理应用用量。在本页选好模型后，请保存 AI 偏好。自动整理须另行开启。","知道了");
        }
        async Task SwitchAccount()
        {
            var next=PlanLogin.Accounts.FirstOrDefault(p=>p.Key==SelectedKey())??throw new IOException("请重新选择账户。");
            if(!next.Authorized){await Authorize(next);return;}
            var previous=PlanLogin.ActiveKey;
            await PlanLogin.Select(next.Key,stop.Token);
            await AccountChanged(previous);
        }
        async Task SignOut()
        {
            if(!await DisplayAlertAsync("退出当前账户？","清除本机令牌并尝试撤销当前登录。保留账户标识便于下次登录，已有笔记不受影响。","退出登录","取消"))return;
            var previous=PlanLogin.ActiveKey;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            var revoked=await PlanLogin.Logout(timeout.Token);
            if(stop.IsCancellationRequested)return;
            await AccountChanged(previous);
            if(!revoked)await DisplayAlertAsync("未确认远端撤销","本机令牌已清除。请到 ChatGPT 设置中确认并断开拾句。","知道了");
        }
        async Task Reset()
        {
            if(!await DisplayAlertAsync("重置本机授权？","仅在无法恢复本机凭据访问时使用。需要重新登录，旧授权可在 ChatGPT 设置中断开。","重置","取消"))return;
            var previous=PlanLogin.ActiveKey;
            PlanLogin.ResetLocked();
            await AccountChanged(previous);
        }
        Task SaveService()
        {
            var service=Service();
            if(service==Ai.Chat&&SelectedKey()!=""&&SelectedKey()!=PlanLogin.Active?.Key)
                throw new IOException("请先切换到选定的账户，或重新选择当前账户。");
            if(service==Ai.Chat&&automatic.IsChecked&&PlanLogin.ActiveKey=="")
                throw new IOException("需要先完成 ChatGPT 授权才能启用自动整理。");
            var id=ChosenModel()?.Id??SavedModel();
            var level=effort.SelectedItem as string??SavedEffort();
            var old=(cfg.Service,cfg.ShowTokens,cfg.ChatModel,cfg.ChatEffort,cfg.ChatAuto,cfg.AutoAccount,cfg.Model,cfg.Effort,cfg.AutoAI);
            cfg.Service=service;cfg.ShowTokens=tokens.IsChecked;
            if(service==Ai.Chat)
            {
                cfg.ChatModel=id;cfg.ChatEffort=level;cfg.ChatAuto=automatic.IsChecked;
                cfg.AutoAccount=cfg.ChatAuto?PlanLogin.ActiveKey:"";
            }
            else if(service==Ai.Cli){cfg.Model=id;cfg.Effort=level;cfg.AutoAI=automatic.IsChecked;}
            try{cfg.Save();}
            catch
            {
                (cfg.Service,cfg.ShowTokens,cfg.ChatModel,cfg.ChatEffort,cfg.ChatAuto,cfg.AutoAccount,cfg.Model,cfg.Effort,cfg.AutoAI)=old;
                throw;
            }
            RefreshService();
            SetStatus("已保存 AI 偏好  ·  "+Ai.Name(service)+(cfg.Automatic?"  ·  新摘录将自动整理":""));
            return Task.CompletedTask;
        }
        Task Change(Func<Task> action)
        {
            if(IsOrganizing)throw new IOException("请等待 AI 整理完成后再更改账户或整理设置。");
            return action();
        }
        login.Clicked+=async(_,_)=>await Guard(()=>Change(()=>Authorize(null)));
        connect.Clicked+=async(_,_)=>await Guard(()=>Change(SwitchAccount));
        renew.Clicked+=async(_,_)=>await Guard(()=>Change(()=>Authorize(PlanLogin.Active)));
        logout.Clicked+=async(_,_)=>await Guard(()=>Change(SignOut));
        reset.Clicked+=async(_,_)=>await Guard(()=>Change(Reset));
        refresh.Clicked+=async(_,_)=>await Guard(()=>Change(()=>Reload(true)));
        model.SelectedIndexChanged+=(_,_)=>{if(!rebuilding)PopulateEfforts(effort.SelectedItem as string??SavedEffort());};
        profiles.SelectedIndexChanged+=(_,_)=>AccountButtons();
        provider.SelectedIndexChanged+=(_,_)=>Update();
        Update();
        return SettingsPage("AI 整理","选择整理服务、登录账户与推理模型。",
            Column(16,SettingRow("整理服务","请求失败时不会自动切换到其他服务。",provider),
                accounts,Column(8,models,modelInfo),options),
            Run("保存 AI 偏好",()=>Change(SaveService),true),"更改服务或模型后请保存，仅影响后续整理。");
    }
}
