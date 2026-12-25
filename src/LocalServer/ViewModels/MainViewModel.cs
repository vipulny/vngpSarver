using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using LocalServer.Helpers;
using LocalServer.Models;
using LocalServer.Services;
using LocalServer.Themes;

namespace LocalServer.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    public PathService Paths { get; }
    public AppLogger Logger { get; }
    public SettingsService Settings { get; }
    public PortService Ports { get; }
    public ServerInitializerService Initializer { get; }
    public ProcessManagerService ProcessManager { get; }
    public MonitoringService Monitoring { get; }
    public ConfigManagerService ConfigManager { get; }
    public PhpManagerService PhpManager { get; }
    public VirtualHostSslService VhostSsl { get; }
    public DatabaseBackupSecurityService DbBackupSecurity { get; }
    public CloudflareTunnelService Tunnel { get; }
    public ComponentDownloaderService Downloader { get; }

    private readonly CancellationTokenSource _cts = new();
    private bool _isBusy;
    private int _activeTabIndex;
    private string _statusBanner = "Ready";
    private bool _statusIsError;

    // Dashboard Module States
    private string _apacheStatus = "Stopped";
    private string _apachePid = "—";
    private string _apachePort = "80";
    private ServerState _apacheState = ServerState.Stopped;

    private string _mysqlStatus = "Stopped";
    private string _mysqlPid = "—";
    private string _mysqlPort = "3306";
    private ServerState _mysqlState = ServerState.Stopped;

    private string _phpStatus = "Available";
    private ServerState _phpState = ServerState.Running;

    private string _pmaStatus = "Offline";
    private string _pmaPort = "—";
    private ServerState _pmaState = ServerState.Warning;

    // Monitoring KPIs
    private string _apacheCpuText = "0.0%";
    private string _apacheRamText = "0.0 MB";
    private string _mysqlCpuText = "0.0%";
    private string _mysqlRamText = "0.0 MB";
    private string _uptimeText = "00:00:00";
    private string _activeProcessesText = "0";
    private string _activeDbConnsText = "0";
    private string _responseTimeText = "—";
    private string _healthStatusText = "Standby";
    private string _liveErrorLogs = string.Empty;

    // Port Conflict Banner
    private PortConflictInfo? _activeConflict;
    private bool _hasPortConflict;
    private string _portConflictMessage = string.Empty;

    // Config Editor
    private ManagedConfigFile? _selectedConfigFile;
    private string _configEditorContent = string.Empty;
    private string _configValidationStatus = string.Empty;

    // PHP & Extensions
    private string _selectedPhpVersion = "8.4";
    private string _phpInfoOutput = string.Empty;

    // Virtual Hosts & SSL
    private string _newVhostDomain = "mysite.vngp";
    private string _newVhostDocRoot = "htdocs/mysite";
    private bool _httpsEnabled;
    private bool _trustLocalCert = true;

    // Databases & Backups
    private string _selectedDatabase = "--all-databases";
    private string _newRootPassword = string.Empty;
    private string _dbConfigHost = "localhost";
    private int _dbConfigPort = 3306;
    private string _dbConfigUser = "root";
    private string _dbConfigSslRequired = "auto";
    private BackupItem? _selectedBackup;
    private bool _autoBackupEnabled;
    private int _autoBackupIntervalHours = 24;

    // Component Downloader Modal
    private bool _isDownloadPopupOpen;
    private string _downloadPopupTitle = "Download Component";
    private string _downloadPopupComponentKey = "apache";
    private bool _isDownloadingComponent;
    private bool _isRefreshingVersions;
    private int _downloadProgressPercent;
    private string _downloadStatusText = string.Empty;
    private CancellationTokenSource? _downloadCts;
    private string _tunnelStatusText = "Offline";
    private ServerState _tunnelState = ServerState.Stopped;
    private string _tunnelPublicUrl = string.Empty;
    private string _tunnelLogs = string.Empty;
    private string _tunnelToken = string.Empty;
    private bool _blockPhpMyAdminOnTunnel = true;
    private string _cloudflaredInstalledText = "Not installed";
    private bool _isDefaultRootPasswordWarning = true;

    // Projects & Logs
    private string _newProjectName = string.Empty;
    private string _selectedLogType = "Apache Error";
    private string _logViewerContent = string.Empty;

    // Settings
    private int _settingsApachePort = 80;
    private int _settingsApacheSslPort = 443;
    private int _settingsMySqlPort = 3306;
    private int _settingsBufferPoolMb = 128;
    private bool _settingsMinimizeToTray = true;
    private bool _settingsCloseToTray = true;
    private bool _settingsStartWithWindows;
    private bool _settingsAutoStartServers;
    private bool _settingsAutoRestartOnCrash = true;
    private bool _settingsRemoteAccess;
    private string _settingsSiteName = "site.vngp";
    private string _settingsDocumentRoot = "htdocs";
    private string _newEnvVarName = string.Empty;
    private string _newEnvVarValue = string.Empty;
    private string _newEnvVarDescription = string.Empty;
    private bool _isAddEnvVarPopupOpen;
    private string _envVarPopupError = string.Empty;
    private string _embeddedUrl = "http://site.vngp/";
    private bool _embeddedInitializedOnce;
    private bool _isFullscreenSite;

    public event Action? RequestExit;
    public event Func<string, Task>? NavigateInAppRequested;
    public event Func<string, Task>? OpenInNewTabRequested;
    public event Action? WebViewBackRequested;
    public event Action? WebViewForwardRequested;
    public event Action? WebViewReloadRequested;
    public event Action<bool>? FullscreenChanged;
    public event Action? SiteConfigChanged;
    public event Func<Task>? PrewarmWebViewRequested;

    public ObservableCollection<ManagedConfigFile> ManagedConfigs { get; } = new();
    public ObservableCollection<string> AvailablePhpVersions { get; } = new();
    public ObservableCollection<PhpExtensionItem> PhpExtensions { get; } = new();
    public ObservableCollection<VirtualHostItem> VirtualHosts { get; } = new();
    public ObservableCollection<string> Databases { get; } = new();
    public ObservableCollection<BackupItem> Backups { get; } = new();
    public ObservableCollection<ProjectItem> Projects { get; } = new();
    public ObservableCollection<EnvVarItem> EnvironmentVariables { get; } = new();
    public ObservableCollection<ComponentVersionOption> DownloadOptions { get; } = new();
    public ObservableCollection<string> DbSslOptions { get; } = new() { "auto", "true", "false" };
    public ObservableCollection<string> LogTypes { get; } = new() { "Apache Error", "Apache Access", "MySQL Error", "PHP Error", "App Log" };

    public MainViewModel()
    {
        Paths = new PathService();
        Logger = new AppLogger(Paths);
        Settings = new SettingsService(Paths, Logger);
        Settings.Load();

        Ports = new PortService();
        Initializer = new ServerInitializerService(Paths, Settings, Logger);
        ProcessManager = new ProcessManagerService(Paths, Settings, Ports, Initializer, Logger);
        Monitoring = new MonitoringService(Paths, Settings, Ports, ProcessManager);
        ConfigManager = new ConfigManagerService(Paths, ProcessManager, Logger);
        PhpManager = new PhpManagerService(Paths, Settings, Initializer, ProcessManager, Logger);
        VhostSsl = new VirtualHostSslService(Paths, Settings, Initializer, ProcessManager, Logger);
        DbBackupSecurity = new DatabaseBackupSecurityService(Paths, Settings, Initializer, Logger);
        Tunnel = new CloudflareTunnelService(Paths, Logger);
        Downloader = new ComponentDownloaderService(Paths, Settings, Initializer, Logger);
        Tunnel.StateChanged += () => System.Windows.Application.Current?.Dispatcher.Invoke(SyncTunnelState);
        Tunnel.LogAppended += text => System.Windows.Application.Current?.Dispatcher.Invoke(() => TunnelLogs = text);

        LoadSettingsIntoFields();

        StartAllCommand = new AsyncRelayCommand(() => RunOpAsync(() => ProcessManager.StartAllAsync(_cts.Token)));
        StopAllCommand = new AsyncRelayCommand(() => RunOpAsync(() => ProcessManager.StopAllAsync(_cts.Token)));
        RestartAllCommand = new AsyncRelayCommand(() => RunOpAsync(() => ProcessManager.RestartAllAsync(_cts.Token)));

        StartApacheCommand = new AsyncRelayCommand(StartApacheWithCheckAsync);
        StopApacheCommand = new AsyncRelayCommand(() => RunOpAsync(() => ProcessManager.StopApacheAsync(_cts.Token)));
        RestartApacheCommand = new AsyncRelayCommand(() => RunOpAsync(() => ProcessManager.RestartApacheAsync(_cts.Token)));

        StartMySqlCommand = new AsyncRelayCommand(StartMySqlWithCheckAsync);
        StopMySqlCommand = new AsyncRelayCommand(() => RunOpAsync(() => ProcessManager.StopMySqlAsync(_cts.Token)));
        RestartMySqlCommand = new AsyncRelayCommand(() => RunOpAsync(() => ProcessManager.RestartMySqlAsync(_cts.Token)));

        OpenLocalhostCommand = new AsyncRelayCommand(() => EnsureServersAndNavigateInAppAsync(GetLocalhostUrl(), enterFullscreen: true, openInNewTab: false));
        OpenLocalhostNewTabCommand = new AsyncRelayCommand(() => EnsureServersAndNavigateInAppAsync(GetLocalhostUrl(), enterFullscreen: true, openInNewTab: true));
        OpenPhpMyAdminCommand = new AsyncRelayCommand(OpenPhpMyAdminWithCheckAsync);
        OpenBillCraftAdminCommand = new AsyncRelayCommand(() => EnsureServersAndNavigateInAppAsync($"{GetLocalhostUrl().TrimEnd('/')}/admin.php", enterFullscreen: true, openInNewTab: ActiveTabIndex == 7));
        NavigateEmbeddedUrlCommand = new AsyncRelayCommand(() => NavigateSmartInputAsync(EmbeddedUrl));
        OpenExternalBrowserCommand = new RelayCommand(() =>
        {
            string url = string.IsNullOrWhiteSpace(EmbeddedUrl) ? GetLocalhostUrl() : EmbeddedUrl;
            OpenBrowser(url);
        });
        WebViewBackCommand = new RelayCommand(() => WebViewBackRequested?.Invoke());
        WebViewForwardCommand = new RelayCommand(() => WebViewForwardRequested?.Invoke());
        WebViewReloadCommand = new RelayCommand(() => WebViewReloadRequested?.Invoke());
        ToggleFullscreenCommand = new RelayCommand(() => SetFullscreen(!IsFullscreenSite));
        ExitFullscreenCommand = new RelayCommand(() => SetFullscreen(false));
        CloseSiteToControlPanelCommand = new RelayCommand(() =>
        {
            SetFullscreen(false);
            ActiveTabIndex = 0;
        });
        OpenProjectFolderCommand = new RelayCommand(() => OpenShellFolder(Paths.HtdocsDir));
        OpenConfigurationCommand = new RelayCommand(() => ActiveTabIndex = 1);
        ViewLogsCommand = new RelayCommand(() => { ActiveTabIndex = 5; RefreshSelectedLog(); });
        SettingsTabCommand = new RelayCommand(() => ActiveTabIndex = 6);
        ExitCommand = new AsyncRelayCommand(ExitCleanlyAsync);

        PhpConfigCommand = new RelayCommand(() =>
        {
            ActiveTabIndex = 1;
            SelectedConfigFile = ManagedConfigs.FirstOrDefault(c => c.Key == "php");
        });
        PhpInfoCommand = new AsyncRelayCommand(LoadPhpInfoAsync);

        SaveAndValidateConfigCommand = new AsyncRelayCommand(SaveConfigAsync);
        RestoreConfigBackupCommand = new RelayCommand(RestoreConfigBackup);

        SwitchPhpVersionCommand = new AsyncRelayCommand(SwitchPhpVersionAsync);
        ApplyPhpExtensionsCommand = new AsyncRelayCommand(ApplyPhpExtensionsAsync);

        AddVirtualHostCommand = new AsyncRelayCommand(AddVirtualHostAsync);
        RemoveVirtualHostCommand = new AsyncRelayCommand(p => RemoveVirtualHostAsync(p as string));
        SyncHostsFileCommand = new AsyncRelayCommand(() => RunOpAsync(() => VhostSsl.SyncWindowsHostsFileAsync(_cts.Token)));
        ApplyHttpsCommand = new AsyncRelayCommand(ApplyHttpsAsync);

        ChangeRootPasswordCommand = new AsyncRelayCommand(ChangeRootPasswordAsync);
        SaveDbConfigCommand = new AsyncRelayCommand(SaveDbConfigAsync);
        BackupNowCommand = new AsyncRelayCommand(() => RunOpAsync(() => DbBackupSecurity.BackupDatabaseAsync(SelectedDatabase, _cts.Token), RefreshDatabasesAndBackupsAsync));
        RestoreBackupCommand = new AsyncRelayCommand(RestoreSelectedBackupAsync);
        RefreshDatabasesCommand = new AsyncRelayCommand(RefreshDatabasesAndBackupsAsync);

        CreateProjectCommand = new RelayCommand(CreateProject);
        OpenFolderCommand = new RelayCommand(p => { if (p is string s) OpenShellFolder(s); });
        OpenUrlCommand = new AsyncRelayCommand(p => p is string u ? EnsureServersAndNavigateInAppAsync(u, enterFullscreen: true) : Task.CompletedTask);
        RefreshSelectedLogCommand = new RelayCommand(RefreshSelectedLog);
        ClearSelectedLogCommand = new RelayCommand(ClearSelectedLog);

        SaveSettingsCommand = new AsyncRelayCommand(SaveSettingsAsync);
        OpenAddEnvVarPopupCommand = new RelayCommand(() =>
        {
            NewEnvVarName = string.Empty;
            NewEnvVarValue = string.Empty;
            NewEnvVarDescription = string.Empty;
            EnvVarPopupError = string.Empty;
            IsAddEnvVarPopupOpen = true;
        });
        CloseAddEnvVarPopupCommand = new RelayCommand(() =>
        {
            IsAddEnvVarPopupOpen = false;
            EnvVarPopupError = string.Empty;
        });
        AddEnvVarCommand = new RelayCommand(AddEnvVar);
        RemoveEnvVarCommand = new RelayCommand(p => RemoveEnvVar(p as EnvVarItem));
        ResetEnvVarsCommand = new RelayCommand(ResetEnvVarsToDefault);
        SaveEnvVarsCommand = new AsyncRelayCommand(SaveEnvVarsAsync);
        ApplyPortConflictFixCommand = new AsyncRelayCommand(FixPortConflictAsync);
        OpenDownloadPopupCommand = new RelayCommand(p => OpenDownloadPopup(p as string ?? "apache"));
        CloseDownloadPopupCommand = new RelayCommand(() =>
        {
            if (!IsDownloadingComponent)
                IsDownloadPopupOpen = false;
        });
        StartComponentDownloadCommand = new AsyncRelayCommand(p => DownloadSelectedComponentAsync(p as ComponentVersionOption));
        RefreshDownloadVersionsCommand = new AsyncRelayCommand(() => RefreshDownloadVersionsAsync(_downloadPopupComponentKey, forceRefresh: true));
        InstallComponentFromZipCommand = new AsyncRelayCommand(InstallComponentFromLocalZipAsync);
        CancelComponentDownloadCommand = new RelayCommand(() => _downloadCts?.Cancel());
        DownloadCloudflaredCommand = new AsyncRelayCommand(DownloadCloudflaredAsync);
        StartQuickTunnelCommand = new AsyncRelayCommand(StartQuickTunnelAsync);
        StartNamedTunnelCommand = new AsyncRelayCommand(StartNamedTunnelAsync);
        StopTunnelCommand = new RelayCommand(() => { Tunnel.StopTunnel(); SyncTunnelState(); SetStatus("Cloudflare Tunnel stopped.", false); });
        CopyTunnelUrlCommand = new RelayCommand(CopyTunnelUrl);
        OpenTunnelUrlCommand = new RelayCommand(() =>
        {
            if (TunnelPublicUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                OpenBrowser(TunnelPublicUrl);
        });
        InstallWindowsServicesCommand = new AsyncRelayCommand(() => RunOpAsync(() => ProcessManager.InstallWindowsServicesAsync(_cts.Token)));
        UninstallWindowsServicesCommand = new AsyncRelayCommand(() => RunOpAsync(() => ProcessManager.UninstallWindowsServicesAsync(_cts.Token)));
    }

    public async Task InitializeAsync()
    {
        try
        {
            ThemeManager.ApplyTheme("Light");
            SetStatus("Initializing workspace and verifying server configuration...", false);
            await Initializer.InitializeWorkspaceAsync(_cts.Token);

            foreach (var cfg in ConfigManager.GetManagedFiles())
                ManagedConfigs.Add(cfg);
            SelectedConfigFile = ManagedConfigs.FirstOrDefault();

            RefreshPhpSection();
            RefreshVirtualHosts();
            RefreshProjects();
            RefreshEnvironmentVariables();
            RefreshSelectedLog();
            RefreshTunnelInfo();

            if (Settings.Current.AutoStartServers)
            {
                await RunOpAsync(() => ProcessManager.StartAllAsync(_cts.Token));
            }

            await RefreshDatabasesAndBackupsAsync();
            SetStatus("vngpServer ready.", false);
            if (PrewarmWebViewRequested != null)
                _ = PrewarmWebViewRequested.Invoke();
            _ = MonitoringLoopAsync(_cts.Token);
        }
        catch (Exception ex)
        {
            Logger.Error("Startup initialization failed", ex);
            SetStatus($"Initialization warning: {ex.Message}", true);
        }
    }

    private async Task MonitoringLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(2500));
        int tickCount = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                tickCount++;
                bool inWebTab = ActiveTabIndex == 7;
                if (inWebTab && (tickCount % 3 != 0))
                    continue;

                var snap = await Monitoring.CollectSnapshotAsync(lightweightMode: inWebTab, ct);

                // Crash detection & recovery
                if (Settings.Current.AutoRestartOnCrash)
                {
                    if (ProcessManager.ExpectApacheRunning && snap.Apache.State == ServerState.Stopped && !ProcessManager.IsApacheStarting)
                    {
                        Logger.Warn("Apache unexpected exit detected! Attempting automatic recovery...");
                        _ = ProcessManager.StartApacheAsync(ct);
                    }
                    if (ProcessManager.ExpectMySqlRunning && snap.MySql.State == ServerState.Stopped && !ProcessManager.IsMySqlStarting)
                    {
                        Logger.Warn("MySQL unexpected exit detected! Attempting automatic recovery...");
                        _ = ProcessManager.StartMySqlAsync(ct);
                    }
                }

                // Automatic scheduled backup check
                if (Settings.Current.AutoBackupEnabled && snap.MySql.State == ServerState.Running)
                {
                    var last = Settings.Current.LastAutoBackupUtc ?? DateTime.MinValue;
                    if ((DateTime.UtcNow - last).TotalHours >= Math.Max(1, Settings.Current.AutoBackupIntervalHours))
                    {
                        Settings.Current.LastAutoBackupUtc = DateTime.UtcNow;
                        Settings.Save();
                        _ = DbBackupSecurity.BackupDatabaseAsync("--all-databases", ct);
                    }
                }

                System.Windows.Application.Current?.Dispatcher.Invoke(() => ApplySnapshot(snap));
            }
        }
        catch (OperationCanceledException) { }
    }

    private void ApplySnapshot(MonitoringSnapshot snap)
    {
        ApacheStatus = snap.Apache.StatusText;
        ApachePid = snap.Apache.PidText;
        ApachePort = snap.Apache.PortText;
        ApacheState = snap.Apache.State;

        MySqlStatus = snap.MySql.StatusText;
        MySqlPid = snap.MySql.PidText;
        MySqlPort = snap.MySql.PortText;
        MySqlState = snap.MySql.State;

        PhpStatus = snap.Php.StatusText;
        PhpState = snap.Php.State;

        PmaStatus = snap.PhpMyAdmin.StatusText;
        PmaPort = snap.PhpMyAdmin.PortText;
        PmaState = snap.PhpMyAdmin.State;

        ApacheCpuText = $"{snap.Apache.CpuPercent:F1}%";
        ApacheRamText = $"{snap.Apache.RamMb:F1} MB";
        MySqlCpuText = $"{snap.MySql.CpuPercent:F1}%";
        MySqlRamText = $"{snap.MySql.RamMb:F1} MB";

        var maxUptime = new[] { snap.Apache.Uptime, snap.MySql.Uptime }
            .Where(u => u.HasValue)
            .Select(u => u!.Value)
            .DefaultIfEmpty(TimeSpan.Zero)
            .Max();
        UptimeText = maxUptime.ToString(@"hh\:mm\:ss");

        ActiveProcessesText = snap.ActiveProcesses.ToString();
        ActiveDbConnsText = snap.ActiveDbConnections.ToString();
        ResponseTimeText = snap.ResponseTimeMs.HasValue ? $"{snap.ResponseTimeMs} ms" : "—";
        HealthStatusText = snap.HealthStatus;
        LiveErrorLogs = snap.LiveErrorLogs;

        var conflict = snap.ApacheConflict ?? snap.ApacheSslConflict ?? snap.MySqlConflict;
        _activeConflict = conflict;
        HasPortConflict = conflict != null;
        PortConflictMessage = conflict == null
            ? string.Empty
            : $"{conflict.ServiceName} conflict on port {conflict.Port}: {conflict.ProcessName} (PID {conflict.Pid}). Suggested free port: {conflict.SuggestedPort}.";
    }

    private async Task FixPortConflictAsync()
    {
        if (_activeConflict == null) return;
        var c = _activeConflict;
        if (c.ServiceName.Contains("HTTPS", StringComparison.OrdinalIgnoreCase))
            Settings.Current.ApacheSslPort = c.SuggestedPort;
        else if (c.ServiceName.Contains("Apache", StringComparison.OrdinalIgnoreCase))
            Settings.Current.ApachePort = c.SuggestedPort;
        else if (c.ServiceName.Contains("MySQL", StringComparison.OrdinalIgnoreCase))
            Settings.Current.MySqlPort = c.SuggestedPort;

        Settings.Save();
        LoadSettingsIntoFields();
        Initializer.RegenerateAllConfigs();
        SetStatus($"Updated {c.ServiceName} port to {c.SuggestedPort} and regenerated configs (Localhost & phpMyAdmin URLs updated).", false);
        await Task.CompletedTask;
    }

    private async Task RunOpAsync(Func<Task<OperationResult>> op, Func<Task>? after = null)
    {
        IsBusy = true;
        try
        {
            var res = await op();
            SetStatus(res.Message, !res.Success);
            if (after != null) await after();
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void LoadSettingsIntoFields()
    {
        var s = Settings.Current;
        SettingsApachePort = s.ApachePort;
        SettingsApacheSslPort = s.ApacheSslPort;
        SettingsMySqlPort = s.MySqlPort;
        SettingsBufferPoolMb = s.MySqlBufferPoolMb;
        SettingsMinimizeToTray = s.MinimizeToTray;
        SettingsCloseToTray = s.CloseToTray;
        SettingsStartWithWindows = s.StartWithWindows;
        SettingsAutoStartServers = s.AutoStartServers;
        SettingsAutoRestartOnCrash = s.AutoRestartOnCrash;
        SettingsRemoteAccess = s.RemoteAccessEnabled;
        SettingsSiteName = string.IsNullOrWhiteSpace(s.SiteName) ? "site.vngp" : s.SiteName;
        SettingsDocumentRoot = string.IsNullOrWhiteSpace(s.DocumentRootRelative) ? Paths.HtdocsDir : s.DocumentRootRelative;
        DbConfigHost = string.IsNullOrWhiteSpace(s.DbHost) ? "localhost" : s.DbHost;
        DbConfigPort = s.MySqlPort > 0 ? s.MySqlPort : 3306;
        DbConfigUser = string.IsNullOrWhiteSpace(s.MySqlRootUser) ? "root" : s.MySqlRootUser;
        DbConfigSslRequired = string.IsNullOrWhiteSpace(s.DbSslRequired) ? "auto" : s.DbSslRequired;
        BlockPhpMyAdminOnTunnel = s.BlockPhpMyAdminOnTunnel;
        TunnelToken = Settings.GetCloudflareTunnelToken();
        IsDefaultRootPasswordWarning = string.Equals(Settings.GetMySqlRootPassword(), "root", StringComparison.Ordinal);
        HttpsEnabled = s.HttpsEnabled;
        SelectedPhpVersion = s.ActivePhpVersion;
        AutoBackupEnabled = s.AutoBackupEnabled;
        AutoBackupIntervalHours = s.AutoBackupIntervalHours;
    }

    private async Task SaveSettingsAsync()
    {
        var s = Settings.Current;
        string normalizedSite = ServerInitializerService.NormalizeSiteHost(SettingsSiteName);
        bool siteNameChanged = !string.Equals(s.SiteName, normalizedSite, StringComparison.OrdinalIgnoreCase);
        string normalizedDocRoot = string.IsNullOrWhiteSpace(SettingsDocumentRoot) ? "htdocs" : SettingsDocumentRoot.Trim();
        bool docRootChanged = !string.Equals(s.DocumentRootRelative, normalizedDocRoot, StringComparison.OrdinalIgnoreCase);
        bool portsOrBindChanged = s.ApachePort != SettingsApachePort ||
                                  s.ApacheSslPort != SettingsApacheSslPort ||
                                  s.MySqlPort != SettingsMySqlPort ||
                                  s.MySqlBufferPoolMb != SettingsBufferPoolMb ||
                                  s.RemoteAccessEnabled != SettingsRemoteAccess ||
                                  siteNameChanged ||
                                  docRootChanged;

        s.SiteName = normalizedSite;
        SettingsSiteName = normalizedSite;
        s.DocumentRootRelative = normalizedDocRoot;
        SettingsDocumentRoot = normalizedDocRoot;
        Paths.SetCustomHtdocsDir(normalizedDocRoot);
        s.ApachePort = SettingsApachePort;
        s.ApacheSslPort = SettingsApacheSslPort;
        s.MySqlPort = SettingsMySqlPort;
        s.MySqlBufferPoolMb = Math.Clamp(SettingsBufferPoolMb, 32, 4096);
        s.MinimizeToTray = SettingsMinimizeToTray;
        s.CloseToTray = SettingsCloseToTray;
        s.AutoStartServers = SettingsAutoStartServers;
        s.AutoRestartOnCrash = SettingsAutoRestartOnCrash;
        s.RemoteAccessEnabled = SettingsRemoteAccess;
        s.BindAddress = SettingsRemoteAccess ? "0.0.0.0" : "127.0.0.1";
        s.Theme = "Light";
        s.AutoBackupEnabled = AutoBackupEnabled;
        s.AutoBackupIntervalHours = Math.Max(1, AutoBackupIntervalHours);

        if (s.StartWithWindows != SettingsStartWithWindows)
            Settings.ApplyWindowsStartup(SettingsStartWithWindows);
        else
            Settings.Save();

        if (portsOrBindChanged)
        {
            Initializer.RegenerateAllConfigs();
            if (SelectedConfigFile != null)
                ConfigEditorContent = ConfigManager.ReadConfig(SelectedConfigFile);
        }

        if (siteNameChanged)
        {
            OnPropertyChanged(nameof(SiteDisplayName));
            OnPropertyChanged(nameof(OpenSiteButtonText));
            EmbeddedUrl = GetLocalhostUrl();
            SiteConfigChanged?.Invoke();
            if (ProcessManager.GetApacheProcesses().Count > 0)
            {
                await ProcessManager.RestartApacheAsync(_cts.Token);
            }
        }

        SetStatus($"Settings saved (Site: {SiteDisplayName}).", false);
        await Task.CompletedTask;
    }

    private void RefreshPhpSection()
    {
        AvailablePhpVersions.Clear();
        foreach (var v in PhpManager.GetAvailableVersions())
            AvailablePhpVersions.Add(v);

        if (!AvailablePhpVersions.Contains(SelectedPhpVersion) && AvailablePhpVersions.Count > 0)
            SelectedPhpVersion = AvailablePhpVersions[0];

        PhpExtensions.Clear();
        foreach (var ext in PhpManager.GetExtensions())
            PhpExtensions.Add(ext);
    }

    private async Task SwitchPhpVersionAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedPhpVersion)) return;
        await RunOpAsync(() => PhpManager.SwitchPhpVersionAsync(SelectedPhpVersion, _cts.Token), () =>
        {
            RefreshPhpSection();
            return Task.CompletedTask;
        });
    }

    private async Task ApplyPhpExtensionsAsync()
    {
        foreach (var ext in PhpExtensions.Where(e => !e.IsBuiltIn && e.IsAvailable))
        {
            PhpManager.SetExtensionState(ext.Name, ext.IsEnabled);
        }
        if (ProcessManager.GetApacheProcesses().Count > 0)
        {
            await RunOpAsync(() => ProcessManager.RestartApacheAsync(_cts.Token));
        }
        else
        {
            SetStatus("PHP extension settings saved to php.ini.", false);
        }
    }

    private async Task LoadPhpInfoAsync()
    {
        ActiveTabIndex = 2;
        PhpInfoOutput = await PhpManager.GetPhpInfoTextAsync(_cts.Token);
    }

    private async Task SaveConfigAsync()
    {
        if (SelectedConfigFile == null) return;
        IsBusy = true;
        try
        {
            var res = await ConfigManager.SaveAndValidateAsync(SelectedConfigFile, ConfigEditorContent, _cts.Token);
            ConfigValidationStatus = res.Message;
            SetStatus(res.Message, !res.Success);
            if (!res.Success)
                ConfigEditorContent = ConfigManager.ReadConfig(SelectedConfigFile);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RestoreConfigBackup()
    {
        if (SelectedConfigFile == null) return;
        var res = ConfigManager.RestoreLatestBackup(SelectedConfigFile);
        ConfigValidationStatus = res.Message;
        SetStatus(res.Message, !res.Success);
        if (res.Success)
            ConfigEditorContent = ConfigManager.ReadConfig(SelectedConfigFile);
    }

    private void RefreshVirtualHosts()
    {
        VirtualHosts.Clear();
        foreach (var vh in Settings.Current.VirtualHosts)
            VirtualHosts.Add(vh);
    }

    private async Task AddVirtualHostAsync()
    {
        var item = new VirtualHostItem
        {
            Domain = NewVhostDomain,
            DocumentRoot = NewVhostDocRoot,
            Enabled = true
        };
        await RunOpAsync(() => VhostSsl.AddOrUpdateVirtualHostAsync(item, _cts.Token), () =>
        {
            RefreshVirtualHosts();
            return Task.CompletedTask;
        });
    }

    private async Task RemoveVirtualHostAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        await RunOpAsync(() => VhostSsl.RemoveVirtualHostAsync(id, _cts.Token), () =>
        {
            RefreshVirtualHosts();
            return Task.CompletedTask;
        });
    }

    private async Task ApplyHttpsAsync()
    {
        await RunOpAsync(() => VhostSsl.SetHttpsEnabledAsync(HttpsEnabled, TrustLocalCert, _cts.Token));
    }

    private async Task RefreshDatabasesAndBackupsAsync()
    {
        var dbs = await DbBackupSecurity.ListDatabasesAsync(_cts.Token);
        var bks = DbBackupSecurity.GetBackups();
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            Databases.Clear();
            Databases.Add("--all-databases");
            foreach (var d in dbs) Databases.Add(d);
            if (!Databases.Contains(SelectedDatabase)) SelectedDatabase = "--all-databases";

            Backups.Clear();
            foreach (var b in bks) Backups.Add(b);
        });
    }

    private async Task StartApacheWithCheckAsync()
    {
        if (!Downloader.IsInstalled("apache"))
        {
            SetStatus("Apache is not downloaded yet. Download Apache first!", true);
            OpenDownloadPopup("apache");
            return;
        }
        await RunOpAsync(() => ProcessManager.StartApacheAsync(_cts.Token));
    }

    private async Task StartMySqlWithCheckAsync()
    {
        if (!Downloader.IsInstalled("mysql"))
        {
            SetStatus("MySQL is not downloaded yet. Download MySQL first!", true);
            OpenDownloadPopup("mysql");
            return;
        }
        await RunOpAsync(() => ProcessManager.StartMySqlAsync(_cts.Token));
    }

    private async Task OpenPhpMyAdminWithCheckAsync()
    {
        if (!Downloader.IsInstalled("phpmyadmin"))
        {
            SetStatus("phpMyAdmin is not downloaded yet. Download phpMyAdmin first!", true);
            OpenDownloadPopup("phpmyadmin");
            return;
        }
        await EnsureServersAndNavigateInAppAsync(GetPhpMyAdminUrl(), enterFullscreen: true, openInNewTab: ActiveTabIndex == 7);
    }

    private void OpenDownloadPopup(string componentKey)
    {
        string key = (componentKey ?? "apache").Trim().ToLowerInvariant();
        _downloadPopupComponentKey = key;
        DownloadPopupTitle = key switch
        {
            "apache" => "Download Apache HTTP Server",
            "mysql" => "Download MySQL Community Server",
            "php" => "Download PHP Runtime",
            "phpmyadmin" => "Download phpMyAdmin",
            _ => "Download Component"
        };
        DownloadOptions.Clear();
        foreach (var opt in Downloader.GetVersions(key))
            DownloadOptions.Add(opt);

        DownloadProgressPercent = 0;
        DownloadStatusText = Downloader.IsInstalled(key)
            ? $"Already installed. Checking official servers for latest {key} versions..."
            : $"Checking official servers for latest {key} versions...";
        IsDownloadPopupOpen = true;
        _ = RefreshDownloadVersionsAsync(key, forceRefresh: false);
    }

    private async Task RefreshDownloadVersionsAsync(string componentKey, bool forceRefresh)
    {
        if (IsRefreshingVersions || IsDownloadingComponent) return;
        IsRefreshingVersions = true;
        try
        {
            DownloadStatusText = $"Checking official servers for latest {componentKey} versions...";
            var (options, fromLive, message) = await Downloader.RefreshVersionsAsync(componentKey, forceRefresh, _cts.Token);
            if (_downloadPopupComponentKey == componentKey)
            {
                DownloadOptions.Clear();
                foreach (var opt in options)
                    DownloadOptions.Add(opt);
                DownloadStatusText = message;
            }
            if (fromLive)
                Logger.Info($"Refreshed live versions for {componentKey}: {options.Count} options.");
        }
        finally
        {
            IsRefreshingVersions = false;
        }
    }

    private async Task DownloadSelectedComponentAsync(ComponentVersionOption? option)
    {
        if (option == null || IsDownloadingComponent) return;
        IsDownloadingComponent = true;
        _downloadCts?.Dispose();
        _downloadCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        try
        {
            var res = await Downloader.DownloadAndInstallAsync(
                option,
                (pct, msg) => System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                {
                    DownloadProgressPercent = pct;
                    DownloadStatusText = msg;
                }),
                _downloadCts.Token);

            DownloadStatusText = res.Message;
            SetStatus(res.Message, !res.Success);
            if (res.Success)
                RefreshPhpSection();
        }
        finally
        {
            IsDownloadingComponent = false;
        }
    }

    private async Task InstallComponentFromLocalZipAsync()
    {
        if (IsDownloadingComponent) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"Select {_downloadPopupComponentKey} ZIP archive",
            Filter = "ZIP Archives (*.zip)|*.zip|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        IsDownloadingComponent = true;
        _downloadCts?.Dispose();
        _downloadCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        try
        {
            var res = await Downloader.InstallFromLocalZipAsync(
                _downloadPopupComponentKey,
                dlg.FileName,
                null,
                (pct, msg) => System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                {
                    DownloadProgressPercent = pct;
                    DownloadStatusText = msg;
                }),
                _downloadCts.Token);

            DownloadStatusText = res.Message;
            SetStatus(res.Message, !res.Success);
            if (res.Success)
                RefreshPhpSection();
        }
        finally
        {
            IsDownloadingComponent = false;
        }
    }

    private async Task ChangeRootPasswordAsync()
    {
        var pwd = NewRootPassword;
        if (string.IsNullOrWhiteSpace(pwd))
        {
            SetStatus("Enter a new MySQL root password first.", true);
            return;
        }
        await RunOpAsync(() => DbBackupSecurity.ChangeMySqlRootPasswordAsync(pwd, _cts.Token));
        RefreshEnvironmentVariables();
        IsDefaultRootPasswordWarning = string.Equals(Settings.GetMySqlRootPassword(), "root", StringComparison.Ordinal);
        NewRootPassword = string.Empty;
    }

    private async Task SaveDbConfigAsync()
    {
        var s = Settings.Current;
        string host = string.IsNullOrWhiteSpace(DbConfigHost) ? "localhost" : DbConfigHost.Trim();
        int port = DbConfigPort > 0 && DbConfigPort < 65536 ? DbConfigPort : 3306;
        string user = string.IsNullOrWhiteSpace(DbConfigUser) ? "root" : DbConfigUser.Trim();
        string ssl = (DbConfigSslRequired ?? "auto").Trim().ToLowerInvariant();
        if (ssl != "true" && ssl != "false") ssl = "auto";

        bool portChanged = s.MySqlPort != port;
        s.DbHost = host;
        s.MySqlPort = port;
        s.MySqlRootUser = user;
        s.DbSslRequired = ssl;
        SettingsMySqlPort = port;

        Settings.UpsertEnvironmentVariable("BILLCRAFT_ACCOUNT_DB_HOST", host, "MySQL host (account_db_config.php)");
        Settings.UpsertEnvironmentVariable("BILLCRAFT_ACCOUNT_DB_PORT", port.ToString(), "MySQL port (account_db_config.php)");
        Settings.UpsertEnvironmentVariable("BILLCRAFT_ACCOUNT_DB_USER", user, "MySQL username (account_db_config.php)");
        Settings.UpsertEnvironmentVariable("BILLCRAFT_ACCOUNT_DB_SSL", ssl == "auto" ? "" : ssl, "SSL: true, false, or empty (auto)");
        Settings.Save();

        if (!string.IsNullOrWhiteSpace(NewRootPassword))
        {
            await ChangeRootPasswordAsync();
        }

        Initializer.RegenerateAllConfigs();
        RefreshEnvironmentVariables();

        if (portChanged)
        {
            var my = ProcessManager.GetMySqlProcesses();
            bool myRunning = my.Count > 0;
            foreach (var p in my) p.Dispose();
            if (myRunning)
                await RunOpAsync(() => ProcessManager.RestartMySqlAsync(_cts.Token));
        }

        var ap = ProcessManager.GetApacheProcesses();
        bool apRunning = ap.Count > 0;
        foreach (var p in ap) p.Dispose();
        if (apRunning)
            await RunOpAsync(() => ProcessManager.RestartApacheAsync(_cts.Token));

        SetStatus($"DB config saved (Host: {host}, Port: {port}, User: {user}, SSL: {ssl}).", false);
    }

    private void RefreshTunnelInfo()
    {
        string? exe = Tunnel.FindCloudflaredExe();
        CloudflaredInstalledText = exe != null ? $"Installed ({exe})" : "Not installed — click Download cloudflared";
        IsDefaultRootPasswordWarning = string.Equals(Settings.GetMySqlRootPassword(), "root", StringComparison.Ordinal);
        SyncTunnelState();
    }

    private void SyncTunnelState()
    {
        TunnelState = Tunnel.State;
        TunnelStatusText = Tunnel.StatusText;
        TunnelPublicUrl = Tunnel.PublicUrl;
    }

    private async Task DownloadCloudflaredAsync()
    {
        IsBusy = true;
        try
        {
            var res = await Tunnel.DownloadCloudflaredAsync(msg => System.Windows.Application.Current?.Dispatcher.Invoke(() => SetStatus(msg, false)), _cts.Token);
            SetStatus(res.Message, !res.Success);
            RefreshTunnelInfo();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task StartQuickTunnelAsync()
    {
        if (Tunnel.FindCloudflaredExe() == null)
        {
            SetStatus("cloudflared not found. Click 'Download cloudflared' first.", true);
            return;
        }
        Settings.Current.BlockPhpMyAdminOnTunnel = BlockPhpMyAdminOnTunnel;
        Settings.Save();
        Initializer.EnsureApacheConfigs(forceOverwrite: true);

        var ap = ProcessManager.GetApacheProcesses();
        bool apRunning = ap.Count > 0;
        foreach (var p in ap) p.Dispose();
        if (!apRunning)
        {
            SetStatus("Starting Apache before opening Cloudflare Tunnel...", false);
            var apRes = await ProcessManager.StartApacheAsync(_cts.Token);
            if (!apRes.Success)
            {
                SetStatus(apRes.Message, true);
                return;
            }
        }

        var res = Tunnel.StartQuickTunnel(Settings.Current.ApachePort);
        SyncTunnelState();
        SetStatus(res.Message, !res.Success);
    }

    private async Task StartNamedTunnelAsync()
    {
        if (Tunnel.FindCloudflaredExe() == null)
        {
            SetStatus("cloudflared not found. Click 'Download cloudflared' first.", true);
            return;
        }
        Settings.Current.BlockPhpMyAdminOnTunnel = BlockPhpMyAdminOnTunnel;
        Settings.SetCloudflareTunnelToken(TunnelToken, save: true);
        Initializer.EnsureApacheConfigs(forceOverwrite: true);

        var ap = ProcessManager.GetApacheProcesses();
        bool apRunning = ap.Count > 0;
        foreach (var p in ap) p.Dispose();
        if (!apRunning)
            await ProcessManager.StartApacheAsync(_cts.Token);

        var res = Tunnel.StartNamedTunnel(TunnelToken);
        SyncTunnelState();
        SetStatus(res.Message, !res.Success);
    }

    private void CopyTunnelUrl()
    {
        if (string.IsNullOrWhiteSpace(TunnelPublicUrl) || !TunnelPublicUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("No public tunnel URL active yet.", true);
            return;
        }
        try
        {
            System.Windows.Clipboard.SetText(TunnelPublicUrl);
            SetStatus("Public URL copied to clipboard.", false);
        }
        catch (Exception ex)
        {
            SetStatus($"Copy failed: {ex.Message}", true);
        }
    }

    private async Task RestoreSelectedBackupAsync()
    {
        if (SelectedBackup == null)
        {
            SetStatus("Select a SQL backup file to restore.", true);
            return;
        }
        await RunOpAsync(() => DbBackupSecurity.RestoreBackupAsync(SelectedBackup.FullPath, null, _cts.Token), RefreshDatabasesAndBackupsAsync);
    }

    private void RefreshEnvironmentVariables()
    {
        EnvironmentVariables.Clear();
        if (Settings.Current.EnvironmentVariables == null || Settings.Current.EnvironmentVariables.Count == 0)
            Settings.Current.EnvironmentVariables = SettingsService.CreateDefaultEnvironmentVariables();
        foreach (var item in Settings.Current.EnvironmentVariables)
        {
            EnvironmentVariables.Add(new EnvVarItem
            {
                Name = item.Name,
                Value = item.Value,
                Description = item.Description
            });
        }
    }

    private void AddEnvVar()
    {
        string name = (NewEnvVarName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
        {
            EnvVarPopupError = "Please enter a variable name.";
            return;
        }
        if (name.Contains(' ') || name.Contains('='))
        {
            EnvVarPopupError = "Variable name cannot contain spaces or '='.";
            return;
        }
        string desc = string.IsNullOrWhiteSpace(NewEnvVarDescription) ? "Custom variable" : NewEnvVarDescription.Trim();
        var existing = EnvironmentVariables.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.Value = NewEnvVarValue ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(NewEnvVarDescription))
                existing.Description = desc;
            RefreshEnvCollectionBindings();
        }
        else
        {
            EnvironmentVariables.Add(new EnvVarItem { Name = name, Value = NewEnvVarValue ?? string.Empty, Description = desc });
        }
        NewEnvVarName = string.Empty;
        NewEnvVarValue = string.Empty;
        NewEnvVarDescription = string.Empty;
        EnvVarPopupError = string.Empty;
        IsAddEnvVarPopupOpen = false;
        SetStatus($"Added '{name}'. Click Save & Apply to push to Apache/PHP.", false);
    }

    private void RemoveEnvVar(EnvVarItem? item)
    {
        if (item == null) return;
        EnvironmentVariables.Remove(item);
        SetStatus($"Removed '{item.Name}'. Click Save & Apply to update Apache/PHP.", false);
    }

    private void ResetEnvVarsToDefault()
    {
        EnvironmentVariables.Clear();
        foreach (var item in SettingsService.CreateDefaultEnvironmentVariables())
            EnvironmentVariables.Add(item);
        SetStatus("Loaded BillCraft defaults (localhost, root, 3306, root, vngpserver). Click Save & Apply.", false);
    }

    private void RefreshEnvCollectionBindings()
    {
        var copy = EnvironmentVariables.ToList();
        EnvironmentVariables.Clear();
        foreach (var item in copy) EnvironmentVariables.Add(item);
    }

    private async Task SaveEnvVarsAsync()
    {
        Settings.Current.EnvironmentVariables = EnvironmentVariables
            .Where(x => !string.IsNullOrWhiteSpace(x.Name))
            .Select(x => new EnvVarItem
            {
                Name = x.Name.Trim(),
                Value = x.Value ?? string.Empty,
                Description = x.Description ?? string.Empty
            })
            .ToList();
        Settings.Save();
        Initializer.EnsureApacheConfigs(forceOverwrite: true);
        if (SelectedConfigFile?.Key == "httpd")
            ConfigEditorContent = ConfigManager.ReadConfig(SelectedConfigFile);

        var ap = ProcessManager.GetApacheProcesses();
        bool running = ap.Count > 0;
        foreach (var p in ap) p.Dispose();
        if (running)
        {
            await RunOpAsync(() => ProcessManager.RestartApacheAsync(_cts.Token));
        }
        SetStatus(running
            ? $"Saved {Settings.Current.EnvironmentVariables.Count} env vars & restarted Apache."
            : $"Saved {Settings.Current.EnvironmentVariables.Count} env vars (will load when Apache starts).", false);
    }

    public static string ResolveInputToUrl(string? input)
    {
        string raw = (input ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
            return "about:newtab";
        if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
            return raw;

        bool hasSpace = raw.Contains(' ');
        bool looksLikeLocal = raw.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) ||
                              raw.StartsWith("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                              raw.StartsWith("[::1]", StringComparison.OrdinalIgnoreCase);
        bool looksLikeDomain = !hasSpace && raw.Contains('.') && !raw.StartsWith('.') && !raw.EndsWith('.');
        if (looksLikeLocal || looksLikeDomain)
            return "http://" + raw;

        return "https://www.google.com/search?q=" + Uri.EscapeDataString(raw);
    }

    public async Task NavigateSmartInputAsync(string? input)
    {
        string resolved = ResolveInputToUrl(input);
        if (IsLocalServerUrl(resolved))
        {
            await EnsureServersAndNavigateInAppAsync(resolved, enterFullscreen: true);
            return;
        }
        ActiveTabIndex = 7;
        _embeddedInitializedOnce = true;
        EmbeddedUrl = resolved == "about:newtab" ? string.Empty : resolved;
        if (!IsFullscreenSite) SetFullscreen(true);
        if (NavigateInAppRequested != null)
            await NavigateInAppRequested.Invoke(resolved);
    }

    private bool IsLocalServerUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        string host = uri.Host;
        string siteHost = GetSiteHost();
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, siteHost, StringComparison.OrdinalIgnoreCase)
            || Settings.Current.VirtualHosts.Any(v => v.Enabled && string.Equals(v.Domain, host, StringComparison.OrdinalIgnoreCase));
    }

    private void RefreshProjects()
    {
        Projects.Clear();
        foreach (var p in DbBackupSecurity.GetProjects())
            Projects.Add(p);
    }

    private void CreateProject()
    {
        var res = DbBackupSecurity.CreateProject(NewProjectName);
        SetStatus(res.Message, !res.Success);
        if (res.Success)
        {
            NewProjectName = string.Empty;
            RefreshProjects();
        }
    }

    private void RefreshSelectedLog()
    {
        string path = SelectedLogType switch
        {
            "Apache Error" => Paths.ApacheErrorLog,
            "Apache Access" => Paths.ApacheAccessLog,
            "MySQL Error" => Paths.MySqlErrorLog,
            "PHP Error" => Paths.PhpErrorLog,
            _ => Paths.AppLog
        };
        var lines = MonitoringService.TailFileLines(path, 250, 65536);
        LogViewerContent = lines.Count == 0 ? "(Log is empty)" : string.Join(Environment.NewLine, lines);
    }

    private void ClearSelectedLog()
    {
        string path = SelectedLogType switch
        {
            "Apache Error" => Paths.ApacheErrorLog,
            "Apache Access" => Paths.ApacheAccessLog,
            "MySQL Error" => Paths.MySqlErrorLog,
            "PHP Error" => Paths.PhpErrorLog,
            _ => Paths.AppLog
        };
        try
        {
            if (File.Exists(path)) File.WriteAllText(path, string.Empty);
            RefreshSelectedLog();
            SetStatus($"Cleared {SelectedLogType} log.", false);
        }
        catch (Exception ex)
        {
            SetStatus($"Cannot clear active log while locked: {ex.Message}", true);
        }
    }

    public string GetSiteHost() => ServerInitializerService.NormalizeSiteHost(Settings.Current.SiteName);
    public string SiteDisplayName => GetSiteHost();
    public string OpenSiteButtonText => $"Open {SiteDisplayName}";

    public string GetLocalhostUrl()
    {
        var s = Settings.Current;
        string host = GetSiteHost();
        if (s.HttpsEnabled)
            return s.ApacheSslPort == 443 ? $"https://{host}/" : $"https://{host}:{s.ApacheSslPort}/";
        return s.ApachePort == 80 ? $"http://{host}/" : $"http://{host}:{s.ApachePort}/";
    }

    public string GetPhpMyAdminUrl()
    {
        var s = Settings.Current;
        string host = GetSiteHost();
        string baseUrl = s.ApachePort == 80 ? $"http://{host}" : $"http://{host}:{s.ApachePort}";
        return $"{baseUrl}/phpmyadmin/";
    }

    public void SetFullscreen(bool fullscreen)
    {
        if (IsFullscreenSite == fullscreen) return;
        IsFullscreenSite = fullscreen;
        FullscreenChanged?.Invoke(fullscreen);
    }

    public async Task EnsureServersAndNavigateInAppAsync(string targetUrl, bool enterFullscreen = true, bool openInNewTab = false)
    {
        if (string.IsNullOrWhiteSpace(targetUrl))
            targetUrl = GetLocalhostUrl();
        if (!targetUrl.Contains("://", StringComparison.Ordinal))
            targetUrl = "http://" + targetUrl;

        ActiveTabIndex = 7;
        _embeddedInitializedOnce = true;
        EmbeddedUrl = targetUrl;
        if (enterFullscreen)
            SetFullscreen(true);

        var (needApache, needMySql) = await Task.Run(() =>
        {
            var ap = ProcessManager.GetApacheProcesses();
            var my = ProcessManager.GetMySqlProcesses();
            bool na = ap.Count == 0;
            bool nm = my.Count == 0;
            foreach (var p in ap) p.Dispose();
            foreach (var p in my) p.Dispose();
            return (na, nm);
        }, _cts.Token);
        if (needApache || needMySql)
        {
            SetStatus($"Starting Apache and MySQL for {SiteDisplayName}...", false);
            IsBusy = true;
            try
            {
                var res = await ProcessManager.StartAllAsync(_cts.Token);
                if (!res.Success)
                {
                    SetStatus(res.Message, true);
                    return;
                }
            }
            finally
            {
                IsBusy = false;
            }
        }

        if (openInNewTab && OpenInNewTabRequested != null)
        {
            await OpenInNewTabRequested.Invoke(targetUrl);
        }
        else if (NavigateInAppRequested != null)
        {
            await NavigateInAppRequested.Invoke(targetUrl);
        }
        SetStatus($"Opened {targetUrl} inside vngpServer.", false);
    }

    private static void OpenBrowser(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    private static void OpenShellFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch { }
    }

    private async Task ExitCleanlyAsync()
    {
        SetStatus("Shutting down tunnel and servers gracefully before exit...", false);
        Tunnel.StopTunnel();
        await ProcessManager.StopAllAsync(CancellationToken.None);
        RequestExit?.Invoke();
    }

    private void SetStatus(string msg, bool isError)
    {
        StatusBanner = msg;
        StatusIsError = isError;
    }

    public void Dispose()
    {
        Tunnel.Dispose();
        _cts.Cancel();
    }

    // Commands
    public ICommand StartAllCommand { get; }
    public ICommand StopAllCommand { get; }
    public ICommand RestartAllCommand { get; }
    public ICommand StartApacheCommand { get; }
    public ICommand StopApacheCommand { get; }
    public ICommand RestartApacheCommand { get; }
    public ICommand StartMySqlCommand { get; }
    public ICommand StopMySqlCommand { get; }
    public ICommand RestartMySqlCommand { get; }
    public ICommand OpenLocalhostCommand { get; }
    public ICommand OpenLocalhostNewTabCommand { get; }
    public ICommand OpenPhpMyAdminCommand { get; }
    public ICommand OpenBillCraftAdminCommand { get; }
    public ICommand NavigateEmbeddedUrlCommand { get; }
    public ICommand OpenExternalBrowserCommand { get; }
    public ICommand WebViewBackCommand { get; }
    public ICommand WebViewForwardCommand { get; }
    public ICommand WebViewReloadCommand { get; }
    public ICommand OpenProjectFolderCommand { get; }
    public ICommand OpenConfigurationCommand { get; }
    public ICommand ViewLogsCommand { get; }
    public ICommand SettingsTabCommand { get; }
    public ICommand ExitCommand { get; }
    public ICommand PhpConfigCommand { get; }
    public ICommand PhpInfoCommand { get; }
    public ICommand SaveAndValidateConfigCommand { get; }
    public ICommand RestoreConfigBackupCommand { get; }
    public ICommand SwitchPhpVersionCommand { get; }
    public ICommand ApplyPhpExtensionsCommand { get; }
    public ICommand AddVirtualHostCommand { get; }
    public ICommand RemoveVirtualHostCommand { get; }
    public ICommand SyncHostsFileCommand { get; }
    public ICommand ApplyHttpsCommand { get; }
    public ICommand ChangeRootPasswordCommand { get; }
    public ICommand SaveDbConfigCommand { get; }
    public ICommand BackupNowCommand { get; }
    public ICommand RestoreBackupCommand { get; }
    public ICommand RefreshDatabasesCommand { get; }
    public ICommand CreateProjectCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand OpenUrlCommand { get; }
    public ICommand RefreshSelectedLogCommand { get; }
    public ICommand ClearSelectedLogCommand { get; }
    public ICommand SaveSettingsCommand { get; }
    public ICommand OpenAddEnvVarPopupCommand { get; }
    public ICommand CloseAddEnvVarPopupCommand { get; }
    public ICommand AddEnvVarCommand { get; }
    public ICommand RemoveEnvVarCommand { get; }
    public ICommand ResetEnvVarsCommand { get; }
    public ICommand SaveEnvVarsCommand { get; }
    public ICommand ToggleFullscreenCommand { get; }
    public ICommand ExitFullscreenCommand { get; }
    public ICommand CloseSiteToControlPanelCommand { get; }
    public ICommand ApplyPortConflictFixCommand { get; }
    public ICommand OpenDownloadPopupCommand { get; }
    public ICommand CloseDownloadPopupCommand { get; }
    public ICommand StartComponentDownloadCommand { get; }
    public ICommand RefreshDownloadVersionsCommand { get; }
    public ICommand InstallComponentFromZipCommand { get; }
    public ICommand CancelComponentDownloadCommand { get; }
    public ICommand DownloadCloudflaredCommand { get; }
    public ICommand StartQuickTunnelCommand { get; }
    public ICommand StartNamedTunnelCommand { get; }
    public ICommand StopTunnelCommand { get; }
    public ICommand CopyTunnelUrlCommand { get; }
    public ICommand OpenTunnelUrlCommand { get; }
    public ICommand InstallWindowsServicesCommand { get; }
    public ICommand UninstallWindowsServicesCommand { get; }

    // Bound Properties
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set
        {
            if (SetProperty(ref _activeTabIndex, value))
            {
                if (value == 7)
                {
                    SetFullscreen(true);
                    if (!_embeddedInitializedOnce)
                        _ = EnsureServersAndNavigateInAppAsync(GetLocalhostUrl(), enterFullscreen: true);
                }
                else if (IsFullscreenSite)
                {
                    SetFullscreen(false);
                }
            }
        }
    }
    public string EmbeddedUrl { get => _embeddedUrl; set => SetProperty(ref _embeddedUrl, value); }
    public bool IsFullscreenSite { get => _isFullscreenSite; set => SetProperty(ref _isFullscreenSite, value); }
    public string SettingsSiteName { get => _settingsSiteName; set => SetProperty(ref _settingsSiteName, value); }
    public string SettingsDocumentRoot { get => _settingsDocumentRoot; set => SetProperty(ref _settingsDocumentRoot, value); }
    public string NewEnvVarName { get => _newEnvVarName; set => SetProperty(ref _newEnvVarName, value); }
    public string NewEnvVarValue { get => _newEnvVarValue; set => SetProperty(ref _newEnvVarValue, value); }
    public string NewEnvVarDescription { get => _newEnvVarDescription; set => SetProperty(ref _newEnvVarDescription, value); }
    public bool IsAddEnvVarPopupOpen { get => _isAddEnvVarPopupOpen; set => SetProperty(ref _isAddEnvVarPopupOpen, value); }
    public string EnvVarPopupError { get => _envVarPopupError; set => SetProperty(ref _envVarPopupError, value); }
    public string StatusBanner { get => _statusBanner; set => SetProperty(ref _statusBanner, value); }
    public bool StatusIsError { get => _statusIsError; set => SetProperty(ref _statusIsError, value); }

    public string ApacheStatus { get => _apacheStatus; set => SetProperty(ref _apacheStatus, value); }
    public string ApachePid { get => _apachePid; set => SetProperty(ref _apachePid, value); }
    public string ApachePort { get => _apachePort; set => SetProperty(ref _apachePort, value); }
    public ServerState ApacheState { get => _apacheState; set => SetProperty(ref _apacheState, value); }

    public string MySqlStatus { get => _mysqlStatus; set => SetProperty(ref _mysqlStatus, value); }
    public string MySqlPid { get => _mysqlPid; set => SetProperty(ref _mysqlPid, value); }
    public string MySqlPort { get => _mysqlPort; set => SetProperty(ref _mysqlPort, value); }
    public ServerState MySqlState { get => _mysqlState; set => SetProperty(ref _mysqlState, value); }

    public string PhpStatus { get => _phpStatus; set => SetProperty(ref _phpStatus, value); }
    public ServerState PhpState { get => _phpState; set => SetProperty(ref _phpState, value); }

    public string PmaStatus { get => _pmaStatus; set => SetProperty(ref _pmaStatus, value); }
    public string PmaPort { get => _pmaPort; set => SetProperty(ref _pmaPort, value); }
    public ServerState PmaState { get => _pmaState; set => SetProperty(ref _pmaState, value); }

    public string ApacheCpuText { get => _apacheCpuText; set => SetProperty(ref _apacheCpuText, value); }
    public string ApacheRamText { get => _apacheRamText; set => SetProperty(ref _apacheRamText, value); }
    public string MySqlCpuText { get => _mysqlCpuText; set => SetProperty(ref _mysqlCpuText, value); }
    public string MySqlRamText { get => _mysqlRamText; set => SetProperty(ref _mysqlRamText, value); }
    public string UptimeText { get => _uptimeText; set => SetProperty(ref _uptimeText, value); }
    public string ActiveProcessesText { get => _activeProcessesText; set => SetProperty(ref _activeProcessesText, value); }
    public string ActiveDbConnsText { get => _activeDbConnsText; set => SetProperty(ref _activeDbConnsText, value); }
    public string ResponseTimeText { get => _responseTimeText; set => SetProperty(ref _responseTimeText, value); }
    public string HealthStatusText { get => _healthStatusText; set => SetProperty(ref _healthStatusText, value); }
    public string LiveErrorLogs { get => _liveErrorLogs; set => SetProperty(ref _liveErrorLogs, value); }

    public bool HasPortConflict { get => _hasPortConflict; set => SetProperty(ref _hasPortConflict, value); }
    public string PortConflictMessage { get => _portConflictMessage; set => SetProperty(ref _portConflictMessage, value); }

    public ManagedConfigFile? SelectedConfigFile
    {
        get => _selectedConfigFile;
        set
        {
            if (SetProperty(ref _selectedConfigFile, value) && value != null)
            {
                ConfigEditorContent = ConfigManager.ReadConfig(value);
                ConfigValidationStatus = value.Description;
            }
        }
    }
    public string ConfigEditorContent { get => _configEditorContent; set => SetProperty(ref _configEditorContent, value); }
    public string ConfigValidationStatus { get => _configValidationStatus; set => SetProperty(ref _configValidationStatus, value); }

    public string SelectedPhpVersion { get => _selectedPhpVersion; set => SetProperty(ref _selectedPhpVersion, value); }
    public string PhpInfoOutput { get => _phpInfoOutput; set => SetProperty(ref _phpInfoOutput, value); }

    public string NewVhostDomain { get => _newVhostDomain; set => SetProperty(ref _newVhostDomain, value); }
    public string NewVhostDocRoot { get => _newVhostDocRoot; set => SetProperty(ref _newVhostDocRoot, value); }
    public bool HttpsEnabled { get => _httpsEnabled; set => SetProperty(ref _httpsEnabled, value); }
    public bool TrustLocalCert { get => _trustLocalCert; set => SetProperty(ref _trustLocalCert, value); }

    public string SelectedDatabase { get => _selectedDatabase; set => SetProperty(ref _selectedDatabase, value); }
    public string NewRootPassword { get => _newRootPassword; set => SetProperty(ref _newRootPassword, value); }
    public string DbConfigHost { get => _dbConfigHost; set => SetProperty(ref _dbConfigHost, value); }
    public int DbConfigPort { get => _dbConfigPort; set => SetProperty(ref _dbConfigPort, value); }
    public string DbConfigUser { get => _dbConfigUser; set => SetProperty(ref _dbConfigUser, value); }
    public string DbConfigSslRequired { get => _dbConfigSslRequired; set => SetProperty(ref _dbConfigSslRequired, value); }
    public string TunnelStatusText { get => _tunnelStatusText; set => SetProperty(ref _tunnelStatusText, value); }
    public ServerState TunnelState { get => _tunnelState; set => SetProperty(ref _tunnelState, value); }
    public string TunnelPublicUrl { get => _tunnelPublicUrl; set => SetProperty(ref _tunnelPublicUrl, value); }
    public string TunnelLogs { get => _tunnelLogs; set => SetProperty(ref _tunnelLogs, value); }
    public string TunnelToken { get => _tunnelToken; set => SetProperty(ref _tunnelToken, value); }
    public bool BlockPhpMyAdminOnTunnel { get => _blockPhpMyAdminOnTunnel; set => SetProperty(ref _blockPhpMyAdminOnTunnel, value); }
    public string CloudflaredInstalledText { get => _cloudflaredInstalledText; set => SetProperty(ref _cloudflaredInstalledText, value); }
    public bool IsDefaultRootPasswordWarning { get => _isDefaultRootPasswordWarning; set => SetProperty(ref _isDefaultRootPasswordWarning, value); }
    public bool IsDownloadPopupOpen { get => _isDownloadPopupOpen; set => SetProperty(ref _isDownloadPopupOpen, value); }
    public string DownloadPopupTitle { get => _downloadPopupTitle; set => SetProperty(ref _downloadPopupTitle, value); }
    public bool IsDownloadingComponent { get => _isDownloadingComponent; set => SetProperty(ref _isDownloadingComponent, value); }
    public bool IsRefreshingVersions { get => _isRefreshingVersions; set => SetProperty(ref _isRefreshingVersions, value); }
    public int DownloadProgressPercent { get => _downloadProgressPercent; set => SetProperty(ref _downloadProgressPercent, value); }
    public string DownloadStatusText { get => _downloadStatusText; set => SetProperty(ref _downloadStatusText, value); }
    public BackupItem? SelectedBackup { get => _selectedBackup; set => SetProperty(ref _selectedBackup, value); }
    public bool AutoBackupEnabled { get => _autoBackupEnabled; set => SetProperty(ref _autoBackupEnabled, value); }
    public int AutoBackupIntervalHours { get => _autoBackupIntervalHours; set => SetProperty(ref _autoBackupIntervalHours, value); }

    public string NewProjectName { get => _newProjectName; set => SetProperty(ref _newProjectName, value); }
    public string SelectedLogType
    {
        get => _selectedLogType;
        set
        {
            if (SetProperty(ref _selectedLogType, value))
                RefreshSelectedLog();
        }
    }
    public string LogViewerContent { get => _logViewerContent; set => SetProperty(ref _logViewerContent, value); }

    public int SettingsApachePort { get => _settingsApachePort; set => SetProperty(ref _settingsApachePort, value); }
    public int SettingsApacheSslPort { get => _settingsApacheSslPort; set => SetProperty(ref _settingsApacheSslPort, value); }
    public int SettingsMySqlPort { get => _settingsMySqlPort; set => SetProperty(ref _settingsMySqlPort, value); }
    public int SettingsBufferPoolMb { get => _settingsBufferPoolMb; set => SetProperty(ref _settingsBufferPoolMb, value); }
    public bool SettingsMinimizeToTray { get => _settingsMinimizeToTray; set => SetProperty(ref _settingsMinimizeToTray, value); }
    public bool SettingsCloseToTray { get => _settingsCloseToTray; set => SetProperty(ref _settingsCloseToTray, value); }
    public bool SettingsStartWithWindows { get => _settingsStartWithWindows; set => SetProperty(ref _settingsStartWithWindows, value); }
    public bool SettingsAutoStartServers { get => _settingsAutoStartServers; set => SetProperty(ref _settingsAutoStartServers, value); }
    public bool SettingsAutoRestartOnCrash { get => _settingsAutoRestartOnCrash; set => SetProperty(ref _settingsAutoRestartOnCrash, value); }
    public bool SettingsRemoteAccess { get => _settingsRemoteAccess; set => SetProperty(ref _settingsRemoteAccess, value); }
}
