using FolderSizes.Core;
using Microsoft.Win32;

namespace FolderSizes;

/// <summary>Adds and removes the "Show folder sizes" right-click entries (current user only).</summary>
internal static class ShellIntegration
{
    public static void Install(string exePath)
    {
        foreach (var e in ShellVerb.Entries(exePath))
        {
            using var key = Registry.CurrentUser.CreateSubKey(e.KeyPath);
            key.SetValue("", ShellVerb.Label);
            key.SetValue("Icon", "\"" + exePath + "\"");
            using var cmd = key.CreateSubKey("command");
            cmd.SetValue("", e.Command);
        }
    }

    public static bool IsInstalled() =>
        ShellVerb.Entries("x").Any(e => Registry.CurrentUser.OpenSubKey(e.KeyPath) != null);

    public static void Uninstall(string cacheFile)
    {
        foreach (var e in ShellVerb.Entries("x"))
            Registry.CurrentUser.DeleteSubKeyTree(e.KeyPath, throwOnMissingSubKey: false);
        var dir = Path.GetDirectoryName(cacheFile);
        if (dir != null && Directory.Exists(dir) && Path.GetFileName(dir) == "FolderSizes")
            Directory.Delete(dir, recursive: true);
    }
}
