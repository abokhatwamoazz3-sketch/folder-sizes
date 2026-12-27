using System.Diagnostics;
using FolderSizes.Core;

namespace FolderSizes;

internal sealed class MainForm : Form
{
    private readonly ResultCache _cache;
    private readonly string _exe;
    private readonly ListView _list = new() { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill };
    private readonly ProgressBar _bar = new() { Dock = DockStyle.Fill, Height = 18 };
    private readonly Label _status = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    private readonly Button _up = new() { Text = "Up", AutoSize = true };
    private readonly Button _rescan = new() { Text = "Scan again", AutoSize = true };
    private readonly Button _open = new() { Text = "Open in Explorer", AutoSize = true };
    private readonly Button _stop = new() { Text = "Stop", AutoSize = true, Enabled = false };
    private readonly CheckBox _onDisk = new() { Text = "Sort by size on disk", AutoSize = true };
    private CancellationTokenSource? _cts;
    private string _path;
    private ScanResult? _result;

    public MainForm(string path, ResultCache cache, bool offerMenu, string exe)
    {
        _path = path;
        _cache = cache;
        _exe = exe;
        Width = 900; Height = 640;
        _list.Columns.Add("Folder", 300);
        _list.Columns.Add("Size", 90, HorizontalAlignment.Right);
        _list.Columns.Add("On disk", 90, HorizontalAlignment.Right);
        _list.Columns.Add("%", 50, HorizontalAlignment.Right);
        _list.Columns.Add("Files", 80, HorizontalAlignment.Right);
        _list.Columns.Add("Note", 260);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        buttons.Controls.AddRange(new Control[] { _up, _rescan, _stop, _open, _onDisk });
        if (offerMenu)
        {
            var add = new LinkLabel { Text = "Add \"Show folder sizes\" to the right-click menu", AutoSize = true, Padding = new Padding(8, 6, 0, 0) };
            add.LinkClicked += (_, _) =>
            {
                ShellIntegration.Install(_exe);
                add.Text = "Added. On Windows 11 it is under \"Show more options\".";
                add.Enabled = false;
            };
            buttons.Controls.Add(add);
        }
        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 1, Padding = new Padding(6) };
        bottom.Controls.Add(_bar);
        bottom.Controls.Add(_status);
        Controls.Add(_list);
        Controls.Add(buttons);
        Controls.Add(bottom);

        _up.Click += (_, _) => { var parent = Directory.GetParent(_path.TrimEnd('\\')); if (parent != null) Display(parent.FullName, false); };
        _rescan.Click += (_, _) => Display(_path, true);
        _stop.Click += (_, _) => _cts?.Cancel();
        _open.Click += (_, _) => OpenSelected();
        _onDisk.CheckedChanged += (_, _) => Fill();
        _list.DoubleClick += (_, _) =>
        {
            if (_list.SelectedItems.Count == 1 && _list.SelectedItems[0].Tag is RowResult r && !r.IsLooseFiles && !r.IsLink && !r.Denied) Display(r.Path, false);
        };
        FormClosing += (_, _) => _cts?.Cancel();
        Shown += (_, _) => Display(_path, false);
    }

    private void Display(string path, bool fresh)
    {
        _cts?.Cancel();
        _path = path;
        Text = "Folder sizes: " + path;
        var cached = fresh ? null : _cache.Get(path);
        if (cached != null)
        {
            _result = cached;
            Fill();
            _status.Text = $"Saved result from {ResultCache.Age(cached.Finished, DateTime.UtcNow)}. Press Scan again for fresh numbers.";
            _bar.Value = 0;
            return;
        }
        _ = ScanAsync(path);
    }

    private async Task ScanAsync(string path)
    {
        var cts = new CancellationTokenSource();
        _cts = cts;
        _list.Items.Clear();
        _bar.Value = 0;
        _stop.Enabled = true;
        _status.Text = "Measuring...";
        var progress = new Progress<ScanProgress>(p =>
        {
            if (cts.IsCancellationRequested) return;
            _bar.Maximum = Math.Max(1, p.Count);
            _bar.Value = Math.Min(_bar.Maximum, p.Done);
            _status.Text = $"Measured {p.Done} of {p.Count} folders, {SizeFormat.Format(p.BytesSoFar)} so far (last: {p.Current})";
        });
        try
        {
            var result = await Task.Run(() => Scanner.Scan(path, new Win32FileSource(), progress, cts.Token));
            if (_cts != cts) return; // the user went to another folder meanwhile
            _result = result;
            _cache.Put(result);
            Fill();
            _status.Text = result.Cancelled
                ? "Stopped. The numbers are for the folders measured so far."
                : $"{SizeFormat.Format(result.Total.Bytes)} in {result.Total.Files:N0} files, measured in {result.Duration.TotalSeconds:0.0} s.";
        }
        catch (UnauthorizedAccessException) { _status.Text = "Windows did not allow this folder to be opened. Try running as administrator."; }
        catch (IOException ex) { _status.Text = ex.Message; }
        finally { if (_cts == cts) _stop.Enabled = false; }
    }

    private void Fill()
    {
        if (_result == null) return;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var r in Scanner.Sort(_result.Rows, _onDisk.Checked))
        {
            var item = new ListViewItem(new[]
            {
                r.Name,
                r.IsLink || r.Denied ? "" : SizeFormat.Format(r.Totals.Bytes),
                r.IsLink || r.Denied ? "" : SizeFormat.Format(r.Totals.OnDisk),
                r.IsLink || r.Denied ? "" : Scanner.Percent(r, _result).ToString("0"),
                r.IsLink || r.Denied ? "" : r.Totals.Files.ToString("N0"),
                Scanner.Note(r),
            }) { Tag = r };
            if (r.IsLink || r.Denied) item.ForeColor = Color.Gray;
            _list.Items.Add(item);
        }
        _list.EndUpdate();
    }

    private void OpenSelected()
    {
        var target = _list.SelectedItems.Count == 1 && _list.SelectedItems[0].Tag is RowResult r ? r.Path : _path;
        Process.Start(new ProcessStartInfo("explorer.exe", "\"" + target + "\"") { UseShellExecute = true });
    }
}
