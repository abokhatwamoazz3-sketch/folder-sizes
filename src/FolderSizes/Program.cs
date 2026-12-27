using FolderSizes.Core;

namespace FolderSizes;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var exe = Environment.ProcessPath ?? Application.ExecutablePath;
        var cacheFile = ResultCache.DefaultFile(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        var o = CommandLine.Parse(args);
        switch (o.Mode)
        {
            case Mode.Help:
                MessageBox.Show(CommandLine.HelpText, "Folder sizes");
                return 0;
            case Mode.Install:
                ShellIntegration.Install(exe);
                MessageBox.Show("Right-click any folder or drive and pick \"Show folder sizes\".\n\nOn Windows 11 it is under \"Show more options\" (or Shift+right-click).\n\nTo remove it: FolderSizes.exe --uninstall", "Folder sizes");
                return 0;
            case Mode.Uninstall:
                ShellIntegration.Uninstall(cacheFile);
                MessageBox.Show("The right-click entries and saved results are removed. You can delete the program folder now.", "Folder sizes");
                return 0;
        }

        var path = o.Path;
        if (path == null)
        {
            using var dlg = new FolderBrowserDialog { Description = "Which folder do you want to look inside?", UseDescriptionForTitle = true };
            if (dlg.ShowDialog() != DialogResult.OK) return 0;
            path = dlg.SelectedPath;
        }
        if (!Directory.Exists(path))
        {
            MessageBox.Show($"The folder {path} does not exist.", "Folder sizes");
            return 1;
        }
        Application.Run(new MainForm(path, new ResultCache(cacheFile), !ShellIntegration.IsInstalled(), exe));
        return 0;
    }
}
