#if SHIJU_DESKTOP_CHECK
using Microsoft.Maui.Controls;
namespace Shiju;

// Compiled only with CheckDesktop=true. No user settings, network, clipboard, account or model access.
internal sealed partial class NotebookPage
{
#if WINDOWS
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="PostMessageW")]
    static extern bool PostTestMessage(nint window,uint message,nuint wParam,nint lParam);
    async Task<string> PlatformCheck()
    {
        var native=(Microsoft.UI.Xaml.Window)Window!.Handler!.PlatformView!;
        var hwnd=WinRT.Interop.WindowNative.GetWindowHandle(native);
        var seen=new List<DesktopCommand>();
        using var shell=new DesktopIntegration(Window!,c=>seen.Add(c));
        if(!shell.Register("Ctrl+Alt+Shift+Q")||shell.Register("Shift+A"))throw new Exception("registration "+shell.Hint);
        // Send only to our own test window. No system-wide keystrokes or clipboard access.
        PostTestMessage(hwnd,0x0312,0x43D1,0);
        for(int i=0;i<30&&!seen.Contains(DesktopCommand.Capture);i++)await Task.Delay(30);
        if(!seen.Contains(DesktopCommand.Capture))throw new Exception("hotkey dispatch");
        if(shell.TrayAvailable)
        {
            shell.Hide();
            if(native.AppWindow.IsVisible)throw new Exception("hide");
            PostTestMessage(hwnd,0x8000+0x21D,0,0x400);
            PostTestMessage(hwnd,0x8000+0x21D,0,0x0202);
            for(int i=0;i<30&&!seen.Contains(DesktopCommand.Show);i++)await Task.Delay(30);
            if(!seen.Contains(DesktopCommand.Show))throw new Exception("tray dispatch");
            shell.Show();
            if(!native.AppWindow.IsVisible)throw new Exception("restore");
        }
        return "hotkey registration, WM_HOTKEY, tray="+shell.TrayAvailable;
    }
