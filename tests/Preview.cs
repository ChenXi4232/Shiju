using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shiju;

internal static class Preview
{
    public static void Render(string target)
    {
        var folder=Path.Combine(target,"samples-"+Guid.NewGuid().ToString("N"));
        var app=new Program{Config=new Settings(),Data=new Vault(Path.Combine(folder,"notes"),folder),Registered=true};
        static Note Example(string title,string quote,string thought,int days,string project,params string[] tags)=>new()
        {
            Title=title,Quote=quote,Thought=thought,ProjectId=project,Tags=[..tags],
            Created=new DateTimeOffset(2026,12,13,14,35,0,TimeSpan.FromHours(8)).AddDays(-days),State="已整理",
            ChatTitle="怎样设计有说服力的消融实验",ReplyTime=new DateTimeOffset(2026,12,13,14,32,0,TimeSpan.FromHours(8)),
            ThreadId=Guid.NewGuid().ToString(),ItemId=Guid.NewGuid().ToString()
        };
        string proj=app.Data.GetOrCreate("论文研究").Id;
        string methods=app.Data.GetOrCreate("研究方法").Id;
        string ideas=app.Data.GetOrCreate("随手记").Id;
        var note=Example("让消融实验排除替代解释","一个好的消融实验，应该能够排除另一种合理的机制解释。","重新设计实验三。增加参数量相近的对照组，看看性能提升是否真的来自新模块。",0,proj,"实验设计","因果分析","消融实验");
        note.Question="如何证明新模块本身有效？";
        note.Context="可以用参数匹配的对照组区分结构贡献与模型容量。";
        note.Starred=true;note.LastTokens=958;note.LastService=Ai.Chat;
        note.Background="对比基线时，新模块同时增加了参数量。当前实验能说明性能有所提升，但还无法区分结构与容量各自的贡献。";
        note.Insight="保留参数量，替换目标机制，观察增益能否复现。";
        app.Data.Save(note);
        app.Data.Save(Example("边界条件也是研究结果","明确一种方法在什么条件下会失效。","补一组低样本量实验。",1,proj,"实验设计","边界条件"));
        app.Data.Save(Example("从反例开始写假设","什么结果会让我放弃这个假设？","下次组会先讨论可能的反例。",3,methods,"因果分析"));
        app.Data.Save(Example("给旧问题留一扇窗","把没有解决的问题也记下来。","周末复盘时再看一遍。",5,ideas,"复盘"));
        app.Data.Save(Example("如何阅读一张结果表","先看对照组，再看显著性。","整理不同论文的对照标准。",8,methods,"文献阅读"));
        app.Config.VaultPath=@"D:\Notes\拾句资料库";
        app.MainView=new Library(app);
        void Snapshot(Window w,string name,int width,int height)
        {
            var e=(FrameworkElement)w.Content;
            w.Content=null;
            var b=new Border{Background=w.Background,Child=e};
            TextElement.SetFontFamily(b,w.FontFamily);TextElement.SetFontSize(b,14);TextElement.SetForeground(b,w.Foreground);
            b.Measure(new Size(width,height));b.Arrange(new Rect(0,0,width,height));b.UpdateLayout();
            var r=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);r.Render(b);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(r));
            using var file=File.Create(Path.Combine(target,name+".png"));enc.Save(file);
        }
        Snapshot(app.MainView,"library",1190,870);
        var edit=new Editor(app,new(note.Quote,note.ThreadId,IntPtr.Zero),null);
        Snapshot(edit,"editor",574,710);
        app.Config.LastRemote=new RemoteProfile("ResearchBox",RemoteProfile.DefaultFolder);
        app.Config.Service=Ai.Chat;
        Snapshot(new Editor(app,new(note.Quote,"",IntPtr.Zero),null),"direct-editor",574,690);
        using(var targetVault=new Vault(Path.Combine(folder,"other"),":memory:"))
        {
            var alt=note.Copy();alt.FileName="";alt.Thought="把新模块与同等容量的常规模块进行对照。";
            alt.ProjectId=targetVault.GetOrCreate("机制研究").Id;
            targetVault.Save(alt);
            var plan=Transfer.Preview(app.Data,targetVault);
            Snapshot(new TransferWindow(plan,"本机 · 论文研究","SSH · ResearchBox",false),"sync-preview",1010,750);
        }
        app.Config.VaultPath=@"D:\Notes\拾句资料库";
        app.Config.Unified=new Shelf("",app.Config.LastRemote);
        Snapshot(new StorageWindow(app,new Shelf(app.Config.VaultPath)),"storage",700,790);
        app.Config.Unified=null;
        Snapshot(new Preferences(app),"ssh-settings",610,780);
        Snapshot(new Guide(),"guide",674,803);
        var pref=new Preferences(app);
        var ai=new ServiceFields(pref,app);
        var page=new Window{Background=Ui.Paper,Foreground=Ui.Ink,FontFamily=Ui.Font,Content=Ui.Box(Ui.Col(Ui.Txt("AI 整理",18,Ui.Ink,true),ai.Panel),Ui.Paper,22)};
        Snapshot(page,"ai-settings",590,510);
        var text=Ui.Selectable("摘录可以任意选中");text.Select(2,2);
        if(!text.IsReadOnly||text.SelectedText!="可以"||text.ContextMenu?.Items.Count!=2)throw new Exception("read-only copy");
        if(!new Guide(true).Hidden||new Guide().Hidden)throw new Exception("guide checkbox");
        Console.WriteLine("OK  WPF text selection, context menu and guide opt-out");
        Snapshot(new BackgroundPreview(app,note),"background-preview",643,825);
        Ui.Dark=true;
        var dark=new Library(app);Snapshot(dark,"dark",1050,694);
        app.Data.Dispose();
        if(Path.GetDirectoryName(Path.GetFullPath(folder))==Path.GetFullPath(target)&&Path.GetFileName(folder).StartsWith("samples-"))
            Directory.Delete(folder,true);
    }
}
