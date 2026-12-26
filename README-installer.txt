DriveVault 2.0 — Native Windows x64
============================
A local daily backup utility using native .NET WinForms only (no Electron). No account, network,
subscription or cloud storage.

INSTALL: Run DriveVault-v2-Native-Setup-x64.exe on Windows 10/11 x64.
The installer includes the .NET Desktop Runtime and backup engine's runtime.
No external runtime, additional download, internet, admin permission or Electron
is needed. It installs for your Windows account only to LocalAppData\Programs\DriveVault.
Open DriveVault from Start. The installer is unsigned; Windows may warn.
Quit any older version using its tray icon and wait for backups to finish.
Existing settings and external backup vaults are preserved during installation
and uninstall. Startup is off by default unless you already opted in; change
the "Start when I sign in" checkbox any time.
Uninstall via Windows Settings > Apps or the Start menu. This removes the app,
not your existing backups or config.

The program lives in the notification area (system tray). Closing its window
does not quit it. Click or right-click the tray icon to reopen, back up, or quit.
Enable "Start when I sign in" if you want automatic backups after logon.

SETUP: Add any folders and/or individual files. Connect your external hard drive,
then Choose folder under Backup location. DriveVault creates a separate vault
inside the folder you choose. Do not edit, move or delete that vault. The OS volume
identity plus a unique marker identify it if the drive letter changes. Drives
without the matching identifier are not used. This is not a mirroring utility:
the contents of the source are never removed, and previously archived data is
never purged by DriveVault. The system Windows volume is refused as a destination.
Scheduled backup runs once per local calendar day, as long as the app is running;
if the drive is absent the app catches up on connection. Back up now is manual.
Failed/partial runs retry approximately every 15 minutes. Selecting new sources
also marks backup as due. The application must run while signed into Windows.

BACKUPS: Each run saves a dated manifest and SHA-256 content blobs. Repeated
identical files use the same stored content; changed versions are kept separately.
Copied content is verified before it is committed. Missing, locked, changing or
inaccessible files and junctions/symbolic links are reported as skipped/errors;
the previous backups remain. A partial run is not a successful daily backup.
No snapshot matches deleted sources unless an older snapshot is selected.
No automatic retention policy: old versions accumulate, so check free disk space.
Disconnecting mid-backup can produce an incomplete/partial run or orphaned blobs,
not a replacement of prior versions. Do not eject a drive while a backup runs.
Files are stored unencrypted; keep the drive physically secure. This is not a
system image or database-aware backup, and doesn't copy Windows ACLs or ADS.

RESTORE: Reconnect the drive. Click Restore files and select a dated snapshot.
Select an empty folder; restored copies are separated by source name and unique
ID. Existing files are not overwritten. Restored file content is verified against
its stored SHA-256 hash. Keep the app and vault together. The "snapshots" JSON
files map source file paths to content hashes in the "content" directory; they
are a documented recovery route even if the app's settings are lost. Keep your
vault on a separate safe drive; backup apps cannot protect against drive loss.

TESTING: Native WinForms and engine compiled self-contained for Windows x64; core engine CLI
backup/restore tests executed on Linux with disposable files. Native Windows
window/tray, volume GUID reconnection, sign-in startup, and physical drive faults
still need testing on your PC. Start by backing up a disposable folder and file, edit
one, run again, and restore the first snapshot into an empty folder. Check both
files, then unplug the drive and confirm the app waits. Do this before trusting
the app with valuable files.
