namespace Shiju;

internal sealed partial class Vault
{
    const string CatalogKey=".shiju/projects.json", PathsKey=".shiju/mappings.json";
    public RemoteProfile? Remote {get;}
    public bool Disconnected {get;private set;}
    private readonly SshPipe? pipe;
    private Dictionary<string,string> remoteMappings=new(StringComparer.Ordinal);
    private readonly Dictionary<string,RemoteEntry> remoteFiles=new(StringComparer.Ordinal);
    private readonly Dictionary<string,RemoteChange>? staged;
    private readonly TurnBatch? stagedTurns;
    readonly object localGate=new();
    readonly SemaphoreSlim gate=new(1,1);
    Dictionary<string,string> LocalMappings(Settings cfg)
    {
        if(Shelf.SameFolder(Root,cfg.VaultPath))return cfg.Mappings;
        if(!cfg.OtherMappings.TryGetValue(Root,out var entries))cfg.OtherMappings[Root]=entries=[];
        return entries;
    }
    public IReadOnlyDictionary<string,string> Paths(Settings settings)=>Remote==null?LocalMappings(settings):remoteMappings;
    string MappingKey(string path)=>Remote==null?path.ToUpperInvariant():path.TrimEnd('/') is { Length:>0 } s?s:"/";
    public void SetMapping(Settings settings,string cwd,string? projectId)
    {
        if(string.IsNullOrWhiteSpace(cwd))return;
        if(Remote!=null && !cwd.StartsWith('/'))throw new IOException("远程项目请填写以 / 开头的 Linux 目录。");
        var dict=Remote==null?LocalMappings(settings):remoteMappings;
        string key=MappingKey(cwd);
        if(projectId==null)dict.Remove(key);
        else if(dict.GetValueOrDefault(key)==projectId)return;
        else dict[key]=projectId;
        if(Remote==null)settings.Save();
        else Stage(PathsKey,JsonSerializer.Serialize(dict,Json));
    }
    void WriteProjects(IEnumerable<Project> list)
    {
        var raw=JsonSerializer.Serialize(list,Json);
        if(staged==null){Put(Catalog,raw);catalogTime=File.GetLastWriteTimeUtc(Catalog);}else Stage(CatalogKey,raw);
    }
    public static async Task<Vault> OpenRemote(RemoteProfile remote,bool create=false,bool test=false)
    {
        var channel=new SshPipe(remote.Alias);
        try
        {
            var result=await channel.Call(new{op=test?"testOpen":"open",root=remote.Folder,create},35).ConfigureAwait(false);
            if(test)remote=remote with {Folder=result.GetProperty("scratch").GetString()!};
            var files=result.GetProperty("files").Deserialize<Dictionary<string,RemoteEntry>>(SshPipe.Options)!;
            return new Vault(remote,channel,files){storageKey=result.GetProperty("storageKey").GetString()!};
        }
        catch {channel.Dispose();throw;}
    }
    Vault(RemoteProfile profile,SshPipe channel,Dictionary<string,RemoteEntry> files)
    {
        Remote=profile;pipe=channel;Root=profile.ToString();remoteFiles=files;
        Projects=JsonSerializer.Deserialize<List<Project>>(files[CatalogKey].Text)??[];
        if(!Projects.Contains(new Project("inbox","收件箱","收件箱"))||
           Projects.Any(p=>string.IsNullOrWhiteSpace(p.Name)||p.Folder!=Safe(p.Folder)||p.Folder is ".shiju" or "回收站"||
            (p.Id!="inbox"&&!Guid.TryParseExact(p.Id,"N",out _)))||
           Projects.Select(p=>p.Id).Distinct().Count()!=Projects.Count)
            throw new IOException("远程项目清单无效。");
        remoteMappings=JsonSerializer.Deserialize<Dictionary<string,string>>(files[PathsKey].Text)??[];
        var ids=new HashSet<string>();
        foreach(var (name,file) in files)
        {
            if(!name.EndsWith(".md",StringComparison.Ordinal))continue;
            try
            {
                var n=Parse(file.Text,name);
                if(!ids.Add(n.Id))throw new InvalidDataException();
                RestoreTurn(n);
                n.WriteTime=DateTime.UtcNow;
                if(n.State=="整理中"){n.State="待整理"; n.Error="另一台设备可能仍在整理，请先刷新再决定是否重试。";}
                Notes.Add(n);
            }
            catch {Skipped++;}
        }
        Search=new SearchIndex(":memory:");Search.Rebuild(Notes);
    }
    // A working copy references unchanged notes. Only a successful server acknowledgement
    // publishes edits to the UI. Conflicts and lost replies leave the original view intact.
    Vault(Vault original)
    {
        Root=original.Root;Remote=original.Remote;Search=original.Search;
        Projects=[..original.Projects];Notes=[..original.Notes];
        remoteFiles=original.remoteFiles;remoteMappings=new(original.remoteMappings,StringComparer.Ordinal);
        staged=new(StringComparer.Ordinal);
        stagedTurns=new TurnBatch(original);
    }
    void Stage(string name,string? text)
    {
        if(staged==null)throw new InvalidOperationException("远程修改必须等待服务器确认。");
        staged[name]=new(text,remoteFiles.GetValueOrDefault(name)?.Version??"");
    }
    void StageNote(Note n,string name)
    {
        int i=Notes.FindIndex(x=>x.Id==n.Id);
        if(i>=0 && (Notes[i].WriteTime!=n.WriteTime||Notes[i].FileName!=n.FileName))
            throw new IOException("这条摘录已更新，请重新打开后编辑。");
        if(n.FileName!=name&&remoteFiles.ContainsKey(name))throw new IOException("远程同名文件已存在。");
        if(n.FileName!="" && n.FileName!=name)Stage(n.FileName,null);
        var next=n.Copy();next.WriteTime=DateTime.UtcNow;next.FileName=name;
        stagedTurns!.Prepare(next);
        n.ContextRef=next.ContextRef;n.ContextPart=next.ContextPart;n.SharedQuestion=next.SharedQuestion;n.QuestionPart=next.QuestionPart;
        if(next.State=="本地")next.State="已存服务器";
        Stage(name,Format(next));
        if(i<0)Notes.Add(next);else Notes[i]=next;
    }
    public Task Write(Action<Vault> mutate)=>WriteCore(mutate,false);
    void WriteLocal(Action mutate)
    {
        if(Monitor.IsEntered(localGate)){mutate();return;}
        lock(localGate)
        {
            using var held=new FileStream(Path.Combine(Root,".shiju","transfer.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            if(!File.Exists(Catalog)||File.GetLastWriteTimeUtc(Catalog)!=catalogTime)
                throw new IOException("资料库项目已在其他窗口更新。请重新打开资料库后再试。");
            mutate();
        }
    }
    async Task WriteCore(Action<Vault> mutate,bool transferring)
    {
        if(Remote==null){WriteLocal(()=>mutate(this));return;}
        await gate.WaitAsync();
        try
        {
            if(Disconnected)throw new IOException("连接已中断，未切回本地。请重新连接并核对远程记录。");
            var copy=new Vault(this);
            mutate(copy);
            foreach(var (key,doc) in copy.stagedTurns!.Changes)copy.Stage(key,JsonSerializer.Serialize(doc,Json));
            if(copy.staged!.Count==0)return;
            JsonElement result;
            try{result=transferring?
                await pipe!.Call(new{op="transfer",changes=copy.staged,expected=Versions()},120):
                await pipe!.Call(new{op="commit",changes=copy.staged,turns=copy.stagedTurns.Reads});}
            catch(IOException ex)
            {
                if(ex.Message.Contains("SSH")||ex.Message.Contains("连接已失效"))Disconnected=true;
                throw;
            }
            var versions=result.GetProperty("versions");
            foreach(var (name,change) in copy.staged)
            {
                if(change.text==null)remoteFiles.Remove(name);
                else remoteFiles[name]=new(change.text,versions.GetProperty(name).GetString()!);
            }
            Projects.Clear();Projects.AddRange(copy.Projects);
            copy.stagedTurns.Publish();
            remoteMappings=copy.remoteMappings;
            Notes.Clear();Notes.AddRange(copy.Notes);
            foreach(var n in Notes.Where(n=>copy.staged.ContainsKey(n.FileName)))Search.Upsert(n);
        }
        finally{gate.Release();}
    }
}
