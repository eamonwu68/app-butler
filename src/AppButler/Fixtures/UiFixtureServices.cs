#if UI_FIXTURE
using System.Globalization;
using System.IO;
using System.Text;
using AppButler.Core.Models;
using AppButler.Core.Services;
using AppButler.Core.Utilities;

namespace AppButler.Fixtures;

internal sealed record FixtureAppDefinition(
    string Id,
    string FallbackName,
    string LookupName,
    string Publisher,
    string InitialVersion,
    string? TargetVersion,
    InstallSourceKind SourceKind,
    string SourceName,
    string WingetId,
    string ReleaseNotesUrl = "");

/// <summary>
/// UI-only acceptance fixture. It is compiled only with UI_FIXTURE and never included in release builds.
/// All update progress is simulated; no real software is installed or modified.
/// </summary>
internal static class FixtureScenario
{
    public static readonly IReadOnlyList<FixtureAppDefinition> Definitions = new[]
    {
        new FixtureAppDefinition("demo_git", "Git", "Git", "The Git Development Community", "2.40.1", "2.56.1.2",
            InstallSourceKind.Official, "Git for Windows 官方 GitHub 发布", "Git.Git",
            "https://github.com/git-for-windows/git/releases"),
        new FixtureAppDefinition("demo_vscode", "Microsoft Visual Studio Code (User)", "Microsoft Visual Studio Code (User)",
            "Microsoft Corporation", "1.150.0", "1.151.1",
            InstallSourceKind.Official, "Visual Studio Code 官网更新接口", "Microsoft.VisualStudioCode",
            "https://code.visualstudio.com/updates"),
        new FixtureAppDefinition("demo_netease", "网易云音乐", "网易云音乐", "杭州网易云音乐科技有限公司", "3.0.15.202965", "3.1.46.205697",
            InstallSourceKind.WingetManifest, "winget 官方清单", "NetEase.CloudMusic"),
        new FixtureAppDefinition("demo_baidu", "百度网盘", "百度网盘", "北京度友科技有限公司", "8.3.6", "8.11.7",
            InstallSourceKind.WingetManifest, "winget 官方清单", "Baidu.BaiduNetdisk"),
        new FixtureAppDefinition("demo_doubao", "豆包", "豆包", "Beijing Chuntian Zhiyun Technology Co., Ltd.", "2.40.20", "2.41.16",
            InstallSourceKind.WingetManifest, "winget 官方清单", "ByteDance.Doubao"),
        new FixtureAppDefinition("demo_wechat", "微信", "微信", "Tencent", "3.9.2.23", "3.9.12.57",
            InstallSourceKind.WingetManifest, "winget 官方清单", "Tencent.WeChat"),
        new FixtureAppDefinition("demo_report", "企业报表助手", "企业微信", "星河软件", "2.0.0", "2.1.0",
            InstallSourceKind.WingetManifest, "winget 官方清单", "Xinghe.ReportAssistant"),
        new FixtureAppDefinition("demo_everything", "Everything", "Everything 1.4.1.1024 (x64)", "voidtools", "1.4.1.1024", null,
            InstallSourceKind.WingetManifest, "winget 官方清单", "voidtools.Everything"),
        new FixtureAppDefinition("demo_toolkit", "系统工具集", "Windows 工具", "本地工具实验室", "3.1.0", null,
            InstallSourceKind.WingetManifest, "winget 官方清单", "Local.SystemToolkit"),
        new FixtureAppDefinition("demo_internal", "某公司内部工具", "", "星河软件", "1.0.0", null,
            InstallSourceKind.None, "", ""),
    };

    private static readonly Dictionary<string, string> CurrentVersions = Definitions.ToDictionary(
        d => d.Id,
        d => d.InitialVersion,
        StringComparer.Ordinal);
    private static readonly HashSet<string> HiddenApps = new(StringComparer.Ordinal);

    public static FixtureAppDefinition? Find(string id) => Definitions.FirstOrDefault(d => d.Id == id);
    public static string CurrentVersion(string id) => CurrentVersions.TryGetValue(id, out var version) ? version : "0.0.0";
    public static void SetCurrentVersion(string id, string version) => CurrentVersions[id] = version;
    public static bool IsHidden(string id) => HiddenApps.Contains(id);
    public static void Hide(string id) => HiddenApps.Add(id);