#endif
    static void CheckInstaller(string dir)
    {
        using var archive=new MemoryStream();
        using(var zip=new System.IO.Compression.ZipArchive(archive,System.IO.Compression.ZipArchiveMode.Create,true))
            foreach(var name in new[]{"Shiju.exe","Shiju.dll","lib/local.dat","app/Shiju.exe","app/移除便携版.exe"})
            {
                using var writer=new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write("1.5-sample");
            }
        string root=Path.Combine(dir,"test-install");
        void Update(){archive.Position=0;ShijuSetup.Installation.Update(root,archive);}
        void Ensure(string file,string value)
        {
            if(File.ReadAllText(Path.Combine(root,file))!=value)throw new Exception("failed to preserve "+file);
        }
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root,"Shiju.exe"),"1.4");
        File.WriteAllText(Path.Combine(root,"personal.md"),"personal");
        File.WriteAllText(Path.Combine(root,".shiju-install.json"),"""{"Files":["Shiju.exe"],"Directories":[],"Shortcuts":[]}""");
        File.WriteAllText(Path.Combine(root,"Shiju.dll"),"unowned");
        try{Update();throw new Exception("unowned file overwritten");}catch(IOException){}
        Ensure("Shiju.exe","1.4");Ensure("Shiju.dll","unowned");
        File.Delete(Path.Combine(root,"Shiju.dll"));
        Update();
        Ensure("Shiju.exe","1.5-sample");Ensure("lib/local.dat","1.5-sample");Ensure("personal.md","personal");
        using(var held=new FileStream(Path.Combine(root,"Shiju.dll"),FileMode.Open,FileAccess.Read,FileShare.None))
            try{Update();throw new Exception("locked upgrade");}catch(IOException){}
        Ensure("Shiju.exe","1.5-sample");Ensure("personal.md","personal");
        var setup=Path.Combine(dir,"mock-setup.bin");
        var link=Path.Combine(dir,"mock-uninstall.lnk");
        File.WriteAllText(setup,"standalone");
        bool Link(string name,string target){File.WriteAllText(name,target);return true;}
        void Configure(bool updating,Action commit)
        {
            archive.Position=0;
            ShijuSetup.Installation.Configure(root,archive,updating,setup,[],link,Link,commit);
        }
        void Reject()=>throw new IOException("mock registration failure");
        try{Configure(true,Reject);throw new Exception("registration accepted");}catch(IOException e) when(e.Message.StartsWith("mock")){}
        if(File.Exists(link)||File.Exists(Path.Combine(root,"Uninstall.exe")))throw new Exception("rollback uninstall entry");
        Ensure("personal.md","personal");Ensure("Shiju.exe","1.5-sample");
        Configure(true,()=>{});
        Ensure("Uninstall.exe","standalone");
        if(File.ReadAllText(link)!=Path.Combine(root,"Uninstall.exe")||File.Exists(Path.Combine(root,"app","移除便携版.exe")))
            throw new Exception("uninstall path or portable tool");
        try{ShijuSetup.Installation.Uninstall(root,[link],Reject);throw new Exception("unregister accepted");}
        catch(IOException e) when(e.Message.StartsWith("mock")){}
        Ensure("Uninstall.exe","standalone");
        if(!File.Exists(link))throw new Exception("rollback link");
        ShijuSetup.Installation.Uninstall(root,[link]);Ensure("personal.md","personal");
        if(File.Exists(link)||File.Exists(Path.Combine(root,"Uninstall.exe")))throw new Exception("remove link or uninstaller");
        root=Path.Combine(dir,"clean-install");
        Configure(false,()=>{});Ensure("Shiju.dll","1.5-sample");
        ShijuSetup.Installation.Uninstall(root,[link]);
    }
    async Task CheckOrganization()
    {
        var mock=new PlanApiChecks.Mock{Reply="""{"models":[{"slug":"sample","visibility":"list","supported_reasoning_efforts":["low"]}]}"""};
        var fake=new PlanAccount{Client="test",Subject="sample",Access="synthetic-access",Scope=Authorization.Permission,Expires=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+3600};
        using var http=new System.Net.Http.HttpClient(mock);
        PlanLogin.UseFixture(PlanAccounts.Empty().Replace(fake),http);
        cfg.Service=Ai.Chat;cfg.AutoAccount=fake.Key;cfg.ChatAuto=true;cfg.UseThought=false;
        await Ai.Discover(Ai.Chat);
        RefreshService();
        if(!cfg.Automatic||!organize.IsChecked||!Ai.Ready(Ai.Chat))throw new Exception("automatic consent");
        const string raw="""{"title":"测试整理","insight":"启发","tags":["测试","本机","样例"],"background":"样本背景"}""";
        mock.Reply="data: "+JsonSerializer.Serialize(new{type="response.completed",response=new{status="completed",usage=new{total_tokens=21},
            output=new[]{new{type="message",content=new[]{new{type="output_text",text=raw}}}}}})+"\n\n";
        async Task<Note> Capture(string phrase,bool antigravity=false)
        {
            await FillCapture(new(phrase,IsAntigravity:antigravity));idea.Text="PRIVATE_NEVER_SEND";
            if(antigravity){style.SelectedIndex=1;supplement.Text="MANUAL_CONTEXT_ONLY";}
            await Guard(CommitCapture);
            for(int i=0;i<80&&IsOrganizing;i++)await Task.Delay(50);
            return current!.Notes.Single(n=>n.Quote==phrase);
        }
        var complete=await Capture("一次正常的摘录");
        if(complete.Background!="样本背景"||complete.LastService!=Ai.Chat||complete.LastTokens!=21||mock.Sent.Contains("PRIVATE_NEVER_SEND"))
            throw new Exception("automatic result "+complete.State+" "+complete.Error+" calls="+mock.Calls+" status="+status.Text);
        var other=await Capture("Antigravity 模拟摘录",true);
        if(!other.IsAntigravity||other.LastService!=Ai.Chat||other.Background!="样本背景"||
            !mock.Sent.Contains("MANUAL_CONTEXT_ONLY")||mock.Sent.Contains("PRIVATE_NEVER_SEND"))
            throw new Exception("Antigravity auto-arrange");
        mock.Status=System.Net.HttpStatusCode.Unauthorized;
        var failed=await Capture("授权失效仍保留原句");
        if(failed.State!="待整理"||failed.Thought!="PRIVATE_NEVER_SEND"||mock.Calls!=4||cfg.Service!=Ai.Chat)
            throw new Exception("unauthorized fallback "+failed.State+" calls="+mock.Calls);
    }
    async Task CheckAntigravity(string dir)
    {
#if WINDOWS
        if(!WindowsSelection.IsAntigravityProcess("Antigravity")||!WindowsSelection.IsAntigravityProcess("ANTIGRAVITY IDE")||
            WindowsSelection.IsAntigravityProcess("Antigravity Helper")||WindowsSelection.IsAntigravityProcess("Codex"))
            throw new Exception("Antigravity foreground detection");
#elif MACCATALYST
        if(DesktopIntegration.DecodeCapture("2","cQ==") is not { IsAntigravity:true, Quote:"q", IsCodex:false }||
            DesktopIntegration.DecodeCapture("2","") is not { IsAntigravity:true, Quote:"" }||
            !DesktopIntegration.DecodeCapture("1","cQ==").IsCodex)throw new Exception("Mac selection routing");
#endif
        const string id="ad0e6b7e-48b2-4fb5-bc6a-2c542cf59f29",quote="先看每个人的变化。";
        var root=Path.Combine(dir,"sample-logs");
        var logs=Directory.CreateDirectory(Path.Combine(root,"antigravity","brain",id,".system_generated","logs"));
        const string rows="""
        {"step_index":0,"type":"USER_INPUT","source":"USER_EXPLICIT","status":"DONE","content":"EXCLUDE_OLD_TURN"}
        {"step_index":1,"type":"PLANNER_RESPONSE","source":"MODEL","status":"DONE","content":"EXCLUDE_OLD_ANSWER"}
        {"step_index":2,"type":"USER_INPUT","source":"USER_EXPLICIT","status":"DONE","content":"<USER_REQUEST>平均分没变，能说训练对每个人都没用吗？</USER_REQUEST><ADDITIONAL_METADATA>EXCLUDE_META"}
        {"step_index":3,"type":"GENERIC","source":"MODEL","status":"DONE","content":"EXCLUDE_TOOL"}
        {"step_index":4,"type":"PLANNER_RESPONSE","source":"MODEL","status":"DONE","thinking":"EXCLUDE_HIDDEN","content":"先看**每个人**的变化。平均分会把相反的变化藏起来。先看每个人的变化。","created_at":"2026-11-11T12:34:56Z","tool_calls":[{"name":"EXCLUDE_ARGS"}]}
        {"step_index":5,"type":"USER_INPUT","source":"SYSTEM_SDK","status":"DONE","content":"EXCLUDE_SDK"}
        {"step_index":6,"type":"PLANNER_RESPONSE","source":"MODEL","status":"DONE","content":"先看每个人的变化。EXCLUDE_SYNTHETIC"}
        {"step_index":7,"type":"USER_INPUT","source":"USER_EXPLICIT","status":"DONE","content":"EXCLUDE_FUTURE"}
        {"step_index":8,"type":"PLANNER_RESPONSE","source":"MODEL","status":"DONE","content":"先看每个人的变化。","truncated_fields":["content"]}
        {"step_index":9,"type":"PLANNER_RESPONSE","source":"MODEL","status":"RUNNING","content":"先看每个人的变化。"}
        {"partial":
        """;
        File.WriteAllText(Path.Combine(logs.FullName,"transcript.jsonl"),rows);
        List<AntigravityMatch> Match(string q,string thread="")=>AntigravityTranscript.Find(root,thread,q,stop.Token);
        var hits=Match(quote);
        if(hits.Count!=2||hits[0].Step!=2||hits[0].Time==null||hits[0].Start>=hits[1].Start||
            hits[0].Question!="平均分没变，能说训练对每个人都没用吗？"||Match("EXCLUDE_TOOL").Count!=0||
            Match(quote,Guid.NewGuid().ToString()).Count!=0)throw new Exception("transcript filtering");
        try{Match(quote,"../x");throw new Exception("unsafe conversation ID");}catch(IOException){}
        if(cfg.Unified==null)throw new Exception("missing designated library");
        await FillCapture(new("","codex://threads/"+id,IsAntigravity:true));
        if(!IsAgDraft||link.Text!=""||!agPanel.IsVisible||keepRow.IsVisible||sshSource.IsVisible||
           !chatContext.IsVisible||linkField.IsVisible)throw new Exception("Antigravity paste fallback");
        excerpt.Text="小样本中也要保留波动信息。";
        agId.Text=id;project.Text="训练观察";
        await CommitCapture();
        var direct=current!.Notes.Single(n=>n.IsAntigravity);
        if(direct.KeepContext||direct.Link!=""||direct.Origin!=""||MissingSource(direct)||
            ChatLinks.ThreadKey(direct)==ChatLinks.ThreadKey(new Note{ThreadId=id})||!cfg.Unified.Matches(current))
            throw new Exception("Antigravity direct capture");
        await FillCapture(new("改看分布。",IsAntigravity:true));
        const string supplementText="我手动补充的背景";
        agId.Text=id;style.SelectedIndex=1;supplement.Text=supplementText;
        await CommitCapture();
        var manual=current!.Notes.Single(n=>n.Quote=="改看分布。");
        var policy=BackgroundPolicy.From(cfg);
        var evidence=await Shiju.Background.Resolve(manual,policy,null,null);
        if(manual.ProjectId!=direct.ProjectId||!manual.ManualContext||manual.Context!=supplementText||
            evidence.Reply!=supplementText||!Shiju.Background.Prompt(manual,evidence,policy,true).Contains("角色未核实"))
            throw new Exception("Antigravity manual context");
        await FillCapture(new(quote,IsAntigravity:true));
        await CheckPage("antigravity-capture",surface.Content);
        SelectAntigravity(hits[1]);
        excerpt.Text="改过的原句";
        if(agMatch!=null)throw new Exception("stale match");
        excerpt.Text=quote;
        var review=ReviewAntigravity(hits);
        for(int i=0;i<60&&Navigation.ModalStack.Count==0;i++)await Task.Delay(25);
        var sheet=(ContentPage)Navigation.ModalStack.Last();
        await CheckPage("antigravity-turn",sheet.Content);
        Click(Part<Button>(sheet,"UseAntigravityTurn"));
        var accepted=await review;
        if(accepted!=hits[0])throw new Exception("review selection");
        SelectAntigravity(accepted);
        await CommitCapture();
        const string second="平均分会把相反的变化藏起来。";
        await FillCapture(new(second,IsAntigravity:true));
        SelectAntigravity(Match(second,id).Single());
        await CommitCapture();
        using var opened=await cfg.Unified.Open();
        var pair=opened.Notes.Where(n=>n.IsAntigravity&&n.FullTurn).ToArray();
        if(pair.Length!=2||!TurnContexts.SameTurn(pair[0],pair[1])||pair[0].ContextRef==""||
            pair[0].ContextRef!=pair[1].ContextRef||pair[0].ContextPart!=pair[1].ContextPart||
            pair.Any(n=>n.ContextUnavailable||n.ProjectId!=direct.ProjectId||n.Link!="")||
            !pair.Any(n=>n.Quote==quote)||BuildTurnHighlights(pair[0].Context,pair[0],pair).Count!=2)
            throw new Exception("Antigravity shared turn round trip");
        var bound=pair[0];
        var read=await Shiju.Background.Resolve(bound,policy,null,null);
        var prompt=Shiju.Background.Prompt(bound,read,policy,true);
        if(read.History.Length!=0||!prompt.Contains(bound.Question)||!prompt.Contains(second)||prompt.Contains("EXCLUDE_")||
            prompt.Contains(id)||prompt.Contains("step_index")||prompt.Contains("thinking"))throw new Exception("Antigravity payload");
        var other=bound.Copy();other.SourceKind="codex";
        if(TurnContexts.Id(bound)==TurnContexts.Id(other)||TurnContexts.SameTurn(bound,other))throw new Exception("turn namespace");
    }
    async Task CheckBrowser(string dir)
    {
        var path=Path.Combine(dir,"reading");
        var book=new Vault(path,":memory:");
        var a=book.GetOrCreate("论文研究");
        var b=book.GetOrCreate("研究方法");
        var c=book.GetOrCreate("随手记");
        var today=DateTimeOffset.Now;
        var first=new Note{Title="让消融实验排除替代解释",Quote="一个好的消融实验，应该能够排除另一种合理的机制解释。",
            Thought="重新设计实验三。增加参数量相近的对照组，看看性能提升是否真的来自新模块。",Created=today,Starred=true,
            Tags=["实验设计","因果分析","消融实验"],Background="讨论模型改进时，新增模块同时增加了参数量。当前实验能说明性能有所提升，但还无法区分结构与容量各自的贡献。",
            Insight="保留变量，替换目标机制，观察增益能否复现。",ProjectId=a.Id,State="已整理",LastService=Ai.Chat,LastTokens=958,
            ThreadId=Guid.NewGuid().ToString(),TurnId="turn-1",ItemId="item-1",ReplyTime=today.AddMinutes(-3),
            Question="怎样设计有说服力的消融实验？",ChatTitle="怎样设计有说服力的消融实验",Context="控制变量后再比较结果。"};
        var second=new Note{ProjectId=a.Id,Created=today.AddDays(-1),Title="边界条件也是研究结果",Quote="补一组低样本量实验。",Tags=["实验设计","边界条件"],State="待整理",
            ThreadId=first.ThreadId,TurnId=first.TurnId,ItemId=first.ItemId};
        var answer=first.Quote+"\n\n先用一个参数量接近的模块替换原模块，让两次实验只改变待研究的机制。观察增益能否复现。\n\n"+second.Quote+
            "如果效果只出现在样本充足时，这个边界条件本身就值得记录。";
        foreach(var note in new[]{first,second})
        {
            int at=answer.IndexOf(note.Quote,StringComparison.Ordinal);
            if(!TurnAnchor.Attach(note,first.Question,answer,at,note.Quote.Length,0))throw new Exception("attach reader example");
            book.Save(note);
        }
        var overlap=first.Copy();overlap.Id="overlap";overlap.Quote=answer.Substring(4,first.QuoteLength+5);
        overlap.QuoteStart=4;overlap.QuoteLength=overlap.Quote.Length;
        var hidden=second.Copy();hidden.Id="removed";hidden.Deleted=true;
        var ranges=BuildTurnHighlights(answer,first,[first,overlap,second,hidden]);
        if(ranges.Count!=3||ranges[0].NoteId!=first.Id||ranges[0].Length!=first.QuoteLength||ranges[1].Start!=first.QuoteLength||
           ranges[2].NoteId!=second.Id||ranges[2].Current)throw new Exception("overlap handling");
        var stale=second.Copy();stale.Context=answer+" (changed)";stale.Id="stale";stale.QuoteStart=1;
        if(BuildTurnHighlights(answer,first,[stale]).Last().Start!=second.QuoteStart)throw new Exception("version skew");
        book.Save(new Note{ProjectId=b.Id,Created=today.AddDays(-3),Title="从反例开始写假设",Quote="先写什么会让自己的假设不成立。",Tags=["因果分析"]});
        book.Save(new Note{ProjectId=c.Id,Created=today.AddDays(-4),Title="给旧问题留一扇窗",Quote="周末复盘时再看一遍。"});
        book.Save(new Note{ProjectId=b.Id,Created=today.AddDays(-8),Title="如何阅读一张结果表",Quote="整理不同论文的对照标准。"});
        cfg.VaultPath=path;
        ResetFilter();selected=first.Id;Adopt(book,new Shelf(path));Show(0);
        SetStatus("本机资料库    ·    5 条摘录");
        await Task.Delay(350);
        if(counter.Text!="5 条"||selected!=first.Id||cards.Children.Count!=5||reader.Content==null)throw new Exception("library");
#if WINDOWS
        var root=(Microsoft.UI.Xaml.FrameworkElement)host.Handler!.PlatformView!;
        var parent=(Microsoft.UI.Xaml.FrameworkElement)browser!.Handler!.PlatformView!;
        if(parent.KeyboardAcceleratorPlacementMode!=Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden||
           parent.KeyboardAccelerators.Count!=2)throw new Exception("unexpected keyboard hint or missing shortcuts");
        var originalNav=navigation.Children[0];var originalCard=cards.Children[0];
        var originalReader=reader.Content;
        var elapsed=new List<double>();
        foreach(int index in new[]{1,2,0,3,0,1,2,0})
        {
            var row=(Border)navigation.Children[index];
            var button=(Button)((Grid)row.Content!).Children[1];
            if(button.Width<90||button.Height<22)throw new Exception("inactive hit area "+button.Width+"x"+button.Height);
            var clock=Stopwatch.StartNew();
            ((Microsoft.Maui.IButton)button).Clicked();
            root.UpdateLayout();
            elapsed.Add(clock.Elapsed.TotalMilliseconds);
            if(filterKey!=new[]{"all","recent","star","pending"}[index])throw new Exception("sidebar selection");
            if(index==1&&elapsed.Count==1&&!ReferenceEquals(originalReader,reader.Content))throw new Exception("rebuilt identical details");
            for(int i=0;i<100&&!reader.IsEnabled;i++)await Task.Delay(10);
            root.UpdateLayout();
            if(!reader.IsEnabled||displayedNote?.Id!=selected)throw new Exception("deferred detail selection");
            elapsed.Add(clock.Elapsed.TotalMilliseconds);
            await Task.Delay(30);
        }
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"navigation.log"),string.Join(", ",elapsed.Select(ms=>ms.ToString("F1"))));
        if(!ReferenceEquals(originalNav,navigation.Children[0])||!ReferenceEquals(originalCard,cards.Children[0]))throw new Exception("navigation row recreation");
        if(Environment.GetEnvironmentVariable("SHIJU_CHECK_RENDER")=="1")
        {
            await Task.Delay(200);
            await SaveBrowserImage("library.png");
            var actions=Descendants(browser).OfType<ActionButton>().ToArray();
            var expand=actions.Single(x=>x.Text=="展开本轮问答");
            foreach(var name in new[]{"设置","存储与同步","展开本轮问答"})
            {
                var button=actions.First(x=>x.Text==name);
                var original=button.BackgroundColor;
                button.Point(true);
                var hover=button.BackgroundColor;
                if(original.Equals(hover))throw new Exception("hover "+name);
                ((Microsoft.Maui.IButton)button).Pressed();
                if(hover.Equals(button.BackgroundColor))throw new Exception("press "+name);
                ((Microsoft.Maui.IButton)button).Released();
                button.Point(false);
                if(!original.Equals(button.BackgroundColor))throw new Exception("leave "+name);
                button.IsEnabled=false;button.Point(true);
                if(!original.Equals(button.BackgroundColor))throw new Exception("disabled "+name);
                button.IsEnabled=true;
            }
            var sample=actions.First(x=>x.Text=="存储与同步");
            var native=(Microsoft.UI.Xaml.Controls.Button)sample.Handler!.PlatformView!;
            sample.Point(true);
            Microsoft.UI.Xaml.VisualStateManager.GoToState(native,"PointerOver",false);
            await Task.Delay(160);
            await SaveBrowserImage("hover.png");
            Microsoft.UI.Xaml.VisualStateManager.GoToState(native,"Normal",false);
            sample.Point(false);
            ((Microsoft.Maui.IButton)expand).Clicked();
            await Task.Delay(160);
            await reader.ScrollToAsync(expand,ScrollToPosition.Center,false);
            await Task.Delay(240);
            await SaveBrowserImage("turn.png");
        }
