using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LocalServer.Models;

namespace LocalServer.Services;

public sealed class ProcessManagerService
{
    public const string ApacheServiceName = "LocalServerApache";
    public const string MySqlServiceName = "LocalServerMySQL";

    private readonly PathService _paths;
    private readonly SettingsService _settings;
    private readonly PortService _ports;
    private readonly ServerInitializerService _initializer;
    private readonly AppLogger _logger;

    private readonly SemaphoreSlim _apacheLock = new(1, 1);
    private readonly SemaphoreSlim _mysqlLock = new(1, 1);

    private bool _userStoppedApache = true;
    private bool _userStoppedMySql = true;

    public bool IsApacheStarting { get; private set; }
    public bool IsMySqlStarting { get; private set; }
    public bool ExpectApacheRunning => !_userStoppedApache;
    public bool ExpectMySqlRunning => !_userStoppedMySql;

    private sealed class PidState
    {
        public int? ApachePid { get; set; }
        public int? MySqlPid { get; set; }
    }

    public ProcessManagerService(
        PathService paths,
        SettingsService settings,
        PortService ports,
        ServerInitializerService initializer,
        AppLogger logger)
    {
        _paths = paths;
        _settings = settings;
        _ports = ports;
        _initializer = initializer;
        _logger = logger;
        RecoverDesiredStateFromRunning();
    }

    private void RecoverDesiredStateFromRunning()
    {
        if (GetApacheProcesses().Count > 0) _userStoppedApache = false;
        if (GetMySqlProcesses().Count > 0) _userStoppedMySql = false;
    }

    public List<Process> GetApacheProcesses() => FindOwnedProcesses("httpd", _paths.ApacheDir);
    public List<Process> GetMySqlProcesses() => FindOwnedProcesses("mysqld", _paths.MySqlDir);

