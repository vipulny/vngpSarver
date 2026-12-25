using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LocalServer.Models;

namespace LocalServer.Services;

public sealed class ServerInitializerService
{
    private readonly PathService _paths;
    private readonly SettingsService _settings;
    private readonly AppLogger _logger;

    public ServerInitializerService(PathService paths, SettingsService settings, AppLogger logger)
    {
        _paths = paths;
        _settings = settings;
        _logger = logger;
    }

    public async Task InitializeWorkspaceAsync(CancellationToken ct = default)
    {
        _paths.EnsureDirectories();
        EnsureApacheConfigs();
        EnsurePhpIni();
        EnsureMySqlIni();
        EnsurePhpMyAdminConfig();
        EnsureDefaultHtdocs();
        await EnsureMySqlDataInitializedAsync(ct);
    }

    public void RegenerateAllConfigs(bool regeneratePhpIni = false)
    {
        _paths.EnsureDirectories();
        EnsureApacheConfigs(forceOverwrite: true);
        EnsureMySqlIni(forceOverwrite: true);
        EnsurePhpMyAdminConfig(forceOverwrite: true);
        if (regeneratePhpIni || !File.Exists(_paths.PhpIni))
        {
            EnsurePhpIni(forceOverwrite: true);
        }
        else
        {
            UpdatePhpIniPaths();
        }
    }

    public void EnsureApacheConfigs(bool forceOverwrite = false)
    {
        if (!Directory.Exists(_paths.ApacheDir))
            return;

        Directory.CreateDirectory(_paths.ApacheConfDir);
        Directory.CreateDirectory(Path.Combine(_paths.ApacheConfDir, "extra"));

        if (forceOverwrite || !File.Exists(_paths.HttpdConf) || IsDefaultGeneratedConfig(_paths.HttpdConf))
        {
            File.WriteAllText(_paths.HttpdConf, BuildHttpdConf(), new UTF8Encoding(false));
        }

        if (forceOverwrite || !File.Exists(_paths.HttpdVhostsConf) || IsDefaultGeneratedConfig(_paths.HttpdVhostsConf))
        {
            File.WriteAllText(_paths.HttpdVhostsConf, BuildHttpdVhostsConf(), new UTF8Encoding(false));
        }

        if (_settings.Current.HttpsEnabled || forceOverwrite || !File.Exists(_paths.HttpdSslConf))
        {
            File.WriteAllText(_paths.HttpdSslConf, BuildHttpdSslConf(), new UTF8Encoding(false));
        }
    }

