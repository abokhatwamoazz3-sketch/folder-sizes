using FolderSizes.Core;
using Xunit;

namespace FolderSizes.Tests;

/// <summary>A made-up folder tree held in memory.</summary>
internal sealed class FakeSource : IFileSource
{
    public readonly Dictionary<string, List<FileEntry>> Folders = new();
    public readonly HashSet<string> Denied = new();
    public long Cluster = 4096;
    public int Calls;

    public FakeSource Dir(string path, params FileEntry[] entries) { Folders[path] = entries.ToList(); return this; }

    public IEnumerable<FileEntry> Enumerate(string folder)
    {
        Interlocked.Increment(ref Calls);
        if (Denied.Contains(folder)) throw new UnauthorizedAccessException(folder);
        return Folders.TryGetValue(folder, out var l) ? l : throw new DirectoryNotFoundException(folder);
    }

    public string Combine(string folder, string name) => folder.TrimEnd('/') + "/" + name;
    public long ClusterSize(string folder) => Cluster;

    public static FileEntry F(string name, long len) => new(name, false, false, len);
    public static FileEntry D(string name) => new(name, true, false, 0);
    public static FileEntry Link(string name) => new(name, true, true, 0);
}

public class SizeTests
{
    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1, "1 byte")]
    [InlineData(1023, "1023 bytes")]
    [InlineData(1536, "1.50 KB")]
    [InlineData(10L * 1024 * 1024, "10.0 MB")]
    [InlineData(250L * 1024 * 1024 * 1024, "250 GB")]
    [InlineData(3L * 1024 * 1024 * 1024 * 1024, "3.00 TB")]
    public void Formats_like_explorer(long bytes, string text) => Assert.Equal(text, SizeFormat.Format(bytes));

    [Theory]
    [InlineData(0, 4096, 0)]
    [InlineData(1, 4096, 4096)]
    [InlineData(4096, 4096, 4096)]
    [InlineData(4097, 4096, 8192)]
    [InlineData(5000, 0, 5000)]
    public void Rounds_up_to_clusters(long len, long cluster, long expected) => Assert.Equal(expected, Allocation.RoundUp(len, cluster));
}

public class ScannerTests
{
    private static FakeSource Tree()
    {
        var s = new FakeSource();
        s.Dir("C:", FakeSource.D("Games"), FakeSource.D("Docs"), FakeSource.Link("Junction"), FakeSource.D("Locked"), FakeSource.F("big.iso", 5000), FakeSource.F("note.txt", 10));
        s.Dir("C:/Games", FakeSource.D("Saves"), FakeSource.F("game.pak", 100_000), FakeSource.Link("Mods"));
        s.Dir("C:/Games/Saves", FakeSource.F("s1", 1), FakeSource.D("Private"));
        s.Dir("C:/Games/Saves/Private", FakeSource.F("x", 1));
        s.Denied.Add("C:/Games/Saves/Private");
        s.Dir("C:/Docs", new FileEntry("cloud.docx", false, false, 9_000_000, IsCloudOnly: true), new FileEntry("packed.bin", false, false, 50_000, AllocatedOverride: 12_000));
        s.Denied.Add("C:/Locked");
        return s;
    }

    [Fact]
    public void Measures_every_subfolder_and_the_loose_files()
    {
        var r = Scanner.Scan("C:", Tree());
        var games = r.Rows.Single(x => x.Name == "Games");
        Assert.Equal(100_001, games.Totals.Bytes);
        Assert.Equal(2, games.Totals.Files);
        Assert.Equal(1, games.Totals.SkippedLinks);
        Assert.Equal(1, games.Totals.DeniedFolders);
        Assert.Equal(Allocation.RoundUp(100_000, 4096) + 4096, games.Totals.OnDisk);

        var loose = r.Rows.Single(x => x.IsLooseFiles);
        Assert.Equal(Scanner.LooseFilesName, loose.Name);
        Assert.Equal(5010, loose.Totals.Bytes);
        Assert.Equal(2, loose.Totals.Files);
    }

