using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LocalServer.Models;
using MySqlConnector;

namespace LocalServer.Services;

public sealed class DatabaseBackupSecurityService
{
    private readonly PathService _paths;
    private readonly SettingsService _settings;
    private readonly ServerInitializerService _initializer;
    private readonly AppLogger _logger;

    private static readonly HashSet<string> SystemSchemas = new(StringComparer.OrdinalIgnoreCase)
    {
        "information_schema", "performance_schema", "mysql", "sys"
    };

    public DatabaseBackupSecurityService(
        PathService paths,
        SettingsService settings,
        ServerInitializerService initializer,
        AppLogger logger)
    {
        _paths = paths;
        _settings = settings;
        _initializer = initializer;
        _logger = logger;
    }

    private string BuildConnectionString() => new MySqlConnectionStringBuilder
    {
        Server = "127.0.0.1",
        Port = (uint)_settings.Current.MySqlPort,
        UserID = _settings.Current.MySqlRootUser,
        Password = _settings.GetMySqlRootPassword(),
        ConnectionTimeout = 3
    }.ConnectionString;

    public async Task<List<string>> ListDatabasesAsync(CancellationToken ct = default)
    {
        var list = new List<string>();
        try
        {
            await using var conn = new MySqlConnection(BuildConnectionString());
            await conn.OpenAsync(ct);
            await using var cmd = new MySqlCommand("SHOW DATABASES", conn);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var db = r.GetString(0);
                if (!SystemSchemas.Contains(db))
                    list.Add(db);
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Unable to list databases: {ex.Message}");
        }
        return list;
    }

    public async Task<OperationResult> ChangeMySqlRootPasswordAsync(string newPassword, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(newPassword))
            return OperationResult.Fail("Password cannot be empty.");

