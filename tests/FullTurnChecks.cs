namespace Shiju;

internal static class FullTurnChecks
{
    static void Check(bool ok,string name)
    {
        if(!ok)throw new Exception("full turn: "+name);
    }

    public static async Task Run(string parent,string? host)
    {
        string thread=Guid.NewGuid().ToString();
        const string pick="选中这一段",title="两个相同摘录",question="原始问题的末尾";
        var ask=new string('问',2100)+question;
        var answer="📝 首段。选中这一段。"+new string('中',3100)+"第二处在这里。**选中** 这一段。最后一句。";
        var item=JsonSerializer.SerializeToElement(new{id="turn",status="completed",items=new object[]{
            new{type="userMessage",content=new object[]{new{type="text",text=ask},new{type="image",url="PRIVATE_IMAGE"}}},
            new{type="agentMessage",id="comment",phase="commentary",text="先看两组。"},
            new{type="reasoning",text="PRIVATE_REASON"},
            new{type="commandExecution",text="PRIVATE_TOOL"},
            new{type="agentMessage",id="answer",phase="final_answer",text=answer}
        }});
        var hits=new List<SourceHit>();
        Codex.ReadTurn(item,hits,new ReadWindow(Full:true),pick,1500);
        Check(hits.Count==2&&hits[1].Occurrence==1&&hits[1].Start>3100,"duplicate locations");
        Check(hits.All(h=>h.FullQuestion==ask&&h.FullAnswer=="先看两组。\n\n"+answer)&&
            hits[1].FullAnswer.Substring(hits[1].Start,hits[1].Length)=="选中** 这一段","complete text, Markdown and UTF-16");
        var bounded=new List<SourceHit>();
        Codex.ReadTurn(item,bounded,new ReadWindow(Turn:"turn",Item:"answer",Occurrence:1),pick,1500);
        Check(bounded.Count==1&&bounded[0].FullAnswer==""&&bounded[0].Nearby.Contains("第二处在这里"),"bounded anchored request");
        Note Anchor(int i)
        {
            var h=hits[i];
            var n=new Note{Title=title,Quote=pick,ThreadId=thread,TurnId=h.Turn,ItemId=h.Item,Limit=1500,Thought="独立想法 "+i};
            Check(TurnAnchor.Attach(n,h.FullQuestion,h.FullAnswer,h.Start,h.Length,i),"attach");
            return n;
        }
        var first=Anchor(0);var second=Anchor(1);
        var evidence=Background.Build(second,new BackgroundPolicy(2,"",false),null,true);
        Check(evidence.Characters<=1500&&evidence.Reply.Contains("第二处在这里")&&!evidence.Reply.Contains("先看两组"),"AI fallback budget");
        var root=Path.Combine(parent,"full");
        using var source=new Vault(root,":memory:");
        source.Save(first);source.Save(second);
        Check(first.ContextRef==second.ContextRef&&first.ContextPart==second.ContextPart,"share");
        foreach(var n in new[]{first,second})
        {
            string md=File.ReadAllText(n.FileName);
            Check(md.StartsWith("---\nshiju: 3\n")&&md.Contains("QuoteStart: "+n.QuoteStart)&&
                !md.Contains(pick)&&!md.Contains("最后一句")&&!md.Contains(question)&&md.Contains(n.Thought),"positions only");
        }
        string path=Path.Combine(root,TurnContexts.Key(first.ContextRef));
        var doc=TurnContexts.Decode(File.ReadAllText(path),first);
        Check(doc.Question==ask&&doc.Fragments.Single().Text==hits[0].FullAnswer,"one Q&A");
        Check(source.Search.Find("最后一句").Count==2&&source.Search.Find("独立想法 原始问题的末尾").Count==2,"shared full text search");
        using(var again=new Vault(root,":memory:"))
        {
            var restored=again.Notes.Single(n=>n.Id==second.Id);
            Check(again.Skipped==0&&restored.Quote==pick&&restored.QuoteStart==hits[1].Start&&restored.Context==second.Context,"reopen");
            var invalid=restored.Copy();invalid.QuoteStart=int.MaxValue;
            bool blocked=false;
            try{again.Save(invalid);}catch(InvalidDataException){blocked=true;}catch(IOException){blocked=true;}
            Check(blocked,"reject invalid range");
        }
        var target=Path.Combine(parent,"dest");
        using(var dest=new Vault(target,":memory:"))
        {
            var older=Anchor(0);
            older.Question="旧版问题片段";older.Context="旧版附近原文";older.FullTurn=false;older.QuoteStart=-1;
            older.QuoteLength=0;older.Quote="旧版卡片";dest.Save(older);
            await Transfer.Preview(source,dest,true).ExecuteAsync();
            await Transfer.Preview(source,dest,true).ExecuteAsync();
            var backup=Path.Combine(parent,"full.zip");
            dest.Export(backup);
            using var copy=new Vault(Vault.Import(backup,Path.Combine(parent,"full-copy")),":memory:");
            Check(copy.Skipped==0&&copy.Notes.Count==3&&copy.Notes.Count(n=>n.FullTurn&&n.Question==ask&&n.Quote==pick)==2&&
                copy.Notes.Single(n=>!n.FullTurn).Context=="旧版附近原文","mixed-format migration, repeat and ZIP");
        }
        if(host!=null)
        {
            using var remote=await Vault.OpenRemote(new RemoteProfile(host,RemoteProfile.DefaultFolder),true,true);
            await Transfer.Preview(source,remote,true).ExecuteAsync();
            using var reopened=await Vault.OpenRemote(remote.Remote!);
            Check(reopened.Skipped==0&&reopened.Notes.Count==2&&reopened.Notes.All(n=>n.Quote==pick&&n.Question==ask)&&
                reopened.Notes.Any(n=>n.QuoteStart==hits[1].Start&&n.Context==second.Context),"SSH positions and fragments");
        }
        File.Move(path,Path.Combine(parent,"displaced.json"));
        using var broken=new Vault(root,":memory:");
        Check(broken.Skipped==2&&broken.Notes.All(n=>n.ContextUnavailable&&n.Quote==""),"missing full turn stays read-only");
        Console.WriteLine("OK  v3 range roundtrip, emoji, duplicate, bounded AI, search, v2 coexistence, ZIP, transfer"+(host!=null?", SSH":""));
    }
}
