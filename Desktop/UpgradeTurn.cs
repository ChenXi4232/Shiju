namespace Shiju;

internal sealed partial class NotebookPage
{
    // Revisit only the explicitly selected turn. Never ask a model to recover a
    // missing quote, or guess between repeated passages on another card.
    async Task UpgradeTurn(Note n)
    {
        EnsureEditable(n);RequireIdleLibrary();
        var book=current!;
        if(n.FullTurn||n.Deleted||!TurnContexts.Eligible(n))return;
        if(book.Skipped>0)throw new IOException("资料库中有未能读取的文件，请先恢复并重新打开。");
        var snapshot=book.SnapshotKey();
        var siblings=book.Notes.Where(x=>!x.FullTurn&&!x.Deleted&&TurnContexts.SameTurn(n,x)).ToArray();
        string question,answer;
        var existing=book.Notes.Where(x=>x.FullTurn&&!x.Deleted&&TurnContexts.SameTurn(n,x))
            .DistinctBy(x=>(x.Question,x.Context)).Take(2).ToArray();
        if(existing.Length==1&&Codex.QuoteRanges(existing[0].Context,n.Quote).Any())
        {
            question=existing[0].Question;answer=existing[0].Context;
        }
        else
        {
            if(n.Origin!=""&&Shelf.Verified(cfg,n.Origin)==null)
                throw new IOException("请先在「存储与同步」中添加这条摘录的原 SSH 主机。");
            SetStatus("正在从原 Codex 会话读取本轮问答…");
            var window=new ReadWindow(Turn:n.TurnId,Item:n.ItemId,Full:true);
            var source=await Task.Run(()=>n.Origin==""?
                Codex.Locate(n.ThreadId,n.Quote,n.Limit,40,window):
                RemoteSource.Locate(n.Origin,n.ThreadId,n.Quote,n.Limit,40,window));
            var hit=source.Hits.FirstOrDefault(h=>h.Turn==n.TurnId&&h.Item==n.ItemId&&h.Start>=0);
            if(hit==null)throw new IOException("未能在原轮次和原消息中确认这句话，已保留现有片段。");
            question=hit.FullQuestion;answer=hit.FullAnswer;
        }
        var updates=new List<(Note Note,string Project)>();
        foreach(var old in siblings)
        {
            var places=Codex.QuoteRanges(answer,old.Quote).Take(old.Id==n.Id?13:2).ToArray();
            if(places.Length==0||places.Length>1&&old.Id!=n.Id)continue;
            int index=0;
            if(places.Length>1)
            {
                if(places.Length>12)throw new IOException("原句在这轮问答中重复过多，请选择更长的原句重新摘录。");
                var options=places.Select((p,i)=>$"{i+1}  ·  {Note.Short(Codex.Slice(answer,p.Start,85),85)}").ToArray();
                index=Array.IndexOf(options,await DisplayActionSheetAsync("请选择原文中的位置","取消",null,options));
                if(index<0){SetStatus("已保留原片段。");return;}
            }
            var changed=old.Copy();
            var (position,length)=places[index];
            if(!TurnAnchor.Attach(changed,question,answer,position,length,index))continue;
            changed.Revision=Guid.NewGuid().ToString("N");
            updates.Add((changed,book.ProjectName(changed.ProjectId)));
        }
        if(!updates.Any(u=>u.Note.Id==n.Id))throw new IOException("没有找到可靠的原文位置，已保留原片段。");
        string skipped=updates.Count==siblings.Length?"":$"另有 {siblings.Length-updates.Count} 条位置不确定，保留原样。";
        if(!await DisplayAlertAsync("保存本轮完整问答？",
            $"{viewing!.Label}\n\n{Note.Short(question,86)}\n\n本轮共 {question.Length+answer.Length:N0} 个字符。将把 {updates.Count} 条摘录改为按位置引用，保留各自的个人想法和整理结果。{skipped}"+
            "不会请求 AI。其他设备需要拾句 1.6 或更新版本才能读取。","保存并标记","取消"))
        {SetStatus("已取消补全，原片段未改动。");return;}
        await book.ApplyTransfer(updates.ToArray(),snapshot);
        selected=n.Id;RefreshCards();
        SetStatus($"已为 {updates.Count} 条摘录补全本轮问答。"+skipped);
    }
}
