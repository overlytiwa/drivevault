# DriveVault

Back up selected files and folders to an external drive, automatically, every day.

DriveVault is a small native Windows tray application. It works offline and doesn't require an account or cloud storage.

## Installation

DriveVault runs on 64-bit Windows 10 and 11. The installer includes everything it needs, so there's no additional software to install.

The installer is not yet published on GitHub. Check the [Releases page](https://github.com/overlytiwa/drivevault/releases) for availability.

## Getting started

1. Select the files and folders you want to back up.
2. Connect your external drive and choose a backup location.
3. Click **Back up now** to make your first backup.
4. Enable **Start when I sign in** if you want DriveVault to start automatically.

Closing the window leaves DriveVault running in the Windows system tray. From there, you can open it, start a backup or quit.

## How backups work

DriveVault backs up once a day while running. If your external drive is disconnected, it waits and catches up once the drive is connected again. It recognizes the same drive even if Windows changes its drive letter.

Changes create new backup versions. Identical files aren't stored repeatedly, and DriveVault never deletes your original files or older backups. Files that cannot be copied are reported.

## Restore files

Open DriveVault, select **Restore files**, choose a previous backup and select an empty folder. Restored copies are verified before they're saved. Existing files are never overwritten.

Uninstalling DriveVault does not delete your backups or settings.

## Good to know

Backups are stored unencrypted. Keep your external drive safe, and check its available storage periodically because older versions aren't automatically deleted. DriveVault is for files and folders, not full Windows system images.

The backup and restore engine has passed automated tests. Test it with disposable files on your PC before relying on it for important data.

[Build and testing documentation](docs/BUILD.md)
