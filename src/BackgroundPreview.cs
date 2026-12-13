using System.Windows;
using System.Windows.Controls;
using static Shiju.Ui;

namespace Shiju;

internal sealed class BackgroundFields
{
    readonly ComboBox rounds;
    readonly CheckBox thought;
    readonly bool compact;
    readonly TextBox prompt;
    public readonly Border Panel;
    public event Action? Changed;
    public BackgroundFields(Settings settings,bool single=false,bool direct=false)
    {
        var policy=BackgroundPolicy.From(settings);compact=settings.Compact;
        rounds=Combo(Enumerable.Range(0,BackgroundPolicy.MaxRounds+1).Select(s=>s==0?"仅所在轮":$"向前 {s} 轮"),"");
        rounds.SelectedIndex=policy.Rounds;
        thought=Check("参考我的想法，帮助选择重点",policy.UseThought);
        prompt=Entry(policy.Instruction,146,true);
        var header=Pair(Txt(single?"这次如何整理":"背景整理默认值",16,Teal,true),
            LinkButton("恢复默认",()=>{rounds.SelectedIndex=2;thought.IsChecked=true;prompt.Text=BackgroundPolicy.DefaultPrompt;Changed?.Invoke();}));
        Panel=Box(Col(header,
            direct?Txt("直接摘录仅使用你提供的原句和允许的补充材料。",13,Sub).M(0,10):Pair(Txt("从摘录所在轮向前回溯",14,Ink),rounds.W(136)).M(0,10),
            direct?Txt("不会自动读取 ChatGPT 的聊天历史。",12,Sub).M(0,6):Txt("0 表示只看当轮，不使用摘录之后的消息。较早的问答仅参与本次整理，不写进笔记。",12,Sub).M(0,6),
            thought.M(0,12),Field("背景整理提示词",prompt),
            Txt(single?"仅用于本次预览。更改后请重新读取材料。":"取消勾选后不会发送个人想法。保存偏好后，新摘录和手动重新整理都会采用这套设置。",12,Sub).M(0,8)),Soft,14,10,Edge);
        prompt.Background=Paper;
        rounds.SelectionChanged+=(_,_)=>Changed?.Invoke();
        thought.Click+=(_,_)=>Changed?.Invoke();
        prompt.TextChanged+=(_,_)=>Changed?.Invoke();
    }
    public BackgroundPolicy Value=>new(Math.Clamp(rounds.SelectedIndex,0,BackgroundPolicy.MaxRounds),
        string.IsNullOrWhiteSpace(prompt.Text)?BackgroundPolicy.DefaultPrompt:prompt.Text.Trim(),thought.IsChecked==true,compact);
}

