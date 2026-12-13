using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Graphics;

namespace Shiju;

internal readonly record struct TurnHighlight(int Start,int Length,string NoteId,bool Current);

internal sealed partial class NotebookPage
{
    // Exposed as a pure mapping step so overlap and UTF-16 offsets can be checked
    // independently from the native text renderer.
    internal static IReadOnlyList<TurnHighlight> BuildTurnHighlights(string reply,Note selected,IEnumerable<Note> notes)
    {
        if(string.IsNullOrEmpty(reply))return Array.Empty<TurnHighlight>();
        var ranges=new List<(int Start,int End,string Id,bool Current)>();

        void Add(Note note,bool isCurrent)
        {
            if(string.IsNullOrWhiteSpace(note.Quote))return;
            int start=note.QuoteStart,length=note.QuoteLength;
            if(note.FullTurn&&note.Context==reply&&start>=0&&length>0&&start<=reply.Length-length)
            {
                ranges.Add((start,start+length,note.Id,isCurrent));
                return;
            }
            var found=Codex.QuoteRanges(reply,note.Quote).ToArray();
            if(found.Length==1)ranges.Add((found[0].Start,found[0].Start+found[0].Length,note.Id,isCurrent));
        }

        Add(selected,true);
        foreach(var note in notes)
        {
            if(note.Id==selected.Id||note.Deleted)continue;
            if(TurnContexts.SameTurn(selected,note))Add(note,false);
        }

        if(ranges.Count==0)return Array.Empty<TurnHighlight>();
        // Build disjoint intervals. Current-card ranges win overlaps so a tap is
        // deterministic; the item list below still exposes every overlapping note.
        var boundaries=ranges.SelectMany(r=>new[]{r.Start,r.End}).Distinct().Order().ToArray();
        var output=new List<TurnHighlight>();
        for(int i=0;i+1<boundaries.Length;i++)
        {
            int start=boundaries[i],end=boundaries[i+1];
            if(end<=start)continue;
            var active=ranges.Where(r=>r.Start<end&&r.End>start)
                .OrderByDescending(r=>r.Current).ThenBy(r=>r.Id,StringComparer.Ordinal).ToArray();
            if(active.Length==0)continue;
            var winner=active[0];
            var prior=output.Count>0?output[^1]:(TurnHighlight?)null;
            if(prior is {} old&&old.NoteId==winner.Id&&old.Current==winner.Current&&old.Start+old.Length==start)
                output[^1]=old with{Length=end-old.Start};
            else output.Add(new(start,end-start,winner.Id,winner.Current));
        }
        return output;
    }

    View TurnReader(Note n)
    {
        var panel=Column(5);
        panel.Margin=new Thickness(0,2,0,2);
        var content=Column(7);content.IsVisible=false;
        var loaded=false;
        Button? expand=null;
        expand=SmallButton("展开本轮问答",()=>{
            if(!loaded)
            {
                loaded=true;
                var notes=current!.Notes.Where(x=>!x.Deleted&&TurnContexts.SameTurn(n,x))
                    .OrderBy(x=>x.Created).ThenBy(x=>x.Id,StringComparer.Ordinal).ToArray();
                var marks=BuildTurnHighlights(n.Context,n,notes);
                if(n.Question!="")content.Children.Add(Column(3,Text("用户",12,Faint,true),TurnPlainText(n.Question,14)));
                content.Children.Add(Text("助手",12,Faint,true));
                content.Children.Add(TurnReply(n.Context,marks));
                if(notes.Length>1)
                {
                    content.Children.Add(Text("本轮摘录",12,Faint,true));
                    foreach(var item in notes)
                    {
                        bool active=item.Id==n.Id;
                        var row=SmallButton((active?"当前 · ":"同轮 · ")+Note.Short(item.Title,38),()=>SelectNote(item.Id),active);
                        row.HorizontalOptions=LayoutOptions.Fill;
                        content.Children.Add(row);
                    }
                }
            }
            content.IsVisible=!content.IsVisible;
            expand!.Text=content.IsVisible?"收起本轮问答":"展开本轮问答";
        });
        var copy=SmallRun("复制本轮问答",()=>Clipboard.Default.SetTextAsync(
            (n.Question==""?"":"用户：\n"+n.Question+"\n\n")+"助手：\n"+n.Context));
        expand.HorizontalOptions=LayoutOptions.Start;
        panel.Children.Add(Split(expand,copy,GridLength.Star,GridLength.Auto,5));
        panel.Children.Add(content);
        return panel;
    }

    View TurnPlainText(string value,double size)
    {
#if WINDOWS
        return ReadingText(value,size);
#else
        return new Label{Text=value,FontSize=size,TextColor=Ink,LineBreakMode=LineBreakMode.WordWrap,
            HorizontalOptions=LayoutOptions.Fill,VerticalOptions=LayoutOptions.Start};
#endif
    }

    static readonly Color OtherHighlight=Color.FromArgb("#FFE3A0");
    View TurnReply(string reply,IReadOnlyList<TurnHighlight> marks)
    {
#if WINDOWS
        var label=new Label{Text=reply,FontSize=14,TextColor=Ink,LineBreakMode=LineBreakMode.WordWrap,
            HorizontalOptions=LayoutOptions.Fill,VerticalOptions=LayoutOptions.Start};
        label.HandlerChanged+=(_,_)=>{
            if(label.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBlock native)
            {
                native.IsTextSelectionEnabled=true;
                native.TextHighlighters.Clear();
                foreach(var mark in marks)
                {
                    var color=mark.Current?Main:OtherHighlight;
                    var foreground=mark.Current?OnMain:Color.FromArgb("#30200A");
                    byte Channel(float value)=>(byte)Math.Clamp((int)Math.Round(value*255),0,255);
                    var highlighter=new Microsoft.UI.Xaml.Documents.TextHighlighter
                    {
                        Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(
                            Channel(color.Alpha),Channel(color.Red),Channel(color.Green),Channel(color.Blue))),
                        Foreground=new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(
                            Channel(foreground.Alpha),Channel(foreground.Red),Channel(foreground.Green),Channel(foreground.Blue)))
                    };
                    highlighter.Ranges.Add(new(){StartIndex=mark.Start,Length=mark.Length});
                    native.TextHighlighters.Add(highlighter);
                }
            }
        };
        return label;
#else
        var formatted=new FormattedString();
        int cursor=0;
        foreach(var mark in marks)
        {
            if(mark.Start<cursor||mark.Start+mark.Length>reply.Length)continue;
            if(mark.Start>cursor)formatted.Spans.Add(new Span{Text=reply[cursor..mark.Start],TextColor=Ink});
            var span=new Span{Text=reply.Substring(mark.Start,mark.Length),
                BackgroundColor=mark.Current?Main:OtherHighlight,TextColor=mark.Current?OnMain:Color.FromArgb("#30200A"),
                FontAttributes=FontAttributes.Bold,TextDecorations=TextDecorations.Underline};
            var tap=new TapGestureRecognizer();var id=mark.NoteId;
            tap.Tapped+=(_,_)=>SelectNote(id);span.GestureRecognizers.Add(tap);
            formatted.Spans.Add(span);cursor=mark.Start+mark.Length;
        }
        if(cursor<reply.Length)formatted.Spans.Add(new Span{Text=reply[cursor..],TextColor=Ink});
        return new Label{FormattedText=formatted,FontSize=14,LineBreakMode=LineBreakMode.WordWrap,
            TextColor=Ink,HorizontalOptions=LayoutOptions.Fill,VerticalOptions=LayoutOptions.Start};
#endif
    }
}
