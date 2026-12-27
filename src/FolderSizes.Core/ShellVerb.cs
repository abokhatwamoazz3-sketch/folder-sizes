namespace FolderSizes.Core;

/// <summary>
/// The right-click entries, all under HKEY_CURRENT_USER\Software\Classes, so no
/// administrator rights are needed and uninstalling removes exactly these keys.
/// </summary>
public static class ShellVerb
{
    public const string VerbName = "FolderSizes";
    public const string Label = "Show folder sizes";

    public sealed record Entry(string KeyPath, string Command);

    /// <summary>The keys to create: on a folder, on a folder's empty background, and on a drive.</summary>
    public static IReadOnlyList<Entry> Entries(string exePath)
    {
        var q = "\"" + exePath + "\"";
        return new[]
        {
            new Entry(@"Software\Classes\Directory\shell\" + VerbName, q + " \"%1\""),
            new Entry(@"Software\Classes\Directory\Background\shell\" + VerbName, q + " \"%V\""),
            new Entry(@"Software\Classes\Drive\shell\" + VerbName, q + " \"%1\""),
        };
    }
}

public enum Mode { Pick, Show, Install, Uninstall, Help }

public sealed record Options(Mode Mode, string? Path);

public static class CommandLine
{
    public static Options Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return new Options(Mode.Pick, null);
        var a = args[0].Trim();
        switch (a.ToLowerInvariant())
        {
            case "--install": return new Options(Mode.Install, null);
            case "--uninstall": return new Options(Mode.Uninstall, null);
            case "--help" or "-h" or "/?": return new Options(Mode.Help, null);
        }
        // Explorer passes "C:\" for a drive, sometimes with a stray quote at the end.
        var path = a.Trim('"');
        if (path.Length == 2 && path[1] == ':') path += "\\";
        return new Options(Mode.Show, path);
    }

    public const string HelpText =
        "FolderSizes.exe <folder>      show the sizes of the folders inside <folder>\n" +
        "FolderSizes.exe --install     add \"Show folder sizes\" to the right-click menu of folders and drives\n" +
        "FolderSizes.exe --uninstall   remove the menu entries and the saved results";
}
