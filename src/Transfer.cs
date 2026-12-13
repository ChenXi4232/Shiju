namespace Shiju;

// Receipts live with the target, survive exports and contain no source path or duplicate note text.
// A user choosing "keep both" creates a new generation for this ID. Subsequent imports find that copy.
internal sealed record SourceMark(string Stamp,string AtRevision,int Generation,string SourceProject);
internal sealed class TransferItem
{
    public Note Source {get;init;}=null!;
    public Note? Target {get;init;}
    public string Reason {get;init;}="";
    public string SourceProject {get;init;}="";
    public string TargetProject {get;init;}="";
    public string Project {get;set;}="";
    public string[] Choices {get;init;}=[];
    public string Action {get;set;}="";
    public bool Conflict {get;init;}
    public string[] Differences {get;init;}=[];
    internal string Stamp="";
    internal int Generation;
}

internal static class Transfer
{
    public static string SuggestProject(Vault target,Note note,string fallback)
    {
        var key=ChatLinks.ThreadKey(note);
        if(key=="")return fallback;
        var projects=target.Notes.Where(n=>!n.Deleted&&n.ProjectId!="inbox"&&ChatLinks.ThreadKey(n)==key)
            .Select(n=>n.ProjectId).Distinct().Take(2).ToArray();
        return projects.Length==1?target.ProjectName(projects[0]):fallback;
    }
    internal static string Normalize(string s)=>s.Replace("\r\n","\n").Trim();
    internal static string[] Differences(Note a,Note b)
    {
        var list=new List<string>();
        if(a.Deleted!=b.Deleted)list.Add("回收状态");
        if(Normalize(a.Quote)!=Normalize(b.Quote))list.Add("原句");
        if(a.Thought!=b.Thought)list.Add("个人想法");
        if(a.Title!=b.Title)list.Add("标题");
        if(a.Insight!=b.Insight||a.Background!=b.Background)list.Add("AI 整理");
        if(a.KeepContext!=b.KeepContext||a.Question!=b.Question||a.Context!=b.Context||a.FullTurn!=b.FullTurn||
            a.FullTurn&&(a.QuoteStart!=b.QuoteStart||a.QuoteLength!=b.QuoteLength||a.Occurrence!=b.Occurrence))list.Add("上下文");
        if(a.SourceKind!=b.SourceKind||a.Origin!=b.Origin||a.ThreadId!=b.ThreadId||a.TurnId!=b.TurnId||
           a.ItemId!=b.ItemId||a.ChatUri!=b.ChatUri||a.ChatTitle!=b.ChatTitle)list.Add("来源");
        if(!a.Links.ToHashSet().SetEquals(b.Links))list.Add("手动关联");
        if(a.Starred!=b.Starred)list.Add("星标");
        if(!a.Tags.ToHashSet().SetEquals(b.Tags))list.Add("标签");
        return list.ToArray();
    }
    public static TransferPlan Preview(Vault source,Vault target,bool migration=false)
    {
        if(ReferenceEquals(source,target)||Shelf.Of(source).Matches(target)||source.StorageKey==target.StorageKey)
            throw new IOException("来源和目标是同一资料库，无需传输。");
        if(source.Skipped+target.Skipped>0)throw new IOException("资料库里有未能读取的文件。请先修复，避免遗漏或生成重复卡片。");
        if(source.Notes.Any(n=>n.State=="整理中")||target.Notes.Any(n=>n.State=="整理中"))
            throw new IOException("请等待正在进行的整理结束后再预览。");
        var plan=new TransferPlan(source,target,migration);
        var byId=target.Notes.ToDictionary(n=>n.Id);
        var imports=target.Notes.SelectMany(n=>n.Imports.Select(t=>(Key:t.Key,Note:n,Mark:t.Value)))
            .ToLookup(x=>x.Key);
        var threads=target.Notes.Where(n=>ChatLinks.ThreadKey(n)!="").ToLookup(ChatLinks.ThreadKey);
        var groups=source.Notes.Where(n=>!n.Deleted&&ChatLinks.ThreadKey(n)!="").ToLookup(ChatLinks.ThreadKey);
        var reserved=new HashSet<string>();
        var otherProjects=target.Projects.ToDictionary(p=>p.Id);
        var priorProjects=imports.SelectMany(g=>g).Where(x=>x.Note.ProjectId!="inbox"&&x.Mark.SourceProject!="inbox"&&!x.Note.Deleted)
            .ToLookup(x=>x.Mark.SourceProject,x=>x.Note.ProjectId);
        // Resolve exact IDs before potential matches so one target cannot absorb two originals.
        foreach(var src in source.Notes.OrderByDescending(n=>imports.Contains(n.Id)||byId.ContainsKey(n.Id)))
        {
            if(src.Deleted&&!migration)continue;
            string key=ChatLinks.ThreadKey(src);
            var relation=imports[src.Id].OrderByDescending(x=>x.Mark.Generation).FirstOrDefault();
            var dst=relation.Note??byId.GetValueOrDefault(src.Id);
            bool inferred=false,ambiguous=false;
            if(dst==null&&key!="")
            {
                var candidates=threads[key].Where(n=>Normalize(n.Quote)==Normalize(src.Quote)&&
                    (src.ItemId==""||n.ItemId==""||n.ItemId==src.ItemId)&&
                    (!src.FullTurn||!n.FullTurn||src.TurnId==n.TurnId&&src.Occurrence==n.Occurrence&&src.QuoteStart==n.QuoteStart)).ToArray();
                if(candidates.Length==1&&!reserved.Contains(candidates[0].Id))
                {dst=candidates[0];inferred=true;}
                else ambiguous=candidates.Length>0;
            }
            if(dst!=null&&!reserved.Add(dst.Id)){dst=null;ambiguous=true;}
            var srcName=source.ProjectName(src.ProjectId);
            var dstName=dst==null?"":target.ProjectName(dst.ProjectId);
            var tp=threads[key].Where(n=>n.ProjectId!="inbox"&&!n.Deleted).Select(n=>n.ProjectId).Distinct().ToArray();
            var sp=groups[key].Where(n=>n.ProjectId!="inbox").Select(n=>n.ProjectId).Distinct().ToArray();
            var previous=priorProjects[src.ProjectId].Distinct().ToArray();
            string project=dst!=null?dstName:migration&&target.Notes.Count==0?srcName:
                tp.Length==1?target.ProjectName(tp[0]):
                previous.Length==1?target.ProjectName(previous[0]):
                src.ProjectId!="inbox"&&otherProjects.ContainsKey(src.ProjectId)?otherProjects[src.ProjectId].Name:
                sp.Length==1?source.ProjectName(sp[0]):srcName;
            string stamp=source.VersionOf(src);
            string[] diff=dst!=null?Differences(src,dst):[];
            void Row(string reason,bool conflict,params string[] choices)
            {
                plan.Items.Add(new TransferItem{Source=src.Copy(),Target=dst?.Copy(),Stamp=stamp,Reason=reason,Conflict=conflict,
                    SourceProject=srcName,TargetProject=dstName,Project=project,Choices=choices,Action=choices[0],
                    Generation=relation.Mark?.Generation??0,Differences=diff});
            }
            if(dst==null)
            {
                if(migration&&target.Notes.Count==0)Row(src.Deleted?"迁移到目标回收站":"沿用来源项目",false,"新增","暂不处理");
                else if(ambiguous)Row("存在多个相似摘录，不自动合并",true,"暂不处理","新增");
                else if(tp.Length>1||tp.Length==0&&(previous.Length>1||sp.Length>1))
                    Row("同一对话或项目已有多个归属，请确认目标项目",true,"暂不处理","新增");
                else if(tp.Length==0&&previous.Length==0&&src.ProjectId!="inbox"&&!otherProjects.ContainsKey(src.ProjectId)&&
                     target.Projects.Any(p=>p.Name.Equals(srcName,StringComparison.OrdinalIgnoreCase)))
                    Row("同名项目的标识不同。确认并入，或修改项目名分开保存",true,"暂不处理","新增");
                else Row(src.Deleted?"迁移到目标回收站":tp.Length==1?"沿用目标对话的项目":previous.Length==1?"沿用上次项目归属":"新增摘录",false,"新增","暂不处理");
                continue;
            }
            var mark=relation.Mark;
            if(src.Deleted){Row("已存在，不用回收站内容覆盖目标",false,"跳过");continue;}
            if(mark!=null&&mark.Stamp==stamp)
            {
                Row(dst.Deleted?"保留目标回收状态":mark.AtRevision==dst.Revision?"已同步":"只在目标修改，保留目标",false,"跳过");
                continue;
            }
            if(Normalize(src.Quote)!=Normalize(dst.Quote)||key!=""&&ChatLinks.ThreadKey(dst)!=""&&key!=ChatLinks.ThreadKey(dst))
            {Row("相同标识对应不同原文或对话",true,"暂不处理","保留两条","保留目标");continue;}
            if(dst.Deleted){Row("目标已移入回收站，不自动恢复",true,"暂不处理","保留目标","恢复并采用来源","保留两条");continue;}
            if(inferred){Row("同一对话有相同原句，但卡片编号不同",true,"暂不处理","合并","保留两条","保留目标");continue;}
            if(diff.Length==0)
            {Row("内容一致，记录对应关系",false,"更新","暂不处理");continue;}
            if(mark==null||mark.AtRevision!=dst.Revision)
            {
                Row(mark==null?"首次对照发现不同版本":"来源与目标均有变更",true,"暂不处理","合并","保留目标","采用来源","保留两条");
                continue;
            }
            // Never overwrite a nonempty independent thought/summary by default, even after external edits.
            static bool Loses(string old,string incoming)=>old!=""&&old!=incoming;
            if(Loses(dst.Thought,src.Thought)||Loses(dst.Title,src.Title)||Loses(dst.Background,src.Background)||
                Loses(dst.Insight,src.Insight)||Loses(dst.Question,src.Question)||Loses(dst.Context,src.Context)||
                src.KeepContext!=dst.KeepContext||diff.Contains("来源")||dst.FullTurn&&diff.Contains("上下文"))
                Row("来源变化可能替换现有内容",true,"暂不处理","采用来源","合并","保留目标","保留两条");
            else Row("来源新增内容，保留目标标签、星标与关系",false,"更新","暂不处理","保留目标","保留两条");
        }
        plan.Items.Sort((a,b)=>b.Conflict.CompareTo(a.Conflict));
        return plan;
    }
}