    private static List<Process> FindOwnedProcesses(string processName, string ownedDir)
    {
        var result = new List<Process>();
        if (!Directory.Exists(ownedDir))
            return result;

        string normalized = Path.GetFullPath(ownedDir).TrimEnd('\\') + "\\";
        foreach (var proc in Process.GetProcessesByName(processName))
        {
            try
            {
                string? exe = proc.MainModule?.FileName;
                if (!string.IsNullOrEmpty(exe) &&
                    exe.StartsWith(normalized, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(proc);
                }
                else
                {
                    proc.Dispose();
                }
            }
            catch
            {
                proc.Dispose();
            }
        }
        return result;
    }

    public Process? GetPrimaryApacheProcess()
    {
        var procs = GetApacheProcesses();
        if (procs.Count == 0) return null;
        // Apache Windows spawns a parent monitor + 1 worker child; parent has earlier StartTime
        var sorted = procs.OrderBy(p => SafeStartTime(p)).ToList();
        for (int i = 1; i < sorted.Count; i++) sorted[i].Dispose();
        return sorted[0];
    }

    public Process? GetPrimaryMySqlProcess()
    {
        var procs = GetMySqlProcesses();
        if (procs.Count == 0) return null;
        for (int i = 1; i < procs.Count; i++) procs[i].Dispose();
        return procs[0];
    }

    private static DateTime SafeStartTime(Process p)
    {
        try { return p.StartTime; } catch { return DateTime.MaxValue; }
    }

    public async Task<OperationResult> StartApacheAsync(CancellationToken ct = default)
    {
        await _apacheLock.WaitAsync(ct);
        try
        {
            if (!File.Exists(_paths.ApacheExe))
                return OperationResult.Fail("Apache is not downloaded yet. Click Download Apache to install.");

            var existing = GetApacheProcesses();
            if (existing.Count > 0)
            {
                foreach (var p in existing) p.Dispose();
                _userStoppedApache = false;
                return OperationResult.Ok("Apache is already running.");
            }

            IsApacheStarting = true;
            _initializer.EnsureApacheConfigs();

            var s = _settings.Current;
            var conflict = _ports.CheckPortConflict("Apache", s.ApachePort, _paths.ApacheDir, new[] { 8080, 8081, 8000, 8888 });
            if (conflict != null)
                return OperationResult.Fail(conflict.Reason);

            if (s.HttpsEnabled)
            {
                var sslConflict = _ports.CheckPortConflict("Apache HTTPS", s.ApacheSslPort, _paths.ApacheDir, new[] { 4443, 8443, 9443 });
                if (sslConflict != null)
                    return OperationResult.Fail(sslConflict.Reason);
            }

            // Validate httpd.conf syntax before launching
            var syntaxCheck = await ValidateApacheConfigAsync(ct);
            if (!syntaxCheck.IsValid)
                return OperationResult.Fail($"Apache config error: {syntaxCheck.Message}");

            if (s.UseWindowsServices && ServiceExists(ApacheServiceName))
            {
                var svcRes = await RunWindowsServiceCommandAsync("start", ApacheServiceName, ct);
                if (!svcRes.Success) return svcRes;
            }
            else
            {
                var psi = new ProcessStartInfo
                {
                    FileName = _paths.ApacheExe,
                    Arguments = $"-f \"{_paths.HttpdConf}\" -d \"{_paths.ApacheDir}\"",
                    WorkingDirectory = _paths.ApacheBinDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
                string currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
                psi.Environment["PATH"] = $"{_paths.PhpDir};{_paths.ApacheBinDir};{currentPath}";
                if (s.EnvironmentVariables != null)
                {
                    foreach (var env in s.EnvironmentVariables)
                    {
                        if (!string.IsNullOrWhiteSpace(env.Name))
                            psi.Environment[env.Name.Trim()] = env.Value ?? string.Empty;
                    }
                }

                var proc = Process.Start(psi);
                if (proc == null)
                    return OperationResult.Fail("Failed to launch httpd.exe.");

                // Wait until Apache binds its port or exits
                for (int i = 0; i < 60; i++)
                {
                    await Task.Delay(250, ct);
                    if (proc.HasExited)
                    {
                        string stderr = await proc.StandardError.ReadToEndAsync(ct);
                        string logTail = ReadTail(_paths.ApacheErrorLog, 10);
                        return OperationResult.Fail($"Apache exited immediately (code {proc.ExitCode}). {stderr} {logTail}".Trim());
                    }
                    if (!_ports.IsPortFree(s.ApachePort))
                        break;
                }
            }

            _userStoppedApache = false;
            SavePidState();
            _logger.Info($"Apache started on port {s.ApachePort}.");
            return OperationResult.Ok($"Apache started on port {s.ApachePort}.");
        }
        catch (Exception ex)
        {
            _logger.Error("Error starting Apache", ex);
            return OperationResult.Fail($"Apache start failed: {ex.Message}");
        }
        finally
        {
            IsApacheStarting = false;
            _apacheLock.Release();
        }
    }

    public async Task<OperationResult> StopApacheAsync(CancellationToken ct = default)
    {
        await _apacheLock.WaitAsync(ct);
        try
        {
            _userStoppedApache = true;
            if (_settings.Current.UseWindowsServices && ServiceExists(ApacheServiceName))
            {
                var svcRes = await RunWindowsServiceCommandAsync("stop", ApacheServiceName, ct);
                if (svcRes.Success)
                {
                    SavePidState();
                    _logger.Info("Apache Windows Service stopped.");
                    return svcRes;
                }
            }

            var procs = GetApacheProcesses();
            if (procs.Count == 0)
                return OperationResult.Ok("Apache is already stopped.");

            // Signal Apache's native Windows shutdown event (ap<pid>_shutdown) for each Apache process
            foreach (var p in procs)
            {
                try
                {
                    if (EventWaitHandle.TryOpenExisting($"ap{p.Id}_shutdown", out var evt))
                    {
                        using (evt) evt.Set();
                    }
                }
                catch { }
            }

            for (int i = 0; i < 20; i++)
            {
                await Task.Delay(250, ct);
                var remaining = GetApacheProcesses();
                int count = remaining.Count;
                foreach (var r in remaining) r.Dispose();
                if (count == 0)
                {
                    SavePidState();
                    _logger.Info("Apache stopped gracefully.");
                    return OperationResult.Ok("Apache stopped gracefully.");
                }
            }

            // Fallback termination only for our own Apache processes if shutdown event did not exit in 5s
            foreach (var p in GetApacheProcesses())
            {
                try { if (!p.HasExited) p.Kill(true); } catch { }
                finally { p.Dispose(); }
            }
            SavePidState();
            _logger.Info("Apache stopped.");
            return OperationResult.Ok("Apache stopped.");
        }
        catch (Exception ex)
        {
            _logger.Error("Error stopping Apache", ex);
            return OperationResult.Fail($"Apache stop failed: {ex.Message}");
        }
        finally
        {
            foreach (var p in Array.Empty<Process>()) p.Dispose();
            _apacheLock.Release();
        }
    }

    public async Task<OperationResult> RestartApacheAsync(CancellationToken ct = default)
    {
        var stop = await StopApacheAsync(ct);
        if (!stop.Success) return stop;
        await Task.Delay(350, ct);
        return await StartApacheAsync(ct);
    }

    public async Task<OperationResult> StartMySqlAsync(CancellationToken ct = default)
    {
        await _mysqlLock.WaitAsync(ct);
        try
        {
            if (!File.Exists(_paths.MySqlExe))
                return OperationResult.Fail("MySQL is not downloaded yet. Click Download MySQL to install.");

            var existing = GetMySqlProcesses();
            if (existing.Count > 0)
            {
                foreach (var p in existing) p.Dispose();
                await _initializer.EnsureRootIpv6LoopbackAsync(ct);
            _userStoppedMySql = false;
                return OperationResult.Ok("MySQL is already running.");
            }

            IsMySqlStarting = true;
            await _initializer.EnsureMySqlDataInitializedAsync(ct);
            _initializer.EnsureMySqlIni();

            var s = _settings.Current;
            var conflict = _ports.CheckPortConflict("MySQL", s.MySqlPort, _paths.MySqlDir, new[] { 3307, 3308, 3309 });
            if (conflict != null)
                return OperationResult.Fail(conflict.Reason);

            var valid = await ValidateMySqlConfigAsync(ct);
            if (!valid.IsValid)
                return OperationResult.Fail($"MySQL config error: {valid.Message}");

            if (s.UseWindowsServices && ServiceExists(MySqlServiceName))
            {
                var svcRes = await RunWindowsServiceCommandAsync("start", MySqlServiceName, ct);
                if (!svcRes.Success) return svcRes;
            }
            else
            {
                var psi = new ProcessStartInfo
                {
                    FileName = _paths.MySqlExe,
                    Arguments = $"--defaults-file=\"{_paths.MyIni}\"",
                    WorkingDirectory = _paths.MySqlBinDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };

                var proc = Process.Start(psi);
                if (proc == null)
                    return OperationResult.Fail("Failed to launch mysqld.exe.");

                // Wait up to 30s until MySQL finishes InnoDB startup and binds its port
                for (int i = 0; i < 100; i++)
                {
                    await Task.Delay(300, ct);
                    if (proc.HasExited)
                    {
                        string stderr = await proc.StandardError.ReadToEndAsync(ct);
                        string logTail = ReadTail(_paths.MySqlErrorLog, 12);
                        return OperationResult.Fail($"MySQL exited immediately (code {proc.ExitCode}). {stderr} {logTail}".Trim());
                    }
                    if (!_ports.IsPortFree(s.MySqlPort))
                        break;
                }
            }

            await _initializer.EnsureRootIpv6LoopbackAsync(ct);
            _userStoppedMySql = false;
            SavePidState();
            _logger.Info($"MySQL Community Server started on port {s.MySqlPort}.");
            return OperationResult.Ok($"MySQL started on port {s.MySqlPort}.");
        }
        catch (Exception ex)
        {
            _logger.Error("Error starting MySQL", ex);
            return OperationResult.Fail($"MySQL start failed: {ex.Message}");
        }
        finally
        {
            IsMySqlStarting = false;
            _mysqlLock.Release();
        }
    }

    public async Task<OperationResult> StopMySqlAsync(CancellationToken ct = default)
    {
        await _mysqlLock.WaitAsync(ct);
        try
        {
            _userStoppedMySql = true;
            if (_settings.Current.UseWindowsServices && ServiceExists(MySqlServiceName))
            {
                var svcRes = await RunWindowsServiceCommandAsync("stop", MySqlServiceName, ct);
                if (svcRes.Success)
                {
                    SavePidState();
                    _logger.Info("MySQL Windows Service stopped.");
                    return svcRes;
                }
            }

            var procs = GetMySqlProcesses();
            if (procs.Count == 0)
                return OperationResult.Ok("MySQL is already stopped.");

            // Graceful shutdown using mysqladmin shutdown (never force kill MySQL to prevent corruption)
            string pwd = _settings.GetMySqlRootPassword();
            string cnf = await _initializer.WriteTempClientDefaultsAsync(pwd, ct);
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = _paths.MySqlAdminExe,
                    Arguments = $"--defaults-extra-file=\"{cnf}\" --host=127.0.0.1 --port={_settings.Current.MySqlPort} --connect-timeout=3 shutdown",
                    WorkingDirectory = _paths.MySqlBinDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
                using var adminProc = Process.Start(psi);
                if (adminProc != null)
                {
                    using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    waitCts.CancelAfter(TimeSpan.FromSeconds(10));
                    try { await adminProc.WaitForExitAsync(waitCts.Token); }
                    catch { try { if (!adminProc.HasExited) adminProc.Kill(); } catch { } }
                }
            }
            finally
            {
                if (File.Exists(cnf)) File.Delete(cnf);
            }

            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(250, ct);
                var remaining = GetMySqlProcesses();
                int count = remaining.Count;
                foreach (var p in remaining) p.Dispose();
                if (count == 0)
                {
                    SavePidState();
                    _logger.Info("MySQL stopped gracefully.");
                    return OperationResult.Ok("MySQL stopped gracefully.");
                }
            }

            foreach (var p in procs) p.Dispose();
            return OperationResult.Fail("MySQL did not shut down within 15 seconds. Check logs/mysql_error.log before taking action to avoid database corruption.");
        }
        catch (Exception ex)
        {
            _logger.Error("Error stopping MySQL", ex);
            return OperationResult.Fail($"MySQL stop failed: {ex.Message}");
        }
        finally
        {
            _mysqlLock.Release();
        }
    }

