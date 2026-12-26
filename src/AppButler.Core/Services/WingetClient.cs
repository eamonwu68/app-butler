using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

public static class WingetLocator
{
    public const string EnvironmentVariable = "APPBUTLER_WINGET_PATH";

    public static string? Find()
    {
        var custom = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(custom))
        {
            return File.Exists(custom) ? custom : null;
        }

        var local = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe");
        if (File.Exists(local))
        {
            return local;
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim('"'), "winget.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }

        return null;
    }
}

public sealed record WingetCommandResult(int ExitCode, string Output, bool TimedOut);

public interface IWingetClient
{
    string? ExecutablePath { get; }
    bool IsAvailable { get; }
    Task<string> GetVersionAsync(CancellationToken cancellationToken = default);
    Task<WingetListResult> ListInstalledAsync(CancellationToken cancellationToken = default);
    Task<WingetCommandResult> UpgradeAsync(
        string packageId,
        string version,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null);
    Task<WingetCommandResult> UninstallAsync(
        string packageId,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null);
}

public sealed class WingetClient : IWingetClient
{
    private readonly string? _executablePath;

    public WingetClient(string? executablePath = null)
    {
        _executablePath = executablePath ?? WingetLocator.Find();
    }

    public string? ExecutablePath => _executablePath;
    public bool IsAvailable => !string.IsNullOrWhiteSpace(_executablePath) && File.Exists(_executablePath);

    public async Task<string> GetVersionAsync(CancellationToken cancellationToken = default)
    {
        if (!IsAvailable)
        {
            return string.Empty;
        }

        var result = await ProcessRunner.RunAsync(
            _executablePath!,
            "--version",
            null,
            TimeSpan.FromSeconds(15),
            cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return string.Empty;
        }

        var lines = result.CombinedOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.LastOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? string.Empty;
    }

    public async Task<WingetListResult> ListInstalledAsync(CancellationToken cancellationToken = default)
    {
        if (!IsAvailable)
        {
            return new WingetListResult { Success = false, Error = "未找到 winget，Windows 程序包管理器不可用。" };
        }

        try
        {
            var result = await ProcessRunner.RunAsync(
                _executablePath!,
                "list --source winget --disable-interactivity --accept-source-agreements --output-locale en-US",
                null,
                TimeSpan.FromSeconds(120),
                cancellationToken).ConfigureAwait(false);

            if (result.TimedOut)
            {
                return new WingetListResult { Success = false, Error = "winget 清单读取超时，请稍后重试。" };
            }

            var rows = WingetTableParser.ParseList(result.CombinedOutput);
            if (result.ExitCode != 0 && rows.Count == 0)
            {
                return new WingetListResult
                {
                    Success = false,
                    Error = "winget 返回错误：" + Shorten(result.CombinedOutput, 300),
                };
            }

            return new WingetListResult { Success = true, Rows = rows };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new WingetListResult { Success = false, Error = "无法运行 winget：" + ex.Message };
        }
    }

    public async Task<WingetCommandResult> UpgradeAsync(
        string packageId,
        string version,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        if (!IsAvailable)
        {
            return new WingetCommandResult(-1, "未找到 winget。", false);
        }

        var args = "upgrade --id \"" + packageId.Replace("\"", string.Empty) + "\" --exact" +
                   (string.IsNullOrWhiteSpace(version) ? string.Empty : " --version \"" + version.Replace("\"", string.Empty) + "\"") +
                   " --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity";
        var result = await ProcessRunner.RunAsync(
            _executablePath!,
            args,
            null,
            TimeSpan.FromMinutes(20),
            cancellationToken,
            onOutput).ConfigureAwait(false);
        return new WingetCommandResult(result.ExitCode, result.CombinedOutput, result.TimedOut);
    }

    public async Task<WingetCommandResult> UninstallAsync(
        string packageId,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        if (!IsAvailable)
        {
            return new WingetCommandResult(-1, "未找到 winget。", false);
        }

        var args = "uninstall --id \"" + packageId.Replace("\"", string.Empty) + "\" --exact --silent" +
                   " --accept-source-agreements --disable-interactivity";
        var result = await ProcessRunner.RunAsync(
            _executablePath!,
            args,
            null,
            TimeSpan.FromMinutes(15),
            cancellationToken,
            onOutput).ConfigureAwait(false);
        return new WingetCommandResult(result.ExitCode, result.CombinedOutput, result.TimedOut);
    }

    private static string Shorten(string text, int max)
    {
        var singleLine = string.Join(" ", text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return singleLine.Length <= max ? singleLine : singleLine[..max] + "…";
    }
}
