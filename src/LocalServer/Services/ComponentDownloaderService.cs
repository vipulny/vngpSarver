using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LocalServer.Models;

namespace LocalServer.Services;

public sealed class ComponentVersionOption
{
    public string ComponentKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string ShortVersion { get; set; } = string.Empty;
    public string SizeLabel { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public bool IsRecommended { get; set; }
    public string BadgeText => IsRecommended ? "Recommended" : "Available";
}

public sealed class ComponentDownloaderService
{
    private readonly PathService _paths;
    private readonly SettingsService _settings;
    private readonly ServerInitializerService _initializer;
    private readonly AppLogger _logger;
    private readonly Dictionary<string, List<ComponentVersionOption>> _liveCache = new(StringComparer.OrdinalIgnoreCase);
    private const string BrowserUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) vngpServer/1.0";

    private static readonly List<ComponentVersionOption> Catalog = new()
    {
        // Apache HTTP Server
        new ComponentVersionOption
        {
            ComponentKey = "apache",
            DisplayName = "Apache HTTP Server 2.4.66 (VS17 x64)",
            Version = "2.4.66",
            ShortVersion = "2.4",
            SizeLabel = "11.0 MB",
            Url = "https://www.apachelounge.com/download/VS17/binaries/httpd-2.4.66-251206-Win64-VS17.zip",
            IsRecommended = true
        },

        // PHP (Thread Safe x64 for Apache)
        new ComponentVersionOption
        {
            ComponentKey = "php",
            DisplayName = "PHP 8.4 Latest (VS17 TS x64)",
            Version = "8.4-latest",
            ShortVersion = "8.4",
            SizeLabel = "33.9 MB",
            Url = "https://windows.php.net/downloads/releases/latest/php-8.4-Win32-vs17-x64-latest.zip",
            IsRecommended = true
        },
        new ComponentVersionOption
        {
            ComponentKey = "php",
            DisplayName = "PHP 8.4.28 (VS17 TS x64 Archive)",
            Version = "8.4.28",
            ShortVersion = "8.4",
            SizeLabel = "33.9 MB",
            Url = "https://windows.php.net/downloads/releases/archives/php-8.4.28-Win32-vs17-x64.zip"
        },
        new ComponentVersionOption
        {
            ComponentKey = "php",
            DisplayName = "PHP 8.3 Latest (VS16 TS x64)",
            Version = "8.3-latest",
            ShortVersion = "8.3",
            SizeLabel = "32.8 MB",
            Url = "https://windows.php.net/downloads/releases/latest/php-8.3-Win32-vs16-x64-latest.zip"
        },
        new ComponentVersionOption
        {
            ComponentKey = "php",
            DisplayName = "PHP 8.3.37 (VS16 TS x64 Archive)",
            Version = "8.3.37",
            ShortVersion = "8.3",
            SizeLabel = "32.7 MB",
            Url = "https://windows.php.net/downloads/releases/archives/php-8.3.37-Win32-vs16-x64.zip"
        },
        new ComponentVersionOption
        {
            ComponentKey = "php",
            DisplayName = "PHP 8.2 Latest (VS16 TS x64)",
            Version = "8.2-latest",
            ShortVersion = "8.2",
            SizeLabel = "32.4 MB",
            Url = "https://windows.php.net/downloads/releases/latest/php-8.2-Win32-vs16-x64-latest.zip"
        },

        // Original MySQL Community Server
        new ComponentVersionOption
        {
            ComponentKey = "mysql",
            DisplayName = "MySQL Community Server 8.4.0 LTS (x64)",
            Version = "8.4.0",
            ShortVersion = "8.4",
            SizeLabel = "247.0 MB",
            Url = "https://cdn.mysql.com//Downloads/MySQL-8.4/mysql-8.4.0-winx64.zip",
            IsRecommended = true
        },

        // phpMyAdmin
        new ComponentVersionOption
        {
            ComponentKey = "phpmyadmin",
            DisplayName = "phpMyAdmin 5.2.3 (All Languages)",
            Version = "5.2.3",
            ShortVersion = "5.2.3",
            SizeLabel = "15.7 MB",
            Url = "https://files.phpmyadmin.net/phpMyAdmin/5.2.3/phpMyAdmin-5.2.3-all-languages.zip",
            IsRecommended = true
        },
        new ComponentVersionOption
        {
            ComponentKey = "phpmyadmin",
            DisplayName = "phpMyAdmin 5.2.2 (All Languages)",
            Version = "5.2.2",
            ShortVersion = "5.2.2",
            SizeLabel = "15.1 MB",
            Url = "https://files.phpmyadmin.net/phpMyAdmin/5.2.2/phpMyAdmin-5.2.2-all-languages.zip"
        }
    };