    public async Task<OperationResult> RestartMySqlAsync(CancellationToken ct = default)
    {
        var stop = await StopMySqlAsync(ct);
        if (!stop.Success) return stop;
        await Task.Delay(400, ct);
        return await StartMySqlAsync(ct);
    }

    public async Task<OperationResult> StartAllAsync(CancellationToken ct = default)
    {
        var mysqlTask = StartMySqlAsync(ct);
        var apacheTask = StartApacheAsync(ct);
        await Task.WhenAll(mysqlTask, apacheTask);
        if (mysqlTask.Result.Success && apacheTask.Result.Success)
            return OperationResult.Ok("Apache and MySQL started.");
        return OperationResult.Fail($"MySQL: {mysqlTask.Result.Message} | Apache: {apacheTask.Result.Message}");
    }

    public async Task<OperationResult> StopAllAsync(CancellationToken ct = default)
    {
        var apacheRes = await StopApacheAsync(ct);
        var mysqlRes = await StopMySqlAsync(ct);
        if (apacheRes.Success && mysqlRes.Success)
            return OperationResult.Ok("All servers stopped gracefully.");
        return OperationResult.Fail($"Apache: {apacheRes.Message} | MySQL: {mysqlRes.Message}");
    }

    public async Task<OperationResult> RestartAllAsync(CancellationToken ct = default)
    {
        var stop = await StopAllAsync(ct);
        if (!stop.Success) return stop;
        await Task.Delay(400, ct);
        return await StartAllAsync(ct);
    }

