# vngpServer

Modern, lightweight, standalone **multi-stack Windows Local Server Manager** built with **C# + .NET 8 + WPF** — an efficient alternative to XAMPP with on-demand official component downloads, **MySQL & PostgreSQL**, a built-in multi-tab browser, and **Cloudflare Tunnel**.

## Download (`v1.0.1`)

Go to the [**Releases page**](https://github.com/vipulny/vngpSarver/releases/tag/v1.0.1) and download:

- **[`vngpServer-Setup-1.0.1.exe`](https://github.com/vipulny/vngpSarver/releases/download/v1.0.1/vngpServer-Setup-1.0.1.exe)** (~99.1 MB) — Windows 10/11 (x64) Setup Installer (recommended; lets you choose both App Install Path and Project Folder `htdocs` path, default `C:\htdocs` with delete protection, bundles Microsoft VC++ Redistributable `14.52.37025.0`, and supports safe uninstall prompts)
- **[`vngpServer-Slim-1.0.1.zip`](https://github.com/vipulny/vngpSarver/releases/download/v1.0.1/vngpServer-Slim-1.0.1.zip)** (~89.7 MB) — Portable Slim Edition (extract and run `vngpServer.exe`)

> **Slim On-Demand Design:** Apache, PHP, MySQL, PostgreSQL, Node.js, Python, and phpMyAdmin are **not bloated into the installer**. Click **Download** next to any module inside the Control Panel to fetch official releases directly from upstream servers with live progress and auto-configuration. Offline `.zip` import is also supported.

## Key Features

- **Multi-Stack Launcher Home Screen** — Pick your runtime stack on launch and run multiple stacks **simultaneously** in the background (use **← Switch Stack** without stopping active servers; live `Running` badges show active ports):
  - **Apache + PHP** — Full control panel with Apache, PHP & extensions, Virtual Hosts (`.vngp`), SSL, Configuration Manager, and phpMyAdmin (when MySQL is selected).
  - **Node.js + Express** — Tailored panel without PHP/phpMyAdmin clutter, on-demand Node.js LTS download, one-click Express.js starter (`node-apps\app` + `npm install express`), and live Node logs.
  - **Python + Flask / Django** — Tailored panel without PHP/phpMyAdmin clutter, embeddable Python download with automatic `pip` bootstrap, Flask/Django switcher, starter creation, and live Python logs.
- **Database Engine Selector (MySQL & PostgreSQL)**
  - **MySQL** (`3306`, user `root`, phpMyAdmin integration, SQL backup/restore, Host/Port/User/SSL/Password sync).
  - **PostgreSQL** (`5432`, user `postgres`, on-demand EnterpriseDB Win64 binaries download, one-time `initdb` cluster init, graceful `pg_ctl stop -m fast`).
- **On-Demand Component & VC++ Downloader** — Modern version picker modal with live official feeds:
  - Apache HTTP Server (Apache Lounge Win64)
  - PHP Thread Safe x64 (`windows.php.net`, multi-version switcher)
  - Original MySQL Community Server (8.4 / 8.0 LTS) & PostgreSQL (17 / 16 Win64)
  - Node.js LTS (`nodejs.org/dist/index.json`) & Python Embeddable (3.13 / 3.12 + auto `pip`)
  - phpMyAdmin
  - **VC++ Redistributable (`VC++` button in all 3 stacks)** — One-click download & install of Microsoft Visual C++ Runtime (`VCRUNTIME140.dll 14.52+` for VS18 / PHP 8.6 & PostgreSQL)
- **Cloudflare Tunnel (`Public Tunnel`) for All 3 Stacks** — One-click `cloudflared` download, free Quick Tunnel HTTPS URL, optional Named Tunnel token (DPAPI-encrypted), quick **target stack switcher** (**Apache + PHP** `:80`, **Node.js + Express** `:3000`, **Python** `:5000`), and automatic `/phpmyadmin` public-request blocking when exposing Apache.
- **Built-in Fullscreen Multi-Tab Browser** — WebView2-powered slim tabs (`+`, `✕`, `Ctrl+T`, `Ctrl+W`), compact 3-dot loading indicator, Google Search new-tab page, and auto-sliding vertical sidebar.
- **Environment Variables Manager** — Modal popup to add/edit/remove variables injected into Apache/PHP (`SetEnv`, `getenv()` / `$_ENV`) as well as Node.js and Python processes.
- **Virtual Hosts (`.vngp`) & Local HTTPS** — Automatic `.vngp` suffix normalization, self-signed SSL generator, and optional Windows `hosts` sync.
- **Real-Time Health Monitoring & Auto-Updater** — Live process + TCP port status, CPU/RAM usage, uptime, response time, live logs, and built-in GitHub release update checker.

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