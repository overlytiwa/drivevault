# Building and testing DriveVault

## Build

Install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and [NSIS 3](https://nsis.sourceforge.io/Download) on Windows.

From the project root:

```powershell
.\build-installer.ps1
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

The automated engine smoke test uses temporary files only. It covers folder and individual-file backups, unchanged content reuse, new versions, missing-source errors, restore without overwrite, wrong destination marker handling, overlap safety, corrupted content detection, source preservation, strong compression, large-file segments, v2 restore migration, individual drive assignments and reassignment without leaking data to unintended drives.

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

The longer operating notes are in [README-installer.txt](../README-installer.txt).
