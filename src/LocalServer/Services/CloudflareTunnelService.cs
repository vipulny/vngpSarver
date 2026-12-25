using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LocalServer.Models;

namespace LocalServer.Services;

public sealed class CloudflareTunnelService : IDisposable
{
    private const string OfficialDownloadUrl = "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe";
    private static readonly Regex QuickUrlRegex = new(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly PathService _paths;
    private readonly AppLogger _logger;
    private Process? _process;
    private readonly object _lock = new();
    private readonly List<string> _logs = new();
    private string? _secretTokenToMask;

    public bool IsRunning
    {
        get
        {
            lock (_lock)
                return _process != null && !_process.HasExited;
        }
    }

    public string PublicUrl { get; private set; } = string.Empty;
    public ServerState State { get; private set; } = ServerState.Stopped;
    public string StatusText { get; private set; } = "Offline";

    public event Action? StateChanged;
    public event Action<string>? LogAppended;

    public CloudflareTunnelService(PathService paths, AppLogger logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public string? FindCloudflaredExe()
    {
        if (File.Exists(_paths.CloudflaredExe))
            return _paths.CloudflaredExe;

        string pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "cloudflared", "cloudflared.exe");
        if (File.Exists(pf)) return pf;

        string pfx86 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "cloudflared", "cloudflared.exe");
        if (File.Exists(pfx86)) return pfx86;

        string envPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in envPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string candidate = Path.Combine(dir.Trim(), "cloudflared.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }

    public string GetLogsText()
    {
        lock (_lock)
            return string.Join(Environment.NewLine, _logs);
    }

    private void AppendLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        if (!string.IsNullOrEmpty(_secretTokenToMask))
            line = line.Replace(_secretTokenToMask, "***MASKED***", StringComparison.Ordinal);

        lock (_lock)
        {
            _logs.Add($"[{DateTime.Now:HH:mm:ss}] {line}");
            if (_logs.Count > 150)
                _logs.RemoveAt(0);
        }

        var m = QuickUrlRegex.Match(line);
        if (m.Success && !string.Equals(PublicUrl, m.Value, StringComparison.OrdinalIgnoreCase))
        {
            PublicUrl = m.Value;
            State = ServerState.Running;
            StatusText = "Online";
            StateChanged?.Invoke();
        }
        else if (line.Contains("Registered tunnel connection", StringComparison.OrdinalIgnoreCase) && State != ServerState.Running)
        {
            State = ServerState.Running;
            StatusText = "Online (Named Tunnel)";
            StateChanged?.Invoke();
        }

        LogAppended?.Invoke(GetLogsText());
    }

    public async Task<OperationResult> DownloadCloudflaredAsync(Action<string>? progress = null, CancellationToken ct = default)
    {
        try
        {
            Directory.CreateDirectory(_paths.ToolsDir);
            string tmp = _paths.CloudflaredExe + ".tmp";
            progress?.Invoke("Downloading official cloudflared from GitHub...");
            AppendLog("Downloading official cloudflared-windows-amd64.exe...");

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("vngpServer/1.0");
            using var resp = await http.GetAsync(OfficialDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            long total = resp.Content.Headers.ContentLength ?? -1;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using (var dst = File.Create(tmp))
            {
                var buf = new byte[81920];
                long readTotal = 0;
                int lastPct = -1;
                int read;
                while ((read = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, read), ct);
                    readTotal += read;
                    if (total > 0)
                    {
                        int pct = (int)(readTotal * 100 / total);
                        if (pct != lastPct && (pct % 10 == 0 || pct == 100))
                        {
                            lastPct = pct;
                            progress?.Invoke($"Downloading cloudflared... {pct}% ({readTotal / (1024 * 1024.0):F1} MB)");
                        }
                    }
                }
            }

            File.Move(tmp, _paths.CloudflaredExe, overwrite: true);
            AppendLog($"cloudflared installed to {_paths.CloudflaredExe}");
            _logger.Info("Downloaded official cloudflared executable.");
            return OperationResult.Ok("cloudflared downloaded successfully.");
        }
        catch (Exception ex)
        {
            _logger.Error("Failed downloading cloudflared", ex);
            AppendLog($"Download error: {ex.Message}");
            return OperationResult.Fail($"Download failed: {ex.Message}");
        }
    }

    public OperationResult StartQuickTunnel(int localPort)
    {
        if (IsRunning)
            return OperationResult.Ok("Cloudflare Tunnel is already running.");

        string? exe = FindCloudflaredExe();
        if (exe == null)
            return OperationResult.Fail("cloudflared.exe not found. Click 'Download cloudflared' first.");

        _secretTokenToMask = null;
        PublicUrl = string.Empty;
        return LaunchTunnelProcess(exe, $"tunnel --url http://127.0.0.1:{localPort} --no-autoupdate", "Starting Quick Tunnel...");
    }

    public OperationResult StartNamedTunnel(string token)
    {
        if (IsRunning)
            return OperationResult.Ok("Cloudflare Tunnel is already running.");
        if (string.IsNullOrWhiteSpace(token))
            return OperationResult.Fail("Enter your Cloudflare Tunnel token first.");

        string? exe = FindCloudflaredExe();
        if (exe == null)
            return OperationResult.Fail("cloudflared.exe not found. Click 'Download cloudflared' first.");

        _secretTokenToMask = token.Trim();
        PublicUrl = "(Configured in Cloudflare Dashboard)";
        return LaunchTunnelProcess(exe, $"tunnel run --token {_secretTokenToMask} --no-autoupdate", "Starting Named Tunnel...");
    }

    private OperationResult LaunchTunnelProcess(string exe, string arguments, string statusMsg)
    {
        try
        {
            State = ServerState.Starting;
            StatusText = statusMsg;
            StateChanged?.Invoke();
            AppendLog(statusMsg);

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.OutputDataReceived += (_, e) => { if (e.Data != null) AppendLog(e.Data); };
            proc.ErrorDataReceived += (_, e) => { if (e.Data != null) AppendLog(e.Data); };
            proc.Exited += (_, _) =>
            {
                State = ServerState.Stopped;
                StatusText = "Offline";
                PublicUrl = string.Empty;
                AppendLog("Tunnel process stopped.");
                StateChanged?.Invoke();
            };

            if (!proc.Start())
            {
                State = ServerState.Error;
                StatusText = "Failed to start";
                StateChanged?.Invoke();
                return OperationResult.Fail("Could not start cloudflared process.");
            }

            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            lock (_lock)
                _process = proc;

            _logger.Info("Cloudflare Tunnel started.");
            return OperationResult.Ok(statusMsg);
        }
        catch (Exception ex)
        {
            State = ServerState.Error;
            StatusText = "Error";
            StateChanged?.Invoke();
            _logger.Error("Cloudflare Tunnel launch error", ex);
            return OperationResult.Fail($"Tunnel error: {ex.Message}");
        }
    }

    public OperationResult StopTunnel()
    {
        lock (_lock)
        {
            if (_process == null)
            {
                State = ServerState.Stopped;
                StatusText = "Offline";
                PublicUrl = string.Empty;
                StateChanged?.Invoke();
                return OperationResult.Ok("Tunnel is already stopped.");
            }
            try
            {
                if (!_process.HasExited)
                    _process.Kill(entireProcessTree: true);
            }
            catch { }
            finally
            {
                _process.Dispose();
                _process = null;
                State = ServerState.Stopped;
                StatusText = "Offline";
                PublicUrl = string.Empty;
            }
        }
        AppendLog("Cloudflare Tunnel stopped by user.");
        StateChanged?.Invoke();
        return OperationResult.Ok("Cloudflare Tunnel stopped.");
    }

    public void Dispose() => StopTunnel();
}
