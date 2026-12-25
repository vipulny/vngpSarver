using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LocalServer.Models;
using LocalServer.Services;
using MySqlConnector;

static class Verifier
{
    private static int _failures = 0;

    static void Assert(bool cond, string label, string detail = "")
    {
        if (cond)
        {
            Console.WriteLine($"[PASS] {label}");
        }
        else
        {
            _failures++;
            Console.WriteLine($"[FAIL] {label} {(string.IsNullOrEmpty(detail) ? "" : "-> " + detail)}");
        }
    }

    static async Task<int> Main(string[] args)
    {
        string targetDir = args.Length > 0 ? args[0] : @"D:\server panal\dist\LocalServer";
        Console.WriteLine($"=== Verifying LocalServer installation at: {targetDir} ===");
        if (!Directory.Exists(targetDir))
        {
            Console.WriteLine("Target directory does not exist.");
            return 1;
        }

        // Resolve PathService by copying verifier or running from targetDir, or use Environment.CurrentDirectory
        // Note: PathService resolves AppContext.BaseDirectory, so we run this exe copied into targetDir or verify via process.
        var paths = new PathService();
        Console.WriteLine($"Resolved RootDir: {paths.RootDir}");

        var logger = new AppLogger(paths);
        var settings = new SettingsService(paths, logger);
        settings.Load();
        var ports = new PortService();
        var init = new ServerInitializerService(paths, settings, logger);
        var procMgr = new ProcessManagerService(paths, settings, ports, init, logger);
        var monitoring = new MonitoringService(paths, settings, ports, procMgr);
        var configMgr = new ConfigManagerService(paths, procMgr, logger);
        var phpMgr = new PhpManagerService(paths, settings, init, procMgr, logger);
        var dbSec = new DatabaseBackupSecurityService(paths, settings, init, logger);

        // 0. Ensure clean stopped state first
        await procMgr.StopAllAsync();

        // 1. Initialize workspace & MySQL data directory
        await init.InitializeWorkspaceAsync();
        Assert(File.Exists(paths.HttpdConf), "httpd.conf generated");
        Assert(!File.ReadAllText(paths.HttpdConf).Contains("C:/Apache24", StringComparison.OrdinalIgnoreCase), "httpd.conf replaced stock C:/Apache24 ServerRoot");
        Assert(!File.ReadAllText(paths.HttpdVhostsConf).Contains("dummy-host.example.com", StringComparison.OrdinalIgnoreCase), "httpd-vhosts.conf replaced stock examples");
        Assert(File.Exists(paths.PhpIni), "php.ini generated");
        Assert(File.Exists(paths.MyIni), "my.ini generated");
        Assert(File.Exists(paths.PhpMyAdminConfig), "phpMyAdmin config.inc.php generated");
        Assert(Directory.Exists(Path.Combine(paths.MySqlDataDir, "mysql")), "MySQL data directory initialized");

        // 2. Port Conflict Detection test (bind temporary listener on port 80 if free, or test occupied port)
        int testConflictPort = settings.Current.ApachePort;
        TcpListener? dummyListener = null;
        try
        {
            if (ports.IsPortFree(testConflictPort))
            {
                dummyListener = new TcpListener(IPAddress.Loopback, testConflictPort);
                dummyListener.Start();
            }
            var conflict = ports.CheckPortConflict("Apache", testConflictPort, paths.ApacheDir, new[] { 8080, 8081, 8888 });
            Assert(conflict != null && conflict.SuggestedPort != testConflictPort,
                "Port conflict detection identifies conflict & suggests alternative port",
                conflict == null ? "No conflict detected" : $"PID={conflict.Pid}, Proc={conflict.ProcessName}, Suggested={conflict.SuggestedPort}");
        }
        finally
        {
            dummyListener?.Stop();
        }

        // If port 80 or 3306 is occupied by another host app (e.g. IIS/FlyEnv), note and switch cleanly for verification or verify free
        var apPreConflict = ports.CheckPortConflict("Apache", settings.Current.ApachePort, paths.ApacheDir, new[] { 8080, 8081, 8888 });
        if (apPreConflict != null)
        {
            Console.WriteLine($"[INFO] Host already uses port {settings.Current.ApachePort} ({apPreConflict.ProcessName} PID {apPreConflict.Pid}). Switching test port to {apPreConflict.SuggestedPort}.");
            settings.Current.ApachePort = apPreConflict.SuggestedPort;
            settings.Save();
            init.RegenerateAllConfigs();
        }
        var myPreConflict = ports.CheckPortConflict("MySQL", settings.Current.MySqlPort, paths.MySqlDir, new[] { 3307, 3308, 3309 });
        if (myPreConflict != null)
        {
            Console.WriteLine($"[INFO] Host already uses port {settings.Current.MySqlPort} ({myPreConflict.ProcessName} PID {myPreConflict.Pid}). Switching test port to {myPreConflict.SuggestedPort}.");
            settings.Current.MySqlPort = myPreConflict.SuggestedPort;
            settings.Save();
            init.RegenerateAllConfigs();
        }

        // 3. Start Apache & MySQL
        var startMy = await procMgr.StartMySqlAsync();
        Assert(startMy.Success, "MySQL Start", startMy.Message);
        var startAp = await procMgr.StartApacheAsync();
        Assert(startAp.Success, "Apache Start", startAp.Message);

        await Task.Delay(1000);
        var snap = await monitoring.CollectSnapshotAsync();
        Assert(snap.Apache.State == ServerState.Running && snap.Apache.Pid.HasValue, "Real Apache process & port running", $"Status={snap.Apache.StatusText}, PID={snap.Apache.PidText}");
        Assert(snap.MySql.State == ServerState.Running && snap.MySql.Pid.HasValue, "Real MySQL process & port running", $"Status={snap.MySql.StatusText}, PID={snap.MySql.PidText}");
        Assert(snap.Php.State == ServerState.Running, "PHP Available", snap.Php.StatusText);
        Assert(snap.PhpMyAdmin.State == ServerState.Running, "phpMyAdmin Available", snap.PhpMyAdmin.StatusText);

        // 4. Write temporary verification PHP script in htdocs for HTTP, Sessions, Extensions, PDO, MySQLi CRUD
        string verifyPhpPath = Path.Combine(paths.HtdocsDir, "_verify_suite.php");
        int mysqlPort = settings.Current.MySqlPort;
        string verifyPhp = $$"""
<?php
declare(strict_types=1);
session_start();
$_SESSION['counter'] = ($_SESSION['counter'] ?? 0) + 1;

$action = $_GET['action'] ?? 'info';
header('Content-Type: application/json');

if ($action === 'session') {
    echo json_encode(['counter' => $_SESSION['counter'], 'sid' => session_id()]);
    exit;
}

if ($action === 'db_crud') {
    $pdo = new PDO("mysql:host=127.0.0.1;port={{mysqlPort}};charset=utf8mb4", 'root', 'root', [
        PDO::ATTR_ERRMODE => PDO::ERRMODE_EXCEPTION,
    ]);
    $pdo->exec("CREATE DATABASE IF NOT EXISTS _verify_db CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
    $pdo->exec("USE _verify_db");
    $pdo->exec("CREATE TABLE IF NOT EXISTS items (id INT AUTO_INCREMENT PRIMARY KEY, val VARCHAR(100))");
    $pdo->exec("TRUNCATE TABLE items");
    $pdo->exec("INSERT INTO items (val) VALUES ('initial')");
    $pdo->exec("UPDATE items SET val = 'updated' WHERE id = 1");
    $row = $pdo->query("SELECT val FROM items WHERE id = 1")->fetchColumn();

    $mysqli = new mysqli('127.0.0.1', 'root', 'root', '_verify_db', {{mysqlPort}});
    $res = $mysqli->query("SELECT val FROM items WHERE id = 1")->fetch_assoc();
    $mysqli->query("DELETE FROM items WHERE id = 1");
    $countAfterDel = (int)$mysqli->query("SELECT COUNT(*) AS c FROM items")->fetch_assoc()['c'];
    // Keep one persistent row for restart persistence test
    $mysqli->query("INSERT INTO items (val) VALUES ('persisted_row')");
    $mysqli->close();

    echo json_encode([
        'pdo_update' => $row,
        'mysqli_read' => $res['val'] ?? null,
        'deleted_count' => $countAfterDel,
        'php_version' => PHP_VERSION,
        'exts' => [
            'mysqli' => extension_loaded('mysqli'),
            'pdo_mysql' => extension_loaded('pdo_mysql'),
            'mbstring' => extension_loaded('mbstring'),
            'openssl' => extension_loaded('openssl'),
            'curl' => extension_loaded('curl'),
            'gd' => extension_loaded('gd'),
            'zip' => extension_loaded('zip'),
            'fileinfo' => extension_loaded('fileinfo'),
            'intl' => extension_loaded('intl'),
            'sodium' => extension_loaded('sodium'),
            'session' => extension_loaded('session'),
            'opcache' => extension_loaded('Zend OPcache'),
        ]
    ]);
    exit;
}

if ($action === 'db_persist_check') {
    $mysqli = new mysqli('127.0.0.1', 'root', 'root', '_verify_db', {{mysqlPort}});
    $val = $mysqli->query("SELECT val FROM items LIMIT 1")->fetch_assoc()['val'] ?? null;
    $mysqli->query("DROP DATABASE IF EXISTS _verify_db");
    $mysqli->close();
    echo json_encode(['persisted' => $val]);
    exit;
}
""";
        await File.WriteAllTextAsync(verifyPhpPath, verifyPhp);

        try
        {
            var cookieContainer = new CookieContainer();
            using var handler = new HttpClientHandler { CookieContainer = cookieContainer, AllowAutoRedirect = true };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
            string baseUrl = $"http://127.0.0.1:{settings.Current.ApachePort}";

            // 5. Localhost HTTP 200 (BillCraft_Pro index.html)
            Assert(!File.Exists(Path.Combine(paths.HtdocsDir, "index.php")), "Old htdocs/index.php removed");
            Assert(File.Exists(Path.Combine(paths.HtdocsDir, "admin.php")) && File.Exists(Path.Combine(paths.HtdocsDir, "index.html")), "BillCraft_Pro files present in htdocs");
            var homeResp = await http.GetAsync($"{baseUrl}/");
            string homeBody = await homeResp.Content.ReadAsStringAsync();
            Assert(homeResp.IsSuccessStatusCode && homeBody.Contains("BillCraft", StringComparison.OrdinalIgnoreCase), "Localhost serves BillCraft_Pro", $"HTTP {(int)homeResp.StatusCode}");

            var apiResp = await http.PostAsync($"{baseUrl}/bill/api.php", new StringContent("{\"action\":\"portal_status\"}", System.Text.Encoding.UTF8, "application/json"));
            string apiBody = await apiResp.Content.ReadAsStringAsync();
            Assert(apiResp.IsSuccessStatusCode && apiBody.Contains("\"ok\":true", StringComparison.OrdinalIgnoreCase), "BillCraft_Pro portal_status returns HTTP 200 (no 503)", $"HTTP {(int)apiResp.StatusCode}: {apiBody}");

            string vhostsText = File.ReadAllText(paths.HttpdVhostsConf);
            Assert(!vhostsText.Contains("billcraft.localhost", StringComparison.OrdinalIgnoreCase) && !vhostsText.Contains("ServerAlias billcraft", StringComparison.OrdinalIgnoreCase), "No hardcoded billcraft or billcraft.localhost in httpd-vhosts.conf");

            // Test dynamic SiteName configuration from Settings
            settings.Current.SiteName = "mycustomsite";
            settings.Save();
            init.RegenerateAllConfigs();
            await procMgr.RestartApacheAsync();
            using var customReq = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/");
            customReq.Headers.Host = "mycustomsite";
            var customResp = await http.SendAsync(customReq);
            string customBody = await customResp.Content.ReadAsStringAsync();
            Assert(customResp.IsSuccessStatusCode && customBody.Contains("BillCraft", StringComparison.OrdinalIgnoreCase), "Dynamic SiteName in Settings updates Apache ServerAlias", $"HTTP {(int)customResp.StatusCode}");
            settings.Current.SiteName = "localhost";
            settings.Save();
            init.RegenerateAllConfigs();

            // 6. PHP Session Persistence
            var s1 = JsonDocument.Parse(await http.GetStringAsync($"{baseUrl}/_verify_suite.php?action=session"));
            var s2 = JsonDocument.Parse(await http.GetStringAsync($"{baseUrl}/_verify_suite.php?action=session"));
            int c1 = s1.RootElement.GetProperty("counter").GetInt32();
            int c2 = s2.RootElement.GetProperty("counter").GetInt32();
            Assert(c2 == c1 + 1, "PHP Session persistence across requests", $"c1={c1}, c2={c2}");

            // 7. phpMyAdmin availability & real cookie login with root / roor
            var pmaResp = await http.GetAsync($"{baseUrl}/phpmyadmin/");
            string pmaBody = await pmaResp.Content.ReadAsStringAsync();
            Assert(pmaResp.IsSuccessStatusCode && pmaBody.Contains("phpMyAdmin", StringComparison.OrdinalIgnoreCase), "phpMyAdmin reachable with login UI", $"HTTP {(int)pmaResp.StatusCode}");

            var tokenMatch = System.Text.RegularExpressions.Regex.Match(pmaBody, @"name=""token""\s+value=""([^""]+)""");
            var setSessMatch = System.Text.RegularExpressions.Regex.Match(pmaBody, @"name=""set_session""\s+value=""([^""]+)""");
            if (tokenMatch.Success)
            {
                var form = new System.Collections.Generic.Dictionary<string, string>
                {
                    ["pma_username"] = "root",
                    ["pma_password"] = "root",
                    ["server"] = "1",
                    ["token"] = System.Net.WebUtility.HtmlDecode(tokenMatch.Groups[1].Value)
                };
                if (setSessMatch.Success)
                    form["set_session"] = System.Net.WebUtility.HtmlDecode(setSessMatch.Groups[1].Value);

                var loginResp = await http.PostAsync($"{baseUrl}/phpmyadmin/index.php", new FormUrlEncodedContent(form));
                string loginHtml = await loginResp.Content.ReadAsStringAsync();
                bool loggedIn = loginResp.IsSuccessStatusCode &&
                                (loginHtml.Contains("server_databases", StringComparison.OrdinalIgnoreCase) ||
                                 loginHtml.Contains("navigation_tree", StringComparison.OrdinalIgnoreCase) ||
                                 loginHtml.Contains("information_schema", StringComparison.OrdinalIgnoreCase));
                Assert(loggedIn, "phpMyAdmin cookie authentication login as root/root", $"HTTP {(int)loginResp.StatusCode}");
            }
            else
            {
                Assert(false, "phpMyAdmin login form token extraction");
            }

            // 8. MySQL root login (roor) + PDO + MySQLi + CRUD + Extensions
            var crudJson = JsonDocument.Parse(await http.GetStringAsync($"{baseUrl}/_verify_suite.php?action=db_crud"));
            var rootElem = crudJson.RootElement;
            Assert(rootElem.GetProperty("pdo_update").GetString() == "updated", "PDO connection + CREATE/INSERT/UPDATE");
            Assert(rootElem.GetProperty("mysqli_read").GetString() == "updated", "MySQLi connection + SELECT");
            Assert(rootElem.GetProperty("deleted_count").GetInt32() == 0, "MySQL DELETE verified");

            var exts = rootElem.GetProperty("exts");
            foreach (var prop in exts.EnumerateObject())
            {
                Assert(prop.Value.GetBoolean(), $"PHP Extension '{prop.Name}' loaded");
            }

            // 9. Restart Apache & MySQL + verify database persistence
            var restAp = await procMgr.RestartApacheAsync();
            Assert(restAp.Success, "Apache Restart", restAp.Message);
            var restMy = await procMgr.RestartMySqlAsync();
            Assert(restMy.Success, "MySQL Restart (graceful shutdown + start)", restMy.Message);

            var persistJson = JsonDocument.Parse(await http.GetStringAsync($"{baseUrl}/_verify_suite.php?action=db_persist_check"));
            Assert(persistJson.RootElement.GetProperty("persisted").GetString() == "persisted_row", "Database persistence after MySQL restart");

            // 10. Config validation rollback check
            var httpdFile = configMgr.GetManagedFiles()[0];
            string validConf = configMgr.ReadConfig(httpdFile);
            var badSave = await configMgr.SaveAndValidateAsync(httpdFile, validConf + "\nInvalidApacheDirectiveXYZ 123\n");
            Assert(!badSave.Success && configMgr.ReadConfig(httpdFile) == validConf, "Config validation rejects invalid httpd.conf and rolls back");

            // 11. PHP Version Switcher test (if 8.3 & 8.4 both bundled)
            var vers = phpMgr.GetAvailableVersions();
            if (vers.Count >= 2)
            {
                string other = vers[1];
                string orig = settings.Current.ActivePhpVersion;
                var sw1 = await phpMgr.SwitchPhpVersionAsync(other);
                Assert(sw1.Success, $"PHP Version Switcher -> {other}", sw1.Message);
                var sw2 = await phpMgr.SwitchPhpVersionAsync(orig);
                Assert(sw2.Success, $"PHP Version Switcher -> {orig}", sw2.Message);
            }
        }
        finally
        {
            if (File.Exists(verifyPhpPath)) File.Delete(verifyPhpPath);
            var stopAll = await procMgr.StopAllAsync();
            Assert(stopAll.Success, "Apache & MySQL Graceful Stop All", stopAll.Message);
        }

        Console.WriteLine($"\n=== Verification Finished: Failures = {_failures} ===");
        return _failures == 0 ? 0 : 2;
    }
}
