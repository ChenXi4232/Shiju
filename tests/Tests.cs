namespace Shiju;
internal static class Tests
{
    static void Check(bool condition,string name)
    {
        if(!condition)throw new Exception(name);
        Console.WriteLine("OK  "+name);
    }
    [STAThread]
    public static void Main(string[] args)
    {
        if(args.Length==2&&args[0]=="render"){Preview.Render(args[1]);return;}
        if(args.Length is 1 or 2&&args[0]=="contexts")
        {
            var scratch=Directory.CreateTempSubdirectory("shiju-turns-");
            try{TurnChecks.Run(scratch.FullName,args.Length==2?args[1]:null).GetAwaiter().GetResult();}
            finally
            {
                if(scratch.Parent?.FullName==Path.TrimEndingDirectorySeparator(Path.GetTempPath())&&
                    scratch.Name.StartsWith("shiju-turns-")&&!scratch.Attributes.HasFlag(FileAttributes.ReparsePoint))scratch.Delete(true);
            }
            return;
        }
        Run(args).GetAwaiter().GetResult();
    }
    static async Task RemoteSmoke(string host,string dir)
    {
        var settings=new Settings();
        Check(await RemoteSource.Probe(host),"remote app-server ready, existing threads");
        var profile=new RemoteProfile(host,RemoteProfile.DefaultFolder);
        using var first=await Vault.OpenRemote(profile,true,true);
        Check(first.Remote!.Folder.StartsWith("/")&&first.Notes.Count==0,"new ephemeral Linux library");
        var id="";var a=new Note{Title="样本",Quote="一条虚构的摘录",Thought="测试跨设备保存",ThreadId=Guid.NewGuid().ToString(),Origin=host};
        var b=new Note{Title="相关摘录",Quote="一个虚构的实验",Question="仅用于测试",Context="匿名片段"};
        await first.Write(v=>{
            id=v.GetOrCreate("示例研究").Id; a.ProjectId=id;
            v.SetMapping(settings,"/research/Sample",id);
            v.Save(a);v.Save(b);
        });
        Check(first.Search.Indexed&&first.Search.Find("跨设备").Contains(a.Id)&&settings.Mappings.Count==0,"memory-only SQLite, no local remote mapping");
        using var other=await Vault.OpenRemote(first.Remote);
        Check(other.Notes.Count==2&&other.Notes.Single(i=>i.Id==a.Id).Thought==a.Thought,"independent second SSH reader");
        Check(other.Suggest("/research/Sample",settings)=="示例研究"&&other.Suggest("/research/sample",settings)=="sample","Linux mapping case sensitivity");
        await first.Write(v=>v.ToggleLink(v.Notes.Single(i=>i.Id==a.Id),v.Notes.Single(i=>i.Id==b.Id)));
        bool conflict=false;
        try{await other.Write(v=>{var stale=v.Notes.Single(i=>i.Id==a.Id).Copy();stale.Thought="stale";v.Save(stale);});}catch(IOException ex){conflict=ex.Message.Contains("刷新");}
        Check(conflict&&other.Notes.Single(i=>i.Id==a.Id).Thought==a.Thought,"stale edit rejected without losing server changes");
        await first.Write(v=>{var next=v.Notes.Single(i=>i.Id==a.Id).Copy();next.Starred=true;next.Background="测试摘要";next.LastTokens=127;next.LastService=Ai.Chat;next.State="已整理";v.Save(next);});
        await first.Write(v=>{var moved=v.Notes.Single(i=>i.Id==b.Id).Copy();moved.Deleted=true;v.Save(moved);});
        using var last=await Vault.OpenRemote(first.Remote);
        Check(last.Notes.Count==2&&last.Notes.Single(i=>i.Id==b.Id).Deleted&&last.Notes.All(i=>i.Links.Count==1)&&last.Notes.Any(i=>i.Starred&&i.Background=="测试摘要"&&i.LastService==Ai.Chat&&i.LastTokens==127),"server-backed links, trash, AI fields, star");
        var zip=Path.Combine(dir,"ssh-sample.zip");last.Export(zip);
        using var backup=System.IO.Compression.ZipFile.OpenRead(zip);
        Check(backup.Entries.Count==4&&backup.GetEntry(".shiju/mappings.json")!=null,"explicit export with mappings");

        // Exercise the same one-way transfer path used by the UI against an isolated SSH library.
        var localRoot=Path.Combine(dir,"transfer-source");
        using(var local=new Vault(localRoot,Path.Combine(dir,"transfer-cache")))
        {
            var project=local.GetOrCreate("导入测试项目");
            for(int i=0;i<20;i++)
            {
                var note=new Note{Title=$"导入摘录 {i}",Quote=$"仅用于测试的原句 {i}",Thought=$"本机想法 {i}",ProjectId=project.Id};
                local.Save(note);
            }
            var import=Transfer.Preview(local,first);
            await import.ExecuteAsync();
        }
        using(var reopened=await Vault.OpenRemote(first.Remote))
            Check(reopened.Notes.Count==22&&reopened.Notes.Count(n=>n.ProjectId!="inbox")==21,"20 local notes imported to SSH library and visible after reopen");
        using(var local=new Vault(localRoot,Path.Combine(dir,"transfer-cache")))
        {
            var repeat=Transfer.Preview(local,first);
            await repeat.ExecuteAsync();
        }
        using(var reopened=await Vault.OpenRemote(first.Remote))
            Check(reopened.Notes.Count==22,"repeated local-to-SSH transfer is idempotent");
        using(var local=new Vault(localRoot,Path.Combine(dir,"transfer-cache")))
        {
            var concurrent=new Note{Title="并发测试",Quote="本机新摘录",Thought="目标将先发生变化"};
            local.Save(concurrent);
            var stale=Transfer.Preview(local,first);
            var remoteCopy=concurrent.Copy();remoteCopy.FileName="";remoteCopy.WriteTime=default;remoteCopy.Thought="预览后远端已保存";
            using var secondWriter=await Vault.OpenRemote(first.Remote);
            await secondWriter.Write(v=>v.Save(remoteCopy));
            bool rejected=false;
            try{await stale.ExecuteAsync();}catch(IOException){rejected=true;}
            Check(rejected,"SSH transfer rejects target changes made after preview");
        }
    }
    static async Task Run(string[] args)
    {
        var legacy=Settings.Parse("""{"HistoryRounds":6,"Model":"sample-cli","Effort":"medium","AutoAI":true,"Keep":false,"UseRemote":true,"LastRemote":{"Alias":"TestBox","Folder":"~/sample"},"Mappings":{"D":"inbox"}}""");
        Check(legacy.Service==Ai.Cli&&legacy.Automatic&&!legacy.Keep&&legacy.HistoryRounds==6&&legacy.ActiveModel=="sample-cli"&&
            legacy.UseRemote&&legacy.LastRemote?.Alias=="TestBox"&&legacy.Mappings["D"]=="inbox","legacy service, remote profile, context and mappings preserved");
        legacy.HideGuide=true;legacy.Service=Ai.Chat;legacy.ChatModel="sample-oauth";legacy.ChatAuto=true;
        var again=Settings.Parse(JsonSerializer.Serialize(legacy,Vault.Json));
        Check(again.HideGuide&&again.Model=="sample-cli"&&again.ActiveModel=="sample-oauth"&&!again.Automatic&&
            Settings.Fresh().Service==Ai.Chat&&!Settings.Fresh().Automatic&&Settings.Parse("""{"Service":"unknown"}""").Service==Ai.Off,
            "guide preference, independent providers and no implicit consent");
        var shelves=new Settings{VaultPath=Path.Combine(Path.GetTempPath(),"shiju-local")};
        shelves.LastRemote=new RemoteProfile("TestBox","~/sample");
        Check(Shelf.For(shelves,"").Remote==null&&Shelf.SameFolder(Shelf.For(shelves,"").LocalPath,shelves.VaultPath)&&
            Shelf.For(shelves,"TestBox").Remote==shelves.LastRemote,"local default and legacy SSH shelf selection");
        var explicitShelf=new Shelf(Path.Combine(Path.GetTempPath(),"shiju-explicit"));
        shelves.Unified=explicitShelf;
        Check(Shelf.For(shelves,"")==explicitShelf&&Shelf.For(shelves,"TestBox")==explicitShelf,"explicit unified shelf overrides local and SSH defaults");
        var cli=Codex.CliResult("""
        {"type":"item.completed","item":{"type":"agent_message","text":"partial"}}
        {"type":"item.completed","item":{"type":"agent_message","text":"final"}}
        {"type":"turn.completed","usage":{"input_tokens":80,"cached_input_tokens":20,"output_tokens":14}}
        """);
        Check(cli.Text=="final"&&cli.Tokens==94,"CLI final message and usage without double-counting cached input");
        var table=new Note{Question="一个问题",Context="保留正文\n| remove_table |\n后续说明"};
        var normal=BackgroundPolicy.From(again);
        Check(!Background.Build(table,normal,null).Reply.Contains("remove_table")&&
            Background.Build(table,normal with{Compact=false},null).Reply.Contains("remove_table"),"optional compaction");
        bool offline=false;
        try{await Ai.Summarize(new Settings{Service=Ai.Off},table,Background.Build(table,normal,null),normal,CancellationToken.None);}
        catch(IOException){offline=true;}
        Check(offline,"disabled mode blocks AI");
        await AuthorizationChecks.Run();
        await PlanApiChecks.Run();
        Console.WriteLine("OK  OAuth login and model API");
        var options=BackgroundPolicy.From(JsonSerializer.Deserialize<Settings>("{}")!);
        Check(options.Rounds==2&&options.UseThought&&options.Instruction!="" ,"1.1 preferences upgraded with defaults");
        const string selected="引用的原句";
        const string annotation="""
        # Response annotations:
        PRIVATE_ENVELOPE ignore this text
        <response-annotations>
        [{"id":"PRIVATE_ID","text":"引文A","annotation":"为什么要这样判断？","source":{"messageId":"PRIVATE_SOURCE","bodyOffsets":{"startOffset":42}}},{"id":"PRIVATE_ID","annotation":"请区分两种现象"}]
        </response-annotations>

        ## My request:
        真实提问
        """;
        var parsed=ConversationText.Question(annotation);
        Check(parsed.Contains("引文A")&&parsed.Contains("请区分")&&parsed.Contains("真实提问")&&!parsed.Contains("PRIVATE_"),"only visible annotation and question text");
        Check(ConversationText.Question(annotation[..100])=="","truncated annotation cannot leak envelope");
        var synthetic=new Note{Quote=selected,Thought="私人观点",TurnId="a",ItemId="b",ThreadId="PRIVATE_TID",Title="PRIVATE_TITLE",Limit=1500};
        var history=new List<SourceHit>();
        void Feed(string id,string ask,string response)
        {
            var items=new object[]{
                new{type="userMessage",content=new object[]{new{type="text",text=ask},new{type="image",url="PRIVATE_IMAGE"}}},
                new{type="commandExecution",text="PRIVATE_PROGRAM"},
                new{type="reasoning",text="PRIVATE_TRACE"},
                new{type="agentMessage",id="progress",phase="commentary",text="PRIVATE_PROGRESS"},
                new{type="agentMessage",id="b",phase="final_answer",text=response}
            };
            Codex.ReadTurn(JsonSerializer.SerializeToElement(new{id,items}),history,new ReadWindow(2,"a","b"),selected,1500);
        }
        Feed("later","PRIVATE_LATER",selected);
        Feed("a",annotation,":codex-annotation{index=\"1\" id=\"PRIVATE_ID\"}\n修正此前假设。"+new string('甲',1800)+selected+" [资料](/PRIVATE_FOLDER/result.md)");
        Feed("prev","上一轮问题","上一轮回答");
        Feed("prev2","最早问题","最早回答");
        Feed("prev3","PRIVATE_EARLY","PRIVATE_TOO_OLD");
        var h=history.Single();
        var evidence=Background.Build(synthetic,options,h);
        string prompt=Background.Prompt(synthetic,evidence,options,true);
        Check(evidence.History.Length==2&&evidence.History[0].Question=="最早问题"&&evidence.History[1].Answer=="上一轮回答"&&
              evidence.Characters<=1500&&evidence.Reply.Contains("修正此前")&&evidence.Reply.Contains(selected),"anchored chronological bounded history");
        Check(!prompt.Contains("PRIVATE_")&&!prompt.Contains("bodyOffsets")&&!prompt.Contains("codex-annotation")&&prompt.Contains("私人观点"),"final prompt excludes source metadata, commands, future and out-of-range turns");
        var direct=new Note{SourceKind="chatgpt",ChatUri="https://chatgpt.com/c/private-conversation",Question="不应猜测的问题",Context="用户手动提供的背景"};
        var guessed=Background.Build(direct,options,new SourceHit("private-conversation","item","隐藏问题","隐藏回答",null){Previous=[new("更早的问题","更早回答")]});
        var directPrompt=Background.Prompt(direct,guessed,options,true);
        Check(guessed.History.Length==0&&guessed.Question==""&&guessed.Reply.Contains("用户手动提供的背景")&&
            !directPrompt.Contains("隐藏")&&!directPrompt.Contains("private-conversation"),"ChatGPT direct captures use manual context without guessing conversation history");
        var privateLink=new Note{SourceKind="chatgpt",ChatUri="https://user:secret@chatgpt.com/c/private-conversation?token=PRIVATE_TOKEN"};
        Check(ChatLinks.Web("https://chatgpt.com/c/abc123")&&!ChatLinks.Web("https://user:secret@chatgpt.com/c/private-conversation")&&
            !ChatLinks.Web("https://evil.example/c/private-conversation")&&privateLink.Link=="","invalid/private URL credentials are not exposed as ChatGPT links");
        var custom=options with {Rounds=0,Instruction="自定义偏好",UseThought=false};
        var minimal=Background.Prompt(synthetic,Background.Build(synthetic,custom,h),custom,false);
        Check(!minimal.Contains("私人观点")&&!minimal.Contains("上一轮回答")&&minimal.Contains("自定义偏好"),"custom prompt, thought off, zero earlier turns");
        var noContext=synthetic.Copy();noContext.KeepContext=false;
        Check(Background.Build(noContext,options,h).Characters==0,"context opt-out applies to history");
        var snapshot=synthetic.Copy();snapshot.Question=annotation;snapshot.Context=selected;
        var fallback=await Background.Resolve(snapshot,options,null,null);
        Check(fallback.Snapshot&&fallback.History.Length==0&&!fallback.Question.Contains("PRIVATE_"),"old snapshot fallback sanitized");
        if(args.Contains("preview-ai"))
        {
            var example=new Note{Quote="相同的分数不一定代表相同的错误。",Thought="以后改用表格记录。",Title="不改标题",Insight="保留启发"};
            var sample=new SourceHit("a","b","为什么两个分类器准确率一样，还需要逐项对比？","按类别查看，一种模型对小样本类别错误更多。相同的分数不一定代表相同的错误。",null)
                {Previous=[new("两组实验结果有什么区别？","平均准确率相同，暂时无法区分。")]};
            var gen=await Codex.Summarize(example,Background.Build(example,options,sample),options,CancellationToken.None,true);
            Check(gen.Background!=""&&gen.Title==example.Title&&gen.Insight==example.Insight&&!gen.Background.Contains("表格"),"real background preview, no unrelated thought or field edits");
            Console.WriteLine(gen.Background);
        }
        var dir=Path.Combine(Path.GetTempPath(),"ShijuTest-"+Guid.NewGuid().ToString("N"));
        string root=Path.Combine(dir,"vault");
        Directory.CreateDirectory(dir);
        var a=new Note{Title="为什么要控制变量",Quote="消融实验\n> 深入一些", Thought="先做小实验",Tags=["控制变量","实验设计"],Question="如何排除参数量？",Context="分析模型贡献",ThreadId=Guid.NewGuid().ToString()};
        var b=new Note{Title="控制变量",Quote="控制变量实验有意义。",Tags=["实验设计"],ThreadId=Guid.NewGuid().ToString()};
        try
        {
            await TransferChecks.Run(dir);
            Console.WriteLine("OK  transfer, migration, conversation grouping, forks, conflicts and stale writes");
            var p=Path.Combine(dir,"synthetic.dpapi");
            var entry=new PlanAccount{Client="client",Subject="subject",IdentityToken="fake-id"};
            var token=JsonSerializer.SerializeToElement(new{scope=Authorization.Permission,token_type="Bearer",access_token="fake-secret",refresh_token="fake-refresh",expires_in=3600});
            var signed=entry.Renew(token,false);
            var accounts=PlanAccounts.Empty().Replace(signed);accounts.Save(p);
            var stored=PlanAccounts.Read(p);
            Check(stored.Host==accounts.Host&&stored.Current==signed&&!File.ReadAllText(p).Contains("fake-secret"),"DPAPI protected local account round trip");
            var rotated=stored.Current!.Renew(JsonSerializer.SerializeToElement(new{token_type="Bearer",access_token="rotated",refresh_token="rotated-refresh",expires_in=3600}),true);
            var cleared=rotated.Clear();
            Check(rotated.Authorized&&rotated.Refresh=="rotated-refresh"&&!cleared.Authorized&&cleared.Refresh==""&&cleared.IdentityToken==""&&cleared.Client==entry.Client,
                "rotation and logout retain registration only");
            bool denied=false;
            try{entry.Renew(JsonSerializer.SerializeToElement(new{scope="openid email"}),false);}catch(IOException){denied=true;}
            Check(denied,"identity-only grant rejected");
            using(var vault=new Vault(root,dir))
            {
                a.ProjectId=vault.GetOrCreate("研究/示例").Id;
                vault.Save(a);vault.Save(b);
                Check(vault.Search.Indexed,"SQLite FTS5");
                Check(vault.Search.Find("消融 参数量").SetEquals([a.Id]),"Chinese short terms + AND");
                Check(vault.Search.Find("控制变量").Count==2,"Chinese trigram");
                Check(vault.Search.Related(a,vault.Notes).Single().Item==b,"related across chats");
                vault.ToggleLink(a,b);a=vault.Notes[0];b=vault.Notes[1];
                Check(b.Links.Contains(a.Id)&&a.Links.Contains(b.Id),"bidirectional");
                b.Deleted=true;vault.Save(b);
                Check(!vault.Search.Find("控制变量").Contains(b.Id),"trash");
                b.Deleted=false;vault.Save(b);
                Check(vault.Search.Find("控制变量").Contains(b.Id),"restore");
                vault.Export(Path.Combine(dir,"notes.zip"));
            }
            using(var imported=new Vault(Vault.Import(Path.Combine(dir,"notes.zip"),dir),Path.Combine(dir,"index")))
            {
                var found=imported.Notes.Single(n=>n.Id==a.Id);
                Check(imported.Notes.Count==2&&found.Quote==a.Quote&&found.Thought==a.Thought&&found.Links.Contains(b.Id)&&found.Context==a.Context,"Markdown + ZIP round trip");
            }
            Check(Codex.Positions("**一个** 观点\n一个观点","一个观点").Count()==2,"ambiguous Markdown matches");
            Check(Capture.ThreadFrom(a.Link)==a.ThreadId&&Capture.ThreadFrom("https://example.org/")=="","local deep link validation");
            Check(Capture.ThreadFrom(a.Link+"?hostId=test")==a.ThreadId && !RemoteProfile.ValidAlias("-oProxyCommand=x"),"remote link and alias handling");
            if(args.Length==2&&args[0]=="remote")await RemoteSmoke(args[1],dir);
            using(var local=new Vault(Path.Combine(dir,"private"),Path.Combine(dir,"cache")))
            {
                var n=new Note{Title="离线",Quote="A/B 测试",Question="敏感上下文",Context="私有资料",KeepContext=false};
                local.Save(n);
                var md=File.ReadAllText(n.FileName);
                Check(!md.Contains("敏感上下文")&&!md.Contains("私有资料"),"optional context omitted on disk");
                var cfg=new Settings{VaultPath=local.Root};var project=local.GetOrCreate("课题甲");
                cfg.Mappings[@"D:\EXP"]=cfg.Mappings[@"D:\LAB"]=project.Id;
                Check(local.Suggest(@"D:\exp",cfg)==local.Suggest(@"D:\lab",cfg)&&local.Suggest("",cfg)=="收件箱","project grouping + inbox");
                File.SetLastWriteTimeUtc(n.FileName,n.WriteTime.AddMinutes(2));
                bool blocked=false;
                try{local.Save(n);}catch(IOException){blocked=true;}
                Check(blocked,"external change preserved");
            }
            if(args.Contains("source"))
            {
                var source=await Codex.Locate(Environment.GetEnvironmentVariable("CODEX_THREAD_ID")!,"本附录永久保留历次需求确认中的全部选项",3000);
                Check(source.Hits.Any(h=>h.Reply!=null&&h.Question.Contains("附录")),"real conversation, reply and original question");
            }
            if(args.Contains("ai"))
            {
                await Codex.Discover();
                Check(Codex.Ready&&Codex.Models.Length>0,"Codex ChatGPT account + models");
                Console.WriteLine("Test model = "+Codex.DefaultModel);
                var policy=BackgroundPolicy.From(new Settings());
                var ai=await Codex.Summarize(a,Background.Build(a,policy,null),policy,CancellationToken.None);
                Check(ai.Tags.Length>0&&ai.Title!="","one real structured summary");
                Console.WriteLine(ai.Title);
            }
        }
        finally
        {
            if(Path.GetDirectoryName(dir)==Path.TrimEndingDirectorySeparator(Path.GetTempPath())&&Path.GetFileName(dir).StartsWith("ShijuTest-"))
                Directory.Delete(dir,true);
        }
    }
}
