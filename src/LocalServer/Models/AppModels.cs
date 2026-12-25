using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace LocalServer.Models;

public enum ServerState
{
    Stopped,
    Starting,
    Running,
    Error,
    Warning
}

public class AppSettings
{
    public int ApachePort { get; set; } = 80;
    public int ApacheSslPort { get; set; } = 443;
    public int MySqlPort { get; set; } = 3306;
    public string DbHost { get; set; } = "localhost";
    public string DbSslRequired { get; set; } = "auto";
    public string BindAddress { get; set; } = "127.0.0.1";
    public bool RemoteAccessEnabled { get; set; } = false;
    public bool BlockPhpMyAdminOnTunnel { get; set; } = true;
    public string CloudflareTunnelTokenProtected { get; set; } = string.Empty;
    public bool HttpsEnabled { get; set; } = false;
    public string ActivePhpVersion { get; set; } = "8.4";
    public string SiteName { get; set; } = "site.vngp";
    public string Theme { get; set; } = "Light";
    public bool MinimizeToTray { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool AutoStartServers { get; set; } = false;
    public bool AutoRestartOnCrash { get; set; } = true;
    public bool UseWindowsServices { get; set; } = false;
    public int MySqlBufferPoolMb { get; set; } = 128;
    public bool AutoBackupEnabled { get; set; } = false;
    public int AutoBackupIntervalHours { get; set; } = 24;
    public DateTime? LastAutoBackupUtc { get; set; }
    public string DocumentRootRelative { get; set; } = "htdocs";
    public string MySqlRootUser { get; set; } = "root";
    public string MySqlRootPasswordProtected { get; set; } = string.Empty;
    public bool MySqlInitialized { get; set; } = false;
    public List<VirtualHostItem> VirtualHosts { get; set; } = new();
    public List<EnvVarItem> EnvironmentVariables { get; set; } = new();
}

public class EnvVarItem
{
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public class ModuleRuntimeInfo
{
    public string Name { get; set; } = string.Empty;
    public ServerState State { get; set; } = ServerState.Stopped;
    public string StatusText { get; set; } = "Stopped";
    public string PidText { get; set; } = "—";
    public int? Pid { get; set; }
    public string PortText { get; set; } = "—";
    public double CpuPercent { get; set; }
    public double RamMb { get; set; }
    public TimeSpan? Uptime { get; set; }
    public string ExtraDetail { get; set; } = string.Empty;
}

public class MonitoringSnapshot
{
    public ModuleRuntimeInfo Apache { get; set; } = new() { Name = "Apache" };
    public ModuleRuntimeInfo MySql { get; set; } = new() { Name = "MySQL" };
    public ModuleRuntimeInfo Php { get; set; } = new() { Name = "PHP" };
    public ModuleRuntimeInfo PhpMyAdmin { get; set; } = new() { Name = "phpMyAdmin" };
    public int ActiveProcesses { get; set; }
    public int ActiveDbConnections { get; set; }
    public long? ResponseTimeMs { get; set; }
    public string HealthStatus { get; set; } = "Idle";
    public string LiveErrorLogs { get; set; } = string.Empty;
    public PortConflictInfo? ApacheConflict { get; set; }
    public PortConflictInfo? ApacheSslConflict { get; set; }
    public PortConflictInfo? MySqlConflict { get; set; }
}

public class PortConflictInfo
{
    public string ServiceName { get; set; } = string.Empty;
    public int Port { get; set; }
    public int Pid { get; set; }
    public string ProcessName { get; set; } = "Unknown";
    public string ProcessPath { get; set; } = string.Empty;
    public int SuggestedPort { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class VirtualHostItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Domain { get; set; } = "project.vngp";
    public string DocumentRoot { get; set; } = "htdocs";
    public bool EnableSsl { get; set; } = false;
    public bool Enabled { get; set; } = true;
}

public class PhpExtensionItem
{
    public string Name { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public bool IsZendExtension { get; set; }
    public bool IsEnabled { get; set; }
    public bool IsBuiltIn { get; set; }
    public bool IsAvailable { get; set; }
    public string Description { get; set; } = string.Empty;
}

public class ManagedConfigFile
{
    public string Key { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public class ConfigValidationResult
{
    public bool IsValid { get; set; }
    public string Message { get; set; } = string.Empty;
}

public class BackupItem
{
    public string FileName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public string DatabaseName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTime CreatedLocal { get; set; }
    public string SizeFormatted => SizeBytes >= 1024 * 1024
        ? $"{SizeBytes / (1024.0 * 1024.0):F2} MB"
        : $"{Math.Max(1, SizeBytes / 1024.0):F1} KB";
}

public class ProjectItem
{
    public string Name { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public bool HasIndex { get; set; }
    public DateTime LastModified { get; set; }
}

public class OperationResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public static OperationResult Ok(string msg = "Completed") => new() { Success = true, Message = msg };
    public static OperationResult Fail(string msg) => new() { Success = false, Message = msg };
}
