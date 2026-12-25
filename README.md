# vngpServer

Modern, lightweight, standalone **Windows Local Server Manager** built with **C# + .NET 8 + WPF** — an efficient alternative to XAMPP with on-demand official component downloads.

## Download (`v1.0.0`)

Go to the [**Releases page**](https://github.com/vipulny/vngpSarver/releases/tag/v1.0.0) and download:

- **`Setup.exe`** (~105.5 MB) — Windows Setup Installer (lets you choose both App Install Path and Project Folder `htdocs` path; default `C:\htdocs` with delete protection)
- **`vngpServer-Slim-1.0.0.zip`** (~89.7 MB) — Portable Edition (extract and run `vngpServer.exe`)

> **Slim On-Demand Design:** Apache, PHP, MySQL, and phpMyAdmin are **not bloated into the installer**. Click **Download** next to any module inside the Control Panel to fetch the latest official version directly from upstream servers with live progress and auto-configuration. Offline `.zip` import is also supported.

## Key Features

- **Control Panel & Real-Time Health Monitoring** — Apache, MySQL, PHP, and phpMyAdmin status based on real process + TCP port checks, CPU/RAM usage, uptime, response time, and live error logs.
- **On-Demand Component Downloader** — Modern version picker modal with live official version fetching:
  - Apache HTTP Server (Apache Lounge official Win64 builds)
  - PHP Thread Safe x64 (official `windows.php.net` releases — supports multiple versions & switcher)
  - Original MySQL Community Server (8.4 / 8.0 LTS)
  - phpMyAdmin (official releases)
- **Built-in Fullscreen Multi-Tab Browser** — WebView2-powered slim tabs (`+`, `✕`, `Ctrl+T`, `Ctrl+W`), compact 3-dot loading bounce, Google Search new-tab page, and auto-sliding vertical sidebar.
- **Environment Variables Manager** — Modal popup to add/edit/remove variables automatically injected into Apache (`SetEnv`) and PHP (`getenv()` / `$_ENV`).
- **Database & Security** — Host, Port, User, SSL Required, and Root Password management with automatic env sync, plus SQL backup/restore.
- **Virtual Hosts (`.vngp`) & Local HTTPS** — Automatic `.vngp` suffix normalization, self-signed SSL generator, and optional Windows `hosts` sync.
- **Cloudflare Tunnel (`Public Tunnel`)** — One-click `cloudflared` download, free Quick Tunnel HTTPS URL, optional Named Tunnel token (DPAPI-encrypted), and automatic `/phpmyadmin` public-request blocking.

## System Requirements

- Windows 10 or Windows 11 (64-bit)
- Microsoft Edge WebView2 Runtime (pre-installed on modern Windows 10/11)

## Source Structure

- `src/` — WPF desktop application source code (`vngpServer`)
- `installer/` — Inno Setup 6 build-time installer script (`LocalServer.iss`)
- `docs/` — Build, installation, and troubleshooting guides
- `tests/` — Verification suite
- `LICENSES/` — Third-party redistribution licenses
- `build_and_package.ps1` — Publish, Slim ZIP, and Setup.exe build script

> Private web assets (`htdocs/`), local databases (`data/`), `settings.json`, and compiled binaries are excluded from this repository. Prebuilt packages are available in [**Releases**](https://github.com/vipulny/vngpSarver/releases).
