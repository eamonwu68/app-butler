using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

public interface IAppUninstaller
{
    Task<HistoryRecord> RunAsync(InstalledApp app, Action<string>? onProgress = null, CancellationToken cancellationToken = default);
}

public sealed record SilentUninstallCommand(string FileName, string Arguments, string Description);

/// <summary>Builds a silent uninstall command from the registry UninstallString / QuietUninstallString.</summary>
public static class SilentUninstallCommandBuilder
{
    public static SilentUninstallCommand? Build(InstalledApp app)
    {
        if (!string.IsNullOrWhiteSpace(app.QuietUninstallString))
        {
            var (file, args) = SplitCommandLine(app.QuietUninstallString);
            if (file.Length == 0)
            {
                return null;
            }

            if (IsMsiExec(file))
            {
                return new SilentUninstallCommand("msiexec.exe", NormalizeMsiArguments(args), "MSI 静默卸载（QuietUninstallString）");
            }

            return new SilentUninstallCommand(file, args, "静默卸载命令（QuietUninstallString）");
        }

        if (string.IsNullOrWhiteSpace(app.UninstallString))
        {
            return null;
        }

        var (executable, arguments) = SplitCommandLine(app.UninstallString);
        if (executable.Length == 0)
        {
            return null;
        }

        if (IsMsiExec(executable))
        {
            return new SilentUninstallCommand("msiexec.exe", NormalizeMsiArguments(arguments), "MSI 静默卸载");
        }

        var lowerArgs = arguments.ToLowerInvariant();
        var lowerFile = Path.GetFileName(executable).ToLowerInvariant();
        var hasSilentFlag = Regex.IsMatch(lowerArgs, @"(?:^|\s)(?:/s|/silent|/verysilent|/quiet|/qn|/qb|--silent|-s)(?:\s|$)");
        if (hasSilentFlag)
        {
            return new SilentUninstallCommand(executable, arguments, "静默卸载命令");
        }

        if (Regex.IsMatch(lowerFile, @"^unins\d+\.exe$") || lowerArgs.Contains("/verysilent"))
        {
            var suffix = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
            return new SilentUninstallCommand(executable, Combine(arguments, suffix), "Inno Setup 静默卸载");
        }

        // Most remaining Windows uninstallers are NSIS-based and accept /S.
        return new SilentUninstallCommand(executable, Combine(arguments, "/S"), "静默卸载（/S）");
    }

    internal static (string FileName, string Arguments) SplitCommandLine(string command)
    {
        var text = Environment.ExpandEnvironmentVariables(command.Trim());
        if (text.Length == 0)
        {
            return (string.Empty, string.Empty);
        }

        if (text[0] == '"')
        {
            var close = text.IndexOf('"', 1);
            if (close < 0)
            {
                return (text[1..].Trim(), string.Empty);
            }

            return (text[1..close].Trim(), text[(close + 1)..].Trim());
        }

        var space = text.IndexOf(' ');
        return space < 0 ? (text, string.Empty) : (text[..space].Trim(), text[(space + 1)..].Trim());
    }

    private static bool IsMsiExec(string file) =>
        Path.GetFileName(file).Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) ||
        Path.GetFileNameWithoutExtension(file).Equals("msiexec", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeMsiArguments(string arguments)
    {
        var args = arguments.Trim();
        // UninstallString often uses "/I{GUID}" (install/modify); switch it to /X for a real uninstall.
        args = Regex.Replace(args, @"(?i)(?<!\S)/I(?=\s|\{)", "/X");
        if (!Regex.IsMatch(args, @"(?i)(?<!\S)/[q]", RegexOptions.None))
        {
            args = Combine(args, "/qn");
        }

        if (!args.Contains("/norestart", StringComparison.OrdinalIgnoreCase))
        {
            args = Combine(args, "/norestart");
        }

        return args;
    }

    private static string Combine(params string[] parts) =>
        string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));
}

/// <summary>Executes silent uninstalls: Winget first when mapped, then the application's own silent uninstaller.</summary>
public sealed class AppUninstallService : IAppUninstaller
{
    private readonly IWingetClient _winget;
    private readonly HistoryStore _history;
    private readonly AppPaths _paths;

    public AppUninstallService(IWingetClient winget, HistoryStore history, AppPaths paths)
    {
        _winget = winget;
        _history = history;
        _paths = paths;
    }

