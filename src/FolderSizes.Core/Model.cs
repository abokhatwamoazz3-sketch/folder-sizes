namespace FolderSizes.Core;

/// <summary>One entry in a folder listing, as the file source reports it.</summary>
public readonly record struct FileEntry(
    string Name,
    bool IsDirectory,
    bool IsReparsePoint,
    long Length,
    long? AllocatedOverride = null,
    bool IsCloudOnly = false);

/// <summary>Where the scanner reads folders from. The app uses FindFirstFileEx; tests use fakes or the managed API.</summary>
public interface IFileSource
{
    /// <summary>Lists one folder. Throws UnauthorizedAccessException when access is denied.</summary>
    IEnumerable<FileEntry> Enumerate(string folder);

    string Combine(string folder, string name);

    /// <summary>Allocation unit (cluster) size of the volume holding the folder, in bytes.</summary>
    long ClusterSize(string folder);
}

/// <summary>Totals for one folder and everything under it. Safe to add to from several threads.</summary>
public sealed class Totals
{
    private long _bytes, _onDisk, _files, _folders, _cloudOnly, _skippedLinks, _denied;
    public long Bytes { get => _bytes; init => _bytes = value; }
    public long OnDisk { get => _onDisk; init => _onDisk = value; }
    public long Files { get => _files; init => _files = value; }
    public long Folders { get => _folders; init => _folders = value; }
    public long CloudOnlyBytes { get => _cloudOnly; init => _cloudOnly = value; }
    public long SkippedLinks { get => _skippedLinks; init => _skippedLinks = value; }
    public long DeniedFolders { get => _denied; init => _denied = value; }

    public void AddFile(long bytes, long onDisk, bool cloudOnly)
    {
        Interlocked.Add(ref _bytes, bytes);
        Interlocked.Add(ref _onDisk, onDisk);
        Interlocked.Increment(ref _files);
        if (cloudOnly) Interlocked.Add(ref _cloudOnly, bytes);
    }

    public void AddFolder() => Interlocked.Increment(ref _folders);
    public void AddSkippedLink() => Interlocked.Increment(ref _skippedLinks);
    public void AddDenied() => Interlocked.Increment(ref _denied);

    public void Add(Totals o)
    {
        Interlocked.Add(ref _bytes, o.Bytes);
        Interlocked.Add(ref _onDisk, o.OnDisk);
        Interlocked.Add(ref _files, o.Files);
        Interlocked.Add(ref _folders, o.Folders);
        Interlocked.Add(ref _cloudOnly, o.CloudOnlyBytes);
        Interlocked.Add(ref _skippedLinks, o.SkippedLinks);
        Interlocked.Add(ref _denied, o.DeniedFolders);
    }
}

/// <summary>One line in the window: a subfolder, or the loose files of the scanned folder.</summary>
public sealed class RowResult
{
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public bool IsLooseFiles { get; init; }
    public bool IsLink { get; init; }
    public bool Denied { get; init; }
    public Totals Totals { get; init; } = new();
}

public sealed class ScanResult
{
    public string Root { get; init; } = "";
    public DateTime Finished { get; init; }
    public TimeSpan Duration { get; init; }
    public bool Cancelled { get; init; }
    public List<RowResult> Rows { get; init; } = new();
    public Totals Total { get; init; } = new();
}

public readonly record struct ScanProgress(int Done, int Count, string Current, long BytesSoFar);
