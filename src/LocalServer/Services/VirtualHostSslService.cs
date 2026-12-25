using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LocalServer.Models;

namespace LocalServer.Services;

public sealed class VirtualHostSslService
{
    private readonly PathService _paths;
    private readonly SettingsService _settings;
    private readonly ServerInitializerService _initializer;
    private readonly ProcessManagerService _processManager;
    private readonly AppLogger _logger;

    private static string HostsFilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

    public VirtualHostSslService(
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

    public async Task<OperationResult> AddOrUpdateVirtualHostAsync(VirtualHostItem item, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(item.Domain))
            return OperationResult.Fail("Domain name is required.");

        item.Domain = ServerInitializerService.NormalizeSiteHost(item.Domain);
        if (item.Domain == "localhost")
            return OperationResult.Fail("'localhost' is reserved as the primary host.");

        var list = _settings.Current.VirtualHosts;
        var existing = list.FirstOrDefault(v => v.Id == item.Id || v.Domain.Equals(item.Domain, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.Domain = item.Domain;
            existing.DocumentRoot = item.DocumentRoot;
            existing.EnableSsl = item.EnableSsl;
            existing.Enabled = item.Enabled;
        }
        else
        {
            list.Add(item);
        }

        Directory.CreateDirectory(_paths.ResolveDocumentRoot(item.DocumentRoot));
        _settings.Save();
        _initializer.EnsureApacheConfigs(forceOverwrite: true);

        if (_processManager.GetApacheProcesses().Count > 0)
            await _processManager.RestartApacheAsync(ct);

        _logger.Info($"VirtualHost configured: {item.Domain} -> {item.DocumentRoot}");
        return OperationResult.Ok($"Virtual Host '{item.Domain}' saved.");
    }

    public async Task<OperationResult> RemoveVirtualHostAsync(string id, CancellationToken ct = default)
    {
        var list = _settings.Current.VirtualHosts;
        int removed = list.RemoveAll(v => v.Id == id);
        if (removed == 0)
            return OperationResult.Fail("Virtual Host not found.");

        _settings.Save();
        _initializer.EnsureApacheConfigs(forceOverwrite: true);
        if (_processManager.GetApacheProcesses().Count > 0)
            await _processManager.RestartApacheAsync(ct);

        return OperationResult.Ok("Virtual Host removed.");
    }

    public async Task<OperationResult> SyncWindowsHostsFileAsync(CancellationToken ct = default)
    {
        try
        {
            var domains = _settings.Current.VirtualHosts
                .Where(v => v.Enabled && !string.IsNullOrWhiteSpace(v.Domain))
                .Select(v => v.Domain)
                .ToList();

            string primarySite = ServerInitializerService.NormalizeSiteHost(_settings.Current.SiteName);
            if (!string.IsNullOrWhiteSpace(primarySite) && !primarySite.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            {
                domains.Insert(0, primarySite);
            }
            domains = domains.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            var lines = File.Exists(HostsFilePath)
                ? File.ReadAllLines(HostsFilePath).ToList()
                : new List<string>();

            const string startMarker = "# >>> LocalServer VirtualHosts >>>";
            const string endMarker = "# <<< LocalServer VirtualHosts <<<";

            int sIdx = lines.FindIndex(l => l.Trim() == startMarker);
            int eIdx = lines.FindIndex(l => l.Trim() == endMarker);
            if (sIdx >= 0 && eIdx >= sIdx)
                lines.RemoveRange(sIdx, eIdx - sIdx + 1);

            if (domains.Count > 0)
            {
                lines.Add(startMarker);
                foreach (var d in domains)
                    lines.Add($"127.0.0.1 {d}");
                lines.Add(endMarker);
            }

            string tempHosts = Path.Combine(_paths.TempDir, "hosts.tmp");
            await File.WriteAllLinesAsync(tempHosts, lines, Encoding.ASCII, ct);

            // Elevate ONLY to copy into Windows hosts file
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c copy /Y \"{tempHosts}\" \"{HostsFilePath}\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var proc = Process.Start(psi);
            if (proc == null) return OperationResult.Fail("Administrator permission cancelled.");
            await proc.WaitForExitAsync(ct);
            if (File.Exists(tempHosts)) File.Delete(tempHosts);

            return proc.ExitCode == 0
                ? OperationResult.Ok("Windows hosts file updated with local domains.")
                : OperationResult.Fail("Failed writing Windows hosts file.");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"Hosts sync failed or cancelled: {ex.Message}");
        }
    }

    public OperationResult EnsureSelfSignedSslCertificate(bool installIntoUserTrustStore = false)
    {
        try
        {
            Directory.CreateDirectory(_paths.SslDir);
            string crtPath = Path.Combine(_paths.SslDir, "localhost.crt");
            string keyPath = Path.Combine(_paths.SslDir, "localhost.key");

            using var rsa = RSA.Create(2048);
            var req = new CertificateRequest(
                "CN=localhost, O=LocalServer Development, C=US",
                rsa,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);

            req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));

            var san = new SubjectAlternativeNameBuilder();
            san.AddDnsName("localhost");
            string customSite = ServerInitializerService.NormalizeSiteHost(_settings.Current.SiteName);
            if (!string.IsNullOrEmpty(customSite) && !customSite.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                san.AddDnsName(customSite);
            san.AddIpAddress(IPAddress.Loopback);
            san.AddIpAddress(IPAddress.IPv6Loopback);
            foreach (var vh in _settings.Current.VirtualHosts.Where(v => v.Enabled))
                san.AddDnsName(vh.Domain);
            req.CertificateExtensions.Add(san.Build());

            using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
            string certPem = cert.ExportCertificatePem();
            string keyPem = rsa.ExportPkcs8PrivateKeyPem();

            File.WriteAllText(crtPath, certPem, new UTF8Encoding(false));
            File.WriteAllText(keyPath, keyPem, new UTF8Encoding(false));

            if (installIntoUserTrustStore)
            {
                using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
                store.Open(OpenFlags.ReadWrite);
                store.Add(cert);
            }

            _logger.Info("Generated local HTTPS SSL certificate for localhost.");
            return OperationResult.Ok("Local SSL certificate generated.");
        }
        catch (Exception ex)
        {
            _logger.Error("SSL certificate generation failed", ex);
            return OperationResult.Fail($"SSL generation failed: {ex.Message}");
        }
    }

    public async Task<OperationResult> SetHttpsEnabledAsync(bool enabled, bool trustCert = false, CancellationToken ct = default)
    {
        if (enabled)
        {
            var res = EnsureSelfSignedSslCertificate(trustCert);
            if (!res.Success) return res;
        }

        _settings.Current.HttpsEnabled = enabled;
        _settings.Save();
        _initializer.EnsureApacheConfigs(forceOverwrite: true);

        if (_processManager.GetApacheProcesses().Count > 0)
            return await _processManager.RestartApacheAsync(ct);

        return OperationResult.Ok(enabled ? "Local HTTPS enabled." : "Local HTTPS disabled.");
    }
}