#endif
        Filter("recent");if(counter.Text!="4 条")throw new Exception("recent");
        Filter("star");if(selected!=first.Id||counter.Text!="1 条")throw new Exception("star");
        Filter("p:"+a.Id);if(counter.Text!="2 条")throw new Exception("project");
        search.Text="边界";if(counter.Text!="2 条")throw new Exception("search across shared answer");
        search.Text="消融实验排除";if(counter.Text!="1 条")throw new Exception("search title");
        // A native loading failure otherwise silently switches Find to the in-memory scan.
        if(!book.Search.Indexed)throw new Exception("SQLite FTS5 index unavailable after search");
        Filter("t:因果分析");if(counter.Text!="2 条")throw new Exception("tag");
        Filter("pending");if(counter.Text!="1 条")throw new Exception("pending");
        Filter("missing");if(counter.Text!="3 条")throw new Exception("missing");
        var moved=first.Copy();moved.Deleted=true;book.Save(moved);
        Filter("trash");if(selected!=first.Id||counter.Text!="1 条")throw new Exception("trash");
        moved.Deleted=false;book.Save(moved);
        ResetFilter();SelectNote(first.Id);if(counter.Text!="5 条"||selected!=first.Id)throw new Exception("restore");
        await CheckPreview(book.Notes.Single(n=>n.Id==first.Id));
    }
    static IEnumerable<Element> Descendants(Element root)
    {
        yield return root;
        if(root is Microsoft.Maui.IVisualTreeElement visual)
            foreach(var child in visual.GetVisualChildren().OfType<Element>())
                foreach(var element in Descendants(child))yield return element;
    }
    static T Part<T>(Element parent,string id) where T:Element=>
        Descendants(parent).OfType<T>().Single(v=>v.AutomationId==id);
    static void Click(Button button)=>((Microsoft.Maui.IButton)button).Clicked();
    static bool RenderCheck=>Environment.GetEnvironmentVariable("SHIJU_CHECK_RENDER")=="1";
    async Task CheckPage(string name,View? view=null)
    {
#if WINDOWS
        if(RenderCheck){await Task.Delay(245);await SaveBrowserImage(name+".png",view);}
#else
        await Task.CompletedTask;
#endif
    }
    async Task CheckPreferences()
    {
        library.ItemsSource=new[]{new Shelf("研究笔记")};
        library.SelectedIndex=0;
        SetStatus("本机资料库    ·    0 条摘录");
        await CheckPage("settings");
        SelectSettingsSection(1);await CheckPage("settings-ai");
        SelectSettingsSection(2);await CheckPage("settings-context");
        var editor=Descendants(surface).OfType<Editor>().Single();
        string original=cfg.BackgroundPrompt;
        Click(Descendants(surface).OfType<Button>().Single(b=>b.Text=="试用推荐词"));
        if(!editor.Text.StartsWith("为摘录")||cfg.BackgroundPrompt!=original)throw new Exception("trial prompt");
        editor.Text="上下文草稿";
        SelectSettingsSection(3);SelectSettingsSection(2);
        if(!Descendants(surface).Contains(editor)||editor.Text!="上下文草稿")throw new Exception("settings draft");
        SelectSettingsSection(0);
        SetStatus("本机资料库    ·    0 条摘录");
        Show(4);await CheckPage("guide");
        Click(Part<Button>(surface,"GuideNext"));await CheckPage("guide-turn");
        Click(Part<Button>(surface,"GuideExample"));
        if(!Descendants(surface).OfType<Label>().Any(x=>x.Text=="当前摘录  1 / 2"))throw new Exception("guide example");
        Click(Part<Button>(surface,"GuideStep3"));await CheckPage("guide-preview");
        Click(Part<Button>(surface,"GuideStep4"));await CheckPage("guide-storage");
        Click(Part<Button>(surface,"GuideNext"));
        if(activeTab!=0)throw new Exception("guide exit");
        RebuildShelves();
    }
    async Task CheckPreview(Note original)
    {
        var mock=new PlanApiChecks.Mock{Reply="""{"models":[{"slug":"sample","visibility":"list","supported_reasoning_efforts":["low"]}]}"""};
        var fake=new PlanAccount{Client="test",Subject="sample",Access="synthetic-access",Scope=Authorization.Permission,Expires=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+3600};
        using var http=new System.Net.Http.HttpClient(mock);
        PlanLogin.UseFixture(PlanAccounts.Empty().Replace(fake),http);
        cfg.Service=Ai.Chat;cfg.AutoAccount=fake.Key;cfg.ChatAuto=true;cfg.UseThought=false;
        await Ai.Discover(Ai.Chat);
        int calls=mock.Calls;
        const string background="加入新模块后，模型的得分提高了，参数量也随之增加。只和原模型比较，还分不清增益来自新结构，还是更大的模型本身就有优势。";
        var raw=JsonSerializer.Serialize(new{background});
        mock.Reply="data: "+JsonSerializer.Serialize(new{type="response.completed",response=new{status="completed",usage=new{total_tokens=312},
            output=new[]{new{type="message",content=new[]{new{type="output_text",text=raw}}}}}})+"\n\n";
        var edit=original.Copy();
        var saved=BackgroundPolicy.From(cfg);
        var before=edit.Background;
        host.IsEnabled=false;
        try
        {
            if(await CheckBackgroundPreview(edit,sheet=>{
                Click(Part<Button>(sheet,"PreviewCancel"));
                return Task.CompletedTask;
            })||edit.Background!=before||mock.Calls!=calls)throw new Exception("cancel preview");
            bool ok=await CheckBackgroundPreview(edit,async sheet=>{
                var material=Part<Editor>(sheet,"PreviewPayload");
                var output=Part<Editor>(sheet,"PreviewResult");
                var thought=Part<CheckBox>(sheet,"PreviewThought");
                var generate=Part<Button>(sheet,"PreviewGenerate");
                var apply=Part<Button>(sheet,"PreviewApply");
                var rounds=Part<Picker>(sheet,"PreviewRounds");
                if(!generate.IsEnabled||apply.IsEnabled||!material.Text.Contains(edit.Quote)||material.Text.Contains(edit.Thought))
                    throw new Exception("initial payload");
                var inspect=Part<Button>(sheet,"PreviewInspect");
                Click(inspect);
                if(!material.IsVisible||!material.IsReadOnly)throw new Exception("inspect request");
                await CheckPage("materials",sheet.Content);
                Click(inspect);
                if(material.IsVisible)throw new Exception("return to preferences");
                Click(Part<Button>(sheet,"PreviewRecommend"));
                thought.IsChecked=true;
                if(!material.Text.Contains("为摘录补写")||!material.Text.Contains(edit.Thought))throw new Exception("trial payload");
                Click(Part<Button>(sheet,"PreviewRestore"));
                if(thought.IsChecked||material.Text.Contains("为摘录补写"))throw new Exception("restore preview");
                rounds.SelectedIndex=rounds.SelectedIndex==0?1:0;
                if(generate.IsEnabled||material.Text!="")throw new Exception("stale payload");
                Click(Part<Button>(sheet,"PreviewRead"));
                if(mock.Calls!=calls||!generate.IsEnabled)throw new Exception("unexpected generation");
                Click(generate);
                for(int i=0;i<120&&!apply.IsEnabled;i++)await Task.Delay(30);
                await CheckPage("preview",sheet.Content);
                if(output.Text!=background||!apply.IsEnabled||mock.Calls!=calls+1||mock.Sent.Contains(edit.Thought))
                    throw new Exception($"preview result text={output.Text==background}, apply={apply.IsEnabled}, calls={mock.Calls}, thought={mock.Sent.Contains(edit.Thought)}");
                output.Text="手动修订。";
                thought.IsChecked=true;
                if(apply.IsEnabled)throw new Exception("stale preview");
                thought.IsChecked=false;
                if(!apply.IsEnabled)throw new Exception("preview reuse");
                Click(apply);
            });
            if(!ok||edit.Background!="手动修订。"||edit.LastTokens!=312||edit.Thought!=original.Thought||
                edit.Insight!=original.Insight||!edit.Tags.SequenceEqual(original.Tags)||original.Background!=before||
                saved!=BackgroundPolicy.From(cfg))throw new Exception("apply edited draft");
            var manual=original.Copy();
            manual.SourceKind="chatgpt";manual.Context="补充的手动材料。";
            if(await CheckBackgroundPreview(manual,sheet=>{
                if(Descendants(sheet).OfType<Picker>().Any(p=>p.AutomationId=="PreviewRounds")||
                    !Part<Editor>(sheet,"PreviewPayload").Text.Contains(manual.Context))throw new Exception("manual context");
                Click(Part<Button>(sheet,"PreviewCancel"));
                return Task.CompletedTask;
            })||mock.Calls!=calls+1)throw new Exception("manual preview");
        }
        finally{host.IsEnabled=true;}
    }