    public static string NormalizeSiteHost(string? siteName)
    {
        if (string.IsNullOrWhiteSpace(siteName))
            return "site.vngp";
        var sb = new StringBuilder();
        foreach (char c in siteName.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c == '-' || c == '.')
                sb.Append(c);
        }
        string cleaned = sb.ToString().Trim('.', '-');
        if (string.IsNullOrWhiteSpace(cleaned))
            return "site.vngp";
        if (cleaned == "localhost" || cleaned == "127.0.0.1" || cleaned.Contains('.'))
            return cleaned;
        return cleaned + ".vngp";
    }

    private static bool IsDefaultGeneratedConfig(string path)
    {
        if (!File.Exists(path)) return true;
        var text = File.ReadAllText(path);
        if (text.Contains("# LocalServer User Customized", StringComparison.Ordinal))
            return false;
        return text.Contains("# LocalServer Managed Configuration", StringComparison.Ordinal)
            || text.Contains("C:/Apache24", StringComparison.OrdinalIgnoreCase)
            || text.Contains("dummy-host.example.com", StringComparison.OrdinalIgnoreCase)
            || !text.Contains("DocumentRoot", StringComparison.OrdinalIgnoreCase);
    }

    public string BuildHttpdConf()
    {
        var s = _settings.Current;
        string srvRoot = PathService.ToUnixPath(_paths.ApacheDir);
        string docRoot = PathService.ToUnixPath(_paths.ResolveDocumentRoot(s.DocumentRootRelative));
        string phpDir = PathService.ToUnixPath(_paths.PhpDir);
        string pmaDir = PathService.ToUnixPath(_paths.PhpMyAdminDir);
        string logsDir = PathService.ToUnixPath(_paths.LogsDir);
        string bindListen = s.RemoteAccessEnabled
            ? $"Listen {s.ApachePort}"
            : $"Listen {s.BindAddress}:{s.ApachePort}\r\nListen [::1]:{s.ApachePort}";
        string pmaRequire = s.RemoteAccessEnabled
            ? "    Require all granted"
            : "    Require local\n    Require ip 127.0.0.1 ::1";

        var sb = new StringBuilder();
        sb.AppendLine("# LocalServer Managed Configuration - Apache HTTP Server");
        sb.AppendLine($"Define SRVROOT \"{srvRoot}\"");
        sb.AppendLine($"ServerRoot \"${{SRVROOT}}\"");
        sb.AppendLine(bindListen);
        sb.AppendLine($"ServerName localhost:{s.ApachePort}");
        sb.AppendLine("HostnameLookups Off");
        sb.AppendLine("EnableMMAP Off");
        sb.AppendLine("EnableSendfile Off");
        sb.AppendLine("ServerTokens Prod");
        sb.AppendLine("ServerSignature Off");
        sb.AppendLine("Timeout 60");
        sb.AppendLine("KeepAlive On");
        sb.AppendLine("MaxKeepAliveRequests 100");
        sb.AppendLine("KeepAliveTimeout 5");
        sb.AppendLine("ThreadsPerChild 64");
        sb.AppendLine("MaxConnectionsPerChild 0");
        sb.AppendLine();
        sb.AppendLine("LoadModule access_compat_module modules/mod_access_compat.so");
        sb.AppendLine("LoadModule actions_module modules/mod_actions.so");
        sb.AppendLine("LoadModule alias_module modules/mod_alias.so");
        sb.AppendLine("LoadModule filter_module modules/mod_filter.so");
        sb.AppendLine("LoadModule deflate_module modules/mod_deflate.so");
        sb.AppendLine("LoadModule allowmethods_module modules/mod_allowmethods.so");
        sb.AppendLine("LoadModule auth_basic_module modules/mod_auth_basic.so");
        sb.AppendLine("LoadModule authn_core_module modules/mod_authn_core.so");
        sb.AppendLine("LoadModule authn_file_module modules/mod_authn_file.so");
        sb.AppendLine("LoadModule authz_core_module modules/mod_authz_core.so");
        sb.AppendLine("LoadModule authz_host_module modules/mod_authz_host.so");
        sb.AppendLine("LoadModule authz_user_module modules/mod_authz_user.so");
        sb.AppendLine("LoadModule autoindex_module modules/mod_autoindex.so");
        sb.AppendLine("LoadModule dir_module modules/mod_dir.so");
        sb.AppendLine("LoadModule env_module modules/mod_env.so");
        sb.AppendLine("LoadModule expires_module modules/mod_expires.so");
        sb.AppendLine("LoadModule headers_module modules/mod_headers.so");
        sb.AppendLine("LoadModule log_config_module modules/mod_log_config.so");
        sb.AppendLine("LoadModule mime_module modules/mod_mime.so");
        sb.AppendLine("LoadModule negotiation_module modules/mod_negotiation.so");
        sb.AppendLine("LoadModule rewrite_module modules/mod_rewrite.so");
        sb.AppendLine("LoadModule setenvif_module modules/mod_setenvif.so");
        sb.AppendLine("LoadModule socache_shmcb_module modules/mod_socache_shmcb.so");
        sb.AppendLine("LoadModule ssl_module modules/mod_ssl.so");
        sb.AppendLine("SSLSessionCache \"shmcb:${SRVROOT}/logs/ssl_scache(512000)\"");
        sb.AppendLine("SSLSessionCacheTimeout 300");
        sb.AppendLine();

        // Preload PHP dependent DLLs if present so extensions (intl, curl, sodium, openssl) load cleanly
        string[] preloadDlls = { "libsodium.dll", "libssl-3-x64.dll", "libcrypto-3-x64.dll" };
        foreach (var dll in preloadDlls)
        {
            if (File.Exists(Path.Combine(_paths.PhpDir, dll)))
            {
                sb.AppendLine($"LoadFile \"{phpDir}/{dll}\"");
            }
        }
        sb.AppendLine($"PHPIniDir \"{phpDir}\"");
        sb.AppendLine($"LoadModule php_module \"{phpDir}/php8apache2_4.dll\"");
        sb.AppendLine();
        sb.AppendLine("<Directory />");
        sb.AppendLine("    AllowOverride none");
        sb.AppendLine("    Require all denied");
        sb.AppendLine("</Directory>");
        sb.AppendLine();
        sb.AppendLine($"DocumentRoot \"{docRoot}\"");
        sb.AppendLine($"<Directory \"{docRoot}\">");
        sb.AppendLine("    Options Indexes FollowSymLinks");
        sb.AppendLine("    AllowOverride All");
        sb.AppendLine("    Require all granted");
        sb.AppendLine("</Directory>");
        sb.AppendLine();
        sb.AppendLine("<IfModule dir_module>");
        sb.AppendLine("    DirectoryIndex index.php index.html index.htm");
        sb.AppendLine("</IfModule>");
        sb.AppendLine();
        sb.AppendLine("<Files \".ht*\">");
        sb.AppendLine("    Require all denied");
        sb.AppendLine("</Files>");
        sb.AppendLine();
        sb.AppendLine($"ErrorLog \"{logsDir}/apache_error.log\"");
        sb.AppendLine("LogLevel warn");
        sb.AppendLine($"CustomLog \"{logsDir}/apache_access.log\" common");
        sb.AppendLine();
        sb.AppendLine("<IfModule mime_module>");
        sb.AppendLine("    TypesConfig conf/mime.types");
        sb.AppendLine("    AddType application/x-httpd-php .php");
        sb.AppendLine("    AddType application/json .json");
        sb.AppendLine("</IfModule>");
        sb.AppendLine("<IfModule deflate_module>");
        sb.AppendLine("    AddOutputFilterByType DEFLATE text/html text/plain text/css application/javascript application/json");
        sb.AppendLine("</IfModule>");
        sb.AppendLine();
        sb.AppendLine($"Alias /phpmyadmin \"{pmaDir}\"");
        sb.AppendLine($"<Directory \"{pmaDir}\">");
        sb.AppendLine("    Options Indexes FollowSymLinks");
        sb.AppendLine("    AllowOverride All");
        if (s.BlockPhpMyAdminOnTunnel)
        {
            sb.AppendLine("    SetEnvIf CF-Connecting-IP \".+\" IS_TUNNEL_REQUEST=1");
            sb.AppendLine("    SetEnvIf CF-Ray \".+\" IS_TUNNEL_REQUEST=1");
            sb.AppendLine("    <RequireAll>");
            if (s.RemoteAccessEnabled)
            {
                sb.AppendLine("        Require all granted");
            }
            else
            {
                sb.AppendLine("        <RequireAny>");
                sb.AppendLine("            Require local");
                sb.AppendLine("            Require ip 127.0.0.1 ::1");
                sb.AppendLine("        </RequireAny>");
            }
            sb.AppendLine("        Require not env IS_TUNNEL_REQUEST");
            sb.AppendLine("    </RequireAll>");
        }
        else
        {
            sb.AppendLine(pmaRequire);
        }
        sb.AppendLine("</Directory>");
        sb.AppendLine();
        sb.AppendLine($"Include \"{PathService.ToUnixPath(_paths.HttpdVhostsConf)}\"");
        if (s.HttpsEnabled)
        {
            sb.AppendLine($"Include \"{PathService.ToUnixPath(_paths.HttpdSslConf)}\"");
        }
        if (s.EnvironmentVariables != null && s.EnvironmentVariables.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("<IfModule env_module>");
            foreach (var env in s.EnvironmentVariables)
            {
                if (string.IsNullOrWhiteSpace(env.Name)) continue;
                string safeName = env.Name.Trim();
                string safeVal = (env.Value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
                sb.AppendLine($"    SetEnv {safeName} \"{safeVal}\"");
            }
            sb.AppendLine("</IfModule>");
        }
        return sb.ToString();
    }

    public string BuildHttpdVhostsConf()
    {
        var s = _settings.Current;
        string defaultDocRoot = PathService.ToUnixPath(_paths.ResolveDocumentRoot(s.DocumentRootRelative));
        string logsDir = PathService.ToUnixPath(_paths.LogsDir);

        var sb = new StringBuilder();
        sb.AppendLine("# LocalServer Managed Configuration - Virtual Hosts");
        sb.AppendLine($"<VirtualHost *:{s.ApachePort}>");
        sb.AppendLine("    ServerName localhost");
        string customSite = NormalizeSiteHost(s.SiteName);
        if (!string.IsNullOrEmpty(customSite) && !customSite.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine($"    ServerAlias {customSite}");
        }
        sb.AppendLine($"    DocumentRoot \"{defaultDocRoot}\"");
        sb.AppendLine($"    <Directory \"{defaultDocRoot}\">");
        sb.AppendLine("        Options Indexes FollowSymLinks");
        sb.AppendLine("        AllowOverride All");
        sb.AppendLine("        Require all granted");
        sb.AppendLine("    </Directory>");
        sb.AppendLine("</VirtualHost>");
        sb.AppendLine();

        foreach (var vhost in s.VirtualHosts)
        {
            if (!vhost.Enabled || string.IsNullOrWhiteSpace(vhost.Domain))
                continue;

            string vDocRoot = PathService.ToUnixPath(_paths.ResolveDocumentRoot(vhost.DocumentRoot));
            Directory.CreateDirectory(_paths.ResolveDocumentRoot(vhost.DocumentRoot));

            sb.AppendLine($"<VirtualHost *:{s.ApachePort}>");
            sb.AppendLine($"    ServerName {vhost.Domain}");
            sb.AppendLine($"    DocumentRoot \"{vDocRoot}\"");
            sb.AppendLine($"    ErrorLog \"{logsDir}/vhost_{vhost.Domain}_error.log\"");
            sb.AppendLine($"    <Directory \"{vDocRoot}\">");
            sb.AppendLine("        Options Indexes FollowSymLinks");
            sb.AppendLine("        AllowOverride All");
            sb.AppendLine("        Require all granted");
            sb.AppendLine("    </Directory>");
            sb.AppendLine("</VirtualHost>");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public string BuildHttpdSslConf()
    {
        var s = _settings.Current;
        string certFile = PathService.ToUnixPath(Path.Combine(_paths.SslDir, "localhost.crt"));
        string keyFile = PathService.ToUnixPath(Path.Combine(_paths.SslDir, "localhost.key"));
        string docRoot = PathService.ToUnixPath(_paths.ResolveDocumentRoot(s.DocumentRootRelative));
        string logsDir = PathService.ToUnixPath(_paths.LogsDir);
        string listen = s.RemoteAccessEnabled
            ? $"Listen {s.ApacheSslPort}"
            : $"Listen {s.BindAddress}:{s.ApacheSslPort}\r\nListen [::1]:{s.ApacheSslPort}";

        var sb = new StringBuilder();
        sb.AppendLine("# LocalServer Managed Configuration - Local HTTPS");
        sb.AppendLine(listen);
        sb.AppendLine($"<VirtualHost *:{s.ApacheSslPort}>");
        sb.AppendLine($"    ServerName localhost:{s.ApacheSslPort}");
        string customSslSite = NormalizeSiteHost(s.SiteName);
        if (!string.IsNullOrEmpty(customSslSite) && !customSslSite.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine($"    ServerAlias {customSslSite}");
        }
        sb.AppendLine($"    DocumentRoot \"{docRoot}\"");
        sb.AppendLine("    SSLEngine on");
        sb.AppendLine($"    SSLCertificateFile \"{certFile}\"");
        sb.AppendLine($"    SSLCertificateKeyFile \"{keyFile}\"");
        sb.AppendLine($"    ErrorLog \"{logsDir}/apache_ssl_error.log\"");
        sb.AppendLine($"    <Directory \"{docRoot}\">");
        sb.AppendLine("        Options Indexes FollowSymLinks");
        sb.AppendLine("        AllowOverride All");
        sb.AppendLine("        Require all granted");
        sb.AppendLine("    </Directory>");
        sb.AppendLine("</VirtualHost>");
        return sb.ToString();
    }

    public void EnsurePhpIni(bool forceOverwrite = false)
    {
        if (!Directory.Exists(_paths.PhpDir))
            return;

        if (!forceOverwrite && File.Exists(_paths.PhpIni))
        {
            UpdatePhpIniPaths();
            return;
        }

        string extDir = PathService.ToUnixPath(_paths.PhpExtDir);
        string tempDir = PathService.ToUnixPath(_paths.TempDir);
        string opcacheDir = PathService.ToUnixPath(Path.Combine(_paths.TempDir, "opcache"));
        string sessionsDir = PathService.ToUnixPath(_paths.SessionsDir);
        string errorLog = PathService.ToUnixPath(_paths.PhpErrorLog);

        var sb = new StringBuilder();
        sb.AppendLine("; LocalServer Managed Configuration - PHP");
        sb.AppendLine("[PHP]");
        sb.AppendLine("engine = On");
        sb.AppendLine("short_open_tag = Off");
        sb.AppendLine("precision = 14");
        sb.AppendLine("output_buffering = 4096");
        sb.AppendLine("zlib.output_compression = Off");
        sb.AppendLine("max_execution_time = 120");
        sb.AppendLine("max_input_time = 120");
        sb.AppendLine("memory_limit = 512M");
        sb.AppendLine("error_reporting = E_ALL & ~E_DEPRECATED & ~E_STRICT");
        sb.AppendLine("display_errors = On");
        sb.AppendLine("display_startup_errors = On");
        sb.AppendLine("log_errors = On");
        sb.AppendLine($"error_log = \"{errorLog}\"");
        sb.AppendLine("post_max_size = 128M");
        sb.AppendLine("upload_max_filesize = 128M");
        sb.AppendLine("max_file_uploads = 50");
        sb.AppendLine("file_uploads = On");
        sb.AppendLine($"upload_tmp_dir = \"{tempDir}\"");
        sb.AppendLine($"sys_temp_dir = \"{tempDir}\"");
        sb.AppendLine("default_charset = \"UTF-8\"");
        sb.AppendLine($"extension_dir = \"{extDir}\"");
        sb.AppendLine("cgi.fix_pathinfo = 0");
        sb.AppendLine("realpath_cache_size = 4096K");
        sb.AppendLine("realpath_cache_ttl = 600");
        sb.AppendLine();
        sb.AppendLine("; Core Required Extensions");
        sb.AppendLine("extension=mysqli");
        sb.AppendLine("extension=pdo_mysql");
        sb.AppendLine("extension=mbstring");
        sb.AppendLine("extension=openssl");
        sb.AppendLine("extension=curl");
        sb.AppendLine("extension=gd");
        sb.AppendLine("extension=zip");
        sb.AppendLine("extension=fileinfo");
        sb.AppendLine("extension=intl");
        sb.AppendLine("extension=sodium");
        sb.AppendLine();
        sb.AppendLine("[Date]");
        sb.AppendLine("date.timezone = UTC");
        sb.AppendLine();
        sb.AppendLine("[Session]");
        sb.AppendLine("session.save_handler = files");
        sb.AppendLine($"session.save_path = \"{sessionsDir}\"");
        sb.AppendLine("session.use_strict_mode = 1");
        sb.AppendLine("session.use_cookies = 1");
        sb.AppendLine("session.use_only_cookies = 1");
        sb.AppendLine("session.name = PHPSESSID");
        sb.AppendLine("session.cookie_httponly = 1");
        sb.AppendLine("session.gc_maxlifetime = 1440");
        sb.AppendLine();
        sb.AppendLine("[opcache]");
        sb.AppendLine($"zend_extension=\"{extDir}/php_opcache.dll\"");
        sb.AppendLine("opcache.enable=1");
        sb.AppendLine("opcache.enable_cli=0");
        sb.AppendLine("opcache.memory_consumption=128");
        sb.AppendLine("opcache.interned_strings_buffer=16");
        sb.AppendLine("opcache.max_accelerated_files=10000");
        sb.AppendLine("opcache.validate_timestamps=1");
        sb.AppendLine("opcache.revalidate_freq=2");
        sb.AppendLine($"opcache.file_cache=\"{opcacheDir}\"");
        sb.AppendLine("opcache.file_cache_only=0");
        sb.AppendLine("opcache.file_cache_consistency_checks=1");
        sb.AppendLine("opcache.file_cache_fallback=1");

        File.WriteAllText(_paths.PhpIni, sb.ToString(), new UTF8Encoding(false));
    }

    private void UpdatePhpIniPaths()
    {
        try
        {
            var lines = File.ReadAllLines(_paths.PhpIni);
            string extDir = PathService.ToUnixPath(_paths.PhpExtDir);
            string tempDir = PathService.ToUnixPath(_paths.TempDir);
            string sessionsDir = PathService.ToUnixPath(_paths.SessionsDir);
            string errorLog = PathService.ToUnixPath(_paths.PhpErrorLog);

            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("extension_dir", StringComparison.OrdinalIgnoreCase))
                    lines[i] = $"extension_dir = \"{extDir}\"";
                else if (trimmed.StartsWith("upload_tmp_dir", StringComparison.OrdinalIgnoreCase))
                    lines[i] = $"upload_tmp_dir = \"{tempDir}\"";
                else if (trimmed.StartsWith("sys_temp_dir", StringComparison.OrdinalIgnoreCase))
                    lines[i] = $"sys_temp_dir = \"{tempDir}\"";
                else if (trimmed.StartsWith("session.save_path", StringComparison.OrdinalIgnoreCase))
                    lines[i] = $"session.save_path = \"{sessionsDir}\"";
                else if (trimmed.StartsWith("error_log", StringComparison.OrdinalIgnoreCase))
                    lines[i] = $"error_log = \"{errorLog}\"";
                else if (trimmed.StartsWith("zend_extension", StringComparison.OrdinalIgnoreCase) && trimmed.Contains("opcache", StringComparison.OrdinalIgnoreCase))
                    lines[i] = $"zend_extension=\"{extDir}/php_opcache.dll\"";
            }
            File.WriteAllLines(_paths.PhpIni, lines, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            _logger.Warn($"Could not update php.ini dynamic paths: {ex.Message}");
        }
    }

    public void EnsureMySqlIni(bool forceOverwrite = false)
    {
        if (!Directory.Exists(_paths.MySqlDir))
            return;

        if (!forceOverwrite && File.Exists(_paths.MyIni) && !IsManagedMyIni(_paths.MyIni))
            return;

        var s = _settings.Current;
        string baseDir = PathService.ToUnixPath(_paths.MySqlDir);
        string dataDir = PathService.ToUnixPath(_paths.MySqlDataDir);
        string errLog = PathService.ToUnixPath(_paths.MySqlErrorLog);
        string bindAddr = s.RemoteAccessEnabled ? "0.0.0.0" : $"{s.BindAddress},::1";

        var sb = new StringBuilder();
        sb.AppendLine("# LocalServer Managed Configuration - MySQL Community Server");
        sb.AppendLine("[mysqld]");
        sb.AppendLine($"port={s.MySqlPort}");
        sb.AppendLine($"bind-address={bindAddr}");
        sb.AppendLine($"basedir=\"{baseDir}\"");
        sb.AppendLine($"datadir=\"{dataDir}\"");
        sb.AppendLine($"log-error=\"{errLog}\"");
        sb.AppendLine("character-set-server=utf8mb4");
        sb.AppendLine("collation-server=utf8mb4_unicode_ci");
        sb.AppendLine($"innodb_buffer_pool_size={Math.Max(32, s.MySqlBufferPoolMb)}M");
        sb.AppendLine("max_connections=150");
        sb.AppendLine("max_allowed_packet=64M");
        sb.AppendLine("mysqlx=0");
        sb.AppendLine("skip-name-resolve");
        sb.AppendLine("local_infile=0");
        sb.AppendLine();
        sb.AppendLine("[client]");
        sb.AppendLine($"port={s.MySqlPort}");
        sb.AppendLine("default-character-set=utf8mb4");

        File.WriteAllText(_paths.MyIni, sb.ToString(), new UTF8Encoding(false));
    }

    private static bool IsManagedMyIni(string path) =>
        File.ReadAllText(path).Contains("# LocalServer Managed Configuration");

    public void EnsurePhpMyAdminConfig(bool forceOverwrite = false)
    {
        if (!Directory.Exists(_paths.PhpMyAdminDir))
            return;

        if (!forceOverwrite && File.Exists(_paths.PhpMyAdminConfig))
        {
            // Keep existing blowfish secret if already generated, only update port/TempDir
            var existing = File.ReadAllText(_paths.PhpMyAdminConfig);
            if (!existing.Contains("LocalServer Managed Configuration"))
                return;
        }

        string secret = GenerateOrLoadBlowfishSecret();
        var s = _settings.Current;
        string tempDir = PathService.ToUnixPath(_paths.PhpMyAdminTempDir);

        var sb = new StringBuilder();
        sb.AppendLine("<?php");
        sb.AppendLine("/* LocalServer Managed Configuration - phpMyAdmin */");
        sb.AppendLine("declare(strict_types=1);");
        sb.AppendLine($"$cfg['blowfish_secret'] = '{secret}';");
        sb.AppendLine("$i = 0;");
        sb.AppendLine("$i++;");
        sb.AppendLine("$cfg['Servers'][$i]['auth_type'] = 'cookie';");
        sb.AppendLine("$cfg['Servers'][$i]['host'] = '127.0.0.1';");
        sb.AppendLine($"$cfg['Servers'][$i]['port'] = '{s.MySqlPort}';");
        sb.AppendLine("$cfg['Servers'][$i]['compress'] = false;");
        sb.AppendLine("$cfg['Servers'][$i]['AllowNoPassword'] = false;");
        sb.AppendLine($"$cfg['TempDir'] = '{tempDir}';");
        sb.AppendLine("$cfg['UploadDir'] = '';");
        sb.AppendLine("$cfg['SaveDir'] = '';");
        sb.AppendLine("$cfg['SendErrorReports'] = 'never';");
        sb.AppendLine("$cfg['VersionCheck'] = false;");

        File.WriteAllText(_paths.PhpMyAdminConfig, sb.ToString(), new UTF8Encoding(false));
    }

    private string GenerateOrLoadBlowfishSecret()
    {
        string secretFile = Path.Combine(_paths.ConfigDir, "pma_secret.txt");
        if (File.Exists(secretFile))
        {
            var val = File.ReadAllText(secretFile).Trim();
            if (val.Length >= 32) return val[..32];
        }
        const string chars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var bytes = RandomNumberGenerator.GetBytes(32);
        var charsArr = new char[32];
        for (int i = 0; i < 32; i++)
            charsArr[i] = chars[bytes[i] % chars.Length];
        var secret = new string(charsArr);
        File.WriteAllText(secretFile, secret);
        return secret;
    }

    public async Task EnsureMySqlDataInitializedAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_paths.MySqlExe))
            return;

        // CRITICAL: Never re-initialize if MySQL system tables already exist.
        string mysqlSystemSchema = Path.Combine(_paths.MySqlDataDir, "mysql");
        string markerFile = Path.Combine(_paths.MySqlDataDir, ".localserver_initialized");
        if (Directory.Exists(mysqlSystemSchema) || File.Exists(markerFile) || _settings.Current.MySqlInitialized)
        {
            if (!_settings.Current.MySqlInitialized && Directory.Exists(mysqlSystemSchema))
            {
                _settings.Current.MySqlInitialized = true;
                _settings.Save();
            }
            return;
        }

        _logger.Info("Initializing MySQL Community Server data directory for first use...");
        _paths.EnsureDirectories();
        EnsureMySqlIni(forceOverwrite: true);

        // Clean empty directory if needed for --initialize-insecure
        if (Directory.Exists(_paths.MySqlDataDir))
        {
            foreach (var f in Directory.GetFiles(_paths.MySqlDataDir))
                File.Delete(f);
            foreach (var d in Directory.GetDirectories(_paths.MySqlDataDir))
                Directory.Delete(d, true);
        }

        var initPsi = new ProcessStartInfo
        {
            FileName = _paths.MySqlExe,
            Arguments = $"--defaults-file=\"{_paths.MyIni}\" --initialize-insecure --basedir=\"{_paths.MySqlDir}\" --datadir=\"{_paths.MySqlDataDir}\"",
            WorkingDirectory = _paths.MySqlBinDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using (var initProc = Process.Start(initPsi))
        {
            if (initProc == null)
                throw new InvalidOperationException("Failed to launch mysqld.exe for initialization.");

            var errTask = initProc.StandardError.ReadToEndAsync(ct);
            await initProc.WaitForExitAsync(ct);
            var errText = await errTask;
            if (initProc.ExitCode != 0)
            {
                _logger.Error($"MySQL initialization failed (exit {initProc.ExitCode}): {errText}");
                throw new InvalidOperationException($"MySQL initialization failed: {errText}");
            }
        }

        // Start MySQL briefly with an init-file to configure root password 'roor' for localhost and 127.0.0.1
        string initSqlPath = Path.Combine(_paths.TempDir, "init_root.sql");
        string defaultPwd = _settings.GetMySqlRootPassword();
        string escapedPwd = defaultPwd.Replace("'", "''");
        string initSql = $@"
ALTER USER 'root'@'localhost' IDENTIFIED WITH caching_sha2_password BY '{escapedPwd}';
CREATE USER IF NOT EXISTS 'root'@'127.0.0.1' IDENTIFIED WITH caching_sha2_password BY '{escapedPwd}';
GRANT ALL PRIVILEGES ON *.* TO 'root'@'127.0.0.1' WITH GRANT OPTION;
CREATE USER IF NOT EXISTS 'root'@'::1' IDENTIFIED WITH caching_sha2_password BY '{escapedPwd}';
GRANT ALL PRIVILEGES ON *.* TO 'root'@'::1' WITH GRANT OPTION;
FLUSH PRIVILEGES;
";
        await File.WriteAllTextAsync(initSqlPath, initSql, new UTF8Encoding(false), ct);

        try
        {
            int initPort = GetFreeEphemeralPort();
            var tempServerPsi = new ProcessStartInfo
            {
                FileName = _paths.MySqlExe,
                Arguments = $"--defaults-file=\"{_paths.MyIni}\" --port={initPort} --bind-address=127.0.0.1 --init-file=\"{initSqlPath}\" --skip-networking=0",
                WorkingDirectory = _paths.MySqlBinDir,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var tempProc = Process.Start(tempServerPsi);
            if (tempProc != null)
            {
                // Wait until MySQL answers ping on isolated initPort, then cleanly shut down
                bool ready = false;
                for (int i = 0; i < 40; i++)
                {
                    await Task.Delay(500, ct);
                    if (await PingMySqlAsync(defaultPwd, initPort, ct))
                    {
                        ready = true;
                        break;
                    }
                    if (tempProc.HasExited) break;
                }

                if (ready)
                {
                    await ShutdownMySqlWithAdminAsync(defaultPwd, initPort, ct);
                    using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    waitCts.CancelAfter(TimeSpan.FromSeconds(15));
                    try { await tempProc.WaitForExitAsync(waitCts.Token); } catch { }
                }
                if (!tempProc.HasExited)
                {
                    tempProc.Kill();
                }
            }
        }
        finally
        {
            if (File.Exists(initSqlPath))
                File.Delete(initSqlPath);
        }

        await File.WriteAllTextAsync(markerFile, DateTime.UtcNow.ToString("O"), ct);
        await File.WriteAllTextAsync(Path.Combine(_paths.MySqlDataDir, ".localserver_ipv6_ready"), DateTime.UtcNow.ToString("O"), ct);
        _settings.Current.MySqlInitialized = true;
        _settings.Save();
        _logger.Info("MySQL Community Server initialized successfully with default root account.");
    }

    public async Task EnsureRootIpv6LoopbackAsync(CancellationToken ct = default)
    {
        string ipv6Marker = Path.Combine(_paths.MySqlDataDir, ".localserver_ipv6_ready");
        if (File.Exists(ipv6Marker)) return;

        try
        {
            string pwd = _settings.GetMySqlRootPassword();
            string cs = new MySqlConnector.MySqlConnectionStringBuilder
            {
                Server = "127.0.0.1",
                Port = (uint)_settings.Current.MySqlPort,
                UserID = _settings.Current.MySqlRootUser,
                Password = pwd,
                ConnectionTimeout = 3
            }.ConnectionString;

            await using var conn = new MySqlConnector.MySqlConnection(cs);
            await conn.OpenAsync(ct);
            string escaped = pwd.Replace("'", "''");
            string sql = $@"
CREATE USER IF NOT EXISTS 'root'@'::1' IDENTIFIED WITH caching_sha2_password BY '{escaped}';
ALTER USER 'root'@'::1' IDENTIFIED WITH caching_sha2_password BY '{escaped}';
GRANT ALL PRIVILEGES ON *.* TO 'root'@'::1' WITH GRANT OPTION;
FLUSH PRIVILEGES;";
            await using var cmd = new MySqlConnector.MySqlCommand(sql, conn);
            await cmd.ExecuteNonQueryAsync(ct);
            await File.WriteAllTextAsync(ipv6Marker, DateTime.UtcNow.ToString("O"), ct);
        }
        catch (Exception ex)
        {
            _logger.Warn($"IPv6 loopback MySQL grant skipped: {ex.Message}");
        }
    }

    private static int GetFreeEphemeralPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private async Task<bool> PingMySqlAsync(string password, int port, CancellationToken ct)
    {
        try
        {
            var cnf = await WriteTempClientDefaultsAsync(password, ct);
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = _paths.MySqlAdminExe,
                    Arguments = $"--defaults-extra-file=\"{cnf}\" --host=127.0.0.1 --port={port} --connect-timeout=2 ping",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using var p = Process.Start(psi);
                if (p == null) return false;
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
                try { await p.WaitForExitAsync(timeoutCts.Token); }
                catch { try { if (!p.HasExited) p.Kill(); } catch { } return false; }
                return p.ExitCode == 0;
            }
            finally
            {
                if (File.Exists(cnf)) File.Delete(cnf);
            }
        }
        catch { return false; }
    }

    private async Task ShutdownMySqlWithAdminAsync(string password, int port, CancellationToken ct)
    {
        var cnf = await WriteTempClientDefaultsAsync(password, ct);
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _paths.MySqlAdminExe,
                Arguments = $"--defaults-extra-file=\"{cnf}\" --host=127.0.0.1 --port={port} --connect-timeout=3 shutdown",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p != null)
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));
                try { await p.WaitForExitAsync(timeoutCts.Token); }
                catch { try { if (!p.HasExited) p.Kill(); } catch { } }
            }
        }
        finally
        {
            if (File.Exists(cnf)) File.Delete(cnf);
        }
    }

    public async Task<string> WriteTempClientDefaultsAsync(string password, CancellationToken ct = default)
    {
        string path = Path.Combine(_paths.TempDir, $"my_cli_{Guid.NewGuid():N}.cnf");
        string escaped = password.Replace("\\", "\\\\").Replace("\"", "\\\"");
        string content = $"[client]\nuser={_settings.Current.MySqlRootUser}\npassword=\"{escaped}\"\n";
        await File.WriteAllTextAsync(path, content, new UTF8Encoding(false), ct);
        return path;
    }

    public void EnsureDefaultHtdocs()
    {
        string indexPhp = Path.Combine(_paths.HtdocsDir, "index.php");
        string indexHtml = Path.Combine(_paths.HtdocsDir, "index.html");
        if (File.Exists(indexPhp) || File.Exists(indexHtml))
            return;

        const string html = """
<?php
declare(strict_types=1);
session_start();
$_SESSION['localserver_visits'] = ($_SESSION['localserver_visits'] ?? 0) + 1;

$phpVersion = PHP_VERSION;
$serverSoftware = $_SERVER['SERVER_SOFTWARE'] ?? 'Apache';
$requiredExts = ['mysqli', 'pdo_mysql', 'mbstring', 'openssl', 'curl', 'gd', 'zip', 'fileinfo', 'intl', 'sodium', 'session', 'Zend OPcache'];
$mysqlStatus = 'Not tested';
$mysqlVersion = '—';

if (extension_loaded('pdo_mysql')) {
    try {
        // Basic TCP check only; credentials are managed inside your apps or phpMyAdmin
        $sock = @fsockopen('127.0.0.1', 3306, $errno, $errstr, 0.5);
        if ($sock) {
            $mysqlStatus = 'Reachable on 127.0.0.1:3306';
            fclose($sock);
        } else {
            $mysqlStatus = 'Offline / Custom Port';
        }
    } catch (Throwable $e) {
        $mysqlStatus = 'Error: ' . $e->getMessage();
    }
}
?>
<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1.0">
    <title>LocalServer Dashboard</title>
    <style>
        :root { --bg:#0f172a; --card:#1e293b; --text:#f8fafc; --muted:#94a3b8; --accent:#3b82f6; --green:#22c55e; --border:#334155; }
        body { margin:0; font-family:'Segoe UI',system-ui,sans-serif; background:var(--bg); color:var(--text); padding:40px 24px; }
        .wrap { max-width:960px; margin:0 auto; }
        .hero { background:linear-gradient(135deg,#1e293b,#0f172a); border:1px solid var(--border); border-radius:16px; padding:28px; margin-bottom:24px; }
        .badge { display:inline-block; background:rgba(34,197,94,.15); color:var(--green); border:1px solid rgba(34,197,94,.4); padding:4px 12px; border-radius:999px; font-size:13px; font-weight:600; }
        h1 { margin:12px 0 8px; font-size:28px; }
        p { color:var(--muted); margin:0 0 18px; }
        .actions { display:flex; gap:12px; flex-wrap:wrap; }
        .btn { background:var(--accent); color:#fff; text-decoration:none; padding:10px 18px; border-radius:8px; font-weight:600; font-size:14px; }
        .btn.sec { background:#334155; }
        .grid { display:grid; grid-template-columns:repeat(auto-fit,minmax(260px,1fr)); gap:16px; margin-bottom:24px; }
        .card { background:var(--card); border:1px solid var(--border); border-radius:12px; padding:18px; }
        .label { font-size:12px; color:var(--muted); text-transform:uppercase; letter-spacing:.05em; }
        .val { font-size:18px; font-weight:600; margin-top:6px; }
        .exts { display:flex; flex-wrap:wrap; gap:8px; margin-top:12px; }
        .ext { padding:4px 10px; border-radius:6px; font-size:12px; border:1px solid var(--border); background:#0f172a; }
        .ext.ok { border-color:rgba(34,197,94,.45); color:#86efac; }
        .ext.miss { border-color:rgba(239,68,68,.5); color:#fca5a5; }
    </style>
</head>
<body>
<div class="wrap">
    <div class="hero">
        <span class="badge">LocalServer Ready</span>
        <h1>Windows Local Server Manager</h1>
        <p>Apache HTTP Server + PHP <?= htmlspecialchars($phpVersion) ?> + MySQL Community Server + phpMyAdmin</p>
        <div class="actions">
            <a class="btn" href="/phpmyadmin/">Open phpMyAdmin</a>
            <a class="btn sec" href="?phpinfo=1">View phpinfo()</a>
        </div>
    </div>
    <?php if (isset($_GET['phpinfo'])): ?>
        <div class="card" style="overflow:auto;background:#fff;color:#111;">
            <?php phpinfo(); ?>
        </div>
    <?php else: ?>
    <div class="grid">
        <div class="card"><div class="label">Web Server</div><div class="val"><?= htmlspecialchars($serverSoftware) ?></div></div>
        <div class="card"><div class="label">PHP Runtime</div><div class="val">PHP <?= htmlspecialchars($phpVersion) ?></div></div>
        <div class="card"><div class="label">Session Counter</div><div class="val">Visits: <?= (int)$_SESSION['localserver_visits'] ?></div></div>
        <div class="card"><div class="label">MySQL Status</div><div class="val"><?= htmlspecialchars($mysqlStatus) ?></div></div>
    </div>
    <div class="card">
        <div class="label">Loaded PHP Extensions</div>
        <div class="exts">
            <?php foreach ($requiredExts as $ext): $loaded = extension_loaded($ext); ?>
                <span class="ext <?= $loaded ? 'ok' : 'miss' ?>"><?= htmlspecialchars($ext) ?>: <?= $loaded ? 'ON' : 'OFF' ?></span>
            <?php endforeach; ?>
        </div>
    </div>
    <?php endif; ?>
</div>
</body>
</html>
""";
        File.WriteAllText(indexPhp, html, new UTF8Encoding(false));
    }
}
