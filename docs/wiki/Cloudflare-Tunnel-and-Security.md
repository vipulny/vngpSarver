# Cloudflare Tunnel and Security

**vngpServer** includes built-in **Cloudflare Tunnel (`cloudflared`)** support so you can share your local PHP/MySQL website over HTTPS from anywhere while your PC and `vngpServer` remain online.

## Does PHP Run Over Cloudflare Tunnel?

**Yes.** Cloudflare Tunnel forwards public HTTPS requests straight to your local Apache server (`http://127.0.0.1:<port>`). PHP pages, REST APIs, sessions, cookies, MySQL queries, CSS, and JS all run exactly as they do locally.

## Quick Tunnel (Free, Zero Account)

1. Open the **`Public Tunnel`** tab in the vertical sidebar.
2. Click **`Download cloudflared`** once (installs official `cloudflared.exe` into `tools\`).
3. Keep **`Block /phpmyadmin on Public Tunnel`** checked (Recommended).
4. Click **`Go Live (Quick Tunnel)`**.
   - Apache starts automatically if stopped.
   - A live `https://xxxx.trycloudflare.com` URL appears with **`Copy URL`** and **`Open Public Link`** buttons.
5. Click **`Stop Tunnel`** (or exit `vngpServer`) to take the site offline immediately.

## Named Tunnel (Custom Permanent Domain)

1. Create a Tunnel in the Cloudflare Zero Trust Dashboard and copy your tunnel token.
2. Paste it under **Custom Domain / Named Tunnel** inside `Public Tunnel` (stored DPAPI-encrypted; never printed in logs).
3. Click **`Start Named Tunnel`**.

## Security Checklist Before Going Public

- **Keep `/phpmyadmin` blocked on tunnel:** Enabled by default — Apache rejects requests carrying `CF-Connecting-IP` or `CF-Ray` headers with **`HTTP 403 Forbidden`**.
- **Change the default MySQL root password:** Open **`Database & Backups`** → set a strong password (`Save DB Settings` / `Change Root Password`). It syncs automatically to `BILLCRAFT_ACCOUNT_DB_PASS` in **Env Variables**.
- **Never expose port `3306`:** MySQL stays bound to local loopback by default.
