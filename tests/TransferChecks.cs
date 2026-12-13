namespace Shiju;

internal static class TransferChecks
{
    static void Check(bool condition,string name)
    {
        if(!condition)throw new Exception("Transfer fixture failed: "+name);
    }

    static Note Card(string title,string quote,string project,string thread="",string item="")
        =>new()
        {
            Title=title,Quote=quote,ProjectId=project,ThreadId=thread,ItemId=item,
            TurnId=thread==""?"":Guid.NewGuid().ToString(),
            Created=new DateTimeOffset(2026,1,2,3,4,0,TimeSpan.Zero),
            State="已整理",Background="背景 "+title,Insight="启发 "+title
        };

    public static async Task Run(string dir)
    {
        var sourceRoot=Path.Combine(dir,"test-source");
        var targetRoot=Path.Combine(dir,"test-target");
        var migratedRoot=Path.Combine(dir,"test-migrated");
        using var source=new Vault(sourceRoot,":memory:");
        using var target=new Vault(targetRoot,":memory:");
        using var migrated=new Vault(migratedRoot,":memory:");

        var targetCodexProject=target.GetOrCreate("远程 Codex 项目");
        var targetChatProject=target.GetOrCreate("ChatGPT 项目");
        var codexThread=Guid.NewGuid().ToString();
        var chatUri="https://chatgpt.com/c/"+Guid.NewGuid().ToString("N");
        var codexAnchor=Card("服务器原有记录","远端原句",targetCodexProject.Id,codexThread);
        codexAnchor.Thought="目标库已有的个人想法";
        target.Save(codexAnchor);
        var codexAnchorPeer=Card("服务器相关记录","另一条远端原句",targetCodexProject.Id);
        target.Save(codexAnchorPeer);
        target.ToggleLink(codexAnchor,codexAnchorPeer);
        var chatAnchor=Card("ChatGPT 原有记录","对话中的原句",targetChatProject.Id);
        chatAnchor.SourceKind="chatgpt";
        chatAnchor.ChatUri=chatUri;
        target.Save(chatAnchor);

        var localOne=source.GetOrCreate("本机项目甲");
        var localTwo=source.GetOrCreate("本机项目乙");
        var codexOne=Card("远程摘录一","同一远程对话第一句",localOne.Id,codexThread,Guid.NewGuid().ToString());
        var codexTwo=Card("远程摘录二","同一远程对话第二句",localTwo.Id,codexThread,Guid.NewGuid().ToString());
        codexOne.Links=[codexTwo.Id,Guid.NewGuid().ToString("N")];
        codexTwo.Links=[codexOne.Id];
        source.Save(codexOne);
        source.Save(codexTwo);

        var chatOne=Card("ChatGPT 摘录一","ChatGPT 摘录原句一",localOne.Id);
        chatOne.SourceKind="chatgpt";chatOne.ChatUri=chatUri;chatOne.Context="手动追加的问答背景";
        var chatTwo=Card("ChatGPT 摘录二","ChatGPT 摘录原句二",localTwo.Id);
        chatTwo.SourceKind="chatgpt";chatTwo.ChatUri=chatUri;
        source.Save(chatOne);source.Save(chatTwo);

        var sourceDeleted=Card("来源回收站记录","已删除内容",localOne.Id);
        sourceDeleted.Deleted=true;source.Save(sourceDeleted);
        var targetDeleted=Card("目标已回收记录","已删除的同 ID 记录",localOne.Id);
        targetDeleted.Id=Guid.NewGuid().ToString("N");
        targetDeleted.ProjectId=targetCodexProject.Id;
        var restoreSource=Card("不能自动恢复","来源仍有效",localTwo.Id);
        restoreSource.Id=targetDeleted.Id;
        targetDeleted.Deleted=true;
        target.Save(targetDeleted);source.Save(restoreSource);

        var conflictSource=Card("双侧修改","共同初始版本",localOne.Id);
        conflictSource.Thought="共同初始想法";
        source.Save(conflictSource);

        var plan=Transfer.Preview(source,target);
        Check(plan.Items.Any(x=>x.Source.Id==codexOne.Id)&&
            plan.Items.Any(x=>x.Source.Id==chatOne.Id),"preview includes Codex and direct ChatGPT captures");
        Check(!plan.Items.Any(x=>x.Source.Id==sourceDeleted.Id),"one-way sync skips source trash");
        Check(plan.Items.Any(x=>x.Source.Id==restoreSource.Id&&x.Target?.Deleted==true),
            "target tombstone is visible during preview");

        await plan.ExecuteAsync();
        Check(target.Notes.Single(x=>x.Id==targetDeleted.Id).Deleted,
            "sync does not revive a target tombstone");
        Check(target.Notes.All(x=>x.Id!=sourceDeleted.Id),
            "one-way sync preserves source-side trash without copying it");

        var codexGroup=target.Notes.Where(x=>x.Id==codexOne.Id||x.Id==codexTwo.Id).ToArray();
        var chatGroup=target.Notes.Where(x=>x.Id==chatOne.Id||x.Id==chatTwo.Id).ToArray();
        Check(codexGroup.Length==2&&codexGroup.All(x=>x.ProjectId==codexAnchor.ProjectId),
            "separate local projects for one Codex conversation converge on its existing target project");
        Check(chatGroup.Length==2&&chatGroup.All(x=>x.ProjectId==chatAnchor.ProjectId),
            "multiple ChatGPT excerpts from one shared link converge on its existing target project");
        Check(target.Notes.Single(x=>x.Id==codexAnchor.Id).Thought=="目标库已有的个人想法",
            "existing target metadata is preserved");
        Check(target.Notes.Single(x=>x.Id==codexAnchor.Id).Links.Contains(codexAnchorPeer.Id)&&
            target.Notes.Single(x=>x.Id==codexAnchorPeer.Id).Links.Contains(codexAnchor.Id),
            "existing target relationships remain bidirectional");
        var importedOne=target.Notes.Single(x=>x.Id==codexOne.Id);
        Check(importedOne.Links.Contains(codexTwo.Id)&&
            importedOne.Links.All(id=>target.Notes.Any(x=>x.Id==id)),
            "keeps included relations and drops dangling source relations");

        int before=target.Notes.Count;
        var repeated=Transfer.Preview(source,target);
        await repeated.ExecuteAsync();
        Check(target.Notes.Count==before&&target.Notes.All(x=>x.Id!=sourceDeleted.Id),
            "repeated one-way sync is idempotent");

        var sourceEdit=source.Notes.Single(x=>x.Id==conflictSource.Id).Copy();
        sourceEdit.Title="源侧修改";
        sourceEdit.Thought="源侧手写内容";
        source.Save(sourceEdit);
        var targetEdit=target.Notes.Single(x=>x.Id==conflictSource.Id).Copy();
        targetEdit.Title="目标侧修改";
        targetEdit.Thought="目标侧手写内容";
        target.Save(targetEdit);
        var conflictPlan=Transfer.Preview(source,target);
        var conflict=conflictPlan.Items.Single(x=>x.Source.Id==conflictSource.Id);
        Check(conflict.Conflict&&conflict.Target?.Thought=="目标侧手写内容"&&
            conflict.Action=="暂不处理"&&conflict.Choices.Contains("保留两条"),
            "double-sided edits are deferred by default and offer keep-both");
        await conflictPlan.ExecuteAsync();
        Check(target.Notes.Single(x=>x.Id==conflictSource.Id).Title=="目标侧修改"&&
            target.Notes.Single(x=>x.Id==conflictSource.Id).Thought=="目标侧手写内容",
            "deferred conflict leaves target edits intact");

        var keepBothPlan=Transfer.Preview(source,target);
        var keepBoth=keepBothPlan.Items.Single(x=>x.Source.Id==conflictSource.Id);
        keepBoth.Action=keepBoth.Choices.Single(x=>x=="保留两条");
        await keepBothPlan.ExecuteAsync();
        Check(target.Notes.Count(x=>x.Id==conflictSource.Id)==1&&
            target.Notes.Any(x=>x.Id!=conflictSource.Id&&x.Title=="源侧修改"&&x.Thought=="源侧手写内容"),
            "keep-both preserves target and adds a distinct source copy");

        var afterFork=target.Notes.Count;
        var retryFork=Transfer.Preview(source,target);
        Check(retryFork.Items.Single(x=>x.Source.Id==conflictSource.Id).Action=="跳过","keep-both receipt selects the newer branch");
        await retryFork.ExecuteAsync();
        Check(target.Notes.Count==afterFork,"retry after keep-both is idempotent");

        var migrationPlan=Transfer.Preview(source,migrated,true);
        await migrationPlan.ExecuteAsync();
        Check(migrated.Notes.Any(x=>x.Id==sourceDeleted.Id&&x.Deleted),
            "migration to a new library includes source recycle-bin notes");
        Check(migrated.Notes.Where(x=>x.Links.Count>0).All(x=>x.Links.All(id=>migrated.Notes.Any(n=>n.Id==id))),
            "migration contains no dangling note relations");

        using var separate=new Vault(Path.Combine(dir,"independent-library"),":memory:");
        using var central=new Vault(Path.Combine(dir,"central-library"),":memory:");
        var original=Card("分歧","同一句话",separate.GetOrCreate("过去的项目").Id);
        original.SourceKind="chatgpt";original.ChatUri=chatUri;original.Thought="最初想法";original.Tags=["本机"];
        separate.Save(original);
        var other=Card("再次摘录","同一句话",central.GetOrCreate("已整理").Id);
        other.SourceKind="chatgpt";other.ChatUri=chatUri+"?foo=1";other.Thought="第二个想法";other.Tags=["指定库"];
        central.Save(other);
        var duplicates=Transfer.Preview(separate,central);
        var candidate=duplicates.Items.Single();
        Check(candidate.Action=="暂不处理"&&candidate.Choices.Contains("合并"),"same quote with different note IDs requires review");
        candidate.Action="合并";await duplicates.ExecuteAsync();
        var combined=central.Notes.Single();
        Check(combined.Id==other.Id&&combined.Thought.Contains("最初想法")&&combined.Thought.Contains("第二个想法")&&combined.Tags.Count==2,
            "independent captures merge without dropping either thought");
        using(var fresh=new Vault(central.Root,":memory:"))
            Check(Transfer.Preview(separate,fresh).Items.Single().Action=="跳过","receipt survives reopening");
        var changed=combined.Copy();changed.Thought="目标独有的想法";central.Save(changed);
        Check(Transfer.Preview(separate,central).Items.Single().Action=="跳过","target-only edit is protected");
        var another=Card("另一个项目","另一句话",central.GetOrCreate("第二个项目").Id);
        another.SourceKind="chatgpt";another.ChatUri=chatUri;central.Save(another);
        var ambiguous=Card("后续","第三句话",original.ProjectId);
        ambiguous.SourceKind="chatgpt";ambiguous.ChatUri=chatUri;separate.Save(ambiguous);
        var twoProjects=Transfer.Preview(separate,central).Items.Single(x=>x.Source.Id==ambiguous.Id);
        Check(twoProjects.Action=="暂不处理"&&twoProjects.Conflict,"ambiguous conversation project prompts for a choice");
        var neutral=Card("离线记录","同一句话","inbox");neutral.SourceKind="chatgpt";separate.Save(neutral);
        var noLink=Transfer.Preview(separate,central);
        Check(noLink.Items.Single(x=>x.Source.Id==neutral.Id).Action=="新增","unlinked direct excerpt never matched by quote alone");
        using(var writer=new Vault(central.Root,":memory:"))
            writer.Save(Card("另一客户端","新增记录","inbox"));
        bool newFileRejected=false;
        try{await noLink.ExecuteAsync();}catch(IOException){newFileRejected=true;}
        Check(newFileRejected,"separate local writer invalidates stale preview");

        var concurrent=Card("预览期间变化","并发修改保护",localOne.Id);
        source.Save(concurrent);
        var stale=Transfer.Preview(source,target);
        var concurrentTarget=concurrent.Copy();
        concurrentTarget.FileName="";concurrentTarget.WriteTime=default;
        concurrentTarget.Thought="预览后目标中新建的内容";
        target.Save(concurrentTarget);
        bool rejected=false;
        try{await stale.ExecuteAsync();}catch(IOException){rejected=true;}
        Check(rejected&&target.Notes.Single(x=>x.Id==concurrent.Id).Thought=="预览后目标中新建的内容",
            "concurrent target changes after preview are rejected without overwrite");
    }
}
