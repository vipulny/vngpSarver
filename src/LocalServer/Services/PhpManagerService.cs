using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LocalServer.Models;

namespace LocalServer.Services;

public sealed class PhpManagerService
{
    private readonly PathService _paths;
    private readonly SettingsService _settings;
    private readonly ServerInitializerService _initializer;
    private readonly ProcessManagerService _processManager;
    private readonly AppLogger _logger;

    private static readonly (string Name, string File, bool Zend, string Desc)[] KnownExtensions =
    {
        ("mysqli", "php_mysqli.dll", false, "MySQL Improved Extension"),
        ("pdo_mysql", "php_pdo_mysql.dll", false, "PDO driver for MySQL"),
        ("mbstring", "php_mbstring.dll", false, "Multibyte String support"),
        ("openssl", "php_openssl.dll", false, "OpenSSL encryption & HTTPS streams"),
        ("curl", "php_curl.dll", false, "cURL HTTP client library"),
        ("gd", "php_gd.dll", false, "Image creation & manipulation"),
        ("zip", "php_zip.dll", false, "ZIP archive read/write"),
        ("fileinfo", "php_fileinfo.dll", false, "File MIME type detection"),
        ("intl", "php_intl.dll", false, "Internationalization (ICU)"),
        ("sodium", "php_sodium.dll", false, "Modern cryptography (libsodium)"),
        ("opcache", "php_opcache.dll", true, "Zend OPcache bytecode caching"),
        ("exif", "php_exif.dll", false, "Image EXIF metadata"),
        ("sockets", "php_sockets.dll", false, "Low-level socket communication"),
        ("soap", "php_soap.dll", false, "SOAP protocol client/server"),
        ("xsl", "php_xsl.dll", false, "XSL transformations"),
        ("ftp", "php_ftp.dll", false, "FTP client functions"),
        ("bz2", "php_bz2.dll", false, "Bzip2 compression"),
        ("gettext", "php_gettext.dll", false, "GNU Gettext localization")
    };

    public PhpManagerService(
        PathService paths,
        SettingsService settings,
        ServerInitializerService initializer,
        ProcessManagerService processManager,
        AppLogger logger)
    {
        _paths = paths;
        _settings = settings;
        _initializer = initializer;
        _processManager = processManager;
        _logger = logger;
    }

    public List<string> GetAvailableVersions()
    {
        var versions = new List<string>();
        if (Directory.Exists(_paths.PhpVersionsDir))
        {
            foreach (var dir in Directory.GetDirectories(_paths.PhpVersionsDir))
            {
                if (File.Exists(Path.Combine(dir, "php.exe")))
                    versions.Add(Path.GetFileName(dir));
            }
        }
        if (versions.Count == 0 && File.Exists(_paths.PhpExe))
        {
            versions.Add(_settings.Current.ActivePhpVersion);
        }
        return versions.OrderByDescending(v => v).ToList();
    }

    public async Task<OperationResult> SwitchPhpVersionAsync(string version, CancellationToken ct = default)
    {
        string sourceDir = Path.Combine(_paths.PhpVersionsDir, version);
        if (!Directory.Exists(sourceDir) || !File.Exists(Path.Combine(sourceDir, "php.exe")))
            return OperationResult.Fail($"PHP version '{version}' is not installed in php-versions/{version}.");

        bool wasApacheRunning = _processManager.GetApacheProcesses().Count > 0;
        if (wasApacheRunning)
        {
            var stopRes = await _processManager.StopApacheAsync(ct);
            if (!stopRes.Success) return stopRes;
        }

        try
        {
            // Preserve existing enabled extensions from current php.ini if present
            var prevEnabled = File.Exists(_paths.PhpIni)
                ? GetExtensions().Where(e => e.IsEnabled).Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            await Task.Run(() =>
            {
                if (Directory.Exists(_paths.PhpDir))
                    Directory.Delete(_paths.PhpDir, recursive: true);
                CopyDirectory(sourceDir, _paths.PhpDir);
            }, ct);

            _settings.Current.ActivePhpVersion = version;
            _settings.Save();

            _initializer.EnsurePhpIni(forceOverwrite: true);
            if (prevEnabled.Count > 0)
            {
                foreach (var ext in GetExtensions())
                {
                    bool shouldEnable = prevEnabled.Contains(ext.Name);
                    if (ext.IsEnabled != shouldEnable && ext.IsAvailable)
                        SetExtensionState(ext.Name, shouldEnable);
                }
            }

            _initializer.EnsureApacheConfigs(forceOverwrite: true);
            _logger.Info($"Switched active PHP version to {version}.");

            if (wasApacheRunning)
            {
                var startRes = await _processManager.StartApacheAsync(ct);
                if (!startRes.Success)
                    return OperationResult.Fail($"Switched to PHP {version}, but Apache restart failed: {startRes.Message}");
            }

            return OperationResult.Ok($"Switched active PHP version to {version}.");
        }
        catch (Exception ex)
        {
            _logger.Error("Failed switching PHP version", ex);
            return OperationResult.Fail($"PHP switch failed: {ex.Message}");
        }
    }

