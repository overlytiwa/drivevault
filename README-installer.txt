DriveVault 3.0 — Native Windows x64
==================================

Back up only the files and folders you select, to as many external hard drives
and flash drives as you need. No cloud, account, Electron, system images or
automatic settings collection. Driver export is separate and runs only when
you click Backup drivers.

INSTALL
Run DriveVault-v3-Native-Setup-x64.exe on Windows 10/11 x64 after quitting
the old DriveVault from its notification-area icon. The installer bundles
.NET and the backup engine; no separate runtime/download is needed.
It is unsigned. Existing configuration and v2 vaults are preserved.
Uninstall removes application files, not user settings or backup vaults.

BACK UP
1. Add individual files and/or folders. At the drive-selection prompt, choose All
   drives (including future drives), or check one or more specific drives.
   Select an existing source and use Choose drives to change its destinations.
2. Click Add drive / existing vault, choose a folder on an external drive,
   and repeat for more drives. Each gets its own separate vault and history.
3. Click Back up now to copy selected data to each connected drive that is assigned to those selections.
   Start when I sign in lets DriveVault stay in the notification area.
   It backs up each connected drive daily independently, catches up on
   reconnect, and retries unsuccessful due backups. A disconnected drive
   does not block the other destinations.

Strong compression: new data uses the .NET Brotli SmallestSize mode. Each
file is split into independent 64 MiB segments before compression, so large
files also work on FAT32 flash drives if enough space is available. Data
that cannot be compressed smaller is kept raw to avoid wasting space.
Files are deduplicated by SHA-256 within each vault; no changed version is
automatically deleted. Old v2 uncompressed blobs remain readable and are
reused rather than rewritten. Already compressed photos/videos/ZIPs may not
shrink much. The initial backup can be slow. Do not disconnect during a run.

The drive is identified by a Windows volume GUID and a unique vault marker.
After reinstalling Windows or changing computers, select the existing
DriveVault-... folder itself with Add drive / existing vault (not its
parent) to reattach its contents; restore does not depend on the original
computer's config. If a stale entry exists, remove it from the list first.
Removing a drive from the list never erases its vault or silently sends files
assigned to that drive everywhere else. Only selections
are backed up. Junctions, symlinks, locked/changing/missing files are
reported, not followed. Previous snapshots are not overwritten. There
is no automatic retention deletion and backups are not encrypted; keep
your backup drives secure. This is not a complete Windows image, nor a
Windows ACL/ADS/database-aware backup.

DRIVERS
Click Backup drivers. The app asks for administrator permission to run
the official Windows PnPUtil export command. This exports the third-party
driver packages in Windows' driver store to a temporary folder, then creates
a separate compressed driver snapshot on each connected selected drive.
It does not install, delete, modify or update any driver. Built-in Windows
drivers are already supplied by Windows; not all vendor utility programs or
device-specific settings are included. If another drive is offline, reconnect
it and click Backup drivers again. The temporary export needs available
local disk space, and is removed when the operation finishes.

RESTORE
Connect a backup drive, click Restore files and choose its dated Files or
Drivers snapshot. Choose a new empty folder outside all backup vaults.
Every restored file is decompressed and verified against its original
SHA-256 hash; existing files aren't overwritten. Driver snapshots restore
the exported INF packages into ordinary folders, not directly into Windows.
To reinstall drivers after a new Windows installation, use Device Manager
or PnPUtil on the restored packages only as appropriate for that hardware.

TEST
Core engine tests passed for multiple drives, offline catch-up, per-drive
daily status, strong compression, large-file segments, deduplication, exact
restore, v2 compatibility, reattaching a vault, isolated driver snapshots,
corrupt content detection, no overwrites, and per-source destination combinations. Windows UI, UAC driver export,
physical USB reconnect, and NTFS/FAT32 behavior require your Windows test.
Always make a trial backup of a disposable folder on each drive and restore
it before relying on this app to protect important data.
