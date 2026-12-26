using System.Diagnostics;
using System.Text;
using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

public sealed record UpdateRequest(int Index, InstalledApp App);

/// <summary>Executes a batch of user-selected updates: resolve → download → verify → silent install → history.</summary>
public sealed class BatchUpdateRunner : IUpdateRunner
{
    private readonly UpdatePlanResolver _resolver;
    private readonly DownloadService _downloader;
    private readonly IWingetClient _winget;
    private readonly HistoryStore _history;
    private readonly AppPaths _paths;

    public BatchUpdateRunner(
        UpdatePlanResolver resolver,
        DownloadService downloader,
        IWingetClient winget,
        HistoryStore history,
        AppPaths paths)
    {
        _resolver = resolver;
        _downloader = downloader;
        _winget = winget;
        _history = history;
        _paths = paths;
    }

    public async Task<IReadOnlyList<HistoryRecord>> RunAsync(
        IReadOnlyList<UpdateRequest> requests,
        Action<UpdateProgress>? onProgress = null,
        CancellationToken cancellationToken = default,
        UpdateRunOptions? options = null)
    {
        if (requests.Count == 0)
        {
            return Array.Empty<HistoryRecord>();
        }

        if (!ElevationHelper.CanInstallUpdates)
        {
            throw new InvalidOperationException("静默安装需要管理员权限，请重新以管理员身份运行应用管家。");
        }

        options ??= new UpdateRunOptions();
        var maxConcurrency = options.NormalizedMaxConcurrency;
        var pauseGate = options.PauseGate;
        var records = new HistoryRecord?[requests.Count];
        var nextIndex = -1;
        var workerCount = Math.Min(maxConcurrency, requests.Count);

        async Task WorkerAsync()
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    if (pauseGate is not null)
                    {
                        await pauseGate.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
                    }

                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    var position = Interlocked.Increment(ref nextIndex);
                    if (position >= requests.Count)
                    {
                        break;
                    }

                    var record = await RunOneAsync(requests[position], onProgress, cancellationToken, pauseGate).ConfigureAwait(false);
                    _history.Add(record);
                    records[position] = record;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Remaining queue slots are recorded as cancelled below.
            }
        }

        await Task.WhenAll(Enumerable.Range(0, workerCount).Select(_ => WorkerAsync())).ConfigureAwait(false);

        for (var position = 0; position < requests.Count; position++)
        {
            if (records[position] is not null)
            {
                continue;
            }

            var request = requests[position];
            var app = request.App;
            var now = DateTimeOffset.Now;
            var cancelled = new HistoryRecord
            {
                AppId = app.Id,
                AppName = app.Name,
                AppIconPath = app.IconPath,
                FromVersion = app.InstalledVersion,
                ToVersion = app.LatestVersion,
                SourceName = string.IsNullOrWhiteSpace(app.SourceName) ? "批量更新" : app.SourceName,
                SourceKind = app.SourceKind,
                StartedAt = now,
                FinishedAt = now,
                Outcome = UpdateOutcome.Cancelled,
                Error = "批量更新已取消，任务尚未开始。",
                Log = "[AppButler] 队列在任务开始前被取消；未下载或执行安装。",
                DownloadUrl = app.UpdatePlan?.InstallerUrl ?? string.Empty,
                Sha256 = app.UpdatePlan?.Sha256 ?? string.Empty,
            };
            _history.Add(cancelled);
            records[position] = cancelled;
            onProgress?.Invoke(new UpdateProgress
            {
                Index = request.Index,
                Stage = "Cancelled",
                Message = cancelled.Error,
            });
        }

        return records.Select(r => r!).ToList();
    }

    public async Task<HistoryRecord> RunOneAsync(
        UpdateRequest request,
        Action<UpdateProgress>? onProgress = null,
        CancellationToken cancellationToken = default,
        UpdatePauseGate? pauseGate = null)
    {
        var app = request.App;
        var index = request.Index;
        var startedAt = DateTimeOffset.Now;
        var log = new StringBuilder();
        var logFile = Path.Combine(_paths.LogsDir, "updates", $"{startedAt:yyyyMMdd-HHmmss}-{recordIdSafe(app.Id)}.log");
        UpdatePlan? plan = null;
        string? installerPath = null;
        var downloadedBytes = 0L;
        var sha256 = string.Empty;
        var downloadUrl = string.Empty;
        int? exitCode = null;
        var rebootRequired = false;
        var outcome = UpdateOutcome.Failed;
        var error = string.Empty;
        var note = string.Empty;

        void Report(string stage, string message, double? percent = null, long bytes = 0, long? total = null)
        {
            onProgress?.Invoke(new UpdateProgress
            {
                Index = index,
                Stage = stage,
                Message = message,
                Percent = percent,
                BytesReceived = bytes,
                TotalBytes = total,
            });
        }

        async Task WaitIfPausedAsync()
        {
            if (pauseGate is null)
            {
                return;
            }

            if (pauseGate.IsPaused)
            {
                Report("Paused", "已暂停，等待继续…");
            }

            await pauseGate.WaitWhilePausedAsync(cancellationToken).ConfigureAwait(false);
        }

        async Task WaitBeforeReadAsync(CancellationToken token) => await WaitIfPausedAsync().ConfigureAwait(false);

        try
        {
            await WaitIfPausedAsync().ConfigureAwait(false);
            Report("Preparing", "正在准备更新方案…");
            plan = await _resolver.ResolveAsync(app, cancellationToken).ConfigureAwait(false);
            if (plan is null)
            {
                throw new InvalidOperationException("未找到该应用可用的更新方案。");
            }

            downloadUrl = plan.InstallerUrl;
            sha256 = plan.Sha256;
            log.AppendLine($"[AppButler] {DateTimeOffset.Now:O} 开始更新 {app.Name}：{Display(app.InstalledVersion)} → {Display(app.LatestVersion)}");
            log.AppendLine($"[Provider] {plan.SourceName} ({plan.SourceKind})");

            await WaitIfPausedAsync().ConfigureAwait(false);
            if (plan.Mode == InstallMode.DirectDownload)
            {
                if (string.IsNullOrWhiteSpace(plan.Sha256) && !plan.AllowSignatureFallback)
                {
                    throw new InvalidOperationException("更新源未提供 SHA-256 校验值，已出于安全考虑取消安装。");
                }

                if (string.IsNullOrWhiteSpace(plan.Sha256))
                {
                    log.AppendLine("[Trust] 网页来源未提供 SHA-256；下载完成后将要求通过可信数字签名验证。");
                }

                Report("Downloading", "正在下载安装包…", 0, 0, plan.SizeBytes);
                log.AppendLine($"[Download] {plan.InstallerUrl}");
                var destination = Path.Combine(_paths.DownloadsDir, recordIdSafe(app.Id), recordIdSafe(plan.TargetVersion));
                var progress = new ActionProgress<DownloadProgress>(p => Report(
                    "Downloading",
                    p.TotalBytes is > 0
                        ? $"正在下载安装包  {FormatBytes(p.BytesReceived)} / {FormatBytes(p.TotalBytes.Value)}"
                        : $"正在下载安装包  {FormatBytes(p.BytesReceived)}",
                    p.Percent,
                    p.BytesReceived,
                    p.TotalBytes));
                var downloaded = await _downloader.DownloadAsync(
                    plan.InstallerUrl,
                    destination,
                    plan.Sha256,
                    preferredFileName: null,
                    progress: progress,
                    cancellationToken: cancellationToken,
                    waitIfPaused: WaitBeforeReadAsync).ConfigureAwait(false);
                installerPath = downloaded.FilePath;
                downloadedBytes = downloaded.Size;
                sha256 = downloaded.Sha256;
                log.AppendLine($"[File] {downloaded.FileName} ({FormatBytes(downloaded.Size)})");
                log.AppendLine($"[SHA-256] {downloaded.Sha256} ({(downloaded.ChecksumVerified ? "verified" : "computed; no expected checksum")})");
                if (downloaded.Reused)
                {
                    log.AppendLine("[Cache] 复用已下载且校验一致的安装包。");
                }

                if (string.IsNullOrWhiteSpace(plan.Sha256))
                {
                    Report("Installing", "网页源未提供摘要，正在验证数字签名…", 100, downloaded.Size, downloaded.Size);
                    if (!AuthenticodeVerifier.IsTrusted(installerPath, out var signer, out var diagnostic))
                    {
                        throw new InvalidOperationException($"安装包未通过可信数字签名验证，已中止安装（{diagnostic}）。");
                    }

                    log.AppendLine($"[Authenticode] valid signer: {signer}");
                }

                await WaitIfPausedAsync().ConfigureAwait(false);
                Report("Installing", "校验通过，正在静默安装…", 100, downloaded.Size, downloaded.Size);
                var usesMsiExec = plan.UsesMsiExec;
                var argumentsTemplate = plan.Arguments ?? string.Empty;
                if (plan.InferInstallerType || string.IsNullOrWhiteSpace(argumentsTemplate))
                {
                    var detectedType = InstallerTypeDetector.ResolveType(installerPath, plan.InstallerType);
                    if (detectedType is "unknown" or "exe" ||
                        !InstallerTypeDetector.TryBuildSilentArguments(detectedType, out usesMsiExec, out argumentsTemplate))
                    {
                        throw new InvalidOperationException("无法识别该安装包的静默安装方式，已中止安装。请改用官方直连源或 Winget 源。");
                    }

                    log.AppendLine($"[InstallerType] inferred={detectedType}");
                }

                var arguments = argumentsTemplate.Replace("{file}", installerPath, StringComparison.Ordinal);
                var executable = usesMsiExec ? "msiexec.exe" : installerPath;
                log.AppendLine($"[Command] {Path.GetFileName(executable)} {MaskArguments(arguments)}");
                var started = Stopwatch.StartNew();
                var result = await ProcessRunner.RunAsync(
                    executable,
                    arguments,
                    Path.GetDirectoryName(installerPath),
                    TimeSpan.FromMinutes(20),
                    cancellationToken,
                    line =>
                    {
                        log.AppendLine(line);
                    }).ConfigureAwait(false);
                log.AppendLine($"[Installer] exit={result.ExitCode} timedOut={result.TimedOut} elapsed={started.Elapsed.TotalSeconds:F1}s");
                exitCode = result.TimedOut ? null : result.ExitCode;
                if (result.TimedOut)
                {
                    throw new TimeoutException("安装程序运行超过 20 分钟，已终止。");
                }

                if (IsSuccessExitCode(result.ExitCode))
                {
                    outcome = UpdateOutcome.Success;
                    rebootRequired = result.ExitCode is 3010 or 1641;
                    if (rebootRequired)
                    {
                        note = "安装成功，重启电脑后生效。";
                    }
                }
                else
                {
                    error = $"安装程序返回退出码 {result.ExitCode}。" + LastMeaningfulLine(result.CombinedOutput);
                    log.AppendLine("[Error] " + error);
                }
            }
            else
            {
                if (string.IsNullOrWhiteSpace(plan.WingetId))
                {
                    throw new InvalidOperationException("缺少 Winget 包标识符，无法自动升级。");
                }

                await WaitIfPausedAsync().ConfigureAwait(false);
                Report("Downloading", "正在由 winget 下载并安装（全过程自动进行）…");
                log.AppendLine($"[Command] winget upgrade --id {plan.WingetId} --exact --version {plan.TargetVersion} --silent");
                var started = Stopwatch.StartNew();
                var result = await _winget.UpgradeAsync(
                    plan.WingetId,
                    plan.TargetVersion,
                    cancellationToken,
                    line =>
                    {
                        log.AppendLine(line);
                    }).ConfigureAwait(false);
                log.AppendLine($"[winget] exit={result.ExitCode} timedOut={result.TimedOut} elapsed={started.Elapsed.TotalSeconds:F1}s");
                exitCode = result.TimedOut ? null : result.ExitCode;
                if (result.TimedOut)
                {
                    throw new TimeoutException("winget 升级超过 20 分钟，已终止。");
                }

                if (result.ExitCode == 0)
                {
                    outcome = UpdateOutcome.Success;
                }
                else
                {
                    error = $"winget 升级失败（退出码 {result.ExitCode}）。" + LastMeaningfulLine(result.Output);
                    log.AppendLine("[Error] " + error);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = UpdateOutcome.Cancelled;
            error = "更新已取消。";
            log.AppendLine("[Cancelled] " + error);
        }
        catch (Exception ex)
        {
            outcome = UpdateOutcome.Failed;
            error = ex.Message;
            log.AppendLine($"[Error] {ex.GetType().Name}: {ex.Message}");
        }

        if (outcome == UpdateOutcome.Success && installerPath is not null)
        {
            try
            {
                if (File.Exists(installerPath))
                {
                    File.Delete(installerPath);
                }
            }
            catch
            {
                // A leftover installer is harmless; it will be reused on the next attempt if still valid.
            }
        }

        var finishedAt = DateTimeOffset.Now;
        var fullLog = log.ToString();
        var record = new HistoryRecord
        {
            AppId = app.Id,
            AppName = app.Name,
            AppIconPath = app.IconPath,
            FromVersion = app.InstalledVersion,
            ToVersion = app.LatestVersion,
            SourceName = plan?.SourceName ?? app.SourceName,
            SourceKind = plan?.SourceKind ?? app.SourceKind,
            StartedAt = startedAt,
            FinishedAt = finishedAt,
            Outcome = outcome,
            ExitCode = exitCode,
            RebootRequired = rebootRequired,
            Error = error,
            Note = note,
            Log = TrimLog(fullLog),
            DownloadUrl = downloadUrl,
            Sha256 = sha256,
            DownloadedBytes = downloadedBytes,
        };

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(logFile)!);
            await File.WriteAllTextAsync(logFile, fullLog, cancellationToken).ConfigureAwait(false);
            record.Log = TrimLog(fullLog) + Environment.NewLine + Environment.NewLine + $"[完整日志] {logFile}";
        }
        catch
        {
            // History still works when the diagnostic file could not be written.
        }

        Report(
            outcome switch
            {
                UpdateOutcome.Success => "Completed",
                UpdateOutcome.Cancelled => "Cancelled",
                _ => "Failed",
            },
            outcome == UpdateOutcome.Success ? "更新完成" : error);
        return record;
    }

    private static bool IsSuccessExitCode(int exitCode) => exitCode is 0 or 3010 or 1641;

    private static string TrimLog(string log)
    {
        const int max = 30000;
        if (log.Length <= max)
        {
            return log;
        }

        return log[..12000] + Environment.NewLine + "…（中间内容已截断，完整日志见文件）…" + Environment.NewLine + log[^16000..];
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024)
        {
            return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
        }

        if (bytes >= 1024L * 1024)
        {
            return $"{bytes / (1024.0 * 1024):F1} MB";
        }

        if (bytes >= 1024)
        {
            return $"{bytes / 1024.0:F0} KB";
        }

        return $"{bytes} B";
    }

    private static string LastMeaningfulLine(string text)
    {
        var line = text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(l => l.Length > 0);
        if (string.IsNullOrEmpty(line))
        {
            return string.Empty;
        }

        return " " + (line.Length > 240 ? line[..240] + "…" : line);
    }

    private static string MaskArguments(string arguments) =>
        arguments.Length > 500 ? arguments[..500] + "…" : arguments;

    private static string recordIdSafe(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            builder.Append(char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' ? ch : '_');
        }

        return builder.Length == 0 ? "unknown" : builder.ToString();
    }

    private static string Display(string version) => string.IsNullOrWhiteSpace(version) ? "未知版本" : version;
}