    public List<PhpExtensionItem> GetExtensions()
    {
        var items = new List<PhpExtensionItem>();
        string iniContent = File.Exists(_paths.PhpIni) ? File.ReadAllText(_paths.PhpIni) : string.Empty;

        items.Add(new PhpExtensionItem
        {
            Name = "session",
            FileName = "(built-in)",
            IsBuiltIn = true,
            IsEnabled = true,
            IsAvailable = true,
            Description = "PHP Session handling (built-in on Windows)"
        });

        foreach (var (name, file, zend, desc) in KnownExtensions)
        {
            bool available = File.Exists(Path.Combine(_paths.PhpExtDir, file));
            bool enabled = IsExtensionEnabledInIni(iniContent, name, file, zend);
            items.Add(new PhpExtensionItem
            {
                Name = name,
                FileName = file,
                IsZendExtension = zend,
                IsEnabled = enabled,
                IsAvailable = available,
                Description = desc
            });
        }
        return items;
    }

    public OperationResult SetExtensionState(string extensionName, bool enable)
    {
        if (!File.Exists(_paths.PhpIni))
            return OperationResult.Fail("php.ini not found.");

        var meta = KnownExtensions.FirstOrDefault(k => k.Name.Equals(extensionName, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(meta.Name))
            return OperationResult.Fail($"Unknown extension '{extensionName}'.");

        var lines = File.ReadAllLines(_paths.PhpIni).ToList();
        string targetLine = meta.Zend
            ? $"zend_extension=\"{PathService.ToUnixPath(_paths.PhpExtDir)}/{meta.File}\""
            : $"extension={meta.Name}";

        bool found = false;
        for (int i = 0; i < lines.Count; i++)
        {
            string t = lines[i].Trim();
            string uncommented = t.TrimStart(';').Trim();
            bool matches = meta.Zend
                ? uncommented.StartsWith("zend_extension", StringComparison.OrdinalIgnoreCase) && uncommented.Contains(meta.File, StringComparison.OrdinalIgnoreCase)
                : Regex.IsMatch(uncommented, $@"^extension\s*=\s*""?(?:php_)?{Regex.Escape(meta.Name)}(?:\.dll)?""?$", RegexOptions.IgnoreCase);

            if (matches)
            {
                lines[i] = enable ? targetLine : $";{targetLine}";
                found = true;
                break;
            }
        }

        if (!found && enable)
        {
            lines.Add(targetLine);
        }

        File.WriteAllLines(_paths.PhpIni, lines, new UTF8Encoding(false));
        _logger.Info($"{(enable ? "Enabled" : "Disabled")} PHP extension '{extensionName}'.");
        return OperationResult.Ok($"{(enable ? "Enabled" : "Disabled")} {extensionName}. Restart Apache to apply.");
    }

    public async Task<string> GetPhpInfoTextAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_paths.PhpExe))
            return "php.exe not found.";

        var psi = new ProcessStartInfo
        {
            FileName = _paths.PhpExe,
            Arguments = $"-c \"{_paths.PhpIni}\" -i",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi);
        if (proc == null) return "Failed to run php -i.";
        var outText = await proc.StandardOutput.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return outText;
    }

    private static bool IsExtensionEnabledInIni(string ini, string name, string dllName, bool isZend)
    {
        foreach (var raw in ini.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.StartsWith(';')) continue;
            if (isZend)
            {
                if (line.StartsWith("zend_extension", StringComparison.OrdinalIgnoreCase) &&
                    line.Contains(dllName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            else
            {
                if (Regex.IsMatch(line, $@"^extension\s*=\s*""?(?:php_)?{Regex.Escape(name)}(?:\.dll)?""?(\s*;.*)?$", RegexOptions.IgnoreCase))
                    return true;
            }
        }
        return false;
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destDir, Path.GetFileName(dir)));
        }
    }
}
