using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;

namespace ShijuSetup;

public partial class MainWindow : Window
{
    internal static readonly string InstallRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Shiju");
    private static readonly string UninstallLink = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "卸载拾句.lnk");
    private static readonly string[] Links =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "Shiju.lnk"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Shiju.lnk")
    ];
    private readonly bool installed = File.Exists(Path.Combine(InstallRoot, Installation.Marker));

    public MainWindow()
    {
        InitializeComponent();
        StatusText.Text = installed
            ? "检测到已安装版本。更新会保留原有快捷方式、个人偏好和资料库。请先右键托盘图标，选择「退出拾句」。"
            : "安装器无需管理员权限。可从 Windows「已安装的应用」或开始菜单「卸载拾句」移除程序。卸载会保留所有个人偏好和资料库。";
        InstallButton.Content = installed ? "更新到 1.6.1" : "安装";
        UninstallButton.IsEnabled = installed;
    }

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        string prompt = installed
            ? "确认更新到拾句 1.6.1？安装程序会替换清单中的旧版程序文件并添加卸载入口。"
            : "确认在以下目录安装拾句 1.6.1？";
        if (MessageBox.Show(this, prompt + "\n\n" + InstallRoot, "拾句安装程序", MessageBoxButton.YesNo,
            MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Execute(() =>
        {
            using var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("ShijuSetup.payload.zip")
                ?? throw new InvalidDataException("安装包缺少程序资源。");
            var self = Environment.ProcessPath ?? throw new IOException("无法定位安装程序。");
            Installation.Configure(InstallRoot, payload, installed, self, Links, UninstallLink, TryCreateShortcut,
                () => Registration.Commit(InstallRoot, false));
        }, installed ? "已更新至拾句 1.6.1。" : "已安装拾句 1.6.1。");
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e) => RequestRemoval();

    internal void RequestRemoval()
    {
        if (!installed)
        {
            MessageBox.Show(this, "找不到安装清单，未删除程序或个人资料。", "卸载拾句");
            return;
        }
        if (MessageBox.Show(this, "确认卸载拾句？将移除程序文件和安装时创建的快捷方式。账户偏好、本机和远程资料库均会保留。", "确认卸载",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        Execute(() => Installation.Uninstall(InstallRoot, [.. Links, UninstallLink],
            () => Registration.Commit(InstallRoot, true)), "已卸载拾句。其他文件和资料库已保留。");
    }

    private void Execute(Action operation, string success)
    {
        try
        {
            // The original Windows client uses this named object to detect another instance.
            // Keep it for the duration of the update so it cannot start during replacement.
            using var guard = new Mutex(false, @"Local\Shiju.Local.Notebook.1", out var available);
            if (!available || Running())
                throw new IOException("拾句仍在运行。请从系统托盘退出拾句，再重试本次操作。");
            operation();
            MessageBox.Show(this, success, "拾句安装程序", MessageBoxButton.OK, MessageBoxImage.Information);
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "操作未完成。\n" + ex.Message, "拾句安装程序", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static bool Running()
    {
        using var current = Process.GetCurrentProcess();
        foreach (var name in new[] { "Shiju", "Shiju.Desktop" })
        {
            var clients = Process.GetProcessesByName(name);
            try
            {
                foreach (var client in clients)
                    try { if (!client.HasExited && client.SessionId == current.SessionId) return true; }
                    catch (InvalidOperationException) { /* Client exited while being checked. */ }
            }
            finally { foreach (var client in clients) client.Dispose(); }
        }
        return false;
    }

    private static bool TryCreateShortcut(string linkPath, string target)
    {
        if (File.Exists(linkPath) || Directory.Exists(linkPath)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
        Type shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("无法创建 Windows 快捷方式。");
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic shortcut = shell.CreateShortcut(linkPath);
        shortcut.TargetPath = target;
        if (string.Equals(linkPath, UninstallLink, StringComparison.OrdinalIgnoreCase)) shortcut.Arguments = "--uninstall";
        shortcut.WorkingDirectory = InstallRoot;
        shortcut.Save();
        return File.Exists(linkPath);
    }
}