    public async Task<ConfigValidationResult> ValidateApacheConfigAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_paths.ApacheExe))
            return new ConfigValidationResult { IsValid = false, Message = "httpd.exe not found." };

        var psi = new ProcessStartInfo
        {
            FileName = _paths.ApacheExe,
            Arguments = $"-t -f \"{_paths.HttpdConf}\" -d \"{_paths.ApacheDir}\"",
            WorkingDirectory = _paths.ApacheBinDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        string currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        psi.Environment["PATH"] = $"{_paths.PhpDir};{_paths.ApacheBinDir};{currentPath}";

        using var proc = Process.Start(psi);
        if (proc == null)
            return new ConfigValidationResult { IsValid = false, Message = "Failed to launch httpd.exe -t." };

        var outText = await proc.StandardOutput.ReadToEndAsync(ct);
        var errText = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);

        string combined = $"{outText}\n{errText}".Trim();
        return new ConfigValidationResult
        {
            IsValid = proc.ExitCode == 0,
            Message = string.IsNullOrWhiteSpace(combined) ? "Syntax OK" : combined
        };
    }

    public async Task<ConfigValidationResult> ValidateMySqlConfigAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_paths.MySqlExe))
            return new ConfigValidationResult { IsValid = false, Message = "mysqld.exe not found." };

        var psi = new ProcessStartInfo
        {
            FileName = _paths.MySqlExe,
            Arguments = $"--defaults-file=\"{_paths.MyIni}\" --validate-config",
            WorkingDirectory = _paths.MySqlBinDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        using var proc = Process.Start(psi);
        if (proc == null)
            return new ConfigValidationResult { IsValid = false, Message = "Failed to launch mysqld.exe --validate-config." };

        var errText = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return new ConfigValidationResult
        {
            IsValid = proc.ExitCode == 0,
            Message = proc.ExitCode == 0 ? "Configuration OK" : errText.Trim()
        };
    }

    public static bool ServiceExists(string serviceName)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = $"query \"{serviceName}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            p.WaitForExit(3000);
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    public async Task<OperationResult> InstallWindowsServicesAsync(CancellationToken ct = default)
    {
        try
        {
            string apacheCmd = $"\"{_paths.ApacheExe}\" -k install -n \"{ApacheServiceName}\" -f \"{_paths.HttpdConf}\"";
            string mysqlCmd = $"\"{_paths.MySqlExe}\" --install \"{MySqlServiceName}\" --defaults-file=\"{_paths.MyIni}\"";
            string script = $"{apacheCmd} & {mysqlCmd}";

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c {script}",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var p = Process.Start(psi);
            if (p == null) return OperationResult.Fail("Elevation was cancelled or failed.");
            await p.WaitForExitAsync(ct);
            _settings.Current.UseWindowsServices = true;
            _settings.Save();
            return OperationResult.Ok("Windows Services installed (LocalServerApache & LocalServerMySQL).");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"Windows Service installation cancelled or failed: {ex.Message}");
        }
    }

    public async Task<OperationResult> UninstallWindowsServicesAsync(CancellationToken ct = default)
    {
        try
        {
            string script = $"sc stop {ApacheServiceName} & sc delete {ApacheServiceName} & sc stop {MySqlServiceName} & sc delete {MySqlServiceName}";
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c {script}",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var p = Process.Start(psi);
            if (p == null) return OperationResult.Fail("Elevation was cancelled.");
            await p.WaitForExitAsync(ct);
            _settings.Current.UseWindowsServices = false;
            _settings.Save();
            return OperationResult.Ok("Windows Services removed.");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"Failed removing Windows Services: {ex.Message}");
        }
    }

    private static async Task<OperationResult> RunWindowsServiceCommandAsync(string action, string serviceName, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = $"{action} \"{serviceName}\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var p = Process.Start(psi);
            if (p == null) return OperationResult.Fail("Service command cancelled.");
            await p.WaitForExitAsync(ct);
            return p.ExitCode == 0
                ? OperationResult.Ok($"Service {serviceName} {action} succeeded.")
                : OperationResult.Fail($"Service {serviceName} {action} returned code {p.ExitCode}.");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"Service command error: {ex.Message}");
        }
    }

    private void SavePidState()
    {
        try
        {
            using var ap = GetPrimaryApacheProcess();
            using var my = GetPrimaryMySqlProcess();
            var state = new PidState { ApachePid = ap?.Id, MySqlPid = my?.Id };
            File.WriteAllText(_paths.PidStateFile, JsonSerializer.Serialize(state));
        }
        catch { }
    }

    private static string ReadTail(string path, int linesCount)
    {
        try
        {
            if (!File.Exists(path)) return string.Empty;
            var all = File.ReadLines(path).TakeLast(linesCount);
            return string.Join(" | ", all);
        }
        catch { return string.Empty; }
    }
}