internal sealed class BackgroundPreview : Window
{
    readonly Program app;
    readonly Note note;
    readonly BackgroundFields fields;
    readonly TextBlock status=Txt("",13,Sub);
    readonly TextBox output=Entry("",136,true);
    readonly TextBox payload=Entry("",216,true);
    readonly Button read,generate,apply;
    readonly CancellationTokenSource cancel=new();
    readonly ScrollViewer view;
    Evidence? evidence;
    BackgroundPolicy? policy;
    SourceHit? cached;
    bool committing;
    long? tokens;
    Note? used;
    public BackgroundPreview(Program app,Note note)
    {
        this.app=app;this.note=note;
        Ui.Window(this,"拾句 · 预览新背景",660,855);WindowStartupLocation=WindowStartupLocation.CenterOwner;
        MinWidth=550;MinHeight=440;
        fields=new BackgroundFields(app.Config,true,note.SourceKind=="chatgpt");
        fields.Changed+=InvalidatePreview;
        payload.IsReadOnly=true;
        output.IsReadOnly=true;
        read=Btn("读取材料",RunAsync(Read));
        generate=Btn("生成预览 · 1 次",RunAsync(Generate),true);generate.IsEnabled=false;
        apply=Btn("仅替换背景",RunAsync(Apply),true);apply.IsEnabled=false;
        var body=Col(Txt("原背景",13,Teal,true),Selectable(note.Background==""?"暂无背景":note.Background,14).M(0,5),
            fields.Panel.M(0,16),status.M(0,12),
            new Expander{Header="查看实际发送的提示词和摘录资料",Foreground=Teal,Content=payload.M(0,6)}.M(0,9),
            Field("新背景  ·  生成后可直接修改",output));
        view=Scroll(body.M(24,8,24,18));
        var close=Btn("取消",Close);close.IsCancel=true;
        Content=Frame(Col(Txt("预览新背景",20,Ink,true),One(note.Title,13,Sub)).M(24,16,24,6),view,
            Col(Rule(),Pair(Row(read,generate.M(8)),Row(close,apply.M(8))).M(20,13,20,14)));
        Loaded+=(_,_)=>RunAsync(Read)();
        Closing+=(_,e)=>{if(committing)e.Cancel=true;};
        Closed+=(_,_)=>cancel.Cancel();
    }
    void InvalidatePreview()
    {
        policy=null;evidence=null;payload.Text="";output.Text="";output.IsReadOnly=true;
        apply.IsEnabled=generate.IsEnabled=false;status.Text="偏好已改变，请点击「读取材料」。";
    }
    void Lock(bool busy)
    {
        fields.Panel.IsEnabled=read.IsEnabled=!busy;
        generate.IsEnabled=!busy&&evidence!=null&&app.Config.Service!=Ai.Off&&
            (app.Config.Service!=Ai.Chat||PlanLogin.ActiveKey!="");
        apply.IsEnabled=!busy&&!output.IsReadOnly;
    }
    async Task Read()
    {
        InvalidatePreview();
        Lock(true);status.Text="正在核对原对话，不调用模型…";status.Foreground=Sub;
        try
        {
            policy=fields.Value;
            var input=note.Copy();input.Limit=app.Config.Limit;
            var data=await Shiju.Background.Resolve(input,policy,Shelf.Verified(app.Config,input.Origin),cached,h=>cached=h);
            if(cancel.IsCancellationRequested)return;
            evidence=data;
            status.Text=$"{data.Status}  ·  问答 {data.Characters} 字符  ·  "+(policy.UseThought?"参考个人想法":"不发送个人想法");
            status.Foreground=data.Snapshot?Gold:Teal;
            payload.Text=Shiju.Background.Prompt(note,data,policy,true);
            status.Text+="  ·  "+Ai.Name(app.Config.Service)+(app.Config.Service==Ai.Chat&&PlanLogin.ActiveKey==""?"，请先在设置授权。":"");
        }
        catch{status.Text="材料读取失败，原卡片未变更。";throw;}
        finally{Lock(false);}
    }
    async Task Generate()
    {
        if(evidence==null||policy==null)return;
        Lock(true);var token=cancel.Token;
        status.Text="正在生成背景。原笔记尚未改动。";
        try
        {
            var input=note.Copy();
            Ai.UsePreferences(input,app.Config);
            var data=evidence;var config=policy;
            var result=await Task.Run(()=>Ai.Summarize(app.Config,input,data,config,token,true),token);
            if(token.IsCancellationRequested)return;
            output.Text=result.Background;output.IsReadOnly=false;tokens=result.Tokens;used=input;
            status.Text="预览尚未写入，点击「仅替换背景」保存。"+(app.Config.ShowTokens?Ai.Usage(tokens):"");status.Foreground=Teal;
            view.ScrollToEnd();
        }
        catch(Exception) when(token.IsCancellationRequested){}
        catch{status.Text="没有更新原卡片，可检查连接或模型后重试。";throw;}
        finally{Lock(false);}
    }
    async Task Apply()
    {
        if(evidence==null||output.IsReadOnly||string.IsNullOrWhiteSpace(output.Text))return;
        committing=true;Lock(true);
        try
        {
            var changed=note.Copy();
            changed.Background=output.Text.Trim();changed.BackgroundHistoryCount=evidence.History.Length;
            changed.BackgroundFromSnapshot=evidence.Snapshot;
            changed.LastTokens=tokens;changed.LastService=app.Config.Service;
            if(used!=null){changed.Model=used.Model;changed.Effort=used.Effort;}
            await app.Write(v=>v.Save(changed));app.MainView.Refresh();
        }
        finally{committing=false;Lock(false);}
        Close();
    }
}
