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
    private readonly ListBox destinations = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    private readonly ListBox sources = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, SelectionMode = SelectionMode.MultiExtended };
    private readonly TextBox warnings = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, BackColor = SystemColors.Window };
    private readonly Button addFiles = new() { Text = "Add files", AutoSize = true };
    private readonly Button addFolders = new() { Text = "Add folder", AutoSize = true };
    private readonly Button remove = new() { Text = "Remove selected", AutoSize = true };
    private readonly Button assign = new() { Text = "Choose drives", AutoSize = true };
    private readonly Button choose = new() { Text = "Add drive / existing vault", AutoSize = true };
    private readonly Button removeDrive = new() { Text = "Remove drive", AutoSize = true };
    private readonly Button drivers = new() { Text = "Backup drivers", AutoSize = true };
    private readonly Button open = new() { Text = "Open backup folder", AutoSize = true };
    private readonly Button backup = new() { Text = "Back up now", AutoSize = true };
    private readonly Button restore = new() { Text = "Restore files", AutoSize = true };
    private readonly CheckBox startup = new() { Text = "Start when I sign in", AutoSize = true, Checked = false };
    private readonly SemaphoreSlim gate = new(1, 1);
    private Status? cached;
    private bool busy, quitting, startupUpdating;
    
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public MainWindow(bool startHidden)
    {
        background = startHidden;
        Text = "DriveVault";
        Font = new Font("Segoe UI", 9F);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(620, 580);
        Size = new Size(720, 660);
        AutoScaleMode = AutoScaleMode.Dpi;
        Icon = new Icon(Assembly.GetExecutingAssembly().GetManifestResourceStream("DriveVault.DriveVault.ico")!);
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 9 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // status
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 22));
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
        sourcePanel.Controls.Add(Row(addFiles, addFolders, assign, remove), 0, 1);
        table.Controls.Add(sourcePanel, 0, 2);
        table.Controls.Add(new Label { Text = "Backup drives", AutoSize = true, Margin = new Padding(3, 10, 3, 4), Font = new Font(Font, FontStyle.Bold) }, 0, 3);
        var targetPanel = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill };
        targetPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        targetPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        targetPanel.Controls.Add(destinations, 0, 0);
        targetPanel.Controls.Add(Row(choose, removeDrive, open), 0, 1);
        table.Controls.Add(targetPanel, 0, 4);
        table.Controls.Add(startup, 0, 5);
        table.Controls.Add(new Label { Text = "Strong compression • Daily backup to each connected drive • Only selected files", AutoSize = true, ForeColor = SystemColors.GrayText }, 0, 6);
        warnings.AccessibleName = "Backup messages";
        table.Controls.Add(warnings, 0, 7);
        var actions = Row(restore, drivers, backup);
        actions.FlowDirection = FlowDirection.RightToLeft;
        table.Controls.Add(actions, 0, 8);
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
            if (d.ShowDialog(this) == DialogResult.OK) await AddSelected(d.FileNames);
        };
        addFolders.Click += async (_, _) =>
        {
            using var d = new FolderBrowserDialog { Description = "Choose a folder to back up", UseDescriptionForTitle = true, ShowNewFolderButton = false };
            if (d.ShowDialog(this) == DialogResult.OK) await AddSelected(new[] { d.SelectedPath });
        };
        assign.Click += async (_,_) =>
        {
            var selected=sources.SelectedItems.Cast<Source>().ToArray();
            if(selected.Length==0)return;
            await Exclusive(async()=>
            {
                cached=await Call<Status>("status");
                var initial=selected.Length==1?selected[0].DestinationTokens:null;
                var spec=ChooseTargets(cached.Destinations,initial,selected.Length>1?"Choose drives for the selected files/folders":"Choose backup drives");
                if(spec==null)return;
                cached=await Call<Status>(new[]{"assign",spec}.Concat(selected.Select(x=>x.Id)).ToArray());
            });
            await Tick();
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
            using var d = new FolderBrowserDialog { Description = "Choose a folder on an external drive, or an existing DriveVault folder", UseDescriptionForTitle = true, ShowNewFolderButton = true };
            if (d.ShowDialog(this) == DialogResult.OK) await Mutate("destination", new[] { d.SelectedPath });
        };
        removeDrive.Click += async (_, _) =>
        {
            if (destinations.SelectedItem is not Destination d) return;
            if(MessageBox.Show(this, "Remove this drive from your backup list? Its saved backups will NOT be deleted.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question)==DialogResult.Yes)
                await Mutate("remove-destination",new[]{d.Token});
        };
        open.Click += (_, _) =>
        {
            if (destinations.SelectedItem is Destination { Connected:true, Resolved:string p } && Directory.Exists(p))
                Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
        };
        drivers.Click += async (_,_)=>await BackupDrivers();
        destinations.SelectedIndexChanged += (_,_)=>RefreshTargetButtons();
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
        sources.SelectedIndexChanged += (_, _) => assign.Enabled=remove.Enabled = !busy && sources.SelectedItems.Count > 0;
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
    private void RefreshTargetButtons()
    {
        removeDrive.Enabled = !busy && destinations.SelectedItem is Destination;
        open.Enabled = !busy && destinations.SelectedItem is Destination { Connected:true };
    }
    private void Render()
    {
        var s=cached;
        int connected=s?.Destinations.Count(d=>d.Connected)??0;
        int total=s?.Destinations.Count??0;
        state.Text=busy?"Operation in progress...":total==0?"Choose backup drives":connected==0?"Waiting for your drives":$"{connected} of {total} drives connected";
        last.Text=total==0?"Add your first destination.":$"{s!.Destinations.Count(d=>d.AssignedCount>0&&d.LastSuccess?.LocalDateTime.Date==DateTime.Today)} of {s.Destinations.Count(d=>d.AssignedCount>0)} assigned drives backed up today";
        message.Text=s?.Sources.Count==0?"Select the files and folders you want to protect.":"Backups are kept separately on each selected drive.";
        if(s!=null)
        {
            var old=sources.SelectedItems.Cast<Source>().Select(x=>x.Id).ToHashSet();
            if(!sources.Items.Cast<Source>().Select(x=>x.Signature).SequenceEqual(s.Sources.Select(x=>x.Signature)))
            {
                sources.BeginUpdate();sources.Items.Clear();sources.Items.AddRange(s.Sources.Cast<object>().ToArray());
                for(int i=0;i<sources.Items.Count;i++)if(old.Contains(((Source)sources.Items[i]).Id))sources.SetSelected(i,true);
                sources.EndUpdate();
            }
            string? selected=(destinations.SelectedItem as Destination)?.Token;
            if(!destinations.Items.Cast<Destination>().SequenceEqual(s.Destinations))
            {
                destinations.BeginUpdate();destinations.Items.Clear();destinations.Items.AddRange(s.Destinations.Cast<object>().ToArray());
                var idx=s.Destinations.FindIndex(d=>d.Token==selected);
                if(destinations.Items.Count>0)destinations.SelectedIndex=idx>=0?idx:0;
                destinations.EndUpdate();
            }
            if(s.Errors.Count>0 && string.IsNullOrWhiteSpace(warnings.Text))warnings.Text=string.Join(Environment.NewLine,s.Errors);
        }
        addFiles.Enabled=addFolders.Enabled=choose.Enabled=!busy;
        assign.Enabled=remove.Enabled=!busy&&sources.SelectedItems.Count>0;
        RefreshTargetButtons();
        restore.Enabled=drivers.Enabled=!busy&&connected>0;
        backup.Enabled=trayBackup.Enabled=!busy&&s?.Destinations.Any(d=>d.Connected&&d.AssignedCount>0)==true;
        trayQuit.Enabled=!busy;
        tray.Text=busy?"DriveVault - Working":connected>0?"DriveVault - Ready":"DriveVault - Waiting for drives";
    }
    private async Task Exclusive(Func<Task> action)
    {
        if (!await gate.WaitAsync(0)) return;
        busy = true; Render();
        try { warnings.Clear(); await action(); }
        catch (Exception ex) { Error(ex.Message); }
        finally { busy = false; gate.Release(); Render(); }
    }
    private async Task AddSelected(string[] paths)
    {
        await Exclusive(async()=>
        {
            cached=await Call<Status>("status");
            var spec=ChooseTargets(cached.Destinations,null,"Where should these files be backed up?");
            if(spec==null)return;
            cached=await Call<Status>(new[]{"add-targeted",spec}.Concat(paths).ToArray());
        });
        await Tick();
    }
    private string? ChooseTargets(List<Destination> drives,List<string>? initial,string title)
    {
        using var dialog=new Form{Text=title,StartPosition=FormStartPosition.CenterParent,Size=new Size(660,365),MinimumSize=new Size(500,300),Font=Font,MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false};
        var table=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(12),ColumnCount=1,RowCount=4};
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));table.RowStyles.Add(new RowStyle(SizeType.AutoSize));table.RowStyles.Add(new RowStyle(SizeType.Percent,100));table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var all=new CheckBox{Text="All drives, including any new drives I add later",Checked=initial==null,AutoSize=true};
        var list=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,HorizontalScrollbar=true};
        foreach(var drive in drives)list.Items.Add(new TargetChoice(drive),initial?.Contains(drive.Token)==true);
        var note=new Label{AutoSize=true,Text=drives.Count==0?"No drives configured yet. Choose All, then add a drive.":"Or uncheck All and choose one or more specific drives, even if offline.",ForeColor=SystemColors.GrayText};
        if(drives.Count==0){all.Checked=true;all.Enabled=false;}
        list.Enabled=!all.Checked&&drives.Count>0;
        all.CheckedChanged+=(_,_)=>list.Enabled=!all.Checked;
        var confirm=new Button{Text="Save selection",AutoSize=true};
        var cancel=new Button{Text="Cancel",DialogResult=DialogResult.Cancel,AutoSize=true};
        string? result=null;
        confirm.Click+=(_,_)=>
        {
            if(all.Checked)result="all";
            else{
                var tokens=list.CheckedItems.Cast<TargetChoice>().Select(c=>c.Drive.Token).ToArray();
                if(tokens.Length==0){MessageBox.Show(dialog,"Choose one or more drives, or select All drives.",Text);return;}
                result=string.Join(",",tokens);
            }
            dialog.DialogResult=DialogResult.OK;dialog.Close();
        };
        table.Controls.Add(note,0,0);table.Controls.Add(all,0,1);table.Controls.Add(list,0,2);
        var buttons=Row(confirm,cancel);buttons.FlowDirection=FlowDirection.RightToLeft;table.Controls.Add(buttons,0,3);
        dialog.Controls.Add(table);dialog.AcceptButton=confirm;dialog.CancelButton=cancel;
        return dialog.ShowDialog(this)==DialogResult.OK?result:null;
    }
    private async Task Mutate(string cmd, string[] args)
    {
        await Exclusive(async () =>
        {
            cached = await Call<Status>(new[] { cmd }.Concat(args).ToArray());

        });
        await Tick();
    }
    private async Task BackupNow()
    {
        await Exclusive(async () =>
        {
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
        if (cached is { Sources.Count:>0 } s && s.Destinations.Any(d=>d.Connected&&d.AssignedCount>0&&d.Due))
            await Exclusive(async()=>cached=await Call<Status>("backup-due"));
    }
    private async Task BackupDrivers()
    {
        if(MessageBox.Show(this,"Export your third-party Windows driver packages and back them up to every connected DriveVault drive? Windows will ask for administrator permission. No drivers will be installed or removed.",Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
        await Exclusive(async()=>
        {
            var current=await Call<Status>("status");
            if(!current.Destinations.Any(d=>d.Connected))throw new IOException("Connect at least one backup drive first.");
            var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"drivevault","driver-export-"+Guid.NewGuid().ToString("N"));
            var export=Path.Combine(root,"Windows Drivers");Directory.CreateDirectory(export);
            try
            {
                message.Text="Exporting driver packages. Approve the Windows prompt...";
                var executable=Path.Combine(Environment.SystemDirectory,"pnputil.exe");
                var psi=new ProcessStartInfo(executable){UseShellExecute=true,Verb="runas",Arguments="/export-driver * \""+export+"\"",WindowStyle=ProcessWindowStyle.Normal};
                using var process=Process.Start(psi)??throw new IOException("Windows driver export did not start.");
                await process.WaitForExitAsync();
                if(process.ExitCode!=0)throw new IOException("Windows could not export all drivers (exit "+process.ExitCode+"). No complete driver backup was saved.");
                message.Text="Compressing and verifying exported drivers...";
                var result=await Call<DriverResult>("backup-drivers",export);
                warnings.Text=string.Join(Environment.NewLine,result.Errors);
                MessageBox.Show(this,$"Driver backup completed on {result.Completed} of {result.Configured} configured drives. {result.Configured-result.Connected} drive(s) were offline. "+(result.Errors.Count>0?"Check the backup messages for errors.":"Restore the driver snapshot into an empty folder when needed."),Text);
            }
            finally
            {
                try { if(Directory.Exists(root)&&(File.GetAttributes(root)&FileAttributes.ReparsePoint)==0)Directory.Delete(root,true); }catch(IOException){ }
                cached=await Call<Status>("status");
            }
        });
    }
    private async Task Restore()
    {
        await Exclusive(async () =>
        {
            var hist = await Call<List<Snapshot>>("snapshots");
            if (hist.Count == 0) { MessageBox.Show(this, "No backups yet.", Text); return; }
            using var picker = new Form { Text = "Choose a backup", MinimumSize = new Size(380, 280), Size = new Size(730, 360), StartPosition = FormStartPosition.CenterParent, Font = Font, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false };
            var list = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar=true };
            list.Items.AddRange(hist.Cast<object>().ToArray()); list.SelectedIndex = 0;
            var choose = new Button { Text = "Restore...", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 35 };
            picker.Controls.Add(list); picker.Controls.Add(choose); picker.AcceptButton = choose;
            if (picker.ShowDialog(this) != DialogResult.OK || list.SelectedItem is not Snapshot snap) return;
            using var folder = new FolderBrowserDialog { Description = "Choose an empty folder for the restored copies", UseDescriptionForTitle = true, ShowNewFolderButton = true };
            if (folder.ShowDialog(this) != DialogResult.OK) return;
            var result = await Call<RestoreResult>("restore", snap.DestinationToken, snap.Id, folder.SelectedPath);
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

internal sealed record Source(string Id,string Path,bool Folder,List<string>? DestinationTokens)
{
    public string Signature=>Id+"|"+(DestinationTokens==null?"all":string.Join(",",DestinationTokens));
    public override string ToString()=> $"[{(DestinationTokens==null?"All drives":DestinationTokens.Count+" drive(s)")}] {(Folder?"Folder":"File")}  {Path}";
}
internal sealed record TargetChoice(Destination Drive)
{
    public override string ToString()=>$"{(Drive.Connected?"[Connected]":"[Offline]")} {Drive.Resolved??Drive.SelectedPath}";
}
internal sealed record Destination(string Volume,string Relative,string Token,string SelectedPath,bool Connected,string? Resolved,DateTimeOffset? LastSuccess,DateTimeOffset? LastAttempt,string? Message,List<string> Errors,bool Due,int AssignedCount)
{
    public override string ToString()=> $"{(Connected?"[Connected]":"[Offline]")}  {Resolved??SelectedPath}  |  {AssignedCount} selection(s)  |  {(LastSuccess is DateTimeOffset t?t.LocalDateTime.ToString("g"):"Not backed up")}"+(Errors.Count>0?"  (errors)":"");
}
internal sealed record Status(List<Source> Sources,List<Destination> Destinations,List<string> Errors);
internal sealed record Snapshot(string DestinationToken,string DestinationPath,string Id,DateTimeOffset Created,int Files,int Errors,string Kind)
{
    public override string ToString()=>$"{Created.LocalDateTime:g} | {(Kind=="drivers"?"Drivers":"Files")} | {Files} files{(Errors>0?" (partial)":"")} | {DestinationPath}";
}
internal sealed record RestoreResult(int Restored,List<string> Warnings);
internal sealed record DriverResult(int Completed,int Connected,int Configured,List<string> Errors);
