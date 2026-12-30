# vngpServer (Releases)

Official download repository for **vngpServer** — a modern, lightweight, standalone **multi-stack Windows Local Server Manager** built with **C# + .NET 8 + WPF**.

> **This repository hosts compiled releases (`.exe` & `.zip`) only.**  
> Source code has moved to [**`vipulny/vngpserver_source_code`**](https://github.com/vipulny/vngpserver_source_code).

## Download (`v2.0.1`)

Go to the [**Releases page**](https://github.com/vipulny/vngpSarver/releases/tag/v2.0.1) and download:

- **[`vngpServer-Setup-2.0.1.exe`](https://github.com/vipulny/vngpSarver/releases/download/v2.0.1/vngpServer-Setup-2.0.1.exe)** (77.6 MB) — Windows 10/11 (x64) Setup Installer (recommended; FileVersion `2.0.1`, lets you choose both App Install Path and Project Folder path, bundles Microsoft VC++ Redistributable `14.52.37025.0`, and preserves existing projects & DB data)
  - SHA-256: `6042b9fc23c1f0305ecd3da054d611759f47f52de1294520a9a8badb87a5bcfe`
- **[`vngpServer-Slim-2.0.1.zip`](https://github.com/vipulny/vngpSarver/releases/download/v2.0.1/vngpServer-Slim-2.0.1.zip)** (68.1 MB) — Portable Slim Edition (extract and run `vngpServer.exe`)
  - SHA-256: `f40d80f8e2c36aa18b3f2dce91b87f1e537f79c4bd8955b4b2b6cf1ed78d25c5`

> Need step-by-step setup instructions? See [**`setup.txt`**](https://github.com/vipulny/vngpSarver/blob/main/setup.txt).

## Key Features (`v2.0.1`)
- **4×2 Home Launcher:**
  - **SERVERS:** `Node.js + Express` → `Python` → `Apache + PHP` / `Nginx + PHP-FPM` → `Public Tunnel`
  - **DATABASES:** `PostgreSQL` → `MongoDB` → `Redis` → `MySQL`
- **One-Click Web Engine Toggle (`Apache + PHP` ↔ `Nginx + PHP-FPM`):**
  - Switch button directly before `localhost` inside the Web Server Control Panel (default on first launch remains `Apache + PHP`).
  - Both engines never run at the same time — switching gracefully stops the active engine first.
  - Both share `project\htdocs\`, `phpMyAdmin`, Env Variables, API Keys, Packages (`composer.json`), Public Tunnel, Virtual Hosts, Local HTTPS, and modern `403 / 404 / 500 / 503` error pages.
  - On-demand official `nginx.org` Windows x64 downloads (`1.28.0` Stable recommended, `1.27.5`, `1.26.3`, `1.26.2`, ~2.0 MB), live `nginx -t` config validation, and automatic `php-cgi.exe` (`127.0.0.1:9000`) FastCGI management.
- **All 4 Databases on `localhost`** with unique 12-char random DPAPI-encrypted passwords (`Show / Hide / Change`) and zero `hosts` sync needed.
- **Full MongoDB Support (`Tab 18`):** On-demand official downloads (`MongoDB 8.0.40 LTS` / `8.2.12` / `9.0.9`, `mongosh 2.14.4`, `Database Tools 100.14.0`), click-to-download `mongosh` Terminal popup, and zero-CLI-password `mongodump` / `mongorestore`.
- **7 Built-in PowerShell Terminals:** `npm`, `pip`, `Composer`, `psql`, `mongosh`, `redis-cli`, `MySQL`.
- **Dedicated `Packages` Export / Import & Install Tabs:** `package.json`, `requirements.txt`, `composer.json`.
- **Modern `403 / 404 / 500 / 503` Error Pages** (HTTP `404` when `htdocs` or project folders have no index file; real files always run normally).
- **Smart Taskbar/Tray UX**, **IPv4-first 8-stream fast downloads**, **unique per-stack PIN-sealed API Keys**, and **Tunnel Safe Mode ON by default**.

## System Requirements
- Windows 10 or Windows 11 (64-bit)
- No WebView2 or external server software required

## License Notices
Third-party license notices are available in [**`LICENSES/`**](https://github.com/vipulny/vngpSarver/tree/main/LICENSES).
