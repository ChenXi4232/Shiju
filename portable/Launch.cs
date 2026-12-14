// Runs on the .NET Framework included in Windows 10/11. The MAUI client
// and its private .NET runtime stay together in the app directory.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("拾句")]
[assembly: AssemblyVersion("1.6.1.0")]
[assembly: AssemblyFileVersion("1.6.1.0")]

namespace Shiju.Portable
{
    internal static class Launch
    {
        [STAThread]
        static int Main()
        {
            try
            {
                string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app");
                string exe = Path.Combine(folder, "Shiju.exe");
                if (!File.Exists(exe) || !File.Exists(Path.Combine(folder, "Shiju.dll")))
                    throw new FileNotFoundException("请完整解压到新文件夹，保留 Shiju.exe 旁的 app 文件夹。安装版可重新运行安装程序。");
                using (var child = Process.Start(new ProcessStartInfo(exe)
                {
                    WorkingDirectory = folder,
                    UseShellExecute = false
                }))
                {
                    if (child == null) throw new IOException("无法启动 " + exe);
                }
                return 0;
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "拾句启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
