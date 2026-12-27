# Contributing to folder-sizes

The goal: **show where the space is, fast, and never count anything twice.**

- Logic goes in `FolderSizes.Core` (no Windows calls) with a test. The scanner takes an `IFileSource`, so tests use a made-up tree (`FakeSource`) or a real temp folder (`ManagedFileSource`).
- `src/FolderSizes` holds only what touches Windows: `Win32FileSource` (FindFirstFileEx), the registry entries, the window.
- The program writes only the three menu keys under `HKCU\Software\Classes` and `%LOCALAPPDATA%\FolderSizes`. Anything new it writes must also be removed by `--uninstall`.
- It never deletes or moves user files. Cleaning is a different tool's job.

Before a pull request:

```
dotnet test tests/FolderSizes.Tests
dotnet build FolderSizes.sln
```

Say whether you tried it on real Windows and on which build.
