using System.Windows;
using System.Windows.Controls;
using static Shiju.Ui;

namespace Shiju;

/// <summary>First-run guide. The caller owns persistence of the visibility preference.</summary>
internal sealed class Guide : Window
{
    readonly CheckBox hideAgain;

    /// <summary>True when the user opts out of showing the guide on next launch.</summary>
    public bool Hidden => hideAgain.IsChecked == true;

    /// <summary>True when the user chose to open Preferences from this guide.</summary>
    public bool OpenPreferences { get; private set; }

    public Guide(bool hidden = false, string hotkey = "Ctrl+Alt+J")
    {
        Ui.Window(this, "拾句 · 新手指引", 700, 785);
        MinWidth = 540;
        MinHeight = 510;
        MaxWidth = 900;
        MaxHeight = SystemParameters.WorkArea.Height - 20;
        ResizeMode = ResizeMode.CanResize;
        hideAgain = Check("不再显示此指引", hidden);

        var intro = Box(Col(
            Txt("把值得回看的话，和它出现时的思路一起留下。", 18, Ink, true),
            Txt("保存后可以按项目、标签和关键词查找。以后还可以把不同对话的摘录关联起来。", 13, Sub).M(0, 5)
        ), Active, 16, 12, Edge);

        var capture = Step("01", "摘录与补充", Col(
            Txt($"在 Codex 或 ChatGPT 对话中选中文字，按 {hotkey} 打开摘录窗口。", 13),
            Txt("写下当时的想法，按 Ctrl + Enter 保存。也可以从剪贴板摘录。普通 ChatGPT 可直接摘录，或追加复制的问答。Codex 可通过聊天链接定位原句。", 13, Sub).M(0, 5),
            Txt("要复制已有摘录，选中详情文字后按 Ctrl + C，或右键选择复制。", 13, Teal, true).M(0, 5)
        ));

        var ai = Step("02", "选择整理方式", Col(
            Choice("ChatGPT OAuth", "用 ChatGPT 账户授权后即可整理，无需 API Key。每次请求消耗订阅中的 Work 与 Codex 共享额度，可在 ChatGPT 设置里管理应用使用上限。"),
            Choice("Codex CLI", "兼容原有设置，使用本机 Codex 登录和 Codex CLI。更换方式时，已有模型、推理强度和资料库仍会保留。"),
            Choice("暂不使用 AI", "摘录照常保存。之后可从设置中启用整理方式。保存后自动整理需要在设置中单独开启。"),
            Txt("自动整理会使用你允许的摘录问答背景。OAuth 只负责模型请求，不会读取 ChatGPT 历史聊天。连接远程 Codex 仍由 SSH 来源定位处理。具体模型用量以接口返回为准。", 12, Sub).M(0, 8)
        ));

        var storage = Step("03", "本机或 SSH 远程资料库", Col(
            Txt("新摘录默认跟随来源。普通聊天与本机 Codex 保存在本机，远程 Codex 请选对应 SSH 别名。可在设置中指定统一库，再预览迁移或单向同步。", 13),
            Txt("摘录窗口、搜索和 OAuth 授权都在本机。远程会话上下文由服务器端的 Codex 接口读取。", 13, Sub).M(0, 5)
        ));

        var tray = Step("04", "快速找回和再次打开", Col(
            Txt("关闭主窗口后拾句会留在系统托盘。右键托盘图标可退出。单击托盘图标可重新打开。", 13),
            Txt("需要重新查看本指引时，打开「设置与迁移」，选择「新手指引」。快捷键、整理轮数、模型和 SSH 资料库也都在设置中调整。", 13, Sub).M(0, 5)
        ));

        var body = Scroll(Col(intro.M(0, 0, 0, 3), capture, ai, storage, tray).M(24, 4, 24, 20));
        var close = Btn("开始使用", Close, true);
        close.IsDefault = true;
        var preferences = Btn("打开设置", () =>
        {
            OpenPreferences = true;
            Close();
        });
        var footer = Col(Rule(), Pair(hideAgain, Row(close, preferences.M(8))).M(24, 10, 24, 10));
        Content = Frame(Txt("欢迎使用拾句", 22, Ink, true).M(24, 19, 24, 12), body, footer);
    }

    static Border Step(string number, string title, FrameworkElement content)
    {
        var badge = Box(Txt(number, 12, Teal, true), Active, 7, 8);
        var heading = Pair(Txt(title, 15, Ink, true), badge);
        return Box(Col(heading, content.M(0, 8)), Soft, 14, 11, Edge).M(0, 10, 0, 0);
    }

    static UIElement Choice(string title, string description)
    {
        return new Border
        {
            BorderBrush = Edge,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 5, 0, 9),
            Child = Col(Txt(title, 13, Teal, true), Txt(description, 12, Sub).M(0, 2))
        };
    }
}
