# folder-sizes

**See which folders are big, right from Explorer.** Right-click any folder or drive, pick **Show folder sizes**, and get the folders inside it sorted by size, with size on disk, share of the total and file count. Double-click to go deeper.

Explorer never shows folder sizes in its list (the request behind [PowerToys issue #356](https://github.com/microsoft/PowerToys/issues/356)). This is a small separate window instead of an Explorer column, so a slow scan never freezes your File Explorer windows.

## Download

Get `folder-sizes-windows.zip` from the [latest release](https://github.com/abokhatwamoazz3-sketch/folder-sizes/releases/latest), unzip it anywhere, and double-click `Start.bat`. Nothing to install: .NET is built into the .exe. Double-click Add-Right-Click-Menu.bat to add "Show folder sizes" to the right-click menu, and Remove-Right-Click-Menu.bat to take it off.

## What you get

| Folder | Size | On disk | % | Files | Note |
|---|---|---|---|---|---|
| Videos | 182 GB | 182 GB | 61 | 1,204 | |
| OneDrive | 40.2 GB | 2.10 GB | 13 | 18,977 | 38.1 GB online-only (not on this disk) |
| AppData | 31.7 GB | 31.9 GB | 11 | 402,118 | 2 folder(s) could not be opened |
| Steam Library | | | | | link to another place: not counted |
| (files directly in this folder) | 1.20 GB | 1.20 GB | 0 | 37 | |

(Made-up example.)

- **Size** is what the files contain. **On disk** is the space they take: rounded up to whole clusters, the real smaller size for compressed and sparse files, and zero for OneDrive "online-only" files.
- **Links** (junctions, symbolic links, mount points) are listed but never followed, so nothing is counted twice and loops are impossible.
- **Access denied** folders are marked, not silently skipped. Run as administrator to measure them.
- **Results are saved**, so opening the same folder again shows the last numbers at once with their age. **Scan again** measures fresh. **Stop** keeps what was measured so far.
- **Up**, double-click to go into a folder, **Open in Explorer**, sort by size or by size on disk.

## How it is fast

Each subfolder is measured on its own thread. Folders are listed with `FindFirstFileExW` using `FindExInfoBasic` (no short 8.3 names) and `FIND_FIRST_EX_LARGE_FETCH` (bigger batches), which Microsoft documents as the faster options. Paths use the `\\?\` prefix, so folders deeper than 260 characters work.

## Install

Needs the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0), Windows 10 or 11.

1. Download `folder-sizes-win-x64` from the latest successful **build** run under Actions, or build it (below), and put the folder somewhere permanent, for example `%LOCALAPPDATA%\Programs\FolderSizes`.
2. Run `FolderSizes.exe --install`. This adds **Show folder sizes** to the right-click menu of folders, folder backgrounds and drives, for your user only (no administrator rights needed).
3. On Windows 11 the entry is under **Show more options** (or hold Shift while right-clicking).

You can also run `FolderSizes.exe C:\Users` directly, or start it with no arguments and pick a folder.

**Uninstall:** `FolderSizes.exe --uninstall` removes the three menu keys under `HKEY_CURRENT_USER\Software\Classes` and the saved results in `%LOCALAPPDATA%\FolderSizes`. Then delete the program folder. Nothing else is ever written.

## Build

```
dotnet publish src/FolderSizes/FolderSizes.csproj -c Release -r win-x64 --self-contained false -o publish
```

## What it cannot do

- It is not a column inside Explorer. Explorer has no built-in way to show folder sizes, and adding one means code running inside Explorer for every folder you open. This tool stays outside Explorer on purpose.
- **Hard links** are counted once per link, so a folder full of hard links (rare outside developer tools and Windows' own WinSxS folder) can look bigger than the space it frees.
- **On disk** for very small files is an estimate: NTFS stores files of a few hundred bytes inside its file table, where they take no cluster, but they are counted as one cluster here.
- Folders you have no right to open are marked and not measured unless you run it as administrator.

## Project layout

```
src/FolderSizes.Core/   no Windows calls: scanner, totals, sizes, saved results, menu entries, arguments
src/FolderSizes/        the Windows app: FindFirstFileEx source, registry entries, window
tests/                  xUnit tests for Core, including a real folder tree with a link loop
```

```
dotnet test tests/FolderSizes.Tests
```

## License

MIT. See [LICENSE](LICENSE).
