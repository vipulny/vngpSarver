using System;
using System.IO;
using System.Text.RegularExpressions;

namespace LocalServer.Services;

public sealed class AppLogger
{
    private readonly string _logPath;
    private readonly object _sync = new();
    private string _secretToMask = "root";

    public event Action<string>? LineLogged;

    public AppLogger(PathService paths)
    {
        _logPath = paths.AppLog;
    }

    public void SetSecretToMask(string? secret)
    {
        if (!string.IsNullOrEmpty(secret))
            _secretToMask = secret;
    }

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message, Exception? ex = null)
        => Write("ERROR", ex == null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}");

    private void Write(string level, string message)
    {
        try
        {
            var sanitized = Sanitize(message);
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {sanitized}";
            lock (_sync)
            {
                var dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.AppendAllText(_logPath, line + Environment.NewLine);
            }
            LineLogged?.Invoke(line);
        }
        catch
        {
            // Logging must never crash the application.
        }
    }

    public string Sanitize(string input)
    {
        if (string.IsNullOrEmpty(input)) return input;
        var result = Regex.Replace(input, @"(--password[=\s]+|Password=)([^\s;""']+)", "$1****", RegexOptions.IgnoreCase);
        if (!string.IsNullOrEmpty(_secretToMask) && _secretToMask.Length >= 3)
        {
            result = Regex.Replace(result, $@"(?<=BY\s+['""]){Regex.Escape(_secretToMask)}(?=['""])", "****", RegexOptions.IgnoreCase);
        }
        return result;
    }
}
