namespace Shiju;

// Synthetic data only. Optional remote tests create a disposable SSH testOpen vault.
internal static class TurnChecks
{
    static void Ensure(bool ok,string name)
    {
        if(!ok)throw new Exception("turn context: "+name);
    }
    public static async Task Run(string dir,string? host=null)
    {
        await FullTurnChecks.Run(dir,host);
        string thread=Guid.NewGuid().ToString();
        const string question="这是共用的原始问题",context="这里是同一段完整的原始回复";
        Note Sample(string label)=>new(){Title=label,Quote=label,ThreadId=thread,TurnId="t1",ItemId="item",
            Question=question,Context=context,Thought="想法"+label,Background="背景"+label};
        var root=Path.Combine(dir,"turns");
        using var book=new Vault(root,":memory:");
        var first=Sample("第一句");var second=Sample("第二句");
        second.ProjectId=book.GetOrCreate("另一个项目").Id;
        book.Save(first);book.Save(second);
        Ensure(first.ContextRef.Length==32&&first.ContextRef==second.ContextRef&&
            first.ContextPart==second.ContextPart&&first.SharedQuestion&&second.SharedQuestion,"share across projects");
        foreach(var item in new[]{first,second})
        {
            var md=File.ReadAllText(item.FileName);
            Ensure(md.StartsWith("---\nshiju: 2\n")&&!md.Contains(question)&&!md.Contains(context)&&md.Contains("../"+TurnContexts.Key(first.ContextRef))&&
                md.Contains(item.Thought)&&md.Contains(item.Background),"Markdown references only");
        }
        var other=Sample("第三句");other.Context="不同位置的附近原文";other.ItemId="second";
        book.Save(other);
        var key=TurnContexts.Key(first.ContextRef);var shared=Path.Combine(root,key);
        Ensure(TurnContexts.Decode(File.ReadAllText(shared),first).Fragments.Length==2&&other.ContextRef==first.ContextRef&&
            other.ContextPart!=first.ContextPart,"retain distinct windows");
        var remote=Sample("另一台机器");remote.Origin="ExampleHost";book.Save(remote);
        var earlier=Sample("上一轮");earlier.TurnId="t0";book.Save(earlier);
        var manual=Sample("粘贴");manual.SourceKind="chatgpt";book.Save(manual);
        var privateNote=Sample("不保留");privateNote.KeepContext=false;book.Save(privateNote);
        Ensure(remote.ContextRef!=first.ContextRef&&earlier.ContextRef!=first.ContextRef&&manual.ContextRef==""&&
            File.ReadAllText(manual.FileName).Contains(context)&&privateNote.ContextRef==""&&privateNote.Context=="","isolation and opt-out");
        using(var again=new Vault(root,":memory:"))
        {
            var n=again.Notes.Single(x=>x.Id==other.Id);
            Ensure(again.Skipped==0&&n.Context==other.Context&&n.Question==question&&n.Thought==other.Thought,"reopen");
            var trash=n.Copy();trash.Deleted=true;again.Save(trash);trash.Deleted=false;again.Save(trash);
            Ensure(again.Notes.Single(x=>x.Id==first.Id).Context==context,"trash, restore, retain sibling");
        }
        using var fresh=new Vault(root,":memory:");
        var zip=Path.Combine(dir,"contexts.zip");
        fresh.Export(zip);
        var restored=Vault.Import(zip,Path.Combine(dir,"import"));
        using(var copy=new Vault(restored,":memory:"))
            Ensure(copy.Skipped==0&&copy.Notes.Count==7&&copy.Notes.Single(x=>x.Id==first.Id).Context==context,"ZIP");
        // Reproduce an inline v1.4 note without a reference. Opening alone must not rewrite it.
        var oldPath=Path.Combine(dir,"inline");var old=Sample("旧格式");old.ItemId="";
        using(var seed=new Vault(oldPath,":memory:"))seed.Save(old);
        var raw=File.ReadAllText(old.FileName).Replace("ItemId: \"\"","ItemId: \"bound\"");
        File.WriteAllText(old.FileName,raw);
        using(var legacy=new Vault(oldPath,":memory:"))
        {
            var n=legacy.Notes.Single();
            Ensure(n.Context==context&&n.ContextRef==""&&File.ReadAllText(n.FileName)==raw,"passive legacy read");
            await legacy.ApplyTransfer([(n.Copy(),"收件箱")],legacy.SnapshotKey());
            Ensure(legacy.Notes.Single().ContextRef==first.ContextRef,"opt-in upgrade");
        }
        var targetPath=Path.Combine(dir,"target");
        using(var target=new Vault(targetPath,":memory:"))
        {
            await Transfer.Preview(fresh,target,true).ExecuteAsync();
            Ensure(target.Notes.Count==fresh.Notes.Count,"copy all");
            await Transfer.Preview(fresh,target,true).ExecuteAsync();
        }
        using(var target=new Vault(targetPath,":memory:"))
            Ensure(target.Skipped==0&&target.Notes.Count==7&&target.Notes.Count(n=>n.ContextRef==first.ContextRef)==3&&
                target.Notes.Single(n=>n.Quote==other.Quote).Context==other.Context,"sync, reopen, repeat");
        File.Move(Path.Combine(restored,key),Path.Combine(restored,"missing.json"));
        using(var broken=new Vault(restored,":memory:"))
        {
            var n=broken.Notes.Single(x=>x.Id==first.Id);
            Ensure(n.ContextUnavailable&&n.Quote==first.Quote&&broken.Skipped>=1,"read with missing file");
            try{broken.Save(n.Copy());throw new Exception("overwrote missing context");}catch(IOException){}
        }
        Console.WriteLine("OK  shared context, independent metadata, split excerpts, legacy upgrade, transfer, backup, missing references");
        if(host==null)return;
        using var server=await Vault.OpenRemote(new RemoteProfile(host,RemoteProfile.DefaultFolder),true,true);
        var one=Sample("线上摘录甲");one.Origin=host;
        var two=Sample("线上摘录乙");two.Origin=host;
        await server.Write(v=>v.Save(one));
        await server.Write(v=>v.Save(two));
        using var outdated=await Vault.OpenRemote(server.Remote!);
        var three=Sample("线上摘录丙");three.Origin=host;three.Context="更远的另一段文字";
        await server.Write(v=>v.Save(three));
        bool rejected=false;
        try{await outdated.Write(v=>v.Save(v.Notes.First().Copy()));}catch(IOException){rejected=true;}
        Ensure(rejected,"reject stale shared file");
        await Transfer.Preview(fresh,server,true).ExecuteAsync();
        using var reopen=await Vault.OpenRemote(server.Remote!);
        Ensure(reopen.Skipped==0&&reopen.Notes.Count==10&&reopen.Notes.Count(n=>n.ContextRef==one.ContextRef)==3&&
            reopen.Notes.Single(n=>n.Id==three.Id).Context==three.Context,"remote batch and reload");
        var backup=Path.Combine(dir,"remote-turns.zip");reopen.Export(backup);
        using var local=new Vault(Vault.Import(backup,Path.Combine(dir,"remote-import")),":memory:");
        Ensure(local.Skipped==0&&local.Notes.Count==10&&local.Notes.Single(n=>n.Id==one.Id).Context==context,"remote ZIP");
        Console.WriteLine("OK  SSH temporary vault, shared contexts, stale reader, local-to-remote sync, remote ZIP");
    }
}
