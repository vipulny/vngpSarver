# Welcome to the vngpServer Wiki

**vngpServer** is a lightweight, standalone **Windows 10/11 (64-bit) Local Server Manager** built with **C# + .NET 8 + WPF**, designed as a fast, modern alternative to XAMPP.

## Quick Downloads (`v1.0.0`)

- [**Setup.exe**](https://github.com/vipulny/vngpSarver/releases/download/v1.0.0/Setup.exe) (~105.5 MB) — Windows Setup Installer
- [**vngpServer-Slim-1.0.0.zip**](https://github.com/vipulny/vngpSarver/releases/download/v1.0.0/vngpServer-Slim-1.0.0.zip) (~89.7 MB) — Portable Edition

## Documentation Pages

1. [[Installation Guide|Installation-Guide]] — How to install `Setup.exe` or run the Portable ZIP
2. [[Component Download Guide|Component-Download-Guide]] — Download & update Apache, PHP, MySQL, and phpMyAdmin on demand
3. [[Cloudflare Tunnel and Security|Cloudflare-Tunnel-and-Security]] — Share your PHP site live over HTTPS while keeping phpMyAdmin local-only
4. [[Troubleshooting and FAQ|Troubleshooting-and-FAQ]] — Common fixes for ports, Apache, MySQL, `.vngp`, and WebView2

## Key Highlights

- **On-Demand Slim Architecture:** Download only the server versions you need directly from official upstream sources.
- **Real Process + Port Health Monitoring:** Live CPU, RAM, PID, port, uptime, DB connections, and error logs.
- **Fullscreen Multi-Tab Browser:** Built-in WebView2 browser with slim tabs, 3-dot loading animation, and Google Search new-tab page.
- **Environment Variables Manager:** Modern modal editor synced automatically to Apache (`SetEnv`) and PHP (`getenv()` / `$_ENV`).
- **Dynamic `.vngp` Local Domains:** Any plain site name (e.g., `myshop`) automatically becomes `myshop.vngp`.
