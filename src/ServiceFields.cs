using System.Windows;
using System.Windows.Controls;
using static Shiju.Ui;

namespace Shiju;

internal sealed class ServiceFields
{
    readonly Preferences window;
    readonly Program app;
    readonly ComboBox service;
    readonly CheckBox auto=Check("保存后自动整理",false);
    readonly CheckBox compact,tokens;
    readonly StackPanel account=Col(),model=Col();
    readonly TextBlock status=Txt("",13,Sub);
    readonly Button cancel;
    readonly ComboBox profiles=Combo([],"");
    readonly Button login,activate,logout,reauthorize,refresh,reset;
    readonly StackPanel controls;
    CancellationTokenSource? action;
    ModelPicker picker=null!;
    public readonly StackPanel Panel;
    public bool Busy=>action!=null;
    string Current=>service.SelectedIndex switch{0=>Ai.Chat,1=>Ai.Cli,_=>Ai.Off};
    public ServiceFields(Preferences window,Program app)
    {
        this.window=window;this.app=app;
        var cfg=app.Config;
        compact=Check("自动精简问答，省略表格和多余空白",cfg.Compact);
        tokens=Check("显示最近一次整理的 Token 用量",cfg.ShowTokens);
        service=Combo(["ChatGPT OAuth","Codex CLI","暂不使用 AI"],Ai.Name(cfg.Service));
        cancel=LinkButton("取消登录",()=>action?.Cancel());cancel.Visibility=Visibility.Collapsed;
        refresh=LinkButton("刷新模型",RunAsync(()=>Reload(true)));
        login=Btn("Continue with ChatGPT",RunAsync(()=>Authorize(null)),true);
        activate=Btn("切换账户",RunAsync(SwitchAccount));
        reauthorize=LinkButton("重新授权",RunAsync(()=>Authorize(PlanLogin.Active)));
        logout=LinkButton("退出登录",RunAsync(SignOut));
        reset=LinkButton("重置本机授权",()=>{
            if(MessageBox.Show(window,"将备份无法读取的加密文件并重新登录。原连接可在 ChatGPT 设置中解除。","重置本机授权",
                MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            if(app.Busy)return;
            PlanLogin.ResetLocked();AccountChanged();
        });
        var permissions=Txt("仅授权模型请求，不会取得聊天历史。凭据由当前 Windows 用户加密保存，不随 SSH 或 ZIP 迁移。",12,Sub);
        var notice=LinkButton("隐私与授权",()=>Privacy(false));
        var usage=LinkButton("查看用量 ↗",()=>Open("https://chatgpt.com/settings/usage"));
        account.Children.Add(Box(Col(permissions,Pair(profiles,activate.M(8)).M(0,8),
            new WrapPanel{Children={login,reauthorize,logout,reset}}.M(0,8),Row(usage,notice)),Soft,12,9,Edge).M(0,8));
        controls=Col(Pair(Txt("AI 整理服务",14,Ink,true),service.W(220)),account);
        Panel=Col(controls,Pair(status,Row(cancel,refresh)).M(0,7),model,auto.M(0,14),
            Txt("勾选后会在保存时后台发送原句和已允许的材料。两种服务共用订阅额度，失败不会自动改用另一种。",12,Sub).M(0,6),
            compact.M(0,12),tokens.M(0,10));
        service.SelectionChanged+=(_,_)=>{ShowMode();if(window.IsLoaded)_=Reload(false);};
        ShowMode();
        window.Loaded+=(_,_)=>_=Reload(false);
        window.Closed+=(_,_)=>action?.Cancel();
    }
    void RebuildAccounts()
    {
        profiles.ItemsSource=PlanLogin.Accounts;
        profiles.DisplayMemberPath=nameof(PlanAccount.Caption);
        profiles.SelectedItem=PlanLogin.Active;
        var visible=PlanLogin.Accounts.Count>0?Visibility.Visible:Visibility.Collapsed;
        ((FrameworkElement)profiles.Parent).Visibility=visible;
        login.IsEnabled=!PlanLogin.Locked;
        login.ToolTip="添加新 ChatGPT 账户或工作区";
        login.Content=PlanLogin.Accounts.Count==0?"Continue with ChatGPT":"添加账户或工作区";
        reauthorize.Content=PlanLogin.ActiveKey==""?"重新登录":"重新授权";
        reset.Visibility=PlanLogin.Locked?Visibility.Visible:Visibility.Collapsed;
        reauthorize.Visibility=PlanLogin.Active==null?Visibility.Collapsed:Visibility.Visible;
        logout.Visibility=PlanLogin.ActiveKey==""?Visibility.Collapsed:Visibility.Visible;
        activate.IsEnabled=PlanLogin.Accounts.Count>1;
    }
    void ShowMode()
    {
        var cfg=app.Config;
        bool isChat=Current==Ai.Chat;
        account.Visibility=isChat?Visibility.Visible:Visibility.Collapsed;
        RebuildAccounts();
        model.Children.Clear();
        picker=new(isChat?cfg.ChatModel:cfg.Model,isChat?cfg.ChatEffort:cfg.Effort,Current);
        model.Children.Add(picker.View());
        auto.IsChecked=isChat?cfg.ChatAuto&&cfg.AutoAccount==PlanLogin.ActiveKey&&PlanLogin.ActiveKey!="":Current==Ai.Cli&&cfg.AutoAI;
        UpdateStatus();
    }
    void UpdateStatus()
    {
        auto.IsEnabled=!Busy&&(Current==Ai.Cli||Current==Ai.Chat&&PlanLogin.ActiveKey!="");
        refresh.Visibility=Current==Ai.Off||Current==Ai.Chat&&PlanLogin.ActiveKey==""?Visibility.Collapsed:Visibility.Visible;
        status.Text=(Current==Ai.Chat&&PlanLogin.Active is {Authorized:true} a?"当前账户  "+a.Caption+"\n":"")+Ai.Status(Current);
        status.Foreground=Ai.Ready(Current)?Teal:Sub;
    }
    async Task Reload(bool force)
    {
        string requested=Current;
        if(requested==Ai.Off||requested==Ai.Chat&&PlanLogin.ActiveKey=="")return;
        status.Text="正在读取可用模型…";
        await Ai.Discover(requested,force);
        if(requested!=Current||!window.IsLoaded)return;
        picker.Refresh();UpdateStatus();app.MainView.Status();
    }
    bool Privacy(bool consent)
    {
        string msg="拾句通过系统浏览器登录 ChatGPT。账户标识、显示名称或邮箱和登录凭据只在当前 Windows 用户下加密保存。切换和登录立即生效。\n\n"+
            "整理时会把原句、提示词、允许的对话片段和可选的想法发给 OpenAI。后台自动整理须另行启用。请求使用 Work 与 Codex 共享额度，若允许使用额外点数，也可能扣除点数。\n\n"+
            "笔记仍保存在选定的本机或 SSH 资料库。可在这里退出登录，或在 ChatGPT 设置中断开连接并管理应用用量。";
        return MessageBox.Show(window,msg+(consent?"\n\n同意并打开官方登录页？":""),"拾句 · 隐私与授权",
            consent?MessageBoxButton.OKCancel:MessageBoxButton.OK,MessageBoxImage.Information)==MessageBoxResult.OK;
    }
    async Task Authorize(PlanAccount? selected)
    {
        if(!Privacy(true))return;
        await Change(async ct=>{
            bool welcome=await PlanLogin.Login(selected,ct);
            if(welcome)MessageBox.Show(window,"拾句现可使用你的 ChatGPT 订阅。请在 ChatGPT「设置 → 用量」查看和限制拾句的用量。自动整理需要另行勾选。","已连接 ChatGPT");
        },"正在等待浏览器授权…",true);
    }
    async Task SwitchAccount()
    {
        if(profiles.SelectedItem is not PlanAccount item)return;
        if(!item.Authorized){await Authorize(item);return;}
        await Change(ct=>PlanLogin.Select(item.Key,ct),"正在切换账户…");
    }
    async Task SignOut()
    {
        if(MessageBox.Show(window,"退出当前账户并撤销此设备的会话？保留账户标识以便重新授权，原笔记不受影响。","退出 ChatGPT",
            MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
        await Change(async ct=>{
            if(!await PlanLogin.Logout(ct))Warn("已清除本机令牌，但未确认远端撤销。请在 ChatGPT 设置中断开拾句。");
        },"正在退出登录…");
    }
    async Task Change(Func<CancellationToken,Task> work,string message,bool interactive=false)
    {
        if(app.Busy||Busy)throw new IOException("请等待后台任务结束再更换账户。");
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(interactive?240:25));
        action=cts;
        controls.IsEnabled=auto.IsEnabled=refresh.IsEnabled=false;
        cancel.Visibility=interactive?Visibility.Visible:Visibility.Collapsed;
        status.Text=message;status.Foreground=Teal;
        try
        {
            await work(cts.Token);
            AccountChanged();
            cancel.Visibility=Visibility.Collapsed;
            await Reload(true);
        }
        catch(OperationCanceledException){status.Text="操作已取消或超时。";status.Foreground=Gold;}
        catch(Exception e){status.Text=e is IOException?e.Message:"账户操作未完成。请检查连接后重试。";status.Foreground=Red;}
        finally
        {
            action=null;controls.IsEnabled=refresh.IsEnabled=true;
            cancel.Visibility=Visibility.Collapsed;
            auto.IsEnabled=PlanLogin.ActiveKey!="";
        }
    }
    void AccountChanged()
    {
        Ai.Clear();
        // A saved background consent is tied to a single local registration.
        if(app.Config.AutoAccount!=PlanLogin.ActiveKey){app.Config.ChatAuto=false;app.Config.AutoAccount="";app.Config.Save();}
        ShowMode();
        app.MainView.Status();
    }
    public void Validate()
    {
        if(Current==Ai.Chat&&profiles.SelectedItem is PlanAccount chosen&&chosen.Key!=PlanLogin.Active?.Key)
            throw new IOException("请先点击“切换账户”确认选择，或重新选择当前账户。");
        if(Busy||app.Busy)throw new IOException("请等待登录或后台整理结束再保存偏好。");
        if(Current==Ai.Chat&&auto.IsChecked==true&&PlanLogin.ActiveKey=="")
            throw new IOException("请先登录再启用自动整理。");
    }
    public void Save(Settings cfg)
    {
        cfg.Service=Current;cfg.ShowTokens=tokens.IsChecked==true;cfg.Compact=compact.IsChecked==true;
        if(Current==Ai.Chat)
        {
            cfg.ChatModel=picker.Model;cfg.ChatEffort=picker.Effort;
            cfg.ChatAuto=auto.IsChecked==true&&PlanLogin.ActiveKey!="";
            cfg.AutoAccount=cfg.ChatAuto?PlanLogin.ActiveKey:"";
        }
        else if(Current==Ai.Cli)
        {
            cfg.Model=picker.Model;cfg.Effort=picker.Effort;cfg.AutoAI=auto.IsChecked==true;
        }
    }
}
