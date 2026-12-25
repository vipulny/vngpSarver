using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using LocalServer.Models;
using Microsoft.Win32;

namespace LocalServer.Services;

public sealed class SettingsService
{
    private readonly PathService _paths;
    private readonly AppLogger _logger;
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };
    private const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRegistryName = "vngpServer";

    public AppSettings Current { get; private set; } = new();

    public SettingsService(PathService paths, AppLogger logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_paths.SettingsFile))
            {
                var json = File.ReadAllText(_paths.SettingsFile, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, _jsonOptions);
                if (loaded != null)
                {
                    Current = loaded;
                }
            }
            else
            {
                Current = new AppSettings();
                SetMySqlRootPassword("root", save: false);
                Save();
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to load settings.json, using defaults", ex);
            Current = new AppSettings();
        }

        if (string.IsNullOrWhiteSpace(Current.MySqlRootPasswordProtected))
        {
            SetMySqlRootPassword("root", save: true);
        }

        if (Current.EnvironmentVariables == null || Current.EnvironmentVariables.Count == 0)
        {
            Current.EnvironmentVariables = CreateDefaultEnvironmentVariables();
            Save();
        }

        _paths.SetCustomHtdocsDir(Current.DocumentRootRelative);
        _logger.SetSecretToMask(GetMySqlRootPassword());
        return Current;
    }

    public static System.Collections.Generic.List<EnvVarItem> CreateDefaultEnvironmentVariables() => new()
    {
        new EnvVarItem { Name = "BILLCRAFT_ACCOUNT_DB_HOST", Value = "localhost", Description = "MySQL host (account_db_config.php)" },
        new EnvVarItem { Name = "BILLCRAFT_ACCOUNT_DB_USER", Value = "root", Description = "MySQL username (account_db_config.php)" },
        new EnvVarItem { Name = "BILLCRAFT_ACCOUNT_DB_PORT", Value = "3306", Description = "MySQL port (account_db_config.php)" },
        new EnvVarItem { Name = "BILLCRAFT_ACCOUNT_DB_PASS", Value = "root", Description = "MySQL password (account_db_config.php)" },
        new EnvVarItem { Name = "BILLCRAFT_ACCOUNT_DB_NAME", Value = "vngpserver", Description = "MySQL database name (account_db_config.php)" },
        new EnvVarItem { Name = "BILLCRAFT_ACCOUNT_DB_SSL", Value = "", Description = "SSL: true, false, or empty (auto)" }
    };

    public void UpsertEnvironmentVariable(string name, string value, string? description = null, bool save = false)
    {
        if (Current.EnvironmentVariables == null)
            Current.EnvironmentVariables = CreateDefaultEnvironmentVariables();
        var item = Current.EnvironmentVariables.Find(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (item != null)
        {
            item.Value = value ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(description))
                item.Description = description;
        }
        else
        {
            Current.EnvironmentVariables.Add(new EnvVarItem
            {
                Name = name,
                Value = value ?? string.Empty,
                Description = description ?? string.Empty
            });
        }
        if (save) Save();
    }

    public void Save()
    {
        try
        {
            var tempFile = _paths.SettingsFile + ".tmp";
            var json = JsonSerializer.Serialize(Current, _jsonOptions);
            File.WriteAllText(tempFile, json, Encoding.UTF8);
            File.Move(tempFile, _paths.SettingsFile, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to save settings.json", ex);
        }
    }

    public string GetMySqlRootPassword()
    {
        if (string.IsNullOrWhiteSpace(Current.MySqlRootPasswordProtected))
            return "root";

        try
        {
            var cipher = Convert.FromBase64String(Current.MySqlRootPasswordProtected);
            var plain = DpapiUnprotect(cipher);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return "root";
        }
    }

    public void SetMySqlRootPassword(string plainPassword, bool save = true)
    {
        var bytes = Encoding.UTF8.GetBytes(plainPassword);
        var cipher = DpapiProtect(bytes);
        Current.MySqlRootPasswordProtected = Convert.ToBase64String(cipher);
        _logger.SetSecretToMask(plainPassword);
        if (save)
            Save();
    }

    public string GetCloudflareTunnelToken()
    {
        if (string.IsNullOrWhiteSpace(Current.CloudflareTunnelTokenProtected))
            return string.Empty;
        try
        {
            var cipher = Convert.FromBase64String(Current.CloudflareTunnelTokenProtected);
            var plain = DpapiUnprotect(cipher);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return string.Empty;
        }
    }

    public void SetCloudflareTunnelToken(string plainToken, bool save = true)
    {
        if (string.IsNullOrWhiteSpace(plainToken))
        {
            Current.CloudflareTunnelTokenProtected = string.Empty;
        }
        else
        {
            var bytes = Encoding.UTF8.GetBytes(plainToken.Trim());
            Current.CloudflareTunnelTokenProtected = Convert.ToBase64String(DpapiProtect(bytes));
        }
        if (save)
            Save();
    }

    public OperationResult ApplyWindowsStartup(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, writable: true);
            if (key == null)
                return OperationResult.Fail("Unable to open Windows Run registry key.");

            if (enabled)
            {
                var exePath = Environment.ProcessPath ?? Path.Combine(_paths.RootDir, "vngpServer.exe");
                key.SetValue(AppRegistryName, $"\"{exePath}\" --minimized");
            }
            else
            {
                key.DeleteValue(AppRegistryName, throwOnMissingValue: false);
            }
            Current.StartWithWindows = enabled;
            Save();
            return OperationResult.Ok(enabled ? "Added to Windows startup." : "Removed from Windows startup.");
        }
        catch (Exception ex)
        {
            _logger.Error("Failed updating Windows startup setting", ex);
            return OperationResult.Fail($"Startup setting failed: {ex.Message}");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool CryptProtectData(ref DATA_BLOB pDataIn, string? szDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, IntPtr ppszDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static byte[] DpapiProtect(byte[] data)
    {
        var inBlob = new DATA_BLOB { cbData = data.Length, pbData = Marshal.AllocHGlobal(data.Length) };
        try
        {
            Marshal.Copy(data, 0, inBlob.pbData, data.Length);
            if (!CryptProtectData(ref inBlob, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0x01, out var outBlob))
                throw new InvalidOperationException("DPAPI CryptProtectData failed.");
            try
            {
                var result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
                return result;
            }
            finally { LocalFree(outBlob.pbData); }
        }
        finally { Marshal.FreeHGlobal(inBlob.pbData); }
    }

    private static byte[] DpapiUnprotect(byte[] data)
    {
        var inBlob = new DATA_BLOB { cbData = data.Length, pbData = Marshal.AllocHGlobal(data.Length) };
        try
        {
            Marshal.Copy(data, 0, inBlob.pbData, data.Length);
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0x01, out var outBlob))
                throw new InvalidOperationException("DPAPI CryptUnprotectData failed.");
            try
            {
                var result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
                return result;
            }
            finally { LocalFree(outBlob.pbData); }
        }
        finally { Marshal.FreeHGlobal(inBlob.pbData); }
    }
}
