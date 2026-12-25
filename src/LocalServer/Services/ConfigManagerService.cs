using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LocalServer.Models;

namespace LocalServer.Services;

public sealed class ConfigManagerService
{
    private readonly PathService _paths;
    private readonly ProcessManagerService _processManager;
    private readonly AppLogger _logger;

    public ConfigManagerService(PathService paths, ProcessManagerService processManager, AppLogger logger)
    {
        _paths = paths;
        _processManager = processManager;
        _logger = logger;
    }

    public List<ManagedConfigFile> GetManagedFiles() => new()
    {
        new() { Key = "httpd", DisplayName = "Apache (httpd.conf)", FilePath = _paths.HttpdConf, Description = "Main Apache HTTP Server configuration" },
        new() { Key = "vhosts", DisplayName = "Virtual Hosts (httpd-vhosts.conf)", FilePath = _paths.HttpdVhostsConf, Description = "Local domain & virtual host definitions" },
        new() { Key = "php", DisplayName = "PHP (php.ini)", FilePath = _paths.PhpIni, Description = "PHP runtime, extensions, uploads & session configuration" },
        new() { Key = "mysql", DisplayName = "MySQL (my.ini)", FilePath = _paths.MyIni, Description = "MySQL Community Server configuration" },
        new() { Key = "pma", DisplayName = "phpMyAdmin (config.inc.php)", FilePath = _paths.PhpMyAdminConfig, Description = "phpMyAdmin connection & authentication settings" }
    };

    public string ReadConfig(ManagedConfigFile file)
    {
        return File.Exists(file.FilePath) ? File.ReadAllText(file.FilePath, Encoding.UTF8) : string.Empty;
    }

    public async Task<OperationResult> SaveAndValidateAsync(ManagedConfigFile file, string newContent, CancellationToken ct = default)
    {
        Directory.CreateDirectory(_paths.ConfigBackupsDir);
        string? previousContent = File.Exists(file.FilePath) ? await File.ReadAllTextAsync(file.FilePath, ct) : null;
        string backupPath = CreateBackupFile(file, previousContent);

        try
        {
            if ((file.Key == "httpd" || file.Key == "vhosts") &&
                !newContent.Contains("# LocalServer User Customized", StringComparison.Ordinal))
            {
                newContent = "# LocalServer User Customized\n" + newContent;
            }
            await File.WriteAllTextAsync(file.FilePath, newContent, new UTF8Encoding(false), ct);
            var validation = await ValidateAsync(file.Key, file.FilePath, ct);
            if (!validation.IsValid)
            {
                if (previousContent != null)
                {
                    await File.WriteAllTextAsync(file.FilePath, previousContent, new UTF8Encoding(false), ct);
                }
                return OperationResult.Fail($"Validation failed (changes rolled back):\n{validation.Message}");
            }

            _logger.Info($"Updated and validated {file.DisplayName}. Backup saved at {Path.GetFileName(backupPath)}");
            return OperationResult.Ok($"{file.DisplayName} validated and saved successfully.");
        }
        catch (Exception ex)
        {
            if (previousContent != null)
            {
                await File.WriteAllTextAsync(file.FilePath, previousContent, new UTF8Encoding(false), ct);
            }
            return OperationResult.Fail($"Save error (restored previous file): {ex.Message}");
        }
    }

    public OperationResult RestoreLatestBackup(ManagedConfigFile file)
    {
        try
        {
            if (!Directory.Exists(_paths.ConfigBackupsDir))
                return OperationResult.Fail("No backups directory found.");

            string prefix = Path.GetFileName(file.FilePath) + ".";
            var latest = Directory.GetFiles(_paths.ConfigBackupsDir, prefix + "*.bak")
                .OrderByDescending(File.GetCreationTimeUtc)
                .FirstOrDefault();

            if (latest == null)
                return OperationResult.Fail($"No backup found for {file.DisplayName}.");

            File.Copy(latest, file.FilePath, overwrite: true);
            _logger.Info($"Restored {file.DisplayName} from backup {Path.GetFileName(latest)}.");
            return OperationResult.Ok($"Restored previous working configuration from {Path.GetFileName(latest)}.");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"Restore failed: {ex.Message}");
        }
    }

    private string CreateBackupFile(ManagedConfigFile file, string? content)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string bakPath = Path.Combine(_paths.ConfigBackupsDir, $"{Path.GetFileName(file.FilePath)}.{stamp}.bak");
        if (content != null)
            File.WriteAllText(bakPath, content, new UTF8Encoding(false));
        return bakPath;
    }

    private async Task<ConfigValidationResult> ValidateAsync(string key, string path, CancellationToken ct)
    {
        return key switch
        {
            "httpd" or "vhosts" => await _processManager.ValidateApacheConfigAsync(ct),
            "mysql" => await _processManager.ValidateMySqlConfigAsync(ct),
            "pma" => await ValidatePhpSyntaxAsync(path, ct),
            "php" => ValidatePhpIni(path),
            _ => new ConfigValidationResult { IsValid = true, Message = "OK" }
        };
    }

    private async Task<ConfigValidationResult> ValidatePhpSyntaxAsync(string filePath, CancellationToken ct)
    {
        if (!File.Exists(_paths.PhpExe))
            return new ConfigValidationResult { IsValid = true, Message = "PHP CLI unavailable; skipped lint." };

        var psi = new ProcessStartInfo
        {
            FileName = _paths.PhpExe,
            Arguments = $"-l \"{filePath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi);
        if (proc == null)
            return new ConfigValidationResult { IsValid = false, Message = "Unable to run php -l." };
        var stdout = await proc.StandardOutput.ReadToEndAsync(ct);
        var stderr = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return new ConfigValidationResult
        {
            IsValid = proc.ExitCode == 0,
            Message = string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : $"{stdout}\n{stderr}".Trim()
        };
    }

    private ConfigValidationResult ValidatePhpIni(string iniPath)
    {
        var lines = File.ReadAllLines(iniPath);
        int lineNum = 0;
        foreach (var raw in lines)
        {
            lineNum++;
            var line = raw.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith(';') || line.StartsWith('#'))
                continue;
            if (line.StartsWith('['))
            {
                if (!line.EndsWith(']'))
                    return new ConfigValidationResult { IsValid = false, Message = $"Line {lineNum}: Unclosed INI section header '{line}'." };
                continue;
            }
            if (!line.Contains('='))
                return new ConfigValidationResult { IsValid = false, Message = $"Line {lineNum}: Expected key = value syntax, found '{line}'." };
        }
        return new ConfigValidationResult { IsValid = true, Message = "php.ini syntax valid." };
    }
}
