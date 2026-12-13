using System.Diagnostics;
using System.IO;
using System.Windows;

namespace ShijuSetup;

public partial class App : Application
{
    private string? workerId;
    private static string WorkerDirectory(string id) => Path.Combine(Path.GetTempPath(), "Shiju-Uninstall-" + id);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var self = Environment.ProcessPath ?? throw new IOException("无法定位安装程序。");
            var installed = Path.Combine(ShijuSetup.MainWindow.InstallRoot, Installation.Uninstaller);
            if (string.Equals(self, installed, StringComparison.OrdinalIgnoreCase))
            {
                // Give the installed executable time to exit before moving its files.
                string id = Guid.NewGuid().ToString("N"), dir = WorkerDirectory(id);
                if (Directory.Exists(dir)) throw new IOException("临时目录已存在。");
                Directory.CreateDirectory(dir);
                if (File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("临时目录不能是链接。");
                var copy = Path.Combine(dir, Installation.Uninstaller);
                File.Copy(self, copy);
                try
                {
                    using var child = Process.Start(new ProcessStartInfo(copy)
                    {
                        UseShellExecute = false, WorkingDirectory = Path.GetTempPath(),
                        ArgumentList = { "--uninstall", id, Environment.ProcessId.ToString() }
                    }) ?? throw new IOException("无法启动卸载程序。");
                }
                catch { File.Delete(copy); Directory.Delete(dir); throw; }
                Shutdown();
                return;
            }
            if (e.Args is ["--uninstall", var token, var pid] && Guid.TryParseExact(token, "N", out _) &&
                int.TryParse(pid, out int parentId) && parentId > 0 && parentId != Environment.ProcessId &&
                string.Equals(self, Path.Combine(WorkerDirectory(token), Installation.Uninstaller), StringComparison.OrdinalIgnoreCase))
            {
                workerId = token;
                try
                {
                    using var parent = Process.GetProcessById(parentId);
                    if (!parent.WaitForExit(10000)) throw new IOException("原卸载程序尚未退出，请稍后重试。");
                }
                catch (ArgumentException) { /* Already exited. */ }
            }
            var window = new MainWindow();
            if (e.Args.FirstOrDefault() == "--uninstall")
                window.Loaded += (_, _) => { window.RequestRemoval(); if (window.IsVisible) window.Close(); };
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "拾句安装程序", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // A running Windows image cannot remove itself. No user path or command is
        // interpolated. Remove only our exact temporary file and its empty directory.
        if (workerId != null)
        {
            try
            {
                var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
                {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Path.GetTempPath(),
                    ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", """
                        if ($env:SHIJU_WORKER -notmatch '^[0-9a-f]{32}$') { exit }
                        Wait-Process -Id ([int]$env:SHIJU_PID) -Timeout 20 -ErrorAction SilentlyContinue
                        $dir = Join-Path ([IO.Path]::GetTempPath()) ('Shiju-Uninstall-' + $env:SHIJU_WORKER)
                        if ([IO.File]::GetAttributes($dir).HasFlag([IO.FileAttributes]::ReparsePoint)) { exit }
                        Remove-Item -LiteralPath (Join-Path $dir 'Uninstall.exe') -ErrorAction Stop
                        [IO.Directory]::Delete($dir)
                        """ }
                };
                info.Environment["SHIJU_WORKER"] = workerId;
                info.Environment["SHIJU_PID"] = Environment.ProcessId.ToString();
                Process.Start(info)?.Dispose();
            }
            catch { /* A restricted shell can leave the temporary copy for Windows to clean. */ }
        }
        base.OnExit(e);
    }
}
