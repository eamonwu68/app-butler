using System.Text;

namespace AppButler.Core.Utilities;

/// <summary>Small append-only diagnostic log. Never stores credentials.</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static string? _logFile;

    public static void Initialize(AppPaths paths)
    {
        paths.EnsureCreated();
        _logFile = Path.Combine(paths.LogsDir, $"app-{DateTime.Now:yyyyMMdd}.log");
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? exception = null) =>
        Write("ERROR", exception is null ? message : $"{message}: {exception.GetType().Name}: {exception.Message}");

    private static void Write(string level, string message)
    {
        var file = _logFile;
        if (string.IsNullOrEmpty(file))
        {
            return;
        }

        try
        {
            var line = $"{DateTimeOffset.Now:O} [{level}] {message}{Environment.NewLine}";
            lock (Gate)
            {
                File.AppendAllText(file, line, Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never break a scan or an update.
        }
    }
}
