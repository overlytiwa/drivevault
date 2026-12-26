using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;
using System.Drawing;
using System.Reflection;

namespace DriveVault;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var mutex = new Mutex(true, @"Local\DriveVault.Native.SingleInstance", out bool first);
        using var reveal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DriveVault.Native.Reveal");
        if (!first)
        {
            reveal.Set();
            return;
        }

        using var form = new MainWindow(args.Contains("--background"));
        var registration = ThreadPool.RegisterWaitForSingleObject(reveal, (_, _) =>
        {
            if (!form.IsDisposed && form.IsHandleCreated)
            {
                try { form.BeginInvoke(new Action(form.Reveal)); }
                catch (InvalidOperationException) { }
            }
        }, null, Timeout.Infinite, false);
        try { Application.Run(form); }
        finally { registration.Unregister(null); mutex.ReleaseMutex(); }
    }
}

internal sealed class MainWindow : Form
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly string Config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "drivevault", "config.json");
    private static readonly string EnginePath = File.Exists(Path.Combine(AppContext.BaseDirectory, "DriveVault.Engine.exe")) ? Path.Combine(AppContext.BaseDirectory, "DriveVault.Engine.exe") : Path.Combine(AppContext.BaseDirectory, "engine", "DriveVault.Engine.exe");
    private readonly bool background;
    private readonly NotifyIcon tray;
    private readonly ToolStripMenuItem trayBackup;
    private readonly ToolStripMenuItem trayQuit;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 30000 };
    private readonly Label state = new() { AutoSize = true, Font = new Font("Segoe UI", 11, FontStyle.Bold), Dock = DockStyle.Top };
    private readonly Label last = new() { AutoSize = true, Dock = DockStyle.Top };
    private readonly Label message = new() { AutoSize = true, Dock = DockStyle.Top, ForeColor = SystemColors.GrayText };
    private readonly TextBox location = new() { ReadOnly = true, Dock = DockStyle.Fill };
    private readonly ListBox sources = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, SelectionMode = SelectionMode.MultiExtended };
    private readonly TextBox warnings = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, BackColor = SystemColors.Window };
    private readonly Button addFiles = new() { Text = "Add files", AutoSize = true };
    private readonly Button addFolders = new() { Text = "Add folder", AutoSize = true };
    private readonly Button remove = new() { Text = "Remove selected", AutoSize = true };
    private readonly Button choose = new() { Text = "Choose folder", AutoSize = true };
    private readonly Button open = new() { Text = "Open backup folder", AutoSize = true };
    private readonly Button backup = new() { Text = "Back up now", AutoSize = true };
    private readonly Button restore = new() { Text = "Restore files", AutoSize = true };
    private readonly CheckBox startup = new() { Text = "Start when I sign in", AutoSize = true, Checked = false };
    private readonly SemaphoreSlim gate = new(1, 1);
    private Status? cached;
    private bool busy, quitting, startupUpdating;
    private DateTimeOffset lastAttempt = DateTimeOffset.MinValue;
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public MainWindow(bool startHidden)
    {
        background = startHidden;
        Text = "DriveVault";
        Font = new Font("Segoe UI", 9F);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(490, 510);
        Size = new Size(560, 585);
        AutoScaleMode = AutoScaleMode.Dpi;
        Icon = new Icon(Assembly.GetExecutingAssembly().GetManifestResourceStream("DriveVault.DriveVault.ico")!);
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 8 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var summary = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(0, 0, 0, 6) };
        summary.Controls.Add(state);
        summary.Controls.Add(last);
        summary.Controls.Add(message);
        table.Controls.Add(summary, 0, 0);
        table.Controls.Add(new Label { Text = "Files and folders", AutoSize = true, Margin = new Padding(3, 8, 3, 4), Font = new Font(Font, FontStyle.Bold) }, 0, 1);
        var sourcePanel = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill };
        sourcePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sourcePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sourcePanel.Controls.Add(sources, 0, 0);
        sourcePanel.Controls.Add(Row(addFiles, addFolders, remove), 0, 1);
        table.Controls.Add(sourcePanel, 0, 2);
        var targetPanel = new TableLayoutPanel { ColumnCount = 2, RowCount = 3, Dock = DockStyle.Fill, AutoSize = true };
        targetPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        targetPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var targetTitle = new Label { Text = "Backup location", AutoSize = true, Margin = new Padding(3, 10, 3, 4), Font = new Font(Font, FontStyle.Bold) };
        targetPanel.Controls.Add(targetTitle, 0, 0);
        targetPanel.SetColumnSpan(targetTitle, 2);
        targetPanel.Controls.Add(location, 0, 1); targetPanel.Controls.Add(choose, 1, 1);
        targetPanel.Controls.Add(open, 0, 2);
        table.Controls.Add(targetPanel, 0, 3);
        table.Controls.Add(startup, 0, 4);
        table.Controls.Add(new Label { Text = "Backs up daily while running, and catches up when your selected drive reconnects.", AutoSize = true, ForeColor = SystemColors.GrayText }, 0, 5);
        warnings.AccessibleName = "Backup messages";
        table.Controls.Add(warnings, 0, 6);
        var actions = Row(restore, backup);
        actions.FlowDirection = FlowDirection.RightToLeft;
        table.Controls.Add(actions, 0, 7);
        Controls.Add(table);
        trayBackup = new ToolStripMenuItem("Back up now", null, async (_, _) => await BackupNow());
        trayQuit = new ToolStripMenuItem("Quit", null, (_, _) => Quit());
        tray = new NotifyIcon
        {
            Icon = Icon,
            Text = "DriveVault",
            Visible = true,
            ContextMenuStrip = new ContextMenuStrip()
        };
        tray.ContextMenuStrip.Items.Add(new ToolStripMenuItem("Open DriveVault", null, (_, _) => Reveal()));
        tray.ContextMenuStrip.Items.Add(trayBackup);
        tray.ContextMenuStrip.Items.Add(new ToolStripSeparator());
        tray.ContextMenuStrip.Items.Add(trayQuit);
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Reveal(); };
        addFiles.Click += async (_, _) =>
        {
            using var d = new OpenFileDialog { Multiselect = true, CheckFileExists = true, Title = "Add files", Filter = "All files (*.*)|*.*" };
            if (d.ShowDialog(this) == DialogResult.OK) await Mutate("add", d.FileNames);
        };
        addFolders.Click += async (_, _) =>
        {
            using var d = new FolderBrowserDialog { Description = "Choose a folder to back up", UseDescriptionForTitle = true, ShowNewFolderButton = false };
            if (d.ShowDialog(this) == DialogResult.OK) await Mutate("add", new[] { d.SelectedPath });
        };
        remove.Click += async (_, _) =>
        {
            var ids = sources.SelectedItems.Cast<Source>().Select(x => x.Id).ToArray();
            if (ids.Length == 0) return;
            await Exclusive(async () =>
            {
                foreach (var id in ids) cached = await Call<Status>("remove", id);
                Render();
            });
        };
        choose.Click += async (_, _) =>
        {
            using var d = new FolderBrowserDialog { Description = "Choose a folder on your external drive", UseDescriptionForTitle = true, ShowNewFolderButton = true };
            if (d.ShowDialog(this) == DialogResult.OK) await Mutate("destination", new[] { d.SelectedPath });
        };
        open.Click += (_, _) =>
        {
            if (cached?.Resolved is string p && Directory.Exists(p)) Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
        };
        backup.Click += async (_, _) => await BackupNow();
        restore.Click += async (_, _) => await Restore();
        startup.Checked = StartupEnabled();
        startup.CheckedChanged += (_, _) =>
        {
            if (startupUpdating) return;
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (startup.Checked) key.SetValue("DriveVault", "\"" + Environment.ProcessPath + "\" --background");
                else key.DeleteValue("DriveVault", false);
            }
            catch (Exception ex) { Error(ex.Message); startupUpdating = true; startup.Checked = StartupEnabled(); startupUpdating = false; }
        };
        sources.SelectedIndexChanged += (_, _) => remove.Enabled = !busy && sources.SelectedItems.Count > 0;
        timer.Tick += async (_, _) => await Tick();
        Shown += async (_, _) =>
        {
            if (background) Hide();
            timer.Start();
            await Tick();
        };
        FormClosing += (_, e) =>
        {
            if (!quitting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
        };
        FormClosed += (_, _) => { timer.Stop(); tray.Visible = false; tray.Dispose(); };
        Render();
    }

    private static FlowLayoutPanel Row(params Control[] c)
    {
        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Padding = new Padding(0, 3, 0, 0) };
        row.Controls.AddRange(c);
        return row;
    }
    public void Reveal()
    {
        if (IsDisposed) return;
        Show(); WindowState = FormWindowState.Normal; Activate();
    }
    private void Quit()
    {
        if (busy) { MessageBox.Show("Wait for the current operation to finish before quitting.", "DriveVault"); return; }
        quitting = true; Close();
    }
    private static bool StartupEnabled()
    {
        try { using var key = Registry.CurrentUser.OpenSubKey(RunKey); return key?.GetValue("DriveVault") is string s && s.Contains(Environment.ProcessPath ?? "", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }
    private void Error(string error) { warnings.Text = error; }
    private void Render()
    {
        var s = cached;
        state.Text = busy ? "Operation in progress..." : s?.Destination is null || s.Sources.Count == 0 ? "Set up your backup" : s.Connected ? "Ready - drive connected" : "Waiting for the selected drive";
        last.Text = s?.LastSuccess is DateTimeOffset dt ? $"Last successful backup: {dt.LocalDateTime:g}" : "No successful backup yet";
        message.Text = s?.Message ?? "";
        location.Text = s?.Resolved ?? s?.Destination?.SelectedPath ?? "No drive selected";
        if (s is not null)
        {
            var selected = sources.SelectedItems.Cast<Source>().Select(x => x.Id).ToHashSet();
            if (!sources.Items.Cast<Source>().Select(x => x.Id).SequenceEqual(s.Sources.Select(x => x.Id)))
            {
                sources.BeginUpdate();
                sources.Items.Clear();
                sources.Items.AddRange(s.Sources.Cast<object>().ToArray());
                for (int i = 0; i < sources.Items.Count; i++) if (selected.Contains(((Source)sources.Items[i]).Id)) sources.SetSelected(i, true);
                sources.EndUpdate();
            }
            if (s.Errors.Count > 0) warnings.Text = string.Join(Environment.NewLine, s.Errors);
        }
        addFiles.Enabled = addFolders.Enabled = choose.Enabled = !busy;
        remove.Enabled = !busy && sources.SelectedItems.Count > 0;
        open.Enabled = restore.Enabled = !busy && s?.Connected == true;
        backup.Enabled = trayBackup.Enabled = !busy && s?.Connected == true && s.Sources.Count > 0;
        trayQuit.Enabled = !busy;
        tray.Text = busy ? "DriveVault - Working" : s?.Connected == true ? "DriveVault - Ready" : "DriveVault - Waiting for drive";
    }

    private async Task Exclusive(Func<Task> action)
    {
        if (!await gate.WaitAsync(0)) return;
        busy = true; Render();
        try { warnings.Clear(); await action(); }
        catch (Exception ex) { Error(ex.Message); }
        finally { busy = false; gate.Release(); Render(); }
    }
    private async Task Mutate(string cmd, string[] args)
    {
        await Exclusive(async () =>
        {
            cached = await Call<Status>(new[] { cmd }.Concat(args).ToArray());
            lastAttempt = DateTimeOffset.MinValue;
        });
        await Tick();
    }
    private async Task BackupNow()
    {
        await Exclusive(async () =>
        {
            lastAttempt = DateTimeOffset.Now;
            cached = await Call<Status>("backup");
        });
    }
    private async Task Tick()
    {
        if (!await gate.WaitAsync(0)) return;
        try
        {
            cached = await Call<Status>("status");
        }
        catch (Exception ex) { Error(ex.Message); }
        finally { gate.Release(); Render(); }
        if (cached?.Connected == true && cached.Sources.Count > 0 &&
            cached.LastSuccess?.LocalDateTime.Date != DateTime.Today &&
            DateTimeOffset.Now - lastAttempt > TimeSpan.FromMinutes(15))
            await BackupNow();
    }
    private async Task Restore()
    {
        await Exclusive(async () =>
        {
            var hist = await Call<List<Snapshot>>("snapshots");
            if (hist.Count == 0) { MessageBox.Show(this, "No backups yet.", Text); return; }
            using var picker = new Form { Text = "Choose a backup", MinimumSize = new Size(380, 280), Size = new Size(440, 340), StartPosition = FormStartPosition.CenterParent, Font = Font, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false };
            var list = new ListBox { Dock = DockStyle.Fill };
            list.Items.AddRange(hist.Cast<object>().ToArray()); list.SelectedIndex = 0;
            var choose = new Button { Text = "Restore...", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 35 };
            picker.Controls.Add(list); picker.Controls.Add(choose); picker.AcceptButton = choose;
            if (picker.ShowDialog(this) != DialogResult.OK || list.SelectedItem is not Snapshot snap) return;
            using var folder = new FolderBrowserDialog { Description = "Choose an empty folder for the restored copies", UseDescriptionForTitle = true, ShowNewFolderButton = true };
            if (folder.ShowDialog(this) != DialogResult.OK) return;
            var result = await Call<RestoreResult>("restore", snap.Id, folder.SelectedPath);
            MessageBox.Show(this, $"Restored {result.Restored} files into the selected folder." + (result.Warnings.Count > 0 ? "\nSome files were unavailable when this partial backup was made." : ""), Text);
        });
    }
    private static async Task<T> Call<T>(params string[] args)
    {
        if (!File.Exists(EnginePath)) throw new IOException("Backup engine is missing. Extract the entire ZIP before launching DriveVault.");
        var psi = new ProcessStartInfo(EnginePath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add(Config);
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var process = Process.Start(psi) ?? throw new IOException("Could not start the backup engine.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var output = await stdout;
        var err = await stderr;
        if (string.IsNullOrWhiteSpace(output)) throw new IOException(string.IsNullOrWhiteSpace(err) ? "Backup engine returned no result." : err.Trim());
        using var response = JsonDocument.Parse(output);
        if (!response.RootElement.GetProperty("ok").GetBoolean()) throw new IOException(response.RootElement.GetProperty("error").GetString());
        return response.RootElement.GetProperty("result").Deserialize<T>(Json) ?? throw new IOException("Invalid backup result.");
    }
}

internal sealed record Source(string Id, string Path, bool Folder)
{
    public override string ToString() => $"{(Folder ? "[Folder]" : "[File]")}  {Path}";
}
internal sealed record Destination(string Volume, string Relative, string Token, string SelectedPath);
internal sealed record Status(List<Source> Sources, Destination? Destination, bool Connected, string? Resolved, DateTimeOffset? LastSuccess, DateTimeOffset? LastAttempt, string? Message, List<string> Errors);
internal sealed record Snapshot(string Id, DateTimeOffset Created, int Files, int Errors)
{
    public override string ToString() => $"{Created.LocalDateTime:g}  -  {Files} files{(Errors > 0 ? " (partial)" : "")}";
}
internal sealed record RestoreResult(int Restored, List<string> Warnings);