    public ComponentDownloaderService(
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

    public List<ComponentVersionOption> GetVersions(string componentKey)
    {
        if (_liveCache.TryGetValue(componentKey, out var cached) && cached.Count > 0)
            return cached.ToList();
        return Catalog.Where(x => string.Equals(x.ComponentKey, componentKey, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public async Task<(List<ComponentVersionOption> Options, bool FromLive, string Message)> RefreshVersionsAsync(
        string componentKey,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        string key = (componentKey ?? string.Empty).Trim().ToLowerInvariant();
        if (!forceRefresh && _liveCache.TryGetValue(key, out var cached) && cached.Count > 0)
            return (cached.ToList(), true, "Showing latest cached versions.");

        var fallback = Catalog.Where(x => string.Equals(x.ComponentKey, key, StringComparison.OrdinalIgnoreCase)).ToList();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUa);

            var live = key switch
            {
                "php" => await FetchLatestPhpVersionsAsync(http, ct),
                "phpmyadmin" => await FetchLatestPhpMyAdminVersionsAsync(http, ct),
                "apache" => await FetchLatestApacheVersionsAsync(http, ct),
                "mysql" => await FetchLatestMySqlVersionsAsync(http, ct),
                _ => new List<ComponentVersionOption>()
            };

            if (live.Count > 0)
            {
                // Merge live items first, then any fallback items with distinct URLs
                var merged = new List<ComponentVersionOption>(live);
                foreach (var f in fallback)
                {
                    if (!merged.Any(x => string.Equals(x.Url, f.Url, StringComparison.OrdinalIgnoreCase)))
                        merged.Add(f);
                }
                _liveCache[key] = merged;
                return (merged, true, $"Live check complete: {live.Count} latest version(s) found from official source.");
            }
            return (fallback, false, "No new versions detected; showing built-in list.");
        }
        catch (Exception ex)
        {
            _logger.Warn($"Live version check failed for {key}: {ex.Message}");
            return (fallback, false, "Offline or server unavailable — showing built-in version list.");
        }
    }

    private static async Task<List<ComponentVersionOption>> FetchLatestPhpVersionsAsync(HttpClient http, CancellationToken ct)
    {
        var result = new List<ComponentVersionOption>();
        string json = await http.GetStringAsync("https://windows.php.net/downloads/releases/releases.json", ct);
        using var doc = JsonDocument.Parse(json);

        var branches = doc.RootElement.EnumerateObject()
            .OrderByDescending(p => Version.TryParse(p.Name + ".0", out var v) ? v : new Version(0, 0))
            .Where(p => p.Name.StartsWith("8.", StringComparison.Ordinal))
            .Take(5)
            .ToList();

        bool first = true;
        foreach (var branch in branches)
        {
            var obj = branch.Value;
            string fullVer = obj.TryGetProperty("version", out var vEl) ? vEl.GetString() ?? branch.Name : branch.Name;

            JsonProperty? tsProp = null;
            foreach (var p in obj.EnumerateObject())
            {
                if (p.Name.StartsWith("ts-vs", StringComparison.OrdinalIgnoreCase) &&
                    p.Name.EndsWith("-x64", StringComparison.OrdinalIgnoreCase))
                {
                    tsProp = p;
                    break;
                }
            }
            if (tsProp == null || tsProp.Value.Value.ValueKind == JsonValueKind.Undefined)
                continue;

            if (!tsProp.Value.Value.TryGetProperty("zip", out var zipObj))
                continue;

            string? path = zipObj.TryGetProperty("path", out var pEl) ? pEl.GetString() : null;
            string size = zipObj.TryGetProperty("size", out var sEl) ? sEl.GetString() ?? "ZIP" : "ZIP";
            if (string.IsNullOrWhiteSpace(path)) continue;

            string vsTag = tsProp.Value.Name.Split('-').ElementAtOrDefault(1)?.ToUpperInvariant() ?? "VS17";
            result.Add(new ComponentVersionOption
            {
                ComponentKey = "php",
                DisplayName = $"PHP {fullVer} ({vsTag} TS x64 · Live)",
                Version = fullVer,
                ShortVersion = branch.Name,
                SizeLabel = size,
                Url = $"https://windows.php.net/downloads/releases/{path.TrimStart('/')}",
                IsRecommended = first
            });
            first = false;
        }
        return result;
    }

    private static async Task<List<ComponentVersionOption>> FetchLatestPhpMyAdminVersionsAsync(HttpClient http, CancellationToken ct)
    {
        var result = new List<ComponentVersionOption>();
        string json = await http.GetStringAsync("https://www.phpmyadmin.net/home_page/version.json", ct);
        using var doc = JsonDocument.Parse(json);
        string? ver = doc.RootElement.TryGetProperty("version", out var vEl) ? vEl.GetString() : null;
        string? date = doc.RootElement.TryGetProperty("date", out var dEl) ? dEl.GetString() : null;
        if (!string.IsNullOrWhiteSpace(ver))
        {
            string url = $"https://files.phpmyadmin.net/phpMyAdmin/{ver}/phpMyAdmin-{ver}-all-languages.zip";
            string sizeLabel = await TryGetRemoteSizeLabelAsync(http, url, ct) ?? "~15–16 MB";
            result.Add(new ComponentVersionOption
            {
                ComponentKey = "phpmyadmin",
                DisplayName = $"phpMyAdmin {ver} (Latest{(string.IsNullOrWhiteSpace(date) ? "" : $" · {date}")})",
                Version = ver,
                ShortVersion = ver,
                SizeLabel = sizeLabel,
                Url = url,
                IsRecommended = true
            });
        }
        return result;
    }

    private static async Task<List<ComponentVersionOption>> FetchLatestApacheVersionsAsync(HttpClient http, CancellationToken ct)
    {
        var result = new List<ComponentVersionOption>();
        string html = await http.GetStringAsync("https://www.apachelounge.com/download/", ct);
        var matches = Regex.Matches(html, @"href=""(/download/(VS\d+)/binaries/httpd-([0-9.]+)-[^""]*Win64-VS\d+\.zip)""", RegexOptions.IgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool first = true;
        foreach (Match m in matches)
        {
            string rel = m.Groups[1].Value;
            if (!seen.Add(rel)) continue;
            string vs = m.Groups[2].Value.ToUpperInvariant();
            string ver = m.Groups[3].Value;
            string url = "https://www.apachelounge.com" + rel;
            string sizeLabel = await TryGetRemoteSizeLabelAsync(http, url, ct) ?? "~11–13 MB";
            result.Add(new ComponentVersionOption
            {
                ComponentKey = "apache",
                DisplayName = $"Apache HTTP Server {ver} ({vs} x64 · Live)",
                Version = ver,
                ShortVersion = "2.4",
                SizeLabel = sizeLabel,
                Url = url,
                IsRecommended = first
            });
            first = false;
            if (result.Count >= 3) break;
        }
        return result;
    }

    private static async Task<List<ComponentVersionOption>> FetchLatestMySqlVersionsAsync(HttpClient http, CancellationToken ct)
    {
        var result = new List<ComponentVersionOption>();
        string json = await http.GetStringAsync("https://endoflife.date/api/mysql.json", ct);
        using var doc = JsonDocument.Parse(json);

        bool first = true;
        foreach (string cycle in new[] { "8.4", "8.0" })
        {
            var match = doc.RootElement.EnumerateArray()
                .FirstOrDefault(e => e.TryGetProperty("cycle", out var cEl) && cEl.GetString() == cycle);
            if (match.ValueKind == JsonValueKind.Undefined) continue;
            string? ver = match.TryGetProperty("latest", out var lEl) ? lEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(ver)) continue;

            string url = $"https://cdn.mysql.com//Downloads/MySQL-{cycle}/mysql-{ver}-winx64.zip";
            string? sizeLabel = await TryGetRemoteSizeLabelAsync(http, url, ct);
            if (sizeLabel == null) continue; // Only show verified reachable CDN zips

            result.Add(new ComponentVersionOption
            {
                ComponentKey = "mysql",
                DisplayName = $"MySQL Community Server {ver} LTS (x64 · Live)",
                Version = ver,
                ShortVersion = cycle,
                SizeLabel = sizeLabel,
                Url = url,
                IsRecommended = first
            });
            first = false;
        }
        return result;
    }

    private static async Task<string?> TryGetRemoteSizeLabelAsync(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var resp = await http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;
            long? len = resp.Content.Headers.ContentLength;
            return len.HasValue && len.Value > 0 ? $"{len.Value / 1048576.0:F1} MB" : "Available";
        }
        catch
        {
            return null;
        }
    }

    public bool IsInstalled(string componentKey) => componentKey.ToLowerInvariant() switch
    {
        "apache" => File.Exists(_paths.ApacheExe),
        "mysql" => File.Exists(_paths.MySqlExe),
        "php" => File.Exists(_paths.PhpExe),
        "phpmyadmin" => File.Exists(Path.Combine(_paths.PhpMyAdminDir, "index.php")),
        _ => false
    };

    public async Task<OperationResult> DownloadAndInstallAsync(
        ComponentVersionOption option,
        Action<int, string>? onProgress,
        CancellationToken ct = default)
    {
        string dlDir = Path.Combine(_paths.TempDir, "downloads");
        Directory.CreateDirectory(dlDir);
        string zipPath = Path.Combine(dlDir, $"{option.ComponentKey}-{option.Version}.zip");
        string tmpPath = zipPath + ".tmp";

        try
        {
            onProgress?.Invoke(0, $"Connecting to download {option.DisplayName}...");
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) vngpServer/1.0");

            using var resp = await http.GetAsync(option.Url, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            long total = resp.Content.Headers.ContentLength ?? -1;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using (var dst = File.Create(tmpPath))
            {
                var buffer = new byte[81920];
                long downloaded = 0;
                int lastPct = -1;
                int read;
                while ((read = await src.ReadAsync(buffer, ct)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                    downloaded += read;
                    if (total > 0)
                    {
                        int pct = (int)Math.Clamp(downloaded * 85 / total, 0, 85);
                        if (pct != lastPct)
                        {
                            lastPct = pct;
                            onProgress?.Invoke(pct, $"Downloading {option.DisplayName}... {downloaded * 100 / total}% ({downloaded / 1048576.0:F1} / {total / 1048576.0:F1} MB)");
                        }
                    }
                    else
                    {
                        onProgress?.Invoke(40, $"Downloading {option.DisplayName}... ({downloaded / 1048576.0:F1} MB)");
                    }
                }
            }

            File.Move(tmpPath, zipPath, overwrite: true);
            var res = await InstallFromLocalZipAsync(option.ComponentKey, zipPath, option.ShortVersion, onProgress, ct);
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            return res;
        }
        catch (OperationCanceledException)
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            return OperationResult.Fail("Download cancelled.");
        }
        catch (Exception ex)
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            _logger.Error($"Component download failed: {option.DisplayName}", ex);
            return OperationResult.Fail($"Download failed: {ex.Message}");
        }
    }

