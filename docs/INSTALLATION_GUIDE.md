# Installation Guide — vngpServer

## Option 1: Windows Setup Installer (`Setup.exe`)
1. Run `vngpServer-Setup-1.0.0.exe` (or `Setup.exe`).
2. Choose your installation directory (default: `%LocalAppData%\Programs\vngpServer` or any custom folder).
3. The installer automatically verifies and installs the Microsoft Visual C++ Redistributable (x64) if not already present.
4. Launch **vngpServer** from the Desktop or Start Menu shortcut.

## Option 2: Portable Version (`vngpServer-Portable-1.0.0.zip`)
1. Extract the ZIP archive to any directory (e.g., `D:\vngpServer\` or `C:\vngpServer\`).
2. Double-click `vngpServer.exe`.
3. All configuration paths (`apache/`, `php/`, `mysql/`, `phpmyadmin/`, `htdocs/`, `data/mysql/`, `logs/`, `temp/sessions/`, `backups/`) are resolved dynamically relative to `vngpServer.exe`.

## First Launch & Default Credentials
- **Localhost URL:** `http://localhost/`
- **phpMyAdmin URL:** `http://localhost/phpmyadmin/`
- **MySQL Host / Port:** `127.0.0.1` / `3306`
- **MySQL Username:** `root`
- **MySQL Password:** `root`
- **Document Root:** `htdocs/`

On first startup, MySQL automatically initializes `data/mysql/` and configures the `root` account with password `root`. Subsequent restarts or application updates preserve your existing databases and never re-initialize `data/mysql/`.

## Updating or Uninstalling Safely
- Running a newer installer over an existing installation preserves `htdocs/`, `data/mysql/`, `backups/`, and `settings.json`.
- **Standard Windows Uninstaller:** Uninstall **vngpServer** anytime from Windows **Settings → Apps → Installed apps** (or **Control Panel → Programs and Features**, or by running `unins000.exe` in the installation folder).
- Uninstalling explicitly asks before touching user data; choose **No** (the default) to retain your projects, databases, and backups.
- **No Build Tools Required:** After installation, vngpServer runs completely standalone and offline; Inno Setup, .NET SDK, or external web/database tools are not required.
