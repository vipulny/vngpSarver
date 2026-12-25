# Troubleshooting and FAQ

## Apache Will Not Start

- **Port Conflict (80 / 443):** Check the orange **Port Conflict Detected** banner in the Control Panel. It identifies the owning process and PID and lets you apply an alternative port (e.g., `8080`) with one click.
- **Configuration Error:** Open the **Configuration** tab, select `httpd.conf`, and click **`Validate & Save`** or **`Restore Last Working`**.
- **Missing Binary:** If status shows **`Not Installed`**, click **`Download`** next to Apache first.

## MySQL Configuration & Password Sync

- Default local MySQL settings:
  - Host: `localhost` / `127.0.0.1`
  - Port: `3306`
  - User: `root`
  - Password: `root`
- To change **Host**, **Port**, **User**, **SSL Required (`auto` / `true` / `false`)**, or **Password**, open **`Database & Backups`** and click **`Save DB Settings`**. Changes automatically sync to **Env Variables** (`BILLCRAFT_ACCOUNT_DB_*`), Apache `SetEnv`, and `my.ini`.
- Existing databases inside `data/mysql/` are **never** re-initialized on restart or upgrade.

## Using `.vngp` Site Names & Virtual Hosts

- Any plain site name entered in **Settings → Site Name** or **Virtual Hosts** (for example, `myshop`) automatically becomes **`myshop.vngp`**.
- Inside `vngpServer`'s built-in fullscreen browser, `.vngp` domains work immediately with **no Admin rights**.
- To open `.vngp` domains in external Chrome/Edge on the same PC, click **`Sync Site to Hosts (Admin)`** in Settings or **`Sync Hosts (Admin)`** in Virtual Hosts.

## Built-in Browser Shortcuts

- **`+` button / `Ctrl+T`:** Open a new slim tab (Google Search home page)
- **`✕` / Middle-click / `Ctrl+W`:** Close the tab and free RAM immediately
- **`F11` / `Esc`:** Toggle or exit fullscreen mode
- Typing a URL navigates directly; typing plain words searches Google automatically.

## Can Anyone Edit This Wiki or Repo?

No — only the repository owner (`vipulny`) can edit the repository code or push branches. Ensure **Settings → Features → Wikis → Restrict editing to collaborators only** is checked so only the owner can edit Wiki pages.