    [Fact]
    public void Never_follows_links()
    {
        var s = Tree();
        var r = Scanner.Scan("C:", s);
        var link = r.Rows.Single(x => x.Name == "Junction");
        Assert.True(link.IsLink);
        Assert.Equal(0, link.Totals.Bytes);
        Assert.Equal("link to another place: not counted", Scanner.Note(link));
        Assert.DoesNotContain("C:/Junction", s.Folders.Keys); // it was never opened, or the fake would have thrown
    }

    [Fact]
    public void Denied_folders_are_shown_not_hidden()
    {
        var r = Scanner.Scan("C:", Tree());
        var locked = r.Rows.Single(x => x.Name == "Locked");
        Assert.True(locked.Denied);
        Assert.Contains("access denied", Scanner.Note(locked));
        Assert.Contains("1 folder(s) could not be opened", Scanner.Note(r.Rows.Single(x => x.Name == "Games")));
    }

    [Fact]
    public void Online_only_files_take_no_disk_space_and_compressed_files_use_their_real_size()
    {
        var docs = Scanner.Scan("C:", Tree()).Rows.Single(x => x.Name == "Docs");
        Assert.Equal(9_050_000, docs.Totals.Bytes);
        Assert.Equal(12_000, docs.Totals.OnDisk);
        Assert.Equal(9_000_000, docs.Totals.CloudOnlyBytes);
        Assert.Contains("online-only", Scanner.Note(docs));
    }

    [Fact]
    public void Largest_first_and_total_adds_up()
    {
        var r = Scanner.Scan("C:", Tree());
        Assert.Equal("Docs", r.Rows[0].Name);
        Assert.Equal(r.Rows.Sum(x => x.Totals.Bytes), r.Total.Bytes);
        Assert.Equal("Games", Scanner.Sort(r.Rows, bySizeOnDisk: true).First().Name);
        Assert.InRange(r.Rows.Sum(x => Scanner.Percent(x, r)), 99.9, 100.1);
    }

    [Fact]
    public void Same_answer_with_one_thread_or_many()
    {
        var a = Scanner.Scan("C:", Tree(), parallelism: 1);
        var b = Scanner.Scan("C:", Tree(), parallelism: 8);
        Assert.Equal(a.Rows.Select(x => (x.Name, x.Totals.Bytes, x.Totals.OnDisk)), b.Rows.Select(x => (x.Name, x.Totals.Bytes, x.Totals.OnDisk)));
    }

    [Fact]
    public void Reports_progress_for_each_folder()
    {
        var seen = new List<ScanProgress>();
        var p = new SyncProgress(seen);
        Scanner.Scan("C:", Tree(), p);
        Assert.Equal(3, seen.Count); // Games, Docs, Locked
        Assert.All(seen, x => Assert.Equal(3, x.Count));
        Assert.Contains(seen, x => x.Done == 3);
    }

