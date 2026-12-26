# DriveVault

Windows tray utility for automatic backups of selected files and folders to an external drive.

DriveVault is a native .NET 10 WinForms application for Windows 10 and 11 (x64). It does not use Electron, require an account, or send files to a cloud service.

## Installation

Build the offline Windows installer from the source (see below), then run it. The installer bundles the .NET Desktop runtime, installs for the current Windows user without requiring administrator access, and adds Start menu shortcuts. It does not enable startup unless a previous installation already had it enabled.

1. Open DriveVault.
2. Select individual files or folders.
3. Choose an existing folder on your external drive as the backup location.
4. Click **Back up now** to test the setup.
5. Optionally tick **Start when I sign in**. Closing the window leaves the app in the notification area (system tray); use its tray menu to quit.

## Backups

A daily backup runs while the application is running. If the selected drive is disconnected, DriveVault waits and catches up when it reconnects. It identifies the selected volume by its Windows volume GUID and a unique marker instead of assuming the same drive letter.

Each backup creates a dated snapshot manifest and stores file content by SHA-256 hash. Identical content is deduplicated; changes create new versions. Source files and previous backup versions are never deleted automatically. Partial backups report skipped, inaccessible, locked, or changed files and retain the earlier snapshots. Copies are verified before commitment.

There is no automatic retention policy. Monitor available disk space, and protect your drive physically because the vault is not encrypted. DriveVault does not create a full system image, copy Windows ACLs or alternate data streams, or perform database-aware backups.

## Restore

Reconnect your selected drive, open DriveVault, click **Restore files**, select a dated backup, and choose an empty destination folder. Restored copies are grouped by source and verified against their stored hashes. Existing files are never overwritten.

Backup manifests map original paths to the associated content hashes. They are stored in the `snapshots` subdirectory of the vault; content blobs are in `content`. Settings are kept separately in the current Windows user's application-data directory. Uninstalling the app preserves the vault and configuration.

## Build

Install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and [NSIS 3](https://nsis.sourceforge.io/Download) on Windows.

From the project root:

```powershell
.\build-installer-v2.ps1
```

The script produces a self-contained x64 installer with both native runtimes embedded. No separate runtime is needed after installing it. If NSIS is in a nonstandard directory, pass the full path to `makensis.exe` with the `-MakeNsis` option.

For development:

```powershell
dotnet build engine/DriveVault.Engine.csproj -c Release
dotnet publish native/DriveVault.csproj -c Release -r win-x64 --self-contained false -o dev-build
dotnet publish engine/DriveVault.Engine.csproj -c Release -r win-x64 --self-contained false -o dev-build/engine
.\dev-build\DriveVault.exe
```

This development build needs the .NET 10 Desktop Runtime x64.

## Tests

The automated engine smoke test uses temporary files only. It covers folder and individual-file backups, unchanged content reuse, new versions, missing-source errors, restore without overwrite, wrong destination marker handling, overlap safety, corrupted content detection and source preservation.

With Python 3 and the .NET SDK:

```powershell
dotnet build engine/DriveVault.Engine.csproj -c Release
python tests/smoke.py dotnet engine/bin/Release/net10.0/DriveVault.Engine.dll
```

The smoke test is intended for Linux or another non-Windows build host; the engine deliberately rejects the Windows system drive as a backup destination, so use a physical external drive for the real Windows test. The published Windows executables and installer were built, and the installer archive was extracted and all 462 payload files compared to the original hashes. Windows installation, tray interaction, login startup and physical drive reconnection have not been tested on a real PC. Test with disposable files before relying on the app for important data.

## Source

- `native/`: WinForms window, tray controls, scheduling and settings integration.
- `engine/`: .NET backup and restore engine.
- `installer/`: NSIS installer and payload assembly tool.
- `tests/`: disposable-file smoke tests.

The longer operating notes are in [README-installer.txt](README-installer.txt).