#if WINDOWS
    async Task SaveBrowserImage(string name,View? view=null)
    {
        // Render only this test app's synthetic page, never capture the desktop.
        var renderer=new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
        var root=(Microsoft.UI.Xaml.FrameworkElement)(view??host).Handler!.PlatformView!;
        await renderer.RenderAsync(root,(int)root.ActualWidth,(int)root.ActualHeight);
        var pixels=await renderer.GetPixelsAsync();
        var data=new byte[pixels.Length];
        using(var read=Windows.Storage.Streams.DataReader.FromBuffer(pixels))read.ReadBytes(data);
        using var buffer=new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var encoder=await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId,buffer);
        encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
            (uint)renderer.PixelWidth,(uint)renderer.PixelHeight,96,96,data);
        await encoder.FlushAsync();buffer.Seek(0);
        var png=new byte[buffer.Size];
        using var reader=new Windows.Storage.Streams.DataReader(buffer.GetInputStreamAt(0));
        await reader.LoadAsync((uint)buffer.Size);reader.ReadBytes(png);
        File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory,name),png);
    }
#endif
    async Task RunDesktopChecks()
    {
        var dir=Path.Combine(AppContext.BaseDirectory,"example-"+Guid.NewGuid().ToString("N"));
        var report=Path.Combine(AppContext.BaseDirectory,"check.log");
        try
        {
            File.WriteAllText(report,"Starting");
            // Check the engine loaded by the packaged app, not the OS SQLite or NuGet version.
            string sqliteVersion;
            using(var connection=new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:;Pooling=False"))
            {
                connection.Open();
                sqliteVersion=connection.ServerVersion;
                if(!Version.TryParse(sqliteVersion,out var engine)||engine<new Version(3,50,2))
                    throw new Exception("SQLite "+sqliteVersion+" does not meet the CVE-2025-6965 fix level");
            }
            await Task.Run(AuthorizationChecks.Run);
            await Task.Run(PlanApiChecks.Run);
            Directory.CreateDirectory(dir);
            await TransferChecks.Run(dir);
            string check="SQLite "+sqliteVersion+" FTS5, offline OAuth, streaming, auto-arrange + failure retention, installer, transfer, conflicts";
#if WINDOWS
            CheckInstaller(dir);
            string file=Path.Combine(dir,"test.dpapi");
            var account=new PlanAccount{Client="local-test",Subject="test",Access="synthetic",Scope=Authorization.Permission};
            var accountSet=PlanAccounts.Empty().Replace(account);
            accountSet.Save(file);
            if(PlanAccounts.Read(file).Current?.Key!=account.Key||File.ReadAllText(file).Contains("synthetic"))throw new Exception("DPAPI");
            check+=", DPAPI, "+await PlatformCheck();
#endif
            cfg=Settings.Parse("""{"Service":"chatgpt","AutoAI":true,"ChatAuto":true,"AutoAccount":"unavailable","Hotkey":"Ctrl+Alt+Y","Servers":[{"Alias":"ResearchBox","Folder":"~/notes"}]}""");
            if(cfg.Automatic||cfg.Servers.Count!=1||cfg.Hotkey!="Ctrl+Alt+Y")throw new Exception("legacy preferences");
            cfg.VaultPath=Path.Combine(dir,"notes");
            RebuildShelves();SetupBrowser();composer=Compose();
            await Inspect(new Shelf(cfg.VaultPath),true);
            Show(3);
            await Task.Delay(220);
            if(organize.IsChecked||organize.IsEnabled)throw new Exception("no consent for another account");
            await CheckPreferences();
            await FillCapture(new("控制模型容量有助于理解机制。","https://chatgpt.com/c/sample?discard=yes"));
            if(activeTab!=1||excerpt.Text==""||origin.SelectedIndex!=0)throw new Exception("capture routing");
            project.Text="研究方法";
            await CommitCapture();
            var first=current!.Notes.Single();
            if(first.Context!=""||first.ChatUri.Contains('?'))throw new Exception("direct");
            Show(1);
            excerpt.Text="加入参数匹配的对照组。";style.SelectedIndex=1;
            supplement.Text="如何分离结构和容量的贡献？";link.Text="https://chatgpt.com/c/sample";
            await CommitCapture();
            if(current!.Notes.Count!=2||current.Notes.Any(x=>x.ProjectId!=first.ProjectId)||current.Notes.All(x=>x.Context==""))
                throw new Exception("context and project");
            await Task.Delay(120);
            var source=current;
            cfg.Unified=new Shelf(Path.Combine(dir,"central"));
            using var target=await cfg.Unified.Open(true);
            RebuildShelves();Show(2);
            await Task.Delay(120);
            await Transfer.Preview(source,target,true).ExecuteAsync();
            if(target.Notes.Count!=2)throw new Exception("migration");
            await FillCapture(new("本机 Codex 摘录","",true));
            if(origin.SelectedIndex!=1)throw new Exception("local source");
            await CommitCapture();
            await FillCapture(new("模拟远程摘录","codex://threads/"+Guid.NewGuid().ToString()+"?hostId=ssh:UnconfiguredHost"));
            if(origin.SelectedIndex!=2||OriginAlias()!="")throw new Exception("remote origin must be confirmed");
            ResetDraft();
            if(current!.Notes.Count!=3||!cfg.Unified.Matches(current))throw new Exception("routing");
            await CheckAntigravity(dir);
            check+=", Antigravity direct + manual + transcript + storage + AI projection";
            await CheckOrganization();
            await CheckBrowser(dir);
            check+=", filters, projects, tags, search, trash, trial prompt, guide navigation, background preview, cancel + edit";
            await Task.Delay(150);
            File.WriteAllText(report,"OK  "+check+", MAUI preferences, guide, direct excerpt, context, project, storage, migration, designated save");
        }
        catch(Exception e){File.WriteAllText(report,e.ToString());}
        finally
        {
            current?.Dispose();current=null;
            if(Path.GetDirectoryName(dir)==Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)&&
                Path.GetFileName(dir).StartsWith("example-")&&Directory.Exists(dir))Directory.Delete(dir,true);
            Microsoft.Maui.Controls.Application.Current?.Quit();
        }
    }
}
#endif