    [Fact]
    public void Stopping_returns_a_partial_result()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var r = Scanner.Scan("C:", Tree(), null, cts.Token);
        Assert.True(r.Cancelled);
    }

    [Fact]
    public void Real_folder_tree_with_a_link_loop_finishes()
    {
        var root = Path.Combine(Path.GetTempPath(), "fs-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "a", "b"));
        File.WriteAllBytes(Path.Combine(root, "a", "one.bin"), new byte[3000]);
        File.WriteAllBytes(Path.Combine(root, "a", "b", "two.bin"), new byte[5000]);
        File.WriteAllBytes(Path.Combine(root, "top.bin"), new byte[10]);
        try
        {
            try { Directory.CreateSymbolicLink(Path.Combine(root, "a", "b", "loop"), root); }
            catch (IOException) { } catch (UnauthorizedAccessException) { } // no symlink rights: still a valid test without it
            var r = Scanner.Scan(root, new ManagedFileSource(4096));
            var a = r.Rows.Single(x => x.Name == "a");
            Assert.Equal(8000, a.Totals.Bytes);
            Assert.Equal(4096 + 8192, a.Totals.OnDisk);
            Assert.Equal(1, a.Totals.Folders);
            Assert.Equal(8010, r.Total.Bytes);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private sealed class SyncProgress : IProgress<ScanProgress>
    {
        private readonly List<ScanProgress> _list;
        public SyncProgress(List<ScanProgress> list) => _list = list;
        public void Report(ScanProgress value) { lock (_list) _list.Add(value); }
    }
}

public class CacheTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), "fs-cache-" + Guid.NewGuid().ToString("N"), "FolderSizes", "cache.json");

    [Fact]
    public void Results_survive_a_restart()
    {
        var file = TempFile();
        var s = new FakeSource().Dir("D:", FakeSource.D("x"), FakeSource.F("f", 10)).Dir("D:/x", FakeSource.F("g", 7000));
        var r = Scanner.Scan("D:", s);
        new ResultCache(file).Put(r);
        var again = new ResultCache(file).Get("D:\\");
        Assert.NotNull(again);
        Assert.Equal(r.Total.Bytes, again!.Total.Bytes);
        Assert.Equal(r.Rows.Count, again.Rows.Count);
        Assert.Equal(8192, again.Rows.Single(x => x.Name == "x").Totals.OnDisk);
        Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(file))!, true);
    }

    [Fact]
    public void Keeps_only_the_newest_entries_and_skips_stopped_scans()
    {
        var file = TempFile();
        var c = new ResultCache(file);
        for (var i = 0; i < ResultCache.MaxEntries + 5; i++)
            c.Put(new ScanResult { Root = "C:\\f" + i, Finished = new DateTime(2026, 1, 1).AddMinutes(i) });
        Assert.Equal(ResultCache.MaxEntries, c.Count);
        Assert.Null(c.Get("C:\\f0"));
        Assert.NotNull(c.Get("C:\\f44"));
        c.Put(new ScanResult { Root = "C:\\stopped", Cancelled = true });
        Assert.Null(c.Get("C:\\stopped"));
        Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(file))!, true);
    }

    [Fact]
    public void A_damaged_cache_file_is_ignored()
    {
        var file = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "{ not json");
        Assert.Equal(0, new ResultCache(file).Count);
        Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(file))!, true);
    }

    [Theory]
    [InlineData(0.5, "just now")]
    [InlineData(12, "12 min ago")]
    [InlineData(150, "2 h ago")]
    [InlineData(3000, "2 day(s) ago")]
    public void Age_reads_plainly(double minutes, string text)
    {
        var now = new DateTime(2026, 5, 1, 12, 0, 0);
        Assert.Equal(text, ResultCache.Age(now.AddMinutes(-minutes), now));
    }
}

public class ShellAndCommandLineTests
{
    [Fact]
    public void Menu_entries_live_under_the_current_user_and_quote_paths()
    {
        var e = ShellVerb.Entries(@"C:\Program Files\FolderSizes\FolderSizes.exe");
        Assert.Equal(3, e.Count);
        Assert.All(e, x => Assert.StartsWith(@"Software\Classes\", x.KeyPath));
        Assert.All(e, x => Assert.EndsWith(@"\shell\FolderSizes", x.KeyPath));
        Assert.Contains(e, x => x.Command == "\"C:\\Program Files\\FolderSizes\\FolderSizes.exe\" \"%1\"");
        Assert.Contains(e, x => x.KeyPath.Contains("Background") && x.Command.EndsWith("\"%V\""));
    }

    [Theory]
    [InlineData(new string[0], Mode.Pick, null)]
    [InlineData(new[] { "--install" }, Mode.Install, null)]
    [InlineData(new[] { "--UNINSTALL" }, Mode.Uninstall, null)]
    [InlineData(new[] { "/?" }, Mode.Help, null)]
    [InlineData(new[] { @"C:\Users\Sam" }, Mode.Show, @"C:\Users\Sam")]
    [InlineData(new[] { "D:" }, Mode.Show, @"D:\")]
    [InlineData(new[] { "E:\\\"" }, Mode.Show, @"E:\")]
    public void Parses_arguments(string[] args, Mode mode, string? path)
    {
        var o = CommandLine.Parse(args);
        Assert.Equal(mode, o.Mode);
        Assert.Equal(path, o.Path);
    }
}
