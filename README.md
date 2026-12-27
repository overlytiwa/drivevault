# DriveVault
A lightweight native Windows utility for backing up the files and folders you choose to external hard drives and flash drives.

- Choose all drives, one specific drive, or any combination for each file or folder. Every drive has its own backup history.
- Strong lossless compression with deduplication and versioned backups.
- Automatic daily backups while running and catch-up when drives reconnect.
- A dedicated **Backup drivers** button for exporting third-party Windows driver packages.
- Restore older files into an empty folder without overwriting existing files.
- No cloud service, account, or Electron. No automatic deletion of existing backup versions.

[Download DriveVault 3.0 for Windows x64](https://github.com/overlytiwa/drivevault/releases/download/v3.0.0/DriveVault-v3-Native-Setup-x64.exe) (preview).

Install the Windows x64 build, open DriveVault, add your selected files and folders, then use **Add drive / existing vault** for each external drive. When adding files or folders, choose all drives (including future ones), or check only the drives you want. Select an existing source and click **Choose drives** to change its destinations. Start at sign-in if you want automatic backups.

The first backup may take time. Already-compressed media may not shrink much. Driver package export requires administrator permission; it does not install or remove drivers. Backup contents are not encrypted; protect your drives.

## Restoring after reinstalling Windows
Install DriveVault again, select the actual existing DriveVault vault folder on your external drive, click **Restore files**, choose a dated snapshot, and restore to a new empty directory. Older v2 raw backups remain supported.

Windows x64 physical device tests remain necessary. Try a disposable file backup and restore before trusting important data.
