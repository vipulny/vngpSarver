# Troubleshooting Guide — vngpServer

## 1. Port 80, 443, or 3306 Already in Use
- **Symptom:** The Control Panel shows an orange **Port Conflict Detected** banner with the conflicting Process Name and PID.
- **Cause:** Another service (e.g., IIS / World Wide Web Publishing Service, Skype, SQL Server Reporting Services, or another MySQL/MariaDB instance) is listening on that port.
- **Solution:**
  1. Click **Use Suggested Port & Update Configs** directly in the banner to automatically switch to a free port (e.g., `8080` or `3307`) and update `httpd.conf`, `my.ini`, `config.inc.php`, and the Localhost/phpMyAdmin URLs.
  2. Alternatively, stop the conflicting application or change ports under **Settings**.

## 2. Apache Fails to Start
- Open **Configuration** -> select `Apache (httpd.conf)` -> click **Validate & Save** to run `httpd -t` and inspect exact syntax/module line errors.
- Check **Projects & Logs** -> **Apache Error** (`logs/apache_error.log`).
- Ensure Microsoft Visual C++ 2015–2022 Redistributable (x64) is installed (`vc_redist.x64.exe`).

## 3. MySQL Fails to Start or Shuts Down Slowly
- Check **Projects & Logs** -> **MySQL Error** (`logs/mysql_error.log`).
- Never force-kill `mysqld.exe` unless absolutely necessary. LocalServer uses `mysqladmin shutdown` for clean InnoDB buffer flushing.
- If `innodb_buffer_pool_size` is set too high for available RAM, lower it under **Settings** -> **MySQL Buffer Pool (MB)** (default `128` MB).

## 4. phpMyAdmin Login Fails
- Verify both **Apache** and **MySQL** show `Running` (Green) in the Control Panel.
- Default credentials: Username `root`, Password `root`.
- If you changed the MySQL `root` password via the **Database & Backups** tab, use the updated password in phpMyAdmin.

## 5. Custom Virtual Host Domain Does Not Resolve in Browser
- Add your domain (e.g., `mysite.local`) in **Virtual Hosts & SSL**.
- Click **Sync Windows Hosts File (Admin)** and approve the UAC prompt so Windows resolves `mysite.local` to `127.0.0.1`.
