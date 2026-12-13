// Built with the Windows .NET Framework C# compiler. The resource is embedded at packaging
// time. Neither command line arguments nor a manifest on disk can redirect this program.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace Shiju.Portable
{
    internal static class RemovePortable
    {
        const string Title = "移除拾句便携版";
        const string Self = "移除便携版.exe";
        const string Launcher = "Shiju.exe";
        const string ApplicationFile = @"app\Shiju.exe";
        const string Marker = ".shiju-install.json";
        static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

        [STAThread]
        static int Main(string[] args)
        {
#if !SHIJU_PORTABLE_CHECK
            int removed = 0;
#endif
            try
            {
                if (args.Length != 0) throw new InvalidDataException("请直接打开移除工具，不要传入路径或参数。");
                string exe = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
                DirectoryInfo app = new FileInfo(exe).Directory;
                if (!Names.Equals(Path.GetFileName(exe), Self) || app == null || !Names.Equals(app.Name, "app") ||
                    app.Parent == null || app.Parent.Parent == null || app.FullName.StartsWith(@"\\", StringComparison.Ordinal))
                    throw new InvalidDataException("请在已完整解压的拾句便携版 app 文件夹中运行此工具。");
                string root = app.Parent.FullName;
                List<string> manifest = ReadManifest(root, exe);
                CheckLocation(root);
#if SHIJU_PORTABLE_CHECK
                // Build-time, silent, non-destructive smoke test. No deletion or interactive mode.
                using (var plan = new Plan()) plan.Prepare(root, manifest, false);
                return 0;
#else
                if (MessageBox.Show("确认移除此处的拾句便携版？\n\n" + root +
                    "\n\n将移除清单中的 " + manifest.Count + " 个程序文件及其空子目录。" +
                    "\n保留个人文件、资料库、账户设置、快捷方式和注册表。移除工具本身会留在 app 文件夹中。" +
                    "\n\n请先右键托盘图标并选择「退出拾句」。", Title, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return 1;

                while (true)
                {
                    bool available;
                    using (var guard = new Mutex(false, @"Local\Shiju.Local.Notebook.1", out available))
                    {
                        if (available)
                        {
                            CheckLocation(root);
                            using (var plan = new Plan())
                            {
                                plan.Prepare(root, manifest, true);
                                CheckLocation(root);
                                plan.Apply(ref removed);
                            }
                            break;
                        }
                    }
                    if (MessageBox.Show("拾句仍在运行。请从系统托盘中退出拾句，再点「重试」。\n取消会保留所有文件。",
                        Title, MessageBoxButtons.RetryCancel, MessageBoxIcon.Information,
                        MessageBoxDefaultButton.Button2) != DialogResult.Retry) return 1;
                }
                MessageBox.Show("已移除 " + removed + " 个程序文件，资料库和个人设置已保留。\n\n" +
                    "关闭本窗口后，可以手动删除以下工具和确认已空的文件夹。\n" + exe +
                    "\n请保留其他个人文件。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
#endif
            }
            catch (Exception ex)
            {
#if SHIJU_PORTABLE_CHECK
                Console.Error.WriteLine(ex.Message);
#else
                MessageBox.Show((removed == 0 ? "未移除程序文件。" : "操作中断，已移除 " + removed + " 个程序文件。") +
                    "\n\n" + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
#endif
                return 2;
            }
        }

        static void CheckLocation(string root)
        {
            for (var dir = new DirectoryInfo(Path.Combine(root, "app")); dir != null; dir = dir.Parent)
                if ((File.GetAttributes(dir.FullName) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("程序路径包含链接或重解析点，已停止操作。");
            if (Attributes(Path.Combine(root, Marker)).HasValue)
                throw new IOException("这是安装版目录。请在 Windows「已安装的应用」中卸载拾句。");
            foreach (string path in new[] { Launcher, ApplicationFile, Path.Combine("app", Self) })
            {
                FileAttributes? flags = Attributes(Path.Combine(root, path));
                if (!flags.HasValue || (flags.Value & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    throw new IOException("缺少便携版程序文件，或路径已被替换。请检查解压目录。");
            }
        }

        static FileAttributes? Attributes(string path)
        {
            try { return File.GetAttributes(path); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        static List<string> ReadManifest(string root, string exe)
        {
            var files = new List<string>();
            var seen = new HashSet<string>(Names);
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Shiju.PortableFiles.txt"))
            {
                if (stream == null) throw new InvalidDataException("移除工具缺少内置清单。");
                using (var reader = new StreamReader(stream, new UTF8Encoding(false, true), false))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (seen.Count == 0) line = line.TrimStart('\uFEFF');
                        var name = line.Replace('/', '\\');
                        if (name.Length == 0) continue;
                        if ((!Names.Equals(name, Launcher) && !name.StartsWith(@"app\", StringComparison.OrdinalIgnoreCase)) ||
                            !seen.Add(name)) throw new InvalidDataException("清单含有重复或越界路径。");
                        foreach (string p in name.Split('\\'))
                        {
                            if (p.Length == 0 || p.EndsWith(".") || p.EndsWith(" ") ||
                                p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || p.Contains(":") ||
                                Names.Equals(p, ".shiju") || Names.Equals(p, Marker) || Names.Equals(p, "settings.json") ||
                                Names.Equals(p, "auth.json") || Names.Equals(p, Self) ||
                                p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ||
                                p.EndsWith(".url", StringComparison.OrdinalIgnoreCase) ||
                                p.EndsWith(".dpapi", StringComparison.OrdinalIgnoreCase) ||
                                p.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException("清单中含有不允许移除的路径。");
                        }
                        string full = Path.GetFullPath(Path.Combine(root, name));
                        if (Names.Equals(full, exe) || !Names.Equals(full, root + "\\" + name))
                            throw new InvalidDataException("清单中的程序路径无效。");
                        if (!Names.Equals(name, Launcher) && !Names.Equals(name, ApplicationFile)) files.Add(full);
                    }
                }
            }
            if (!seen.Contains(Launcher) || !seen.Contains(ApplicationFile))
                throw new InvalidDataException("清单缺少便携版启动程序。");
            // Keep both entry points until all other listed files have been processed.
            files.Add(Path.Combine(root, ApplicationFile));
            files.Add(Path.Combine(root, Launcher));
            return files;
        }

        sealed class Plan : IDisposable
        {
            readonly Dictionary<string, SafeFileHandle> directories = new Dictionary<string, SafeFileHandle>(Names);
            readonly List<SafeFileHandle> files = new List<SafeFileHandle>();
            readonly List<SafeFileHandle> emptyCandidates = new List<SafeFileHandle>();

            // Pin the checked objects until completion. A pathname swapped to a link after
            // confirmation cannot redirect handle-based file disposition to another object.
            static SafeFileHandle Open(string path, bool directory, bool deleteAccess)
            {
                const uint ReadAttributes = 0x80, Delete = 0x10000;
                const uint OpenExisting = 3, OpenReparsePoint = 0x200000, BackupSemantics = 0x2000000;
                var h = CreateFile(path, ReadAttributes | (deleteAccess ? Delete : 0), directory ? 3u : 1u,
                    IntPtr.Zero, OpenExisting, OpenReparsePoint | BackupSemantics, IntPtr.Zero);
                try
                {
                    if (h.IsInvalid)
                    {
                        int code = Marshal.GetLastWin32Error();
                        throw new IOException("无法打开程序文件。请退出拾句并关闭占用该文件的应用。\n" +
                            path + "\n" + new Win32Exception(code).Message);
                    }
                    FileInfoByHandle info;
                    if (!GetFileInformationByHandle(h, out info) ||
                        (info.Attributes & FileAttributes.ReparsePoint) != 0 ||
                        ((info.Attributes & FileAttributes.Directory) != 0) != directory ||
                        (!directory && (info.Links != 1 || (info.Attributes & FileAttributes.ReadOnly) != 0)))
                        throw new IOException("文件类型、链接或权限异常，已停止操作。\n" + path);
                    return h;
                }
                catch { h.Dispose(); throw; }
            }

            public void Prepare(string root, List<string> manifest, bool deleteAccess)
            {
                string app = Path.Combine(root, "app");
                directories.Add(root, Open(root, true, false));
                directories.Add(app, Open(app, true, false));
                foreach (var full in manifest)
                {
                    string path = root;
                    string[] parts = full.Substring(root.Length + 1).Split('\\');
                    bool missing = false;
                    for (int i = 0; i < parts.Length - 1; i++)
                    {
                        path = Path.Combine(path, parts[i]);
                        if (directories.ContainsKey(path)) continue;
                        if (!Attributes(path).HasValue) { missing = true; break; }
                        var directory = Open(path, true, deleteAccess);
                        directories.Add(path, directory);
                        emptyCandidates.Add(directory);
                    }
                    if (!missing && Attributes(full).HasValue) files.Add(Open(full, false, deleteAccess));
                }
            }

            public void Apply(ref int removed)
            {
                byte delete = 1;
                foreach (var h in files)
                {
                    if (!SetFileInformationByHandle(h, 4, ref delete, 1))
                        throw new IOException("无法移除程序文件。\n" + new Win32Exception(Marshal.GetLastWin32Error()).Message);
                    h.Dispose();
                    removed++;
                }
                // Only directories on a known path, from leaves to parents. Windows refuses
                // a non-empty directory. Never enumerate children or perform recursive removal.
                for (int i = emptyCandidates.Count - 1; i >= 0; i--)
                {
                    SetFileInformationByHandle(emptyCandidates[i], 4, ref delete, 1);
                    emptyCandidates[i].Dispose();
                }
            }

            public void Dispose()
            {
                foreach (var h in files) h.Dispose();
                foreach (var h in directories.Values) h.Dispose();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct FileInfoByHandle
        {
            internal FileAttributes Attributes;
            internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            internal uint Volume, SizeHigh, SizeLow, Links, IdHigh, IdLow;
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
            uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle h, out FileInfoByHandle info);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle h, int infoClass, ref byte info, uint size);
    }
}
