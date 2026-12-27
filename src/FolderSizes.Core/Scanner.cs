namespace FolderSizes.Core;

public static class Allocation
{
    /// <summary>
    /// Space a file of this length takes on disk: rounded up to whole clusters.
    /// NTFS keeps files of a few hundred bytes inside the file table itself, where
    /// they take no cluster; this estimate counts one cluster for them.
    /// </summary>
    public static long RoundUp(long length, long cluster)
    {
        if (length <= 0) return 0;
        if (cluster <= 0) return length;
        return (length + cluster - 1) / cluster * cluster;
    }
}

public static class Scanner
{
    public const string LooseFilesName = "(files directly in this folder)";

    /// <summary>
    /// Measures every subfolder of <paramref name="root"/>, several at a time.
    /// Links (junctions, symbolic links, mount points) are listed but never followed,
    /// so nothing is counted twice and loops cannot happen.
    /// </summary>
    public static ScanResult Scan(string root, IFileSource source, IProgress<ScanProgress>? progress = null,
        CancellationToken cancel = default, int parallelism = 0)
    {
        var started = DateTime.UtcNow;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var cluster = Math.Max(0, source.ClusterSize(root));
        var top = source.Enumerate(root).ToList();

        var loose = new Totals();
        foreach (var f in top.Where(e => !e.IsDirectory)) AddFile(loose, f, cluster);

        var rows = new List<RowResult>();
        var folders = top.Where(e => e.IsDirectory && !IsDots(e.Name)).ToList();
        foreach (var link in folders.Where(f => f.IsReparsePoint))
            rows.Add(new RowResult { Name = link.Name, Path = source.Combine(root, link.Name), IsLink = true, Totals = new Totals { SkippedLinks = 1 } });

        var real = folders.Where(f => !f.IsReparsePoint).ToList();
        var results = new RowResult[real.Count];
        var done = 0;
        long soFar = loose.Bytes;
        var options = new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = parallelism > 0 ? parallelism : Math.Max(2, Environment.ProcessorCount) };
        var cancelled = false;
        try
        {
            Parallel.For(0, real.Count, options, i =>
            {
                var path = source.Combine(root, real[i].Name);
                var t = new Totals();
                var denied = !MeasureTree(path, source, cluster, t, cancel);
                results[i] = new RowResult { Name = real[i].Name, Path = path, Totals = t, Denied = denied };
                var n = Interlocked.Increment(ref done);
                var bytes = Interlocked.Add(ref soFar, t.Bytes);
                progress?.Report(new ScanProgress(n, real.Count, real[i].Name, bytes));
            });
        }
        catch (OperationCanceledException) { cancelled = true; }

        rows.AddRange(results.Where(r => r != null));
        if (loose.Files > 0) rows.Add(new RowResult { Name = LooseFilesName, Path = root, IsLooseFiles = true, Totals = loose });

        var total = new Totals();
        foreach (var r in rows) total.Add(r.Totals);
        total.AddDeniedCount(rows.Count(r => r.Denied));
        return new ScanResult
        {
            Root = root,
            Finished = started + watch.Elapsed,
            Duration = watch.Elapsed,
            Cancelled = cancelled,
            Rows = Sort(rows, bySizeOnDisk: false).ToList(),
            Total = total,
        };
    }

    /// <summary>Walks one folder tree with an explicit stack (no deep recursion). Returns false if the top folder itself was denied.</summary>
    private static bool MeasureTree(string top, IFileSource source, long cluster, Totals t, CancellationToken cancel)
    {
        var stack = new Stack<string>();
        stack.Push(top);
        var first = true;
        while (stack.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            List<FileEntry> entries;
            try { entries = source.Enumerate(dir).ToList(); }
            catch (UnauthorizedAccessException)
            {
                if (first) return false;
                t.AddDenied();
                continue;
            }
            catch (IOException) { t.AddDenied(); first = false; continue; }
            first = false;
            foreach (var e in entries)
            {
                if (e.IsDirectory)
                {
                    if (IsDots(e.Name)) continue;
                    if (e.IsReparsePoint) { t.AddSkippedLink(); continue; }
                    t.AddFolder();
                    stack.Push(source.Combine(dir, e.Name));
                }
                else AddFile(t, e, cluster);
            }
        }
        return true;
    }

    private static void AddFile(Totals t, FileEntry f, long cluster)
    {
        long onDisk = f.IsCloudOnly ? 0 : f.AllocatedOverride ?? Allocation.RoundUp(f.Length, cluster);
        t.AddFile(f.Length, onDisk, f.IsCloudOnly);
    }

    private static bool IsDots(string n) => n == "." || n == "..";

    public static IEnumerable<RowResult> Sort(IEnumerable<RowResult> rows, bool bySizeOnDisk) =>
        rows.OrderByDescending(r => bySizeOnDisk ? r.Totals.OnDisk : r.Totals.Bytes)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase);

    public static double Percent(RowResult row, ScanResult all) =>
        all.Total.Bytes <= 0 ? 0 : 100.0 * row.Totals.Bytes / all.Total.Bytes;

    /// <summary>A short note for a row: links, denied folders, online-only files.</summary>
    public static string Note(RowResult r)
    {
        if (r.IsLink) return "link to another place: not counted";
        if (r.Denied) return "access denied: run as administrator to measure";
        var notes = new List<string>();
        if (r.Totals.CloudOnlyBytes > 0) notes.Add(SizeFormat.Format(r.Totals.CloudOnlyBytes) + " online-only (not on this disk)");
        if (r.Totals.DeniedFolders > 0) notes.Add($"{r.Totals.DeniedFolders} folder(s) could not be opened");
        if (r.Totals.SkippedLinks > 0) notes.Add($"{r.Totals.SkippedLinks} link(s) skipped");
        return string.Join("; ", notes);
    }
}

internal static class TotalsExtensions
{
    public static void AddDeniedCount(this Totals t, int n)
    {
        for (var i = 0; i < n; i++) t.AddDenied();
    }
}

public static class SizeFormat
{
    private static readonly string[] Units = { "bytes", "KB", "MB", "GB", "TB", "PB" };

    /// <summary>1024-based, like Explorer: 1536 -> "1.5 KB".</summary>
    public static string Format(long bytes)
    {
        if (bytes < 1024) return bytes == 1 ? "1 byte" : $"{bytes} bytes";
        double v = bytes;
        var u = 0;
        while (v >= 1024 && u < Units.Length - 1) { v /= 1024; u++; }
        var s = v >= 100 ? v.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
              : v >= 10 ? v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
              : v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        return s + " " + Units[u];
    }
}
