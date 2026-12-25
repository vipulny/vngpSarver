using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LocalServer.Models;
using MySqlConnector;

namespace LocalServer.Services;

public sealed class MonitoringService
{
    private readonly PathService _paths;
    private readonly SettingsService _settings;
    private readonly PortService _ports;
    private readonly ProcessManagerService _processManager;
    private readonly HttpClient _http;

    private readonly Dictionary<int, (TimeSpan cpu, DateTime timestamp)> _prevCpu = new();
    private readonly int _cpuCount = Math.Max(1, Environment.ProcessorCount);

    public MonitoringService(
        PathService paths,
        SettingsService settings,
        PortService ports,
        ProcessManagerService processManager)
    {
        _paths = paths;
        _settings = settings;
        _ports = ports;
        _processManager = processManager;
        _http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1500) };
    }

    public async Task<MonitoringSnapshot> CollectSnapshotAsync(CancellationToken ct = default)
        => await CollectSnapshotAsync(lightweightMode: false, ct);

    public async Task<MonitoringSnapshot> CollectSnapshotAsync(bool lightweightMode, CancellationToken ct = default)
    {
        var s = _settings.Current;
        var snap = new MonitoringSnapshot();

        var (listening, apacheProcs, mysqlProcs) = await Task.Run(() =>
        {
            var l = _ports.GetListeningTcpPortOwners();
            var ap = _processManager.GetApacheProcesses();
            var my = _processManager.GetMySqlProcesses();
            return (l, ap, my);
        }, ct);

        try
        {
            // Apache status (real process + port check)
            bool apacheInstalled = File.Exists(_paths.ApacheExe);
            bool apachePortListening = listening.ContainsKey(s.ApachePort);
            snap.Apache = apacheInstalled
                ? BuildModuleInfo(
                    "Apache",
                    apacheProcs,
                    _processManager.IsApacheStarting,
                    s.HttpsEnabled ? $"{s.ApachePort}/{s.ApacheSslPort}" : $"{s.ApachePort}",
                    apachePortListening)
                : new ModuleRuntimeInfo { Name = "Apache", State = ServerState.Warning, StatusText = "Not Installed", PidText = "—", PortText = "—" };

            // MySQL status (real process + port check)
            bool mysqlInstalled = File.Exists(_paths.MySqlExe);
            bool mysqlPortListening = listening.ContainsKey(s.MySqlPort);
            snap.MySql = mysqlInstalled
                ? BuildModuleInfo(
                    "MySQL",
                    mysqlProcs,
                    _processManager.IsMySqlStarting,
                    $"{s.MySqlPort}",
                    mysqlPortListening)
                : new ModuleRuntimeInfo { Name = "MySQL", State = ServerState.Warning, StatusText = "Not Installed", PidText = "—", PortText = "—" };

            // Port conflicts (only inspect when installed & stopped)
            if (apacheInstalled && apacheProcs.Count == 0)
            {
                snap.ApacheConflict = _ports.CheckPortConflict("Apache HTTP", s.ApachePort, _paths.ApacheDir, new[] { 8080, 8081, 8000, 8888 });
                if (s.HttpsEnabled)
                    snap.ApacheSslConflict = _ports.CheckPortConflict("Apache HTTPS", s.ApacheSslPort, _paths.ApacheDir, new[] { 4443, 8443, 9443 });
            }
            if (mysqlInstalled && mysqlProcs.Count == 0)
            {
                snap.MySqlConflict = _ports.CheckPortConflict("MySQL", s.MySqlPort, _paths.MySqlDir, new[] { 3307, 3308, 3309 });
            }

            // PHP runtime check
            bool phpFiles = File.Exists(_paths.PhpExe);
            bool phpOk = phpFiles && File.Exists(_paths.PhpApacheModule);
            snap.Php = new ModuleRuntimeInfo
            {
                Name = "PHP",
                State = phpOk ? ServerState.Running : ServerState.Warning,
                StatusText = phpOk ? $"Available ({s.ActivePhpVersion})" : (phpFiles ? "Incomplete" : "Not Installed"),
                PidText = "—",
                PortText = "—",
                ExtraDetail = phpOk ? _paths.PhpDir : "Click Download to install PHP"
            };

            // phpMyAdmin check (requires files + Apache + MySQL running)
            bool pmaFiles = File.Exists(Path.Combine(_paths.PhpMyAdminDir, "index.php"));
            bool pmaAvailable = pmaFiles && snap.Apache.State == ServerState.Running && snap.MySql.State == ServerState.Running;
            snap.PhpMyAdmin = new ModuleRuntimeInfo
            {
                Name = "phpMyAdmin",
                State = pmaAvailable ? ServerState.Running : ServerState.Warning,
                StatusText = pmaAvailable ? "Available" : (pmaFiles ? "Offline" : "Not Installed"),
                PidText = "—",
                PortText = snap.Apache.State == ServerState.Running ? $"{s.ApachePort}" : "—"
            };

            snap.ActiveProcesses = apacheProcs.Count + mysqlProcs.Count;

            if (!lightweightMode)
            {
                if (snap.Apache.State == ServerState.Running)
                {
                    snap.ResponseTimeMs = await MeasureHttpResponseAsync(s.ApachePort, ct);
                }

                if (snap.MySql.State == ServerState.Running)
                {
                    snap.ActiveDbConnections = await QueryActiveDbConnectionsAsync(s.MySqlPort, ct);
                }

                snap.LiveErrorLogs = ReadCombinedErrorLogs();
            }

            snap.HealthStatus = ComputeHealth(snap);
        }
        finally
        {
            foreach (var p in apacheProcs) p.Dispose();
            foreach (var p in mysqlProcs) p.Dispose();
        }

        return snap;
    }

    private ModuleRuntimeInfo BuildModuleInfo(string name, List<Process> procs, bool isStarting, string portText, bool portListening)
    {
        var info = new ModuleRuntimeInfo { Name = name, PortText = portText };
        if (isStarting)
        {
            info.State = ServerState.Starting;
            info.StatusText = "Starting...";
            info.PidText = "—";
            return info;
        }

        if (procs.Count == 0)
        {
            info.State = ServerState.Stopped;
            info.StatusText = "Stopped";
            info.PidText = "—";
            return info;
        }

        double totalCpu = 0;
        double totalRamMb = 0;
        DateTime earliest = DateTime.MaxValue;
        int? primaryPid = null;

        foreach (var p in procs)
        {
            try
            {
                if (p.HasExited) continue;
                var start = p.StartTime;
                if (start < earliest)
                {
                    earliest = start;
                    primaryPid = p.Id;
                }
                totalRamMb += p.WorkingSet64 / (1024.0 * 1024.0);
                totalCpu += SampleCpuPercent(p);
            }
            catch { }
        }

        info.Pid = primaryPid;
        info.PidText = primaryPid?.ToString() ?? "—";
        info.RamMb = Math.Round(totalRamMb, 1);
        info.CpuPercent = Math.Round(Math.Clamp(totalCpu, 0, 100), 1);
        info.Uptime = earliest < DateTime.MaxValue ? DateTime.Now - earliest : null;
        info.State = portListening ? ServerState.Running : ServerState.Warning;
        info.StatusText = portListening ? "Running" : "Port Unbound";
        return info;
    }

    private double SampleCpuPercent(Process p)
    {
        var now = DateTime.UtcNow;
        var cpu = p.TotalProcessorTime;
        if (_prevCpu.TryGetValue(p.Id, out var prev))
        {
            double elapsedMs = (now - prev.timestamp).TotalMilliseconds;
            _prevCpu[p.Id] = (cpu, now);
            if (elapsedMs > 50)
            {
                double cpuMs = (cpu - prev.cpu).TotalMilliseconds;
                return (cpuMs / (elapsedMs * _cpuCount)) * 100.0;
            }
            return 0;
        }
        _prevCpu[p.Id] = (cpu, now);
        return 0;
    }

    private async Task<long?> MeasureHttpResponseAsync(int port, CancellationToken ct)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            using var req = new HttpRequestMessage(HttpMethod.Head, $"http://127.0.0.1:{port}/");
            using var resp = await _http.SendAsync(req, ct);
            sw.Stop();
            return sw.ElapsedMilliseconds;
        }
        catch
        {
            return null;
        }
    }

    private async Task<int> QueryActiveDbConnectionsAsync(int port, CancellationToken ct)
    {
        try
        {
            string cs = new MySqlConnectionStringBuilder
            {
                Server = "127.0.0.1",
                Port = (uint)port,
                UserID = _settings.Current.MySqlRootUser,
                Password = _settings.GetMySqlRootPassword(),
                ConnectionTimeout = 1,
                Pooling = false
            }.ConnectionString;

            await using var conn = new MySqlConnection(cs);
            await conn.OpenAsync(ct);
            await using var cmd = new MySqlCommand("SHOW STATUS LIKE 'Threads_connected'", conn);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                return int.TryParse(reader.GetString(1), out int count) ? count : 1;
            }
        }
        catch { }
        return 0;
    }

    private static string ComputeHealth(MonitoringSnapshot snap)
    {
        if (snap.ApacheConflict != null || snap.MySqlConflict != null)
            return "Port Conflict Detected";
        if (snap.Apache.State == ServerState.Running && snap.MySql.State == ServerState.Running)
            return "Healthy (All Services Operational)";
        if (snap.Apache.State == ServerState.Running || snap.MySql.State == ServerState.Running)
            return "Partial (One Server Running)";
        return "Standby (Servers Stopped)";
    }

    private string ReadCombinedErrorLogs()
    {
        var sb = new StringBuilder();
        AppendLogSection(sb, "Apache", _paths.ApacheErrorLog, 8);
        AppendLogSection(sb, "MySQL", _paths.MySqlErrorLog, 8);
        AppendLogSection(sb, "PHP", _paths.PhpErrorLog, 8);
        return sb.Length > 0 ? sb.ToString().TrimEnd() : "No recent errors recorded.";
    }

    private static void AppendLogSection(StringBuilder sb, string label, string path, int maxLines)
    {
        var lines = TailFileLines(path, maxLines);
        foreach (var line in lines)
        {
            if (!string.IsNullOrWhiteSpace(line))
                sb.AppendLine($"[{label}] {line}");
        }
    }

    public static List<string> TailFileLines(string path, int maxLines, int maxBytes = 12288)
    {
        var result = new List<string>();
        try
        {
            if (!File.Exists(path)) return result;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long len = fs.Length;
            if (len == 0) return result;

            long offset = Math.Max(0, len - maxBytes);
            fs.Seek(offset, SeekOrigin.Begin);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string content = reader.ReadToEnd();
            var lines = content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            int skip = offset > 0 && lines.Length > 1 ? 1 : 0;
            foreach (var l in lines.Skip(skip).TakeLast(maxLines))
                result.Add(l);
        }
        catch { }
        return result;
    }
}
