# vngpServer (Releases)

Official download repository for **vngpServer** — a modern, lightweight, standalone **multi-stack Windows Local Server Manager** built with **C# + .NET 8 + WPF**.

> **This repository hosts compiled releases (`.exe` & `.zip`) only.**  
> Source code is maintained at [**`vipulny/vngpserver_source_code`**](https://github.com/vipulny/vngpserver_source_code).

## Download (`v1.0.1`)

Go to the [**Releases page**](https://github.com/vipulny/vngpSarver/releases/tag/v1.0.1) and download:

- **[`vngpServer-Setup-1.0.1.exe`](https://github.com/vipulny/vngpSarver/releases/download/v1.0.1/vngpServer-Setup-1.0.1.exe)** (77.6 MB) — Windows 10/11 (x64) Setup Installer (recommended; FileVersion `1.0.1`, lets you choose both App Install Path and Project Folder path, bundles Microsoft VC++ Redistributable `14.52.37025.0`, and preserves existing projects & DB data)
  - SHA-256: `7bf9a0654f12be45781643d35e925309c3b4697bbeb63fd54bd84ccedea274fc`
- **[`vngpServer-Slim-1.0.1.zip`](https://github.com/vipulny/vngpSarver/releases/download/v1.0.1/vngpServer-Slim-1.0.1.zip)** (68.1 MB) — Portable Slim Edition (extract and run `vngpServer.exe`)
  - SHA-256: `978e02e9dcfd9dbf6c073a7a7cd70120f955a96753cc1b91bf0dcc7753a668b2`

> Need step-by-step setup instructions? See [**`setup.txt`**](https://github.com/vipulny/vngpSarver/blob/main/setup.txt).

## Key Features (`v1.0.1`)
- **4×2 Home Launcher:**
  - **SERVERS:** `Node.js + Express` → `Python` → `Apache + PHP` / `Nginx + PHP-FPM` → `Public Tunnel`
  - **DATABASES:** `PostgreSQL` (+ **`PgBouncer`**) → `MongoDB` → `Redis` → `MySQL`
- **PgBouncer Connection Pooler (PostgreSQL `Tab 14`):** official GitHub Windows x64 binaries (`1.26.2`, ~2.5 MB), `scram-sha-256`, dual IPv4 + IPv6 loopback (`127.0.0.1,::1`), `transaction` / `session` / `statement` modes, `PGBOUNCER_HOST` / `PGBOUNCER_PORT` (`6432`) / `PGBOUNCER_URL` env vars, Config Editor syntax validation, and combined `[PostgreSQL]+[PgBouncer]` live logs.
- **One-Click Web Engine Toggle (`Apache + PHP` ↔ `Nginx + PHP-FPM`):** shared `project\htdocs\`, `phpMyAdmin`, Env Variables, API Keys, Packages (`composer.json`), Virtual Hosts, Local HTTPS, Public Tunnel, modern `403 / 404 / 500 / 503` error pages, generic `.htaccess` → Nginx auto-mirror, custom `nginx.conf` protection, fast GitHub `nginx/nginx` CDN downloads, and combined `[Nginx]+[MySQL]+[PHP]` live error logs.
- **Cross-Stack API Key Sharing (Memory-Only):** save keys only to ticked stack lists; existing `PHP_API_KEY`, `NODE_API_KEY`, and `PYTHON_API_KEY` are shared across all 3 runtimes in memory (`PassEnv` only in Apache — zero plaintext on disk).
- **All 4 Databases on `localhost` (IPv4 + IPv6):**
  - `PostgreSQL` (`listen_addresses = 'localhost'`, PHP `pdo_pgsql` + `pgsql` + Apache `libpq.dll`, + **`PgBouncer`** pooler)
  - `MongoDB` (`bindIp: 127.0.0.1,::1`, smart `MONGODB_URI`, zero-CLI-password `mongosh`/`mongodump`)
  - `Redis` (`bind 127.0.0.1 -::1`, `REDISCLI_AUTH`)
  - `MySQL` (`bind-address=127.0.0.1,::1`, `mysqli` + `pdo_mysql`, `phpMyAdmin`)
- **7 Built-in PowerShell Terminals:** `npm`, `pip`, `Composer`, `psql`, `mongosh`, `redis-cli`, `MySQL`.
- **Dedicated `Packages` Export / Import & Install Tabs:** `package.json`, `requirements.txt`, `composer.json`.
- **Smart Taskbar/Tray UX**, **IPv4-first parallel downloads**, **PIN-sealed Env Variables**, and **Tunnel Safe Mode ON by default**.

## System Requirements
- Windows 10 or Windows 11 (64-bit)
- No WebView2 or external server software required

## License Notices
Third-party license notices are available in [**`LICENSES/`**](https://github.com/vipulny/vngpSarver/tree/main/LICENSES).
