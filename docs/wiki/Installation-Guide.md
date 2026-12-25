# Installation Guide

## Option 1: Windows Setup Installer (`Setup.exe`) — Recommended

1. Download **`Setup.exe`** from the [**v1.0.0 Release**](https://github.com/vipulny/vngpSarver/releases/tag/v1.0.0).
2. Run `Setup.exe`:
   - Choose your **App Install Path** (default: standard Windows programs folder).
   - Choose your **Project Folder (`htdocs`) Path** (default: **`C:\htdocs`** at the root of your Windows drive for easy file management).
3. On install, `Setup.exe` protects the root `htdocs` folder from accidental deletion (`Everyone:(DENY)(DE)` ACL — files and subfolders inside remain fully editable). When you uninstall `vngpServer`, the uninstaller removes the protection and deletes `htdocs` cleanly.
4. Launch **vngpServer** from the Desktop or Start Menu shortcut.

## Option 2: Portable Edition (`vngpServer-Slim-1.0.0.zip`)

1. Download **`vngpServer-Slim-1.0.0.zip`** from the [**v1.0.0 Release**](https://github.com/vipulny/vngpSarver/releases/tag/v1.0.0).
2. Extract it to any writable folder (for example, `D:\vngpServer`).
3. Run **`vngpServer.exe`**.

## Requirements

- Windows 10 or Windows 11 (64-bit)
- Microsoft Edge WebView2 Runtime (built into modern Windows 10/11)
- Internet connection only when downloading Apache, PHP, MySQL, phpMyAdmin, or `cloudflared` for the first time (once installed, everything runs 100% offline).

## Uninstalling

Use Windows **Settings → Apps → Installed apps → vngpServer → Uninstall** (or run `unins000.exe` in the app directory). Before deleting your database (`data/`), backups (`backups/`), or configs, the uninstaller asks for confirmation.
