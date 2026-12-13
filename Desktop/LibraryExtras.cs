using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

namespace Shiju;

internal sealed partial class NotebookPage
{
    void RequireIdleLibrary()
    {
        if(IsOrganizing)throw new IOException("请等待整理结束后再操作资料库。");
    }

    View BackupPane()
    {
        var book=current;
        var root=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var panel=Column(10,Text("备份与恢复",17,Ink,true),
            Text("ZIP 是明文文件，包含原句、想法、上下文和回收站。远程备份还包含该库的项目映射。请放在受信任的本机目录。",13,Faint));
        var folder=Input("现有本机文件夹的完整路径",root);
        panel.Children.Add(Field("备份保存位置与导入时的父目录",folder));
        string LocalDirectory()
        {
            var path=(folder.Text??"").Trim().Trim('"');
            if(!Path.IsPathFullyQualified(path)||!Directory.Exists(path)||path.StartsWith(@"\\",StringComparison.Ordinal))
                throw new IOException("请填写已有的本机文件夹绝对路径。");
            return Path.GetFullPath(path);
        }
        var actions=Row(8);
        if(book!=null)
        {
            panel.Children.Add(Text("当前资料库  ·  "+viewing!.Label,13,Main,true));
            actions.Children.Add(Run("导出 ZIP",async()=>{
                RequireIdleLibrary();
                if(book.Skipped>0)throw new IOException("有未能读取的文件。请先修复后再导出，避免遗漏摘录。");
                var output=Path.Combine(LocalDirectory(),"Shiju-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip");
                if(!await DisplayAlertAsync("将当前资料库导出到本机？",
                    $"{viewing!.Label}\n含回收站共 {book.Notes.Count} 条。请确认允许在本机写入明文备份。\n\n{output}","导出","取消"))return;
                await book.CheckSnapshot(book.SnapshotKey());
                await Task.Run(()=>book.Export(output));
                SetStatus("已导出到 "+output);
            }));
        }
        actions.Children.Add(Run("导入 ZIP 到新目录",async()=>{
            RequireIdleLibrary();
            string parent=LocalDirectory();
            var file=await FilePicker.Default.PickAsync(new PickOptions{PickerTitle="选择可信的拾句 ZIP 备份"});
            if(file==null)return;
            var zip=file.FullPath;
            if(string.IsNullOrWhiteSpace(zip)||!File.Exists(zip)||!string.Equals(Path.GetExtension(zip),".zip",StringComparison.OrdinalIgnoreCase))
                throw new IOException("请选取本机上可以读取的拾句 ZIP 文件。");
            if(!await DisplayAlertAsync("导入本机副本？",
                $"{file.FileName}\n\n将在 {parent} 中新建一个带日期的资料库并打开。不会覆盖现有资料库或改变保存规则。服务器目录映射不会应用到本机。","导入","取消"))return;
            string result=await Task.Run(()=>Vault.Import(zip,parent));
            var local=new Shelf(result);
            var imported=await local.Open();
            if(!additional.Contains(local))additional.Add(local);
            search.Text="";selected="";
            Adopt(imported,local);
            Show(2);
            SetStatus($"已导入 {imported.Notes.Count} 条，跳过 {imported.Skipped} 个异常文件。新目录为 {result}",imported.Skipped>0);
        }));
        panel.Children.Add(actions);
        if(book==null)return Box(panel,Linen);

        if(book.Remote==null&&!Shelf.SameFolder(book.Root,cfg.VaultPath))
            panel.Children.Add(Run("将当前目录设为本机默认库",async()=>{
                RequireIdleLibrary();
                if(!await DisplayAlertAsync("更改本机默认库？",book.Root+
                    "\n仅在跟随来源时影响新的本机摘录。已指定的统一库及已有笔记保持不变。","更改","取消"))return;
                var previous=cfg.VaultPath;var wasRemote=cfg.UseRemote;
                var paths=cfg.Mappings;var previousOther=cfg.OtherMappings;
                cfg.OtherMappings=new(previousOther){[Path.GetFullPath(previous)]=paths};
                cfg.Mappings=cfg.OtherMappings.Remove(book.Root,out var found)?found:[];
                cfg.VaultPath=book.Root;cfg.UseRemote=false;
                try{cfg.Save();}
                catch{cfg.VaultPath=previous;cfg.Mappings=paths;cfg.OtherMappings=previousOther;cfg.UseRemote=wasRemote;throw;}
                if(!additional.Contains(new Shelf(previous)))additional.Add(new Shelf(previous));
                RebuildShelves();Show(2);SetStatus("本机默认库已更新。");
            }));

        var projects=book.Projects.Where(x=>x.Id!="inbox").ToArray();
        if(projects.Length>0)
        {
            var choose=Pick("选择项目",projects.Select(p=>p.Name).ToArray());
            panel.Children.Add(Text("当前库的项目",15,Ink,true));
            panel.Children.Add(Split(choose,Run("重命名",async()=>{
                RequireIdleLibrary();
                if(choose.SelectedIndex<0)return;
                var project=projects[choose.SelectedIndex];
                var name=await DisplayPromptAsync("重命名项目","保留目录、摘录及关联，仅修改项目显示名称。","保存","取消",maxLength:60,initialValue:project.Name);
                if(name==null||name.Trim()==project.Name)return;
                await book.Write(v=>v.Rename(project.Id,name));
                Adopt(book,viewing!);Show(2);SetStatus("项目名称已更新。");
            }),GridLength.Star,GridLength.Auto));
        }

        var trash=book.Notes.Where(x=>x.Deleted).OrderByDescending(x=>x.Created).ToArray();
        panel.Children.Add(Text($"回收站  ·  {trash.Length} 条",15,Ink,true));
        if(trash.Length>0)
        {
            var pick=Pick("选择已移除的摘录",trash.Select(x=>$"{x.Created:yyyy-MM-dd}  ·  {book.ProjectName(x.ProjectId)}  ·  {Note.Short(x.Title,40)}").ToArray());
            var preview=ReadOnly(trash[0].Quote,14);
            preview.MaximumHeightRequest=135;
            pick.SelectedIndexChanged+=(_,_)=>preview.Text=pick.SelectedIndex<0?"":trash[pick.SelectedIndex].Quote;
            panel.Children.Add(Split(pick,Run("恢复摘录",async()=>{
                RequireIdleLibrary();
                if(pick.SelectedIndex<0)return;
                var original=trash[pick.SelectedIndex];
                if(!await DisplayAlertAsync("恢复这条摘录？",original.Title+"\n将恢复到当前库的「"+book.ProjectName(original.ProjectId)+"」。","恢复","取消"))return;
                var copy=original.Copy();copy.Deleted=false;
                await book.Write(v=>v.Save(copy));
                ResetFilter();selected=copy.Id;Adopt(book,viewing!);Show(0);SetStatus("已恢复到 "+book.ProjectName(copy.ProjectId));
            }),GridLength.Star,GridLength.Auto));
            panel.Children.Add(preview);
        }
        return Box(panel,Linen);
    }