    public async Task<OperationResult> InstallFromLocalZipAsync(
        string componentKey,
        string zipPath,
        string? phpShortVersion = null,
        Action<int, string>? onProgress = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(zipPath))
            return OperationResult.Fail("ZIP file not found.");

        string stage = Path.Combine(_paths.TempDir, $"extract_{componentKey}_{Guid.NewGuid():N}");
        try
        {
            onProgress?.Invoke(88, $"Extracting {componentKey} archive...");
            await Task.Run(() =>
            {
                Directory.CreateDirectory(stage);
                ZipFile.ExtractToDirectory(zipPath, stage, overwriteFiles: true);
            }, ct);

            ct.ThrowIfCancellationRequested();
            onProgress?.Invoke(94, $"Installing {componentKey} files into vngpServer...");

            await Task.Run(() =>
            {
                string sourceRoot = FindPayloadRoot(componentKey, stage);
                switch (componentKey.ToLowerInvariant())
                {
                    case "apache":
                        ReplaceDirectoryContents(sourceRoot, _paths.ApacheDir);
                        break;
                    case "mysql":
                        ReplaceDirectoryContents(sourceRoot, _paths.MySqlDir);
                        StripUnneededDebugFiles(_paths.MySqlDir);
                        break;
                    case "php":
                    {
                        string ver = string.IsNullOrWhiteSpace(phpShortVersion)
                            ? DetectPhpShortVersion(sourceRoot)
                            : phpShortVersion;
                        string verDir = Path.Combine(_paths.PhpVersionsDir, ver);
                        ReplaceDirectoryContents(sourceRoot, verDir);
                        ReplaceDirectoryContents(verDir, _paths.PhpDir);
                        _settings.Current.ActivePhpVersion = ver;
                        _settings.Save();
                        break;
                    }
                    case "phpmyadmin":
                        ReplaceDirectoryContents(sourceRoot, _paths.PhpMyAdminDir);
                        break;
                    default:
                        throw new InvalidOperationException($"Unknown component: {componentKey}");
                }
            }, ct);

            onProgress?.Invoke(98, $"Configuring {componentKey}...");
            switch (componentKey.ToLowerInvariant())
            {
                case "apache":
                    _initializer.EnsureApacheConfigs(forceOverwrite: true);
                    break;
                case "php":
                    _initializer.EnsurePhpIni(forceOverwrite: true);
                    if (File.Exists(_paths.ApacheExe))
                        _initializer.EnsureApacheConfigs(forceOverwrite: true);
                    break;
                case "mysql":
                    _initializer.EnsureMySqlIni(forceOverwrite: true);
                    await _initializer.EnsureMySqlDataInitializedAsync(ct);
                    break;
                case "phpmyadmin":
                    _initializer.EnsurePhpMyAdminConfig(forceOverwrite: true);
                    break;
            }

            onProgress?.Invoke(100, $"{componentKey} installed and ready!");
            _logger.Info($"Installed component '{componentKey}' successfully.");
            return OperationResult.Ok($"{componentKey} installed and configured. You can Start it now!");
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed installing {componentKey} from zip", ex);
            return OperationResult.Fail($"Install failed: {ex.Message}");
        }
        finally
        {
            try { if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true); } catch { }
        }
    }

    private static string FindPayloadRoot(string componentKey, string stageDir)
    {
        string marker = componentKey.ToLowerInvariant() switch
        {
            "apache" => Path.Combine("bin", "httpd.exe"),
            "mysql" => Path.Combine("bin", "mysqld.exe"),
            "php" => "php.exe",
            "phpmyadmin" => "index.php",
            _ => string.Empty
        };

        if (!string.IsNullOrEmpty(marker))
        {
            if (File.Exists(Path.Combine(stageDir, marker)))
                return stageDir;

            foreach (var sub in Directory.GetDirectories(stageDir))
            {
                if (File.Exists(Path.Combine(sub, marker)))
                    return sub;
            }
            // One level deeper fallback
            foreach (var sub in Directory.GetDirectories(stageDir))
            {
                foreach (var sub2 in Directory.GetDirectories(sub))
                {
                    if (File.Exists(Path.Combine(sub2, marker)))
                        return sub2;
                }
            }
        }
        throw new InvalidOperationException($"Archive does not contain expected {componentKey} files ({marker}).");
    }

    private static string DetectPhpShortVersion(string phpDir)
    {
        string? ver = null;
        try
        {
            var exe = Path.Combine(phpDir, "php.exe");
            if (File.Exists(exe))
            {
                var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe);
                if (!string.IsNullOrWhiteSpace(info.ProductVersion))
                {
                    var parts = info.ProductVersion.Split('.');
                    if (parts.Length >= 2)
                        ver = $"{parts[0]}.{parts[1]}";
                }
            }
        }
        catch { }
        return string.IsNullOrWhiteSpace(ver) ? "8.4" : ver;
    }

    private static void ReplaceDirectoryContents(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var dir in Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, dir);
            Directory.CreateDirectory(Path.Combine(targetDir, rel));
        }
        foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, file);
            string dst = Path.Combine(targetDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(file, dst, overwrite: true);
        }
    }

    private static void StripUnneededDebugFiles(string mysqlDir)
    {
        try
        {
            foreach (var pdb in Directory.GetFiles(mysqlDir, "*.pdb", SearchOption.AllDirectories))
            {
                try { File.Delete(pdb); } catch { }
            }
            string dbg = Path.Combine(mysqlDir, "lib", "plugin", "debug");
            if (Directory.Exists(dbg)) Directory.Delete(dbg, true);
            string inc = Path.Combine(mysqlDir, "include");
            if (Directory.Exists(inc)) Directory.Delete(inc, true);
            foreach (var lib in new[] { "mysqlclient.lib", "libmysql.lib", "mysqlservices.lib" })
            {
                string lp = Path.Combine(mysqlDir, "lib", lib);
                if (File.Exists(lp)) File.Delete(lp);
            }
        }
        catch { }
    }
}
