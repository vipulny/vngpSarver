# Component Download Guide

The **Slim On-Demand Edition** keeps the installer lightweight (~105.5 MB `Setup.exe`, ~89.7 MB Portable ZIP) by letting you download only the exact server versions you want from inside the Control Panel.

## How to Download a Component

1. Open the **Control Panel** tab.
2. Next to **Apache**, **MySQL**, **PHP**, or **phpMyAdmin**, click **`Download`**.
   - If a component is not yet installed, its status displays **`Not Installed`**, and clicking **Start** / **Open** reminds you to download it and opens the popup automatically.
3. Click **`Refresh`** anytime to check official upstream servers live for the newest releases:
   - **Apache HTTP Server:** Apache Lounge official Win64 builds
   - **PHP (Thread Safe x64):** `windows.php.net/downloads/releases/releases.json`
   - **MySQL Community Server:** Original MySQL 8.4 / 8.0 LTS (`cdn.mysql.com`)
   - **phpMyAdmin:** `phpmyadmin.net/home_page/version.json`
4. Click **`Install`** on your chosen version.
   - A rounded progress bar with live `%` and animated 3-dot status tracks download, extraction, stripping of unnecessary debug files, and automatic configuration.
5. Once complete, click **`Start`**!

## Offline / Local `.zip` Install

Already have an official `.zip` archive on disk? Open any component's **Download** popup and click **`Install from Local .zip`** to extract, configure, and register it offline.

## Switching PHP Versions

After downloading multiple PHP versions (e.g., `8.3` and `8.4`), open the **PHP & Extensions** tab, pick the active version, and click **`Switch`**.
