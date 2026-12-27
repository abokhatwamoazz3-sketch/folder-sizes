namespace FolderSizes.Core;

/// <summary>
/// A file source built on .NET's own directory listing. It works on any OS and
/// is used by the tests; the Windows app uses the faster FindFirstFileEx source.
/// </summary>
public sealed class ManagedFileSource : IFileSource
{
    private readonly long _cluster;

    public ManagedFileSource(long clusterSize = 4096) => _cluster = clusterSize;

    public IEnumerable<FileEntry> Enumerate(string folder)
    {
        var dir = new DirectoryInfo(folder);
        var options = new EnumerationOptions { IgnoreInaccessible = false, RecurseSubdirectories = false, AttributesToSkip = 0, ReturnSpecialDirectories = false };
        foreach (var i in dir.EnumerateFileSystemInfos("*", options))
        {
            var isDir = (i.Attributes & FileAttributes.Directory) != 0;
            var isLink = (i.Attributes & FileAttributes.ReparsePoint) != 0 || i.LinkTarget != null;
            long len = 0;
            if (!isDir && !isLink && i is FileInfo fi) len = fi.Length;
            if (isLink && !isDir)
            {
                // A file symlink takes no data of its own; count it as an empty file.
                yield return new FileEntry(i.Name, false, true, 0);
                continue;
            }
            yield return new FileEntry(i.Name, isDir, isLink, len);
        }
    }

    public string Combine(string folder, string name) => Path.Combine(folder, name);

    public long ClusterSize(string folder) => _cluster;
}