    public static void SeedHistory(HistoryStore store)
    {
        if (store.GetAll().Count > 0)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        var demoNote = "UI 验收示例数据（未执行真实安装）。";

        var git = BuildSeed("demo_git", "Git", "The Git Development Community", "2.39.0", "2.40.1",
            UpdateOutcome.Success, "Git for Windows 官方 GitHub 发布", InstallSourceKind.Official,
            now.AddDays(-1).AddHours(-3), 12.4, 68412000, "https://github.com/git-for-windows/git/releases/download/v2.40.1.windows.1/Git-2.40.1-64-bit.exe",
            new string('a', 64), string.Empty, demoNote);
        git.Log = "[AppButler] UI 验收示例数据（未执行真实安装）。\n[Provider] Git for Windows 官方 GitHub 发布\n[Download] https://github.com/git-for-windows/git/releases/download/v2.40.1.windows.1/Git-2.40.1-64-bit.exe\n[SHA-256] verified\n[Installer] exit=0\n[AppButler] 更新完成。";

        var sevenZip = BuildSeed("demo_7zip", "7-Zip 26.00 (x64)", "Igor Pavlov", "25.01", "26.00",
            UpdateOutcome.Success, "winget 官方清单", InstallSourceKind.WingetManifest,
            now.AddDays(-1).AddHours(-1), 7.8, 1624000, "https://www.7-zip.org/a/7z2600-x64.exe",
            new string('b', 64), string.Empty, demoNote);
        sevenZip.Log = "[AppButler] UI 验收示例数据（未执行真实安装）。\n[Provider] winget 官方清单\n[Download] https://www.7-zip.org/a/7z2600-x64.exe\n[SHA-256] verified\n[Installer] exit=0\n[AppButler] 更新完成。";

        var failed = BuildSeed("demo_internal", "某公司内部工具", "星河软件", "0.9.0", "1.0.0",
            UpdateOutcome.Failed, "winget 官方清单", InstallSourceKind.WingetManifest,
            now.AddHours(-2), 18.6, 0, string.Empty, string.Empty,
            "安装程序返回退出码 3：目标目录被占用。", "更新失败，原版本保持不变。");
        failed.Log = "[AppButler] UI 验收示例数据（未执行真实安装）。\n[Provider] winget 官方清单\n[Installer] exit=3\n[Error] 安装程序返回退出码 3：目标目录被占用。\n[AppButler] 更新失败，原版本保持不变。";

        var netease = BuildSeed("demo_netease", "网易云音乐", "杭州网易云音乐科技有限公司", "3.0.14", "3.0.15",
            UpdateOutcome.Success, "winget 官方清单", InstallSourceKind.WingetManifest,
            now.AddHours(-5), 23.7, 142000000, "https://d8.music.126.net/cloudmusic/netease-cloudmusic-3.0.15.exe",
            new string('c', 64), string.Empty, demoNote);
        netease.RebootRequired = false;
        netease.Note = "安装成功，建议重新启动应用以完成生效。 " + demoNote;
        netease.Log = "[AppButler] UI 验收示例数据（未执行真实安装）。\n[Provider] winget 官方清单\n[Download] https://d8.music.126.net/cloudmusic/netease-cloudmusic-3.0.15.exe\n[SHA-256] verified\n[Installer] exit=0\n[AppButler] 更新完成。";

        foreach (var record in new[] { git, sevenZip, failed, netease })
        {
            store.Add(record);
        }
    }

    private static HistoryRecord BuildSeed(
        string appId,
        string name,
        string publisher,
        string from,
        string to,
        UpdateOutcome outcome,
        string sourceName,
        InstallSourceKind sourceKind,
        DateTimeOffset started,
        double seconds,
        long bytes,
        string url,
        string sha,
        string error,
        string note)
    {
        return new HistoryRecord
        {
            AppId = appId,
            AppName = name,
            FromVersion = from,
            ToVersion = to,
            Outcome = outcome,
            SourceName = sourceName,
            SourceKind = sourceKind,
            StartedAt = started,
            FinishedAt = started.AddSeconds(seconds),
            DownloadedBytes = bytes,
            DownloadUrl = url,
            Sha256 = sha,
            Error = error,
            Note = note,
            ExitCode = outcome == UpdateOutcome.Failed ? 3 : 0,
            Log = "[AppButler] UI 验收示例数据（未执行真实安装）。",
        };
    }
}

