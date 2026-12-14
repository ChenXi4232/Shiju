using System.IO;
using Microsoft.Win32;

namespace ShijuSetup;

internal static class Registration
{
    private const string Parent = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Product = "Shiju";

    internal static void Commit(string root, bool removing)
    {
        var command = "\"" + Path.Combine(root, Installation.Uninstaller) + "\" --uninstall";
        using var parent = removing ? Registry.CurrentUser.OpenSubKey(Parent, true) : Registry.CurrentUser.CreateSubKey(Parent);
        if (parent == null && removing) return;
        if (parent == null) throw new IOException("无法打开当前用户的 Windows 应用注册表。");
        using var old = parent.OpenSubKey(Product);
        if (old != null && (!string.Equals(old.GetValue("InstallLocation") as string, root, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(old.GetValue("UninstallString") as string, command, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Windows 中的同名卸载注册指向其他程序，已停止操作。");
        if (removing)
        {
            if (old != null) parent.DeleteSubKey(Product);
            return;
        }
        var values = new Dictionary<string,object>
        {
            ["DisplayName"] = "拾句 (Shiju)", ["DisplayVersion"] = "1.6.1", ["Publisher"] = "Shiju",
            ["InstallLocation"] = root, ["DisplayIcon"] = Path.Combine(root, "Shiju.exe"),
            ["UninstallString"] = command, ["NoModify"] = 1, ["NoRepair"] = 1
        };
        var before = values.Keys.ToDictionary(name => name, name => old?.GetValue(name));
        try
        {
            using var key = parent.CreateSubKey(Product);
            foreach (var (name, value) in values) key.SetValue(name, value);
        }
        catch
        {
            if (old == null) parent.DeleteSubKey(Product, false);
            else
            {
                using var key = parent.OpenSubKey(Product, true);
                foreach (var (name, value) in before)
                    if (value == null) key?.DeleteValue(name, false);
                    else key?.SetValue(name, value);
            }
            throw;
        }
    }
}