        try
        {
            await using var conn = new MySqlConnection(BuildConnectionString());
            await conn.OpenAsync(ct);

            string escaped = newPassword.Replace("'", "''");
            string sql = $@"
ALTER USER 'root'@'localhost' IDENTIFIED WITH caching_sha2_password BY '{escaped}';
CREATE USER IF NOT EXISTS 'root'@'127.0.0.1' IDENTIFIED WITH caching_sha2_password BY '{escaped}';
ALTER USER 'root'@'127.0.0.1' IDENTIFIED WITH caching_sha2_password BY '{escaped}';
CREATE USER IF NOT EXISTS 'root'@'::1' IDENTIFIED WITH caching_sha2_password BY '{escaped}';
ALTER USER 'root'@'::1' IDENTIFIED WITH caching_sha2_password BY '{escaped}';
GRANT ALL PRIVILEGES ON *.* TO 'root'@'::1' WITH GRANT OPTION;
FLUSH PRIVILEGES;";
            await using var cmd = new MySqlCommand(sql, conn);
            await cmd.ExecuteNonQueryAsync(ct);

            _settings.SetMySqlRootPassword(newPassword, save: false);
            _settings.UpsertEnvironmentVariable("BILLCRAFT_ACCOUNT_DB_PASS", newPassword, "MySQL password (account_db_config.php)", save: true);
            _initializer.EnsureApacheConfigs(forceOverwrite: true);
            _logger.Info("MySQL root password updated successfully.");
            return OperationResult.Ok("MySQL root password changed & synced to Env Variables.");
        }
        catch (Exception ex)
        {
            _logger.Error("Failed changing MySQL root password", ex);
            return OperationResult.Fail($"Password update failed (ensure MySQL is running): {ex.Message}");
        }
    }

    public async Task<OperationResult> BackupDatabaseAsync(string databaseName, CancellationToken ct = default)
    {
        if (!File.Exists(_paths.MySqlDumpExe))
            return OperationResult.Fail("mysqldump.exe not found.");

        Directory.CreateDirectory(_paths.BackupsDir);
        bool allDatabases = string.IsNullOrWhiteSpace(databaseName) || databaseName == "--all-databases";
        string safeName = allDatabases ? "all_databases" : databaseName.Replace(" ", "_");
        string outFile = Path.Combine(_paths.BackupsDir, $"{safeName}_{DateTime.Now:yyyyMMdd_HHmmss}.sql");

        string cnf = await _initializer.WriteTempClientDefaultsAsync(_settings.GetMySqlRootPassword(), ct);
        try
        {
            string dbArg = allDatabases ? "--all-databases" : $"\"{databaseName}\"";
            var psi = new ProcessStartInfo
            {
                FileName = _paths.MySqlDumpExe,
                Arguments = $"--defaults-extra-file=\"{cnf}\" --host=127.0.0.1 --port={_settings.Current.MySqlPort} --single-transaction --routines --triggers {dbArg}",
                WorkingDirectory = _paths.MySqlBinDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };

            using var proc = Process.Start(psi);
            if (proc == null) return OperationResult.Fail("Failed to launch mysqldump.exe.");

            var dumpTask = proc.StandardOutput.ReadToEndAsync(ct);
            var errTask = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);

            if (proc.ExitCode != 0)
            {
                string err = await errTask;
                return OperationResult.Fail($"Backup failed: {err}");
            }

            await File.WriteAllTextAsync(outFile, await dumpTask, new UTF8Encoding(false), ct);
            _logger.Info($"Database backup created: {Path.GetFileName(outFile)}");
            return OperationResult.Ok($"Backup created: {Path.GetFileName(outFile)}");
        }
        finally
        {
            if (File.Exists(cnf)) File.Delete(cnf);
        }
    }

    public async Task<OperationResult> RestoreBackupAsync(string sqlFilePath, string? targetDatabase = null, CancellationToken ct = default)
    {
        if (!File.Exists(sqlFilePath))
            return OperationResult.Fail("Backup SQL file not found.");
        if (!File.Exists(_paths.MySqlClientExe))
            return OperationResult.Fail("mysql.exe not found.");

        string cnf = await _initializer.WriteTempClientDefaultsAsync(_settings.GetMySqlRootPassword(), ct);
        try
        {
            if (!string.IsNullOrWhiteSpace(targetDatabase))
            {
                await using var conn = new MySqlConnection(BuildConnectionString());
                await conn.OpenAsync(ct);
                await using var cmd = new MySqlCommand($"CREATE DATABASE IF NOT EXISTS `{targetDatabase.Replace("`", "")}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;", conn);
                await cmd.ExecuteNonQueryAsync(ct);
            }

            string dbArg = string.IsNullOrWhiteSpace(targetDatabase) ? "" : $" \"{targetDatabase}\"";
            var psi = new ProcessStartInfo
            {
                FileName = _paths.MySqlClientExe,
                Arguments = $"--defaults-extra-file=\"{cnf}\" --host=127.0.0.1 --port={_settings.Current.MySqlPort}{dbArg}",
                WorkingDirectory = _paths.MySqlBinDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                StandardInputEncoding = Encoding.UTF8
            };

            using var proc = Process.Start(psi);
            if (proc == null) return OperationResult.Fail("Failed to launch mysql.exe.");

            string sqlContent = await File.ReadAllTextAsync(sqlFilePath, Encoding.UTF8, ct);
            await proc.StandardInput.WriteAsync(sqlContent);
            proc.StandardInput.Close();

            string err = await proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);

            if (proc.ExitCode != 0)
                return OperationResult.Fail($"Restore failed: {err}");

            _logger.Info($"Database restored from {Path.GetFileName(sqlFilePath)}");
            return OperationResult.Ok($"Restored backup '{Path.GetFileName(sqlFilePath)}' successfully.");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"Restore error: {ex.Message}");
        }
        finally
        {
            if (File.Exists(cnf)) File.Delete(cnf);
        }
    }

    public List<BackupItem> GetBackups()
    {
        Directory.CreateDirectory(_paths.BackupsDir);
        return Directory.GetFiles(_paths.BackupsDir, "*.sql")
            .Select(f =>
            {
                var fi = new FileInfo(f);
                return new BackupItem
                {
                    FileName = fi.Name,
                    FullPath = fi.FullName,
                    DatabaseName = fi.Name.Split('_')[0],
                    SizeBytes = fi.Length,
                    CreatedLocal = fi.CreationTime
                };
            })
            .OrderByDescending(b => b.CreatedLocal)
            .ToList();
    }

    public List<ProjectItem> GetProjects()
    {
        Directory.CreateDirectory(_paths.HtdocsDir);
        int port = _settings.Current.ApachePort;
        string scheme = _settings.Current.HttpsEnabled ? "https" : "http";
        string portSuffix = (scheme == "http" && port == 80) ? "" : $":{port}";

        return Directory.GetDirectories(_paths.HtdocsDir)
            .Select(d =>
            {
                var di = new DirectoryInfo(d);
                return new ProjectItem
                {
                    Name = di.Name,
                    FolderPath = di.FullName,
                    Url = $"http://localhost{portSuffix}/{Uri.EscapeDataString(di.Name)}/",
                    HasIndex = File.Exists(Path.Combine(d, "index.php")) || File.Exists(Path.Combine(d, "index.html")),
                    LastModified = di.LastWriteTime
                };
            })
            .OrderBy(p => p.Name)
            .ToList();
    }

    public OperationResult CreateProject(string projectName)
    {
        string clean = string.Concat(projectName.Trim().Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_'));
        if (string.IsNullOrWhiteSpace(clean))
            return OperationResult.Fail("Provide a valid alphanumeric project folder name.");

        string dir = Path.Combine(_paths.HtdocsDir, clean);
        if (Directory.Exists(dir))
            return OperationResult.Fail($"Project '{clean}' already exists.");

        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "index.php"),
            $"<?php\nheader('Content-Type: text/html; charset=utf-8');\necho '<h1>Project: {clean}</h1><p>PHP ' . PHP_VERSION . ' running cleanly.</p>';\n");
        File.WriteAllText(Path.Combine(dir, ".htaccess"),
            "Options -Indexes\nRewriteEngine On\n");
        _logger.Info($"Created new project in htdocs/{clean}");
        return OperationResult.Ok($"Project '{clean}' created.");
    }
}