    public async Task<HistoryRecord> RunAsync(InstalledApp app, Action<string>? onProgress = null, CancellationToken cancellationToken = default)
    {
        if (!ElevationHelper.CanInstallUpdates)
        {
            throw new InvalidOperationException("静默卸载需要管理员权限。");
        }

        var startedAt = DateTimeOffset.Now;
        var log = new StringBuilder();
        log.AppendLine($"[AppButler] {startedAt:O} 开始静默卸载 {app.Name}（{Display(app.InstalledVersion)}）");
        var outcome = UpdateOutcome.Failed;
        var error = string.Empty;
        int? exitCode = null;
        var rebootRequired = false;
        var sourceName = string.Empty;
        var sourceKind = InstallSourceKind.None;

        void Report(string message) => onProgress?.Invoke(message);

        try
        {
            Report("正在准备静默卸载…");
            var wingetFailure = string.Empty;
            if (!string.IsNullOrWhiteSpace(app.WingetId) && _winget.IsAvailable)
            {
                sourceName = "winget 静默卸载";
                sourceKind = InstallSourceKind.WingetCli;
                log.AppendLine($"[Command] winget uninstall --id {app.WingetId} --exact --silent");
                Report($"正在通过 winget 静默卸载 {app.Name}…");
                var result = await _winget.UninstallAsync(app.WingetId, cancellationToken, line => log.AppendLine(line)).ConfigureAwait(false);
                log.AppendLine($"[winget] exit={result.ExitCode} timedOut={result.TimedOut}");
                if (result.ExitCode == 0 && !result.TimedOut)
                {
                    outcome = UpdateOutcome.Success;
                    exitCode = 0;
                }
                else
                {
                    wingetFailure = result.TimedOut
                        ? "winget 卸载超时"
                        : $"winget 卸载失败（退出码 {result.ExitCode}）";
                    log.AppendLine("[Fallback] " + wingetFailure + "，尝试应用自带静默卸载程序。");
                }
            }

            if (outcome != UpdateOutcome.Success)
            {
                var command = SilentUninstallCommandBuilder.Build(app);
                if (command is null)
                {
                    throw new InvalidOperationException(string.IsNullOrEmpty(wingetFailure)
                        ? "该应用没有提供可用的卸载命令。"
                        : wingetFailure + "，且没有找到应用自带的静默卸载命令。");
                }

                sourceName = string.IsNullOrEmpty(wingetFailure) ? "应用自带静默卸载程序" : "应用自带静默卸载程序（winget 失败后回退）";
                sourceKind = InstallSourceKind.SystemUninstaller;
                exitCode = null;
                log.AppendLine($"[Uninstall] {command.Description}");
                log.AppendLine($"[Command] {Path.GetFileName(command.FileName)} {Mask(command.Arguments)}");
                Report($"正在运行静默卸载程序（{command.Description}）…");
                var workingDirectory = Path.GetDirectoryName(command.FileName);
                var result = await ProcessRunner.RunAsync(
                    command.FileName,
                    command.Arguments,
                    string.IsNullOrWhiteSpace(workingDirectory) || !Directory.Exists(workingDirectory) ? null : workingDirectory,
                    TimeSpan.FromMinutes(10),
                    cancellationToken,
                    line => log.AppendLine(line)).ConfigureAwait(false);
                log.AppendLine($"[Uninstaller] exit={result.ExitCode} timedOut={result.TimedOut}");
                if (result.TimedOut)
                {
                    throw new TimeoutException("卸载程序运行超过 10 分钟，已终止。");
                }

                exitCode = result.ExitCode;
                if (result.ExitCode is 0 or 3010 or 1641)
                {
                    outcome = UpdateOutcome.Success;
                    rebootRequired = result.ExitCode is 3010 or 1641;
                }
                else
                {
                    throw new InvalidOperationException($"卸载程序返回退出码 {result.ExitCode}。{LastMeaningfulLine(result.CombinedOutput)}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = UpdateOutcome.Cancelled;
            error = "卸载已取消。";
            log.AppendLine("[Cancelled] " + error);
        }
        catch (Exception ex)
        {
            outcome = UpdateOutcome.Failed;
            error = ex.Message;
            log.AppendLine($"[Error] {ex.GetType().Name}: {ex.Message}");
        }

        var finishedAt = DateTimeOffset.Now;
        var record = new HistoryRecord
        {
            Operation = OperationKind.Uninstall,
            AppId = app.Id,
            AppName = app.Name,
            AppIconPath = app.IconPath,
            FromVersion = app.InstalledVersion,
            ToVersion = string.Empty,
            SourceName = string.IsNullOrWhiteSpace(sourceName) ? "静默卸载" : sourceName,
            SourceKind = sourceKind,
            StartedAt = startedAt,
            FinishedAt = finishedAt,
            Outcome = outcome,
            ExitCode = exitCode,
            RebootRequired = rebootRequired,
            Error = error,
            Note = rebootRequired ? "卸载成功，重启电脑后生效。" : string.Empty,
            Log = TrimLog(log.ToString()),
        };

        try
        {
            Directory.CreateDirectory(Path.Combine(_paths.LogsDir, "updates"));
            var logFile = Path.Combine(_paths.LogsDir, "updates", $"uninstall-{startedAt:yyyyMMdd-HHmmss}-{Safe(app.Id)}.log");
            await File.WriteAllTextAsync(logFile, log.ToString(), cancellationToken).ConfigureAwait(false);
            record.Log += Environment.NewLine + Environment.NewLine + $"[完整日志] {logFile}";
        }
        catch
        {
            // History is still recorded when the diagnostic file cannot be written.
        }

        _history.Add(record);
        Report(outcome == UpdateOutcome.Success ? "卸载完成" : error);
        return record;
    }

    private static string TrimLog(string log)
    {
        const int max = 30000;
        return log.Length <= max ? log : log[..12000] + Environment.NewLine + "…（中间内容已截断，完整日志见文件）…" + Environment.NewLine + log[^16000..];
    }

    private static string Mask(string arguments) => arguments.Length > 400 ? arguments[..400] + "…" : arguments;

    private static string LastMeaningfulLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return string.IsNullOrEmpty(line) ? string.Empty : " " + (line.Length > 220 ? line[..220] + "…" : line);
    }

    private static string Safe(string value) => Regex.Replace(value, @"[^A-Za-z0-9_.\-]", "_");

    private static string Display(string version) => string.IsNullOrWhiteSpace(version) ? "未知版本" : version;
}
