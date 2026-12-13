using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using static Shiju.Ui;

namespace Shiju;

// The dialog only edits a draft. The caller owns the commit and version checks.
internal sealed class TransferWindow : Window
{
    sealed class Draft(TransferItem item) : INotifyPropertyChanged
    {
        public readonly TransferItem Item=item;
        public string Project=item.Project;
        string action=item.Action;
        public string Action
        {
            get=>action;
            set
            {
                if(action==value)return;
                action=value;
                PropertyChanged?.Invoke(this,new(nameof(Meta)));
                PropertyChanged?.Invoke(this,new(nameof(Tone)));
            }
        }
        public string Heading=>Note.Short(string.IsNullOrWhiteSpace(Item.Source.Title)?Item.Source.Quote:Item.Source.Title,46);
        public string Meta=>(Item.Conflict?"冲突  ·  ":"")+Action+"  ·  "+Item.SourceProject;
        public Brush Tone=>Action=="暂不处理"?Gold:Action=="跳过"?Sub:Teal;
        public bool Unchanged=>Action is "暂不处理" or "跳过";
        public bool WritesContent=>!Unchanged&&Action!="保留目标";
        public bool Locked=>Item.Choices.Length<=1;
        public string Thread=>ChatLinks.ThreadKey(Item.Source);
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    readonly bool migration;
    readonly Draft[] rows;
    readonly string[] projects;
    readonly Dictionary<string,Draft[]> threads;
    readonly ListBox list;
    readonly CheckBox conflicts;
    readonly TextBlock counts=Txt("",13,Ink,true);
    readonly TextBlock shown=Txt("",12,Sub);
    readonly Button confirm;
    readonly ScrollViewer detail=Scroll(new Border());
    public TransferWindow(TransferPlan plan,string sourceLabel,string targetLabel,bool migration)
    {
        this.migration=migration;
        string mode=migration?"迁移":"单向同步";
        rows=plan.Items.Select(x=>new Draft(x)).ToArray();
        projects=rows.SelectMany(r=>new[]{r.Project,r.Item.SourceProject,r.Item.TargetProject})
            .Where(s=>!string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s=>s,StringComparer.CurrentCultureIgnoreCase).ToArray();
        threads=rows.Where(r=>!r.Locked&&r.Thread!="").GroupBy(r=>r.Thread).ToDictionary(g=>g.Key,g=>g.ToArray());
        Ui.Window(this,"拾句 · "+mode+"预览",1050,785);
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        MinWidth=Math.Min(725,Width);MinHeight=Math.Min(480,Height);

        var from=One("来源    "+sourceLabel,13,Sub);from.ToolTip=sourceLabel;
        var to=One("目标    "+targetLabel,13,Teal,true);to.ToolTip=targetLabel;
        var route=Col(from,to.M(0,3));
        var header=Col(Txt(mode+"预览",22,Ink,true),route.M(0,7),
            Box(Col(Txt(plan.Summary,13,Teal,true),Txt(migration?
                "将选定的摘录和回收站记录复制到目标库。保留来源库。":
                "只从来源库写到目标库。保留来源库，不同步回收站，不因来源缺失而删除目标摘录。",12,Sub).M(0,4)),Soft,11).M(0,10)).M(22,15,22,12);
        conflicts=Check("只看冲突",false);
        conflicts.IsEnabled=rows.Any(x=>x.Item.Conflict);
        conflicts.Click+=(_,_)=>Filter();
        list=new ListBox{Background=Side,BorderThickness=new(0),HorizontalContentAlignment=HorizontalAlignment.Stretch,
            Foreground=Ink,SelectionMode=SelectionMode.Single};
        VirtualizingPanel.SetIsVirtualizing(list,true);
        VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(list,true);
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        list.Resources[SystemColors.HighlightBrushKey]=Active;
        list.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=Active;
        list.Resources[SystemColors.HighlightTextBrushKey]=Ink;
        list.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey]=Ink;
        list.ItemTemplate=(DataTemplate)XamlReader.Parse("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <StackPanel Margin="9,9,9,10">
                <TextBlock Text="{Binding Heading}" FontSize="14" FontWeight="SemiBold" TextTrimming="CharacterEllipsis"/>
                <TextBlock Text="{Binding Meta}" Foreground="{Binding Tone}" FontSize="12" TextTrimming="CharacterEllipsis" Margin="0,6,0,0"/>
              </StackPanel>
            </DataTemplate>
            """);
        list.SelectionChanged+=(_,_)=>ShowItem();
        var left=Box(Frame(Pair(shown,conflicts).M(13,11,13,11),list),Side,0,9,Edge);
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(.3,GridUnitType.Star),MinWidth=208,MaxWidth=305});
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(.7,GridUnitType.Star)});
        Grid.SetColumn(detail,1);grid.Children.Add(left);grid.Children.Add(detail.M(14));
        var cancel=Btn("取消",Close);cancel.IsCancel=true;
        confirm=Btn("确认"+mode,Apply,true);
        var note=Txt("筛选不改变执行范围。跳过的摘录仍可补齐双向关联。",12,Sub).M(0,4);
        var footer=Pair(Col(counts,note),Row(cancel,confirm.M(8)));
        Content=Frame(header,grid.M(22,0,16,11),Col(Rule(),footer.M(22,12,22,13)));
        Filter();Totals();
    }

    void Filter(Draft? focus=null)
    {
        focus??=list.SelectedItem as Draft;
        var visible=conflicts.IsChecked==true?rows.Where(r=>r.Item.Conflict).ToArray():rows;
        shown.Text=$"显示 {visible.Length} / {rows.Length}";
        list.ItemsSource=visible;
        list.SelectedItem=focus!=null&&visible.Contains(focus)?focus:
            visible.FirstOrDefault(r=>r.Item.Conflict)??visible.FirstOrDefault();
        if(list.SelectedItem is Draft selected)list.ScrollIntoView(selected);
        else ShowItem();
    }
    void Totals()
    {
        int notes=rows.Count(x=>x.WritesContent);
        int tracking=rows.Count(x=>x.Action=="保留目标");
        int waiting=rows.Count(x=>x.Action=="暂不处理");
        counts.Text=$"写入 {notes} 条"+(tracking>0?$"  ·  仅记同步状态 {tracking} 条":"")+
            (waiting>0?$"  ·  暂不处理 {waiting} 条":"");
        confirm.IsEnabled=notes+tracking>0;
    }
    static string Explain(string action)=>action switch
    {
        "暂不处理"=>"这次不写入，后续可以重新比较。",
        "跳过"=>"保留原有内容。有其他关联摘录写入时，可能补齐双向关联。",
        "保留目标"=>"保留目标内容，仅记录本次同步决定。",
        "采用来源"=>"以来源版本替换目标版本。请先检查目标侧独有的修改。",
        "恢复并采用来源"=>"将目标记录从回收站恢复，并采用来源版本。",
        "合并"=>"优先保留目标内容，补齐缺项。不同想法并列，标签和星标取并集，保留并补齐可对应的关联。",
        "保留两条"=>"目标记录保持原样，来源另建为独立摘录。",
        "新增"=>"在目标库添加这条摘录。",
        "更新"=>"将来源的变更写入目标库。",
        _=>"请核对处理方式和目标项目。"
    };
    void ShowItem()
    {
        detail.ScrollToHome();
        if(list.SelectedItem is not Draft r)
        {
            detail.Content=Txt("当前范围内没有需要处理的摘录。",14,Sub).M(18,20);return;
        }
        var item=r.Item;
        var choice=Combo(item.Choices,r.Action);
        choice.IsEnabled=!r.Locked;
        var project=Combo(projects,r.Project,true);
        project.IsTextSearchEnabled=false;
        var help=Txt(Explain(r.Action),12,Sub).M(0,8);
        var tooLong=Txt("",12,Red);
        var applyProject=LinkButton("同一对话使用此项目",()=>{
            if(!ValidateProject(r)||!threads.TryGetValue(r.Thread,out var group))return;
            var other=group.Where(v=>v!=r&&v.Action!="保留目标"&&v.Action!="跳过").ToArray();
            if(other.Length==0){Warn("这段对话没有其他可调整项目的摘录。");return;}
            if(MessageBox.Show(this,$"将同一对话其余 {other.Length} 条可选摘录的目标项目改为「{r.Project.Trim()}」？\n包括当前筛选隐藏的记录。每条摘录的冲突处理选择保持不变。",
                "批量调整项目",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
            foreach(var x in other)x.Project=r.Project.Trim();
            tooLong.Foreground=Teal;tooLong.Text=$"已调整同一对话的 {other.Length} 条摘录，可逐条再修改。";
        });
        bool sameThread=threads.TryGetValue(r.Thread,out var peers)&&peers.Length>1;
        void RefreshDecision()
        {
            help.Text=Explain(r.Action);
            project.IsEnabled=!r.Locked&&r.Action is not ("保留目标" or "跳过");
            applyProject.Visibility=project.IsEnabled&&sameThread?Visibility.Visible:Visibility.Collapsed;
            tooLong.Text="";Totals();
        }
        choice.SelectionChanged+=(_,_)=>{
            if(choice.SelectedItem is string value){r.Action=value;RefreshDecision();}
        };
        project.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler((_,e)=>{
            if(e.OriginalSource is TextBox t){r.Project=t.Text;tooLong.Text="";}
        }));
        project.SelectionChanged+=(_,_)=>{if(project.SelectedItem is string p)r.Project=p;};
        RefreshDecision();
        var form=Two(Field("处理方式",choice),Field("目标项目",project));
        var heading=Col(Txt(item.Conflict?"需要核对":"摘录详情",15,item.Conflict?Gold:Teal,true),
            Txt(item.Reason,14,Ink,true).M(0,5),form,help,applyProject,tooLong);
        if(item.Differences.Length>0)
            heading.Children.Add(Txt("差异项  ·  "+string.Join("、",item.Differences),12,Gold).M(0,8));
        var source=Card("来源",item.Source,item.SourceProject);
        var target=item.Target==null?Box(Txt("目标库中没有对应记录。",13,Sub),Soft,12):Card("目标",item.Target,item.TargetProject);
        var compare=item.Target==null?Col(target,source.M(0,9)):(FrameworkElement)Two(source,target);
        detail.Content=Col(heading,compare.M(0,13)).M(4,3,10,16);
    }
    static Grid Two(FrameworkElement left,FrameworkElement right)
    {
        var g=new Grid();
        g.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        g.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Grid.SetColumn(right,1);g.Children.Add(left.M(0,0,5));g.Children.Add(right.M(5));
        return g;
    }
    static Border Card(string side,Note n,string project)
    {
        var body=Col(Txt(side,13,Teal,true),
            Selectable(string.IsNullOrWhiteSpace(n.Title)?"无标题":n.Title,15,Ink,true).M(0,6),
            Selectable("项目  ·  "+project,12,Sub).M(0,6),
            Txt(n.Created.ToString("yyyy-MM-dd HH:mm zzz")+(n.Deleted?"  ·  回收站":"")+(n.Starred?"  ·  星标":""),12,n.Deleted?Gold:Sub).M(0,3));
        void FieldValue(string name,string value)
        {
            body.Children.Add(Txt(name,12,Teal,true).M(0,11,0,3));
            body.Children.Add(Selectable(string.IsNullOrWhiteSpace(value)?"—":value,13,Ink));
        }
        FieldValue("我的想法",n.Thought);
        FieldValue("摘录原句",n.Quote);
        FieldValue("标签",string.Join("、",n.Tags));
        FieldValue("AI 背景",n.Background);
        FieldValue("核心启发",n.Insight);
        FieldValue("对话",n.ChatTitle);
        FieldValue("关联",n.Links.Count+" 条");
        if(n.Origin!="")FieldValue("SSH 来源",n.Origin);
        var source=Col(Selectable("卡片  ·  "+n.Id,12,Sub));
        if(n.ChatUri!="")source.Children.Add(Selectable(n.ChatUri,12,Sub).M(0,5));
        if(n.ThreadId!="")source.Children.Add(Selectable("对话  ·  "+n.ThreadId,12,Sub).M(0,5));
        if(n.TurnId!="")source.Children.Add(Selectable("轮次  ·  "+n.TurnId,12,Sub).M(0,5));
        if(n.ItemId!="")source.Children.Add(Selectable("消息  ·  "+n.ItemId,12,Sub).M(0,5));
        body.Children.Add(new Expander{Header="查看来源标识",Foreground=Teal,Content=source.M(0,6)}.M(0,11));
        if(n.KeepContext&&(n.Context!=""||n.Question!=""))
            body.Children.Add(new Expander{Header="查看保留的上下文",Foreground=Teal,
                Content=Selectable((n.Question+"\n\n"+n.Context).Trim(),12,Sub).M(0,6)}.M(0,11));
        return Box(body,Soft,12,9,Edge);
    }
    static bool ValidateProject(Draft row)
    {
        if(row.Project.Trim().Length is >=1 and <=60&&!row.Project.Contains('\r')&&!row.Project.Contains('\n'))return true;
        Warn("「"+row.Heading+"」的目标项目名请使用 1 至 60 个字符，不含换行。");return false;
    }
    void Apply()
    {
        foreach(var row in rows.Where(x=>x.WritesContent&&!x.Locked))
        {
            if(ValidateProject(row))continue;
            conflicts.IsChecked=false;Filter(row);return;
        }
        int replacements=rows.Count(r=>r.Action is "采用来源" or "恢复并采用来源");
        if(replacements>0&&MessageBox.Show(this,$"将以来源内容覆盖 {replacements} 条目标记录。仍要继续吗？",
            migration?"确认迁移":"确认单向同步",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        foreach(var r in rows.Where(x=>!x.Locked))
        {
            r.Item.Action=r.Action;
            if(r.WritesContent)r.Item.Project=r.Project.Trim();
        }
        DialogResult=true;
    }
}