    void RelatedAndTrash(Note n,VerticalStackLayout body)
    {
        var book=current!;
        bool Linked(Note peer)=>n.Links.Contains(peer.Id)||peer.Links.Contains(n.Id);
        void GoTo(Note peer)
        {
            SelectNote(peer.Id);
        }
        async Task Toggle(Note peer)
        {
            if(n.ContextUnavailable||peer.ContextUnavailable)throw new IOException("共享上下文缺失或损坏，恢复资料库文件后才能编辑关联。");
            EnsureEditable(n);EnsureEditable(peer);
            bool remove=Linked(peer);
            if(!await DisplayAlertAsync(remove?"解除双向关联？":"建立双向关联？",
                $"{n.Title}\n↔  {peer.Title}\n\n操作后会刷新当前卡片。",remove?"解除":"关联","取消"))return;
            await book.Write(v=>v.ToggleLink(n,peer));
            RefreshCards();SetStatus(remove?"已解除关联。":"已关联两条摘录。");
        }
        if(n.Deleted)
        {
            body.Children.Add(Text("回收站",17,Ink,true));
            body.Children.Add(Text("这条摘录已移入回收站，恢复后会回到它原来的项目。",13,Faint));
            var restore=SmallRun("恢复摘录",async()=>{
                if(n.ContextUnavailable)throw new IOException("共享上下文缺失或损坏，恢复资料库文件后才能恢复。");
                EnsureEditable(n);
                if(!await DisplayAlertAsync("恢复这条摘录？",n.Title+"\n将恢复到「"+book.ProjectName(n.ProjectId)+"」。","恢复","取消"))return;
                var copy=n.Copy();copy.Deleted=false;
                await book.Write(v=>v.Save(copy));
                SelectNote(copy.Id);SetStatus("已恢复到 "+book.ProjectName(copy.ProjectId));
            },true);
            restore.IsEnabled=!n.ContextUnavailable;
            body.Children.Add(restore);
            return;
        }

        var conversation=ChatLinks.ThreadKey(n);
        if(conversation!="")
        {
            var peers=book.Notes.Where(x=>x.Id!=n.Id&&!x.Deleted&&ChatLinks.ThreadKey(x)==conversation)
                .OrderByDescending(x=>TurnContexts.SameTurn(n,x)).ThenByDescending(x=>x.Created).ToArray();
            if(peers.Length>0)
            {
                body.Children.Add(Text("同一对话的其他摘录  ·  "+peers.Length,15,Ink,true));
                foreach(var peer in peers)
                {
                    bool same=TurnContexts.SameTurn(n,peer);
                    var jump=SmallButton((same?"同轮  ·  ":"")+Note.Short(peer.Title,44),()=>GoTo(peer));
                    jump.HorizontalOptions=LayoutOptions.Fill;
                    body.Children.Add(Split(jump,Text(book.ProjectName(peer.ProjectId)+"  ·  "+peer.Created.ToString("MM/dd HH:mm"),11,Faint),GridLength.Star,GridLength.Auto,7));
                }
            }
        }

        var manual=Column(8);
        manual.IsVisible=false;
        body.Children.Add(Split(Text("相关灵感",15,Ink,true),
            SmallButton("手动关联",()=>manual.IsVisible=!manual.IsVisible),GridLength.Star,GridLength.Auto));
        body.Children.Add(manual);
        void RelatedRow(Note peer,string reason)
        {
            bool sameTurn=TurnContexts.SameTurn(n,peer);
            var go=SmallButton((sameTurn?"同轮 · ":"")+Note.Short(peer.Title,35),()=>GoTo(peer));
            go.HorizontalOptions=LayoutOptions.Fill;
            var toggle=SmallRun(Linked(peer)?"解除关联":"关联",()=>Toggle(peer));
            toggle.IsEnabled=!n.ContextUnavailable&&!peer.ContextUnavailable;
            body.Children.Add(Split(go,toggle,GridLength.Star,GridLength.Auto,6));
            body.Children.Add(Text(book.ProjectName(peer.ProjectId)+"  ·  "+reason,12,Faint));
        }
        foreach(var peer in book.Notes.Where(x=>x.Id!=n.Id&&!x.Deleted&&Linked(x)))RelatedRow(peer,"已关联");
        foreach(var (peer,why) in book.Search.Related(n,book.Notes))RelatedRow(peer,why);
        var query=Input("输入关键词，查找要关联的其他摘录");
        var results=Column(8);
        void Match()
        {
            results.Children.Clear();
            string term=(query.Text??"").Trim();
            if(term==""){results.Children.Add(Text("请输入关键词。",13,Faint));return;}
            var ids=book.Search.Find(term);
            var peers=book.Notes.Where(x=>!x.Deleted&&x.Id!=n.Id&&ids.Contains(x.Id)&&!Linked(x)).OrderByDescending(x=>x.Created).Take(11).ToList();
            if(peers.Count==0)results.Children.Add(Text("没有找到尚未关联的摘录。",13,Faint));
            foreach(var peer in peers.Take(10))
            {
                var toggle=SmallRun("关联",()=>Toggle(peer));toggle.IsEnabled=!n.ContextUnavailable&&!peer.ContextUnavailable;
                results.Children.Add(Split(Column(4,Text(peer.Title,14,Ink,true),Text(Note.Short(peer.Quote,76),13,Faint)),
                    toggle,GridLength.Star,GridLength.Auto));
            }
            if(peers.Count>10)results.Children.Add(Text("显示最近的 10 条，可增加关键词缩小范围。",13,Faint));
        }
        query.Completed+=(_,_)=>Match();
        query.TextChanged+=(_,_)=>results.Children.Clear();
        manual.Children.Add(Split(query,Act("查找关联",Match),GridLength.Star,GridLength.Auto));
        manual.Children.Add(results);
    }
}
