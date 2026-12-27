using System.Runtime.InteropServices;
using FolderSizes.Core;

namespace FolderSizes;

/// <summary>
/// Lists folders with FindFirstFileExW: FindExInfoBasic skips the short 8.3 names
/// and FIND_FIRST_EX_LARGE_FETCH asks for bigger batches, both documented as faster.
/// Paths get the \\?\ prefix so folders deeper than 260 characters still work.
/// </summary>
internal sealed class Win32FileSource : IFileSource
{
    private const int FindExInfoBasic = 1;
    private const int FindExSearchNameMatch = 0;
    private const int FindFirstExLargeFetch = 2;
    private const uint AttrDirectory = 0x10;
    private const uint AttrReparsePoint = 0x400;
    private const uint AttrSparse = 0x200;
    private const uint AttrCompressed = 0x800;
    private const uint AttrOffline = 0x1000;
    private const uint AttrRecallOnOpen = 0x40000;
    private const uint AttrRecallOnDataAccess = 0x400000;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int ErrorAccessDenied = 5;
    private const int ErrorNoMoreFiles = 18;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Win32FindData
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint Reserved0;
        public uint Reserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string FileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string AlternateFileName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstFileExW(string fileName, int infoLevel, out Win32FindData data, int searchOp, IntPtr filter, int flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool FindNextFileW(IntPtr find, out Win32FindData data);

    [DllImport("kernel32.dll")]
    private static extern bool FindClose(IntPtr find);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSizeW(string fileName, out uint high);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDiskFreeSpaceW(string root, out uint sectorsPerCluster, out uint bytesPerSector, out uint freeClusters, out uint totalClusters);

    private static readonly IntPtr Invalid = new(-1);

    public IEnumerable<FileEntry> Enumerate(string folder)
    {
        var pattern = LongPath(Path.Combine(folder, "*"));
        var h = FindFirstFileExW(pattern, FindExInfoBasic, out var d, FindExSearchNameMatch, IntPtr.Zero, FindFirstExLargeFetch);
        if (h == Invalid)
        {
            var err = Marshal.GetLastWin32Error();
            if (err == ErrorAccessDenied) throw new UnauthorizedAccessException(folder);
            if (err is ErrorFileNotFound or ErrorNoMoreFiles) yield break;
            if (err == ErrorPathNotFound) throw new DirectoryNotFoundException(folder);
            throw new IOException($"Could not list {folder} (error {err}).");
        }
        try
        {
            do
            {
                if (d.FileName is "." or "..") continue;
                yield return ToEntry(folder, d);
            } while (FindNextFileW(h, out d));
        }
        finally { FindClose(h); }
    }

    private static FileEntry ToEntry(string folder, Win32FindData d)
    {
        var isDir = (d.FileAttributes & AttrDirectory) != 0;
        var isLink = (d.FileAttributes & AttrReparsePoint) != 0;
        var length = ((long)d.FileSizeHigh << 32) | d.FileSizeLow;
        if (isDir) return new FileEntry(d.FileName, true, isLink, 0);
        // OneDrive and similar "online-only" files: listed with their size but nothing is on this disk.
        if ((d.FileAttributes & (AttrRecallOnDataAccess | AttrRecallOnOpen | AttrOffline)) != 0)
            return new FileEntry(d.FileName, false, isLink, length, 0, IsCloudOnly: true);
        long? allocated = null;
        if ((d.FileAttributes & (AttrCompressed | AttrSparse)) != 0)
        {
            var low = GetCompressedFileSizeW(LongPath(Path.Combine(folder, d.FileName)), out var high);
            if (low != 0xFFFFFFFF || Marshal.GetLastWin32Error() == 0) allocated = ((long)high << 32) | low;
        }
        return new FileEntry(d.FileName, false, isLink, length, allocated);
    }

    public string Combine(string folder, string name) => Path.Combine(folder, name);

    public long ClusterSize(string folder)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(folder));
        if (root != null && GetDiskFreeSpaceW(root, out var spc, out var bps, out _, out _)) return (long)spc * bps;
        return 4096;
    }

    private static string LongPath(string p)
    {
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) return p;
        if (p.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + p[2..];
        return @"\\?\" + p;
    }
}