internal sealed class FixtureScanner : IAppScanner
{
    private readonly RegistryAppScanner _realScanner;

    public FixtureScanner(RegistryAppScanner realScanner)
    {
        _realScanner = realScanner;
    }

    public async Task<List<InstalledApp>> ScanAsync(CancellationToken cancellationToken = default)
    {
        var realApps = await _realScanner.ScanAsync(cancellationToken).ConfigureAwait(false);
        var realByName = realApps
            .GroupBy(a => TextNormalizer.NormalizeName(a.Name), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var result = new List<InstalledApp>();
        foreach (var definition in FixtureScenario.Definitions)
        {
            if (FixtureScenario.IsHidden(definition.Id))
            {
                continue;
            }

            realByName.TryGetValue(TextNormalizer.NormalizeName(definition.LookupName), out var real);
            var app = real is null
                ? new InstalledApp
                {
                    Name = definition.FallbackName,
                    Publisher = definition.Publisher,
                    RegistryPath = @"HKLM\SOFTWARE\AppButlerUiFixture\" + definition.Id,
                    Architecture = "x64",
                    IsMachineScope = true,
                    InstallDate = new DateTimeOffset(2025, 6, 18, 10, 0, 0, TimeSpan.FromHours(8)),
                    EstimatedSizeBytes = 68L * 1024 * 1024,
                }
                : new InstalledApp
                {
                    Name = real.Name,
                    Publisher = string.IsNullOrWhiteSpace(real.Publisher) ? definition.Publisher : real.Publisher,
                    InstallLocation = real.InstallLocation,
                    UninstallString = real.UninstallString,
                    QuietUninstallString = real.QuietUninstallString,
                    DisplayIcon = real.DisplayIcon,
                    RegistryPath = real.RegistryPath,
                    Architecture = real.Architecture,
                    IsMachineScope = real.IsMachineScope,
                    InstallDate = real.InstallDate,
                    EstimatedSizeBytes = real.EstimatedSizeBytes,
                    IconPath = real.IconPath,
                };
            app.Id = definition.Id;
            app.Name = definition.FallbackName;
            app.InstalledVersion = FixtureScenario.CurrentVersion(definition.Id);
            result.Add(app);
        }

        return result;
    }
}

internal sealed class FixtureChecker : IUpdateChecker
{
    private readonly CustomSourceRegistry? _customSources;
    private readonly WebPageSniffer? _webSniffer;

    public FixtureChecker(CustomSourceRegistry? customSources = null, WebPageSniffer? webSniffer = null)
    {
        _customSources = customSources;
        _webSniffer = webSniffer;
    }