internal sealed class TransferPlan
{
    readonly Vault source,target;
    readonly string sourceState,targetState;
    readonly bool migration;
    public List<TransferItem> Items {get;}=[];
    public string Summary=>$"{(migration?"迁移副本":"单向同步")}  ·  共 {Items.Count} 条，{Items.Count(x=>x.Conflict)} 条需确认，{Items.Count(x=>x.Action=="跳过")} 条跳过";
    internal TransferPlan(Vault from,Vault to,bool copy)
    {
        source=from;target=to;migration=copy;
        sourceState=from.SnapshotKey();targetState=to.SnapshotKey();
    }
    public async Task<string> ExecuteAsync()
    {
        var chosen=Items.Where(i=>i.Action is not ("跳过" or "暂不处理")).ToList();
        if(source.SnapshotKey()!=sourceState||target.SnapshotKey()!=targetState)throw new IOException("预览后资料库已有变动，请重新预览。");
        if(chosen.Count==0)return "没有需要写入的内容。源库未修改。";
        if(chosen.Any(i=>!i.Choices.Contains(i.Action)||i.Project.Trim().Length is 0 or >60||i.Project.IndexOfAny(['\r','\n'])>=0))
            throw new IOException("请核对处理方式和目标项目名（1–60 字）。");
        await source.CheckSnapshot(sourceState);
        var updates=new Dictionary<string,(Note Note,string Project)>();
        var mapped=new Dictionary<string,string>();
        var existing=target.Notes.ToDictionary(n=>n.Id);
        foreach(var item in Items)
        {
            var a=item.Source;var b=item.Target;
            if(item.Action=="暂不处理"||a.Deleted&&!migration)continue;
            if(item.Action=="跳过")
            {
                if(b!=null&&a.Deleted==b.Deleted)mapped[a.Id]=b.Id;
                continue;
            }
            bool fork=item.Action=="保留两条", keep=item.Action=="保留目标";
            bool fresh=b==null||fork;
            var n=keep||item.Action=="合并"?b!.Copy():a.Copy();
            if(fresh)
            {
                n.FileName="";n.WriteTime=default;n.Imports=[];
                if(fork||existing.ContainsKey(n.Id)||updates.ContainsKey(n.Id))n.Id=Guid.NewGuid().ToString("N");
                n.Links=[];
            }
            else
            {
                n.Id=b!.Id;n.Created=b.Created;n.FileName=b.FileName;n.WriteTime=b.WriteTime;
                n.Imports=new(b.Imports);n.Links=[..b.Links];
                if(!keep)
                {
                    n.Starred=a.Starred||b.Starred;
                    n.Tags=b.Tags.Union(a.Tags,StringComparer.OrdinalIgnoreCase).ToList();
                    if(item.Action=="合并")
                    {
                        if(n.Thought=="")n.Thought=a.Thought;
                        else if(a.Thought!=""&&n.Thought!=a.Thought&&!n.Thought.EndsWith("\n\n【来源想法】\n"+a.Thought,StringComparison.Ordinal))
                            n.Thought+="\n\n【来源想法】\n"+a.Thought;
                        if(n.Title=="")n.Title=a.Title;
                        if(n.Insight=="")n.Insight=a.Insight;
                        if(n.Background=="")n.Background=a.Background;
                        if(n.KeepContext&&a.KeepContext&&!n.FullTurn&&!a.FullTurn)
                        {
                            if(n.Question=="")n.Question=a.Question;
                            if(n.Context=="")n.Context=a.Context;
                        }
                    }
                }
            }
            if(!n.KeepContext){n.Question="";n.Context="";}
            n.Revision=Guid.NewGuid().ToString("N");
            n.Imports[a.Id]=new(item.Stamp,n.Revision,item.Generation+(fork?1:0),a.ProjectId);
            updates.Add(n.Id,(n,keep?item.TargetProject:item.Project.Trim()));
            if(!n.Deleted||a.Deleted)mapped.Add(a.Id,n.Id);
        }
        // Map both ends using the final IDs. No source-only or self links are copied.
        var blocked=Items.Where(i=>i.Action is "保留目标" or "暂不处理").Select(i=>i.Source.Id).ToHashSet();
        void Attach(string id,string other)
        {
            if(!updates.TryGetValue(id,out var update))
            {
                if(!existing.TryGetValue(id,out var old)||old.Links.Contains(other))return;
                update=(old.Copy(),target.ProjectName(old.ProjectId));update.Item1.Revision=Guid.NewGuid().ToString("N");
                updates[id]=update;
            }
            if(!update.Note.Links.Contains(other))update.Note.Links.Add(other);
        }
        foreach(var i in Items)
        {
            if(!mapped.TryGetValue(i.Source.Id,out var id)||blocked.Contains(i.Source.Id))continue;
            foreach(var peer in i.Source.Links)
            {
                if(blocked.Contains(peer)||!mapped.TryGetValue(peer,out var other)||id==other||
                    !updates.ContainsKey(id)&&!updates.ContainsKey(other))continue;
                Attach(id,other);Attach(other,id);
            }
        }
        await target.ApplyTransfer(updates.Values.ToArray(),targetState);
        return $"已确认写入 {updates.Count} 条，暂不处理 {Items.Count(i=>i.Action=="暂不处理")} 条。源库未修改。";
    }
}
