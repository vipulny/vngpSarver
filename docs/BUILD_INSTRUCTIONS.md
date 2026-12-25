# Build Instructions — vngpServer

## Prerequisites
- Windows 10 or Windows 11 (64-bit)
- .NET 8 SDK (`winget install Microsoft.DotNet.SDK.8`)
- Inno Setup 6 (`winget install JRSoftware.InnoSetup`) — required only for building `Setup.exe`
- Official binary ZIPs placed in `downloads/`:
  - Apache HTTP Server 2.4 Win64 VS17 (`httpd-2.4.x-win64-VS17.zip`)
  - PHP 8.3 & 8.4 Thread Safe Win64 (`php-8.x.x-Win32-vs16/vs17-x64.zip`)
  - MySQL Community Server 8.4 LTS Win64 (`mysql-8.4.x-winx64.zip`)
  - phpMyAdmin 5.2.x (`phpMyAdmin-5.2.x-all-languages.zip`)
  - Visual C++ Redistributable x64 (`vc_redist.x64.exe`)

## Build & Publish Application
```powershell
dotnet restore src/LocalServer/LocalServer.csproj
dotnet publish src/LocalServer/LocalServer.csproj -c Release -r win-x64 --self-contained true -o dist/LocalServer
```

## Full Automated Build & Packaging
Run the provided packaging script:
```powershell
powershell -ExecutionPolicy Bypass -File build_and_package.ps1
```

Outputs generated in `dist/`:
- `dist/vngpServer/` — Ready-to-run standalone application directory
- `dist/vngpServer-Portable-1.0.0.zip` — Portable distribution
- `dist/Setup.exe` (and `vngpServer-Setup-1.0.0.exe`) — Windows Setup Installer