    public async Task<CheckReport> CheckAsync(
        IReadOnlyList<InstalledApp> apps,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report("正在读取 winget 官方清单…");
        await Task.Delay(420, cancellationToken).ConfigureAwait(false);
        progress?.Report("正在访问官网更新源…");
        await Task.Delay(420, cancellationToken).ConfigureAwait(false);
        progress?.Report("正在汇总版本信息…");
        await Task.Delay(260, cancellationToken).ConfigureAwait(false);

        var report = new CheckReport
        {
            CheckedAt = DateTimeOffset.Now,
            WingetAvailable = true,
            WingetStatus = "winget v1.30.320（UI 验收夹具）",
        };
        foreach (var app in apps)
        {
            var definition = FixtureScenario.Find(app.Id);
            if (definition is null)
            {
                app.UpdateState = UpdateState.Unknown;
                report.UnknownCount++;
                continue;
            }

            var current = FixtureScenario.CurrentVersion(definition.Id);
            app.InstalledVersion = current;
            app.UpdateState = UpdateState.Unknown;
            app.LatestVersion = string.Empty;
            app.WingetId = definition.WingetId;
            app.SourceKind = definition.SourceKind;
            app.SourceName = definition.SourceName;
            app.UpdateError = string.Empty;
            app.UpdatePlan = null;
            app.ReleaseNotesUrl = definition.ReleaseNotesUrl;

            if (definition.TargetVersion is not null)
            {
                if (VersionComparer.Compare(definition.TargetVersion, current) > 0)
                {
                    app.UpdateState = UpdateState.Available;
                    app.LatestVersion = definition.TargetVersion;
                    if (definition.SourceKind == InstallSourceKind.Official)
                    {
                        app.UpdatePlan = new UpdatePlan
                        {
                            Mode = InstallMode.DirectDownload,
                            SourceKind = InstallSourceKind.Official,
                            SourceName = definition.SourceName,
                            TargetVersion = definition.TargetVersion,
                            InstallerUrl = "https://example.invalid/" + definition.Id + "-setup.exe",
                            Sha256 = new string('a', 64),
                            InstallerType = "inno",
                            Arguments = "/VERYSILENT /NORESTART",
                            SizeBytes = 68_000_000,
                            Architecture = "x64",
                            Scope = app.Scope,
                            ProviderDetail = "UI 验收夹具：此处仅展示官网直连方案的结构，不会下载任何文件。",
                        };
                    }

                    report.AvailableCount++;
                }
                else
                {
                    app.UpdateState = UpdateState.UpToDate;
                    app.LatestVersion = current;
                    report.UpToDateCount++;
                }
            }
            else if (definition.SourceKind != InstallSourceKind.None)
            {
                app.UpdateState = UpdateState.UpToDate;
                app.LatestVersion = current;
                report.UpToDateCount++;
            }
            else
            {
                app.SourceKind = InstallSourceKind.None;
                app.SourceName = string.Empty;
                app.WingetId = string.Empty;
                report.UnknownCount++;
            }
        }

        if (_customSources is not null && _webSniffer is not null)
        {
            foreach (var app in apps)
            {
                var source = _customSources.FindByAppId(app.Id);
                if (source is null)
                {
                    continue;
                }

                var previousState = app.UpdateState;
                try
                {
                    progress?.Report("正在读取已绑定的官网页面…");
                    var result = await _webSniffer.ProbeAsync(app, source, null, cancellationToken).ConfigureAwait(false);
                    _customSources.Upsert(source);
                    if (result is null || !VersionComparer.IsKnown(result.LatestVersion))
                    {
                        continue;
                    }

                    var host = Uri.TryCreate(source.PageUrl, UriKind.Absolute, out var uri) ? uri.Host : "官网";
                    var sourceName = "网页嗅探 · " + host;
                    if (previousState == UpdateState.Available) report.AvailableCount--;
                    else if (previousState == UpdateState.UpToDate) report.UpToDateCount--;
                    else report.UnknownCount--;
                    var newer = VersionComparer.Compare(result.LatestVersion, app.InstalledVersion) > 0;
                    app.SourceKind = InstallSourceKind.CustomWeb;
                    app.SourceName = sourceName;
                    app.ReleaseNotesUrl = source.PageUrl;
                    app.WingetId = string.Empty;
                    app.UpdateError = string.Empty;
                    if (newer)
                    {
                        app.UpdateState = UpdateState.Available;
                        app.LatestVersion = result.LatestVersion;
                        app.UpdatePlan = new UpdatePlan
                        {
                            Mode = InstallMode.DirectDownload,
                            SourceKind = InstallSourceKind.CustomWeb,
                            SourceName = sourceName,
                            TargetVersion = result.LatestVersion,
                            InstallerUrl = result.DownloadUrl,
                            Sha256 = result.Sha256,
                            InstallerType = string.IsNullOrEmpty(result.InstallerType) ? "auto" : result.InstallerType,
                            Arguments = string.Empty,
                            AllowSignatureFallback = true,
                            InferInstallerType = true,
                            Scope = app.Scope,
                            ProviderDetail = $"UI 验收夹具：官网页面由真实 WebPageSniffer 读取（{result.ExtractMethod}），但更新仍为模拟执行。",
                        };
                        report.AvailableCount++;
                    }
                    else
                    {
                        app.UpdateState = UpdateState.UpToDate;
                        app.LatestVersion = app.InstalledVersion;
                        app.UpdatePlan = null;
                        report.UpToDateCount++;
                    }
                }
                catch (Exception ex)
                {
                    _customSources.Upsert(source);
                    if (previousState == UpdateState.Unknown && string.IsNullOrWhiteSpace(app.UpdateError))
                    {
                        app.UpdateError = "网页源暂不可用：" + ex.Message;
                    }
                }
            }
        }

        return report;
    }
}

internal sealed class FixtureRunner : IUpdateRunner
{
    private readonly HistoryStore _history;

