using System;
using System.IO;

namespace LocalServer.Services;

public sealed class PathService
{
    public string RootDir { get; }
    public string ApacheDir => Path.Combine(RootDir, "apache");
    public string ApacheBinDir => Path.Combine(ApacheDir, "bin");
    public string ApacheExe => Path.Combine(ApacheBinDir, "httpd.exe");
    public string ApacheConfDir => Path.Combine(ApacheDir, "conf");
    public string HttpdConf => Path.Combine(ApacheConfDir, "httpd.conf");
    public string HttpdVhostsConf => Path.Combine(ApacheConfDir, "extra", "httpd-vhosts.conf");
    public string HttpdSslConf => Path.Combine(ApacheConfDir, "extra", "httpd-ssl.conf");

    public string PhpDir => Path.Combine(RootDir, "php");
    public string PhpVersionsDir => Path.Combine(RootDir, "php-versions");
    public string PhpExe => Path.Combine(PhpDir, "php.exe");
    public string PhpIni => Path.Combine(PhpDir, "php.ini");
    public string PhpExtDir => Path.Combine(PhpDir, "ext");
    public string PhpApacheModule => Path.Combine(PhpDir, "php8apache2_4.dll");

    public string MySqlDir => Path.Combine(RootDir, "mysql");
    public string MySqlBinDir => Path.Combine(MySqlDir, "bin");
    public string MySqlExe => Path.Combine(MySqlBinDir, "mysqld.exe");
    public string MySqlClientExe => Path.Combine(MySqlBinDir, "mysql.exe");
    public string MySqlAdminExe => Path.Combine(MySqlBinDir, "mysqladmin.exe");
    public string MySqlDumpExe => Path.Combine(MySqlBinDir, "mysqldump.exe");
    public string MyIni => Path.Combine(MySqlDir, "my.ini");

    private string? _customHtdocsDir;

    public string PhpMyAdminDir => Path.Combine(RootDir, "phpmyadmin");
    public string PhpMyAdminConfig => Path.Combine(PhpMyAdminDir, "config.inc.php");

    public string HtdocsDir => !string.IsNullOrWhiteSpace(_customHtdocsDir)
        ? _customHtdocsDir
        : Path.Combine(RootDir, "htdocs");

    public void SetCustomHtdocsDir(string? relativeOrAbsolute)
    {
        if (string.IsNullOrWhiteSpace(relativeOrAbsolute))
        {
            _customHtdocsDir = null;
            return;
        }
        _customHtdocsDir = Path.IsPathRooted(relativeOrAbsolute)
            ? relativeOrAbsolute
            : Path.GetFullPath(Path.Combine(RootDir, relativeOrAbsolute));
    }
    public string DataDir => Path.Combine(RootDir, "data");
    public string MySqlDataDir => Path.Combine(DataDir, "mysql");
    public string ConfigDir => Path.Combine(RootDir, "config");
    public string ConfigBackupsDir => Path.Combine(ConfigDir, "backups");
    public string SslDir => Path.Combine(ConfigDir, "ssl");
    public string LogsDir => Path.Combine(RootDir, "logs");
    public string TempDir => Path.Combine(RootDir, "temp");
    public string SessionsDir => Path.Combine(TempDir, "sessions");
    public string PhpMyAdminTempDir => Path.Combine(TempDir, "phpmyadmin");
    public string BackupsDir => Path.Combine(RootDir, "backups");
    public string ToolsDir => Path.Combine(RootDir, "tools");
    public string CloudflaredExe => Path.Combine(ToolsDir, "cloudflared.exe");
    public string SettingsFile => Path.Combine(RootDir, "settings.json");

    public string ApacheErrorLog => Path.Combine(LogsDir, "apache_error.log");
    public string ApacheAccessLog => Path.Combine(LogsDir, "apache_access.log");
    public string MySqlErrorLog => Path.Combine(LogsDir, "mysql_error.log");
    public string PhpErrorLog => Path.Combine(LogsDir, "php_errors.log");
    public string AppLog => Path.Combine(LogsDir, "app.log");
    public string PidStateFile => Path.Combine(TempDir, "runtime_pids.json");

    public PathService()
    {
        RootDir = ResolveRootDirectory();
    }

    private static string ResolveRootDirectory()
    {
        var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (LooksLikeServerRoot(baseDir))
            return baseDir;

        var current = new DirectoryInfo(baseDir);
        for (int i = 0; i < 6 && current != null; i++)
        {
            if (LooksLikeServerRoot(current.FullName))
                return current.FullName;
            current = current.Parent;
        }
        return baseDir;
    }

    private static bool LooksLikeServerRoot(string dir) =>
        Directory.Exists(Path.Combine(dir, "apache")) ||
        Directory.Exists(Path.Combine(dir, "mysql")) ||
        Directory.Exists(Path.Combine(dir, "php")) ||
        File.Exists(Path.Combine(dir, "settings.json"));

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(HtdocsDir);
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(MySqlDataDir);
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(ConfigBackupsDir);
        Directory.CreateDirectory(SslDir);
        Directory.CreateDirectory(LogsDir);
        Directory.CreateDirectory(TempDir);
        Directory.CreateDirectory(SessionsDir);
        Directory.CreateDirectory(Path.Combine(TempDir, "opcache"));
        Directory.CreateDirectory(PhpMyAdminTempDir);
        Directory.CreateDirectory(BackupsDir);
        Directory.CreateDirectory(ToolsDir);
        Directory.CreateDirectory(PhpVersionsDir);
    }

    public string ResolveDocumentRoot(string relativeOrAbsolute)
    {
        if (string.IsNullOrWhiteSpace(relativeOrAbsolute))
            return HtdocsDir;
        return Path.IsPathRooted(relativeOrAbsolute)
            ? relativeOrAbsolute
            : Path.GetFullPath(Path.Combine(RootDir, relativeOrAbsolute));
    }

    public static string ToUnixPath(string path) => path.Replace('\\', '/');
}
