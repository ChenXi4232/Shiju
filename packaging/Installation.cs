using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace ShijuSetup;

// File operations only. Tests can pass a temporary root and a synthetic ZIP stream.
internal static class Installation
{
    internal const string Marker = ".shiju-install.json";
    internal const string Uninstaller = "Uninstall.exe";
    private const string Main = "Shiju.exe";
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private sealed record Manifest(List<string> Files, List<string> Directories, List<string> Shortcuts);

    public static void Install(string root, Stream payload, string[]? links = null, Func<string,string,bool>? createLink = null) =>
        Apply(root, payload, false, links ?? [], createLink);
    public static void Update(string root, Stream payload) => Apply(root, payload, true, [], null);
    public static void Uninstall(string root, string[]? allowedLinks = null, Action? commit = null) =>
        Apply(root, null, true, allowedLinks ?? [], null, commit);

    // The caller supplies the setup binary and shell integration. Unit tests need no
    // administrator access, real registry key, Start menu, desktop or running app.
    public static void Configure(string root, Stream archive, bool existing, string setupFile, string[] appLinks,
        string uninstallLink, Func<string,string,bool> createLink, Action commit) =>
        Apply(root, archive, existing, appLinks, createLink, commit, setupFile, uninstallLink);

    private static string Relative(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || Path.IsPathRooted(value))
            throw new InvalidDataException("安装文件路径无效。");
        var parts = value.Split('/', '\\');
        if (Names.Equals(parts[0], Marker) || parts.Any(p => p.Length == 0 || p.EndsWith(' ') || p.EndsWith('.') ||
            p.Contains(':') || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new InvalidDataException("安装包或清单含有不安全的相对路径。");
        return Path.Combine(parts);
    }

    private static FileAttributes? Attributes(string path)
    {
        try
        {
            var flags = File.GetAttributes(path);
            if (flags.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("安装路径包含符号链接或重解析点，操作已停止。");
            return flags;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static string CheckedPath(string root, string relative)
    {
        string path = root;
        foreach (string component in relative.Split(Path.DirectorySeparatorChar))
        {
            path = Path.Combine(path, component);
            Attributes(path);
        }
        return path;
    }

    private static Manifest ReadInstalled(string root, bool updating)
    {
        string marker = CheckedPath(root, Marker);
        var old = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(marker));
        if (old?.Files == null || old.Directories == null || old.Shortcuts == null)
            throw new InvalidDataException("安装清单无效，已保留原文件。");
        var files = old.Files.Select(Relative).Distinct(Names).ToList();
        var folders = old.Directories.Select(Relative).Distinct(Names).ToList();
        if (!files.Contains(Main, Names) || updating && !File.Exists(Path.Combine(root, Main)))
            throw new InvalidDataException("现有程序与安装清单不符，已保留原文件。");
        foreach (string name in files)
            if (Directory.Exists(CheckedPath(root, name))) throw new IOException("清单文件已被目录替代，操作已停止。");
        foreach (string folder in folders) CheckedPath(root, folder);
        return new Manifest(files, folders, old.Shortcuts);
    }

    private static Manifest Extract(Stream payload, string staging)
    {
        using var archive = new ZipArchive(payload, ZipArchiveMode.Read, leaveOpen:true);
        var files = new HashSet<string>(Names);
        var dirs = new HashSet<string>(Names);
        Directory.CreateDirectory(staging);
        foreach (var entry in archive.Entries)
        {
            var name = Relative(entry.FullName.TrimEnd('/', '\\'));
            if (Names.Equals(name, Path.Combine("app", "移除便携版.exe"))) continue;
            if ((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000)
                throw new InvalidDataException("安装包不能包含链接。");
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;
            if (!files.Add(name)) throw new InvalidDataException("安装包中存在重名文件。");
            for (string? parent = Path.GetDirectoryName(name); !string.IsNullOrEmpty(parent); parent = Path.GetDirectoryName(parent))
                dirs.Add(parent);
            string file = Path.Combine(staging, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var input = entry.Open();
            using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
            if (output.Length != entry.Length || Names.Equals(name, Main) && output.Length == 0)
                throw new InvalidDataException("安装包中文件不完整。");
        }
        if (!files.Contains(Main)) throw new InvalidDataException("安装包根目录缺少 Shiju.exe。");
        return new Manifest(files.ToList(), dirs.OrderBy(d => d.Length).ToList(), []);
    }

    private static void RemoveEmpty(string folder)
    {
        if (Attributes(folder)?.HasFlag(FileAttributes.Directory) == true &&
            !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }

    private static void Apply(string directory, Stream? payload, bool existing, string[] links, Func<string,string,bool>? createLink,
        Action? commit = null, string? setupFile = null, string? uninstallLink = null)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var parent = Path.GetDirectoryName(root) ?? throw new IOException("安装目录无效。");
        if (!existing && Attributes(root) != null)
            throw new IOException("目标目录已存在，未覆盖现有文件。请检查安装位置。");
        if (existing && Attributes(root)?.HasFlag(FileAttributes.Directory) != true)
            throw new IOException("未找到安装目录。");
        var old = existing ? ReadInstalled(root, payload != null) : new Manifest([], [], []);
        var owned = old.Files.ToHashSet(Names);
        var ownedDirs = old.Directories.ToHashSet(Names);
        var work = Path.Combine(parent, ".ShijuSetup-" + Guid.NewGuid().ToString("N"));
        var stage = Path.Combine(work, "new");
        var prior = Path.Combine(work, "old");
        var undo = new Stack<Action>();
        bool keepBackup = false;

        void Move(string source, string destination)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(source, destination);
            undo.Push(() => File.Move(destination, source));
        }
        try
        {
            Directory.CreateDirectory(work);
            var next = payload != null ? Extract(payload, stage) : new Manifest([], [], []);
            if (setupFile != null)
            {
                if (next.Files.Contains(Uninstaller, Names) || new FileInfo(setupFile).Length == 0)
                    throw new InvalidDataException("安装包中的卸载程序冲突或源程序为空。");
                File.Copy(setupFile, Path.Combine(stage, Uninstaller));
                next.Files.Add(Uninstaller);
            }
            // Reject name collisions before moving any installed files. The contents of an
            // unrelated directory never become installer-owned by virtue of sharing a parent.
            foreach (string name in next.Files)
                if (Attributes(CheckedPath(root, name)) != null && !owned.Contains(name))
                    throw new IOException($"目标存在不属于旧安装的文件或目录，已停止更新。\n{name}");
            foreach (string folder in next.Directories)
                if (File.Exists(CheckedPath(root, folder))) throw new IOException($"目标文件占用了程序目录。\n{folder}");

            if (!existing)
            {
                if (Attributes(root) != null) throw new IOException("安装目录已存在，操作已停止。");
                Directory.CreateDirectory(root);
                undo.Push(() => RemoveEmpty(root));
            }
            else
            {
                // Remove the launch entry first. A locked original aborts the update and
                // previous moves are undone in reverse order, including the old manifest.
                foreach (var name in old.Files.OrderByDescending(n => Names.Equals(n, Main)).Append(Marker))
                {
                    var from = CheckedPath(root, name);
                    if (File.Exists(from)) Move(from, Path.Combine(prior, name));
                }
            }
            if (payload != null)
            {
                var created = new List<string>();
                foreach (var folder in next.Directories)
                {
                    string path = CheckedPath(root, folder);
                    if (!Directory.Exists(path))
                    {
                        Directory.CreateDirectory(path);
                        undo.Push(() => RemoveEmpty(path));
                        created.Add(folder);
                    }
                    else if (ownedDirs.Contains(folder)) created.Add(folder);
                }
                foreach (string name in next.Files.OrderBy(n => Names.Equals(n, Main)))
                    Move(Path.Combine(stage, name), CheckedPath(root, name));
                var keptLinks = new List<string>(old.Shortcuts);
                if (!existing && createLink != null)
                {
                    foreach (string link in links)
                    {
                        if (Attributes(link) != null || !createLink(link, Path.Combine(root, Main))) continue;
                        keptLinks.Add(link);
                        undo.Push(() => File.Delete(link));
                    }
                }
                if (uninstallLink != null)
                {
                    bool ours = keptLinks.Contains(uninstallLink, Names);
                    if (Attributes(uninstallLink) != null)
                    {
                        if (!ours || !File.Exists(uninstallLink))
                            throw new IOException("开始菜单中已有同名卸载入口，已保留原文件。");
                    }
                    else
                    {
                        if (createLink == null || !createLink(uninstallLink, Path.Combine(root, Uninstaller)))
                            throw new IOException("未能创建卸载快捷方式。");
                        undo.Push(() => File.Delete(uninstallLink));
                        if (!ours) keptLinks.Add(uninstallLink);
                    }
                }
                var result = new Manifest(next.Files, created, keptLinks);
                string marker = Path.Combine(stage, Marker);
                File.WriteAllText(marker, JsonSerializer.Serialize(result));
                Move(marker, Path.Combine(root, Marker));
            }
            else
            {
                // Install manifests are user-writable. Never trust an arbitrary shortcut path.
                var previousLinks = old.Shortcuts.ToHashSet(Names);
                int index = 0;
                foreach (var link in links)
                    if (previousLinks.Contains(link) && Attributes(link) != null && File.Exists(link))
                        Move(link, Path.Combine(work, $"shortcut-{index++}.lnk"));
            }
            // Register last. A failure restores all old files, links and the previous marker.
            commit?.Invoke();
            undo.Clear();
            foreach (var folder in old.Directories.Except(next.Directories, Names).OrderByDescending(n => n.Length))
            {
                try { RemoveEmpty(CheckedPath(root, folder)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            if (payload == null)
            {
                try { RemoveEmpty(root); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception error)
        {
            while (undo.TryPop(out var rollback))
            {
                try { rollback(); }
                catch { keepBackup = true; }
            }
            if (keepBackup) throw new IOException("未能完全回滚。请保留并核对备份目录。\n" + work, error);
            throw;
        }
        finally
        {
            if (!keepBackup && Path.GetDirectoryName(work) == parent && Path.GetFileName(work).StartsWith(".ShijuSetup-",StringComparison.Ordinal))
            {
                try { if (Attributes(work) != null) Directory.Delete(work, recursive:true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