    public FixtureRunner(HistoryStore history)
    {
        _history = history;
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

        options ??= new UpdateRunOptions();
        var pauseGate = options.PauseGate;
        var records = new HistoryRecord?[requests.Count];
        var nextIndex = -1;
        var workerCount = Math.Min(options.NormalizedMaxConcurrency, requests.Count);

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

                    var record = await RunOneSimulatedAsync(requests[position], onProgress, cancellationToken, pauseGate).ConfigureAwait(false);
                    _history.Add(record);
                    records[position] = record;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Remaining queue slots are filled as cancelled below.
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
                SourceName = string.IsNullOrWhiteSpace(app.SourceName) ? "UI 验收夹具" : app.SourceName,
                SourceKind = app.SourceKind,
                StartedAt = now,
                FinishedAt = now,
                Outcome = UpdateOutcome.Cancelled,
                Error = "批量更新已取消，任务尚未开始。",
                Log = $"[AppButler UI Fixture] {now:O} {app.Name} 尚未开始即被取消；未模拟安装。",
                Note = "UI 验收模拟取消，未安装任何真实软件。",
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

    private async Task<HistoryRecord> RunOneSimulatedAsync(
        UpdateRequest request,
        Action<UpdateProgress>? onProgress,
        CancellationToken cancellationToken,
        UpdatePauseGate? pauseGate)
    {
        var app = request.App;
        var definition = FixtureScenario.Find(app.Id);
        var started = DateTimeOffset.Now;
        var size = definition?.SourceKind == InstallSourceKind.Official ? 68_000_000L : 78_000_000L;
        var log = new StringBuilder();
        log.AppendLine($"[AppButler UI Fixture] {started:O} {app.Name}: {app.InstalledVersion} → {app.LatestVersion}");
        log.AppendLine("[Provider] " + app.SourceName);
        log.AppendLine("[Fixture] UI 验收夹具，仅模拟下载、校验和安装步骤，不会访问网络或修改任何软件。");

        void Report(string stage, string message, double? percent = null, long bytes = 0)
        {
            onProgress?.Invoke(new UpdateProgress
            {
                Index = request.Index,
                Stage = stage,
                Message = message,
                Percent = percent,
                BytesReceived = bytes,
                TotalBytes = size,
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

        try
        {
            await WaitIfPausedAsync().ConfigureAwait(false);
            Report("Preparing", "正在准备更新方案…");
            await Task.Delay(380, cancellationToken).ConfigureAwait(false);

            await WaitIfPausedAsync().ConfigureAwait(false);
            Report("Downloading", $"正在下载安装包  0 B / {FormatSize(size)}", 0, 0);
            for (var step = 1; step <= 12; step++)
            {
                await WaitIfPausedAsync().ConfigureAwait(false);
                await Task.Delay(150, cancellationToken).ConfigureAwait(false);
                var percent = step * 100.0 / 12.0;
                var bytes = (long)(size * percent / 100.0);
                Report("Downloading", $"正在下载安装包  {FormatSize(bytes)} / {FormatSize(size)}", percent, bytes);
            }

            await WaitIfPausedAsync().ConfigureAwait(false);
            Report("Installing", "校验通过，正在静默安装…", 100, size);
            await Task.Delay(950, cancellationToken).ConfigureAwait(false);

            var success = app.Id != "demo_report";
            if (success)
            {
                FixtureScenario.SetCurrentVersion(app.Id, app.LatestVersion);
            }

            var error = success ? string.Empty : "安装程序返回退出码 3：目标目录被占用。";
            log.AppendLine("[SHA-256] " + new string('a', 64) + " (simulated)");
            log.AppendLine(success ? "[Installer] exit=0" : "[Installer] exit=3");
            if (!success)
            {
                log.AppendLine("[Error] " + error);
            }

            log.AppendLine("[AppButler UI Fixture] 此记录仅用于界面验收，未执行真实安装。");
            var record = new HistoryRecord
            {
                AppId = app.Id,
                AppName = app.Name,
                AppIconPath = app.IconPath,
                FromVersion = app.InstalledVersion,
                ToVersion = app.LatestVersion,
                SourceName = app.SourceName,
                SourceKind = app.SourceKind,
                StartedAt = started,
                FinishedAt = DateTimeOffset.Now,
                Outcome = success ? UpdateOutcome.Success : UpdateOutcome.Failed,
                ExitCode = success ? 0 : 3,
                Error = error,
                Note = "UI 验收模拟更新，未安装任何真实软件。",
                Log = log.ToString(),
                DownloadUrl = app.SourceKind == InstallSourceKind.Official ? app.UpdatePlan?.InstallerUrl ?? string.Empty : string.Empty,
                Sha256 = app.SourceKind == InstallSourceKind.Official ? new string('a', 64) : string.Empty,
                DownloadedBytes = success ? size : 0,
            };
            Report(success ? "Completed" : "Failed", success ? "更新完成" : error);
            return record;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            const string cancelledError = "批量更新已取消，任务尚未完成。";
            log.AppendLine("[Cancelled] " + cancelledError);
            Report("Cancelled", cancelledError);
            return new HistoryRecord
            {
                AppId = app.Id,
                AppName = app.Name,
                AppIconPath = app.IconPath,
                FromVersion = app.InstalledVersion,
                ToVersion = app.LatestVersion,
                SourceName = app.SourceName,
                SourceKind = app.SourceKind,
                StartedAt = started,
                FinishedAt = DateTimeOffset.Now,
                Outcome = UpdateOutcome.Cancelled,
                Error = cancelledError,
                Note = "UI 验收模拟取消，未安装任何真实软件。",
                Log = log.ToString(),
            };
        }
    }

    private static string FormatSize(long bytes) => (bytes / (1024.0 * 1024)).ToString("F1", CultureInfo.InvariantCulture) + " MB";
}

internal sealed class FixtureUninstaller : IAppUninstaller
{
    private readonly HistoryStore _history;

    public FixtureUninstaller(HistoryStore history)
    {
        _history = history;
    }

    public async Task<HistoryRecord> RunAsync(InstalledApp app, Action<string>? onProgress = null, CancellationToken cancellationToken = default)
    {
        var startedAt = DateTimeOffset.Now;
        onProgress?.Invoke("正在准备静默卸载…");
        await Task.Delay(480, cancellationToken).ConfigureAwait(false);
        onProgress?.Invoke("正在调用 winget 或应用自带卸载程序…");
        await Task.Delay(900, cancellationToken).ConfigureAwait(false);
        FixtureScenario.Hide(app.Id);
        var log = $"[AppButler UI Fixture] {startedAt:O} 静默卸载 {app.Name}（{app.InstalledVersion}）\n[Uninstall] winget uninstall --id 示例包 --exact --silent\n[Uninstaller] exit=0\n[AppButler UI Fixture] 此记录仅用于界面验收，未卸载任何真实软件。";
        var record = new HistoryRecord
        {
            Operation = OperationKind.Uninstall,
            AppId = app.Id,
            AppName = app.Name,
            AppIconPath = app.IconPath,
            FromVersion = app.InstalledVersion,
            ToVersion = string.Empty,
            SourceName = "UI 验收夹具 · 静默卸载",
            SourceKind = InstallSourceKind.SystemUninstaller,
            StartedAt = startedAt,
            FinishedAt = DateTimeOffset.Now,
            Outcome = UpdateOutcome.Success,
            ExitCode = 0,
            Note = "UI 验收模拟卸载，未卸载任何真实软件。",
            Log = log,
        };
        _history.Add(record);
        onProgress?.Invoke("卸载完成");
        return record;
    }
}
#endif
