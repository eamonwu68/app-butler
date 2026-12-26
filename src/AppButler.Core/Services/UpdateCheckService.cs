using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

/// <summary>Combines registry apps with official probes and the Winget catalog, then resolves their update state.</summary>
public sealed class UpdateCheckService : IUpdateChecker
{
    private readonly IWingetClient _winget;
    private readonly IReadOnlyList<IOfficialUpdateSource> _officialSources;

    public UpdateCheckService(IWingetClient winget, IReadOnlyList<IOfficialUpdateSource> officialSources)
    {
        _winget = winget;
        _officialSources = officialSources;
    }

    public async Task<CheckReport> CheckAsync(
        IReadOnlyList<InstalledApp> apps,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress?.Report("正在读取 winget 官方清单…");
        foreach (var app in apps)
        {
            app.UpdateState = UpdateState.Unknown;
            app.LatestVersion = string.Empty;
            app.WingetId = string.Empty;
            app.SourceName = string.Empty;
            app.SourceKind = InstallSourceKind.None;
            app.ReleaseNotesUrl = string.Empty;
            app.UpdatePlan = null;
            app.UpdateError = string.Empty;
        }

        var wingetTask = _winget.GetVersionAsync(cancellationToken);
        var listTask = _winget.ListInstalledAsync(cancellationToken);

        var probeTasks = new List<Task<ProbeOutcome>>();
        foreach (var source in _officialSources)
        {
            foreach (var app in apps.Where(source.AppliesTo))
            {
                probeTasks.Add(ProbeAsync(source, app, cancellationToken));
            }
        }

        if (probeTasks.Count > 0)
        {
            progress?.Report("正在访问官网更新源…");
        }

        if (probeTasks.Count > 0)
        {
            await Task.WhenAll(probeTasks).ConfigureAwait(false);
        }

        await listTask.ConfigureAwait(false);
        progress?.Report("正在汇总版本信息…");

        var wingetVersion = await wingetTask.ConfigureAwait(false);
        var wingetResult = await listTask.ConfigureAwait(false);
        var wingetAvailable = wingetResult.Success;
        var wingetStatus = wingetAvailable
            ? (string.IsNullOrWhiteSpace(wingetVersion) ? "winget 已就绪" : $"winget {wingetVersion} 已就绪")
            : (string.IsNullOrWhiteSpace(wingetVersion) && _winget.ExecutablePath is null
                ? "未检测到 winget，仅使用官网直连源。"
                : wingetResult.Error);

        var notice = wingetStatus;
        if (!string.IsNullOrWhiteSpace(wingetResult.Error) && wingetAvailable)
        {
            notice = wingetResult.Error;
        }

        var report = new CheckReport
        {
            CheckedAt = DateTimeOffset.Now,
            WingetAvailable = wingetAvailable,
            WingetStatus = wingetStatus,
        };
        if (!wingetAvailable && !string.IsNullOrWhiteSpace(wingetResult.Error))
        {
            report.Notices.Add(wingetResult.Error);
        }

        var matches = wingetAvailable
            ? WingetMatcher.Match(apps, wingetResult.Rows)
            : new Dictionary<string, WingetRow>(StringComparer.Ordinal);

        var outcomes = await Task.WhenAll(probeTasks).ConfigureAwait(false);
        var probesByApp = outcomes
            .GroupBy(o => o.App.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        foreach (var app in apps)
        {
            var candidates = new List<UpdateCandidate>();
            matches.TryGetValue(app.Id, out var row);
            if (row is not null)
            {
                var newer = !string.IsNullOrWhiteSpace(row.Available) &&
                            !VersionComparer.SameVersion(row.Available, app.InstalledVersion);
                var latest = !string.IsNullOrWhiteSpace(row.Available) ? row.Available
                    : !string.IsNullOrWhiteSpace(row.Version) ? row.Version
                    : app.InstalledVersion;
                candidates.Add(new UpdateCandidate
                {
                    AppId = app.Id,
                    LatestVersion = latest,
                    DetectedNewer = newer && !string.IsNullOrWhiteSpace(latest),
                    SourceName = "winget 官方清单",
                    SourceKind = InstallSourceKind.WingetManifest,
                    WingetId = row.Id,
                });
            }

            probesByApp.TryGetValue(app.Id, out var appProbes);
            if (appProbes is not null)
            {
                foreach (var outcome in appProbes)
                {
                    if (outcome.Result is not null)
                    {
                        var result = outcome.Result;
                        var newer = VersionComparer.IsKnown(result.LatestVersion) &&
                                    (!VersionComparer.IsKnown(app.InstalledVersion) ||
                                     VersionComparer.Compare(result.LatestVersion, app.InstalledVersion) > 0);
                        candidates.Add(new UpdateCandidate
                        {
                            AppId = app.Id,
                            LatestVersion = result.LatestVersion,
                            DetectedNewer = newer,
                            SourceName = result.SourceName,
                            SourceKind = InstallSourceKind.Official,
                            ReleaseNotesUrl = result.ReleaseNotesUrl,
                            Plan = result.Plan,
                            WingetId = row?.Id ?? string.Empty,
                        });
                    }
                    else if (!string.IsNullOrWhiteSpace(outcome.Error))
                    {
                        report.OfficialSourceErrors++;
                        report.Notices.Add(outcome.Error);
                        if (string.IsNullOrWhiteSpace(app.UpdateError))
                        {
                            app.UpdateError = "官网源暂时不可用：" + outcome.Error;
                        }
                    }
                }
            }

            var newerCandidates = candidates.Where(c => c.DetectedNewer && !string.IsNullOrWhiteSpace(c.LatestVersion)).ToList();
            if (newerCandidates.Count > 0)
            {
                var winner = PickBest(newerCandidates);
                app.UpdateState = UpdateState.Available;
                app.LatestVersion = winner.LatestVersion;
                app.WingetId = !string.IsNullOrWhiteSpace(winner.WingetId) ? winner.WingetId : row?.Id ?? string.Empty;
                app.SourceName = winner.SourceName;
                app.SourceKind = winner.SourceKind;
                app.UpdatePlan = winner.Plan;
                app.ReleaseNotesUrl = winner.ReleaseNotesUrl;
                if (winner.SourceKind == InstallSourceKind.Official && app.UpdatePlan is not null)
                {
                    app.UpdatePlan.WingetId = app.WingetId;
                }

                report.AvailableCount++;
            }
            else if (candidates.Count > 0)
            {
                app.UpdateState = UpdateState.UpToDate;
                app.LatestVersion = app.InstalledVersion;
                var best = candidates
                    .OrderByDescending(c => SourceRank(c.SourceKind))
                    .ThenByDescending(c => VersionComparer.IsKnown(c.LatestVersion))
                    .First();
                app.WingetId = row?.Id ?? best.WingetId;
                app.SourceName = best.SourceName;
                app.SourceKind = best.SourceKind;
                app.UpdatePlan = null;
                report.UpToDateCount++;
            }
            else
            {
                app.UpdateState = UpdateState.Unknown;
                app.WingetId = string.Empty;
                app.SourceName = string.Empty;
                app.SourceKind = InstallSourceKind.None;
                app.UpdatePlan = null;
                report.UnknownCount++;
            }
        }

        return report;
    }

    private static async Task<ProbeOutcome> ProbeAsync(IOfficialUpdateSource source, InstalledApp app, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            var result = await source.ProbeAsync(app, timeout.Token).ConfigureAwait(false);
            return new ProbeOutcome(app, result, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warn($"官网更新源探测失败（{source.Id} / {app.Name}）：{ex.Message}");
            return new ProbeOutcome(app, null, $"{source.SourceName}：{ex.Message}");
        }
    }

    private static UpdateCandidate PickBest(IReadOnlyList<UpdateCandidate> candidates)
    {
        var best = candidates[0];
        for (var i = 1; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            var cmp = VersionComparer.Compare(candidate.LatestVersion, best.LatestVersion);
            if (cmp > 0 || (cmp == 0 && SourceRank(candidate.SourceKind) > SourceRank(best.SourceKind)))
            {
                best = candidate;
            }
        }

        return best;
    }

    private static int SourceRank(InstallSourceKind kind) => kind switch
    {
        InstallSourceKind.Official => 4,
        InstallSourceKind.WingetManifest => 3,
        InstallSourceKind.WingetCli => 2,
        _ => 0,
    };

    private sealed record ProbeOutcome(InstalledApp App, OfficialProbeResult? Result, string? Error);
}
