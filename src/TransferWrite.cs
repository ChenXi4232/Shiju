namespace Shiju;

internal sealed partial class Vault
{
    string storageKey="";
    internal string StorageKey=>(Remote==null?"local:":"ssh:")+storageKey;
    DateTime catalogTime;
    internal string VersionOf(Note n)=>n.Revision+"."+(Remote==null?n.WriteTime.Ticks.ToString():remoteFiles[n.FileName].Version);
    internal string SnapshotKey()=>JsonSerializer.Serialize(new{Projects,Notes=Notes.Select(n=>new{n.Id,n.ProjectId,v=VersionOf(n)})});
    Dictionary<string,string> Versions()=>remoteFiles.ToDictionary(k=>k.Key,k=>k.Value.Version);
    const string ConflictMessage="预览后资料库有变动。请刷新并重新预览，未覆盖新版本。";
    public async Task CheckSnapshot(string expected)
    {
        if(SnapshotKey()!=expected)throw new IOException(ConflictMessage);
        if(Remote!=null)
        {
            await pipe!.Call(new{op="check",expected=Versions()});
            return;
        }
        int count=0;
        foreach(var folder in Projects.Select(p=>p.Folder).Append("回收站").Distinct())
        {
            var path=Path.Combine(Root,folder);
            if(!Directory.Exists(path))continue;
            if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException(ConflictMessage);
            count+=Directory.EnumerateFiles(path,"*.md").Count();
        }
        if(count!=Notes.Count||!File.Exists(Catalog)||File.GetLastWriteTimeUtc(Catalog)!=catalogTime||
           Notes.Any(n=>!File.Exists(n.FileName)||File.GetLastWriteTimeUtc(n.FileName)!=n.WriteTime))
            throw new IOException(ConflictMessage);
        foreach(var key in Notes.Select(n=>n.ContextRef).Where(id=>id!="").Distinct().Select(TurnContexts.Key))
        {
            if(!turns.TryGetValue(key,out var prior))throw new IOException(BadTurn);
            CheckTurn(key,prior);
        }
    }
    internal async Task ApplyTransfer((Note Note,string Project)[] updates,string expected)
    {
        if(Remote!=null)
        {
            await WriteCore(copy=>{
                if(SnapshotKey()!=expected)throw new IOException(ConflictMessage);
                foreach(var (n,project) in updates)
                {
                    var p=copy.GetOrCreate(project);
                    n.ProjectId=p.Id;
                    string name=n.FileName==""?NewFile(n):Path.GetFileName(n.FileName);
                    var path=(n.Deleted?"回收站":p.Folder)+"/"+name;
                    if(copy.staged!.ContainsKey(path))throw new IOException("检测到重名文件，请核对项目。");
                    copy.StageNote(n,path);
                }
            },true);
            return;
        }
        await gate.WaitAsync();
        try
        {
            using var held=new FileStream(Path.Combine(Root,".shiju","transfer.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            await CheckSnapshot(expected);
            // Plan project creation in memory. Never change the live catalog during preview.
            var stagedBook=new Vault(this);
            var batch=stagedBook.stagedTurns!;
            var changes=new Dictionary<string,string?>(StringComparer.OrdinalIgnoreCase);
            var originals=new Dictionary<string,string?>(StringComparer.OrdinalIgnoreCase);
            var written=new List<string>();
            foreach(var (n,project) in updates)
            {
                var p=stagedBook.GetOrCreate(project);n.ProjectId=p.Id;
                var directory=Path.Combine(Root,n.Deleted?"回收站":p.Folder);
                if(Directory.Exists(directory)&&File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("目标目录为链接，已停止写入。");
                string filename=n.FileName==""?NewFile(n):Path.GetFileName(n.FileName);
                string path=Path.Combine(directory,filename);
                if(!string.Equals(n.FileName,path,StringComparison.OrdinalIgnoreCase))
                {
                    if(File.Exists(path))throw new IOException("目标存在同名文件，原文件已保留。");
                    if(n.FileName!="")changes.Add(n.FileName,null);
                }
                if(n.State=="已存服务器")n.State="本地";
                batch.Prepare(n);
                changes.Add(path,Format(n));n.FileName=path;
            }
            foreach(var (key,doc) in batch.Changes)changes.Add(LocalTurnPath(key),JsonSerializer.Serialize(doc,Json));
            if(stagedBook.Projects.Count!=Projects.Count)changes[Catalog]=JsonSerializer.Serialize(stagedBook.Projects,Json);
            foreach(var key in changes.Keys)
            {
                if(File.Exists(key)&&File.GetAttributes(key).HasFlag(FileAttributes.ReparsePoint))throw new IOException("目标文件为链接，已停止写入。");
                originals[key]=File.Exists(key)?File.ReadAllText(key):null;
            }
            await CheckSnapshot(expected);
            batch.Verify();
            try
            {
                foreach(var (key,contents) in changes.OrderBy(k=>k.Value==null?2:k.Key.EndsWith(".md",StringComparison.OrdinalIgnoreCase)?1:0))
                {
                    if(contents==null)File.Delete(key);
                    else Put(key,contents);
                    written.Add(key);
                }
            }
            catch
            {
                bool partial=false;
                foreach(var key in written.AsEnumerable().Reverse())
                {
                    try{if(originals[key] is {} prior)Put(key,prior);else File.Delete(key);}
                    catch{partial=true;}
                }
                throw new IOException(partial?"回滚未全部完成，请重新打开目标核对。源库未修改。":"传输中断，已还原本批次文件。请重新预览。");
            }
            Projects.Clear();Projects.AddRange(stagedBook.Projects);catalogTime=File.GetLastWriteTimeUtc(Catalog);
            batch.Publish();
            var ids=updates.Select(x=>x.Note.Id).ToHashSet();Notes.RemoveAll(n=>ids.Contains(n.Id));
            foreach(var (n,_) in updates){n.WriteTime=File.GetLastWriteTimeUtc(n.FileName);Notes.Add(n);}
            Search.Rebuild(Notes);
        }
        finally{gate.Release();}
    }
    static string NewFile(Note n)=>$"{n.Created:yyyy-MM-dd}-{Safe(Note.Short(n.Title,24))}-{n.Id}.md";
}
