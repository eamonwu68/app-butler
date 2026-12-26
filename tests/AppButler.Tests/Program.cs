using System.Text;
using AppButler.Core.Models;
using AppButler.Core.Services;
using AppButler.Core.Utilities;

namespace AppButler.Tests;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var live = args.Contains("--live", StringComparer.OrdinalIgnoreCase);
        var reportArgIndex = Array.FindIndex(args, a => a.Equals("--report", StringComparison.OrdinalIgnoreCase));
        var reportPath = reportArgIndex >= 0 && reportArgIndex + 1 < args.Length
            ? args[reportArgIndex + 1]
            : Path.Combine(Repo.Root, "artifacts", live ? "live-check.json" : "test-results.json");

        Console.WriteLine($"AppButler {AppInfo.Version} · {(live ? "实时更新源冒烟检查" : "自动化测试套件")}");
        Console.WriteLine(new string('─', 72));
        var runner = new TestRunner();
        if (live)
        {
            await RegisterLive(runner);
        }
        else
        {
            await UnitTests.Register(runner);
            await IntegrationTests.Register(runner);
            await V11Tests.Register(runner);
            await V12Tests.Register(runner);
        }

        runner.WriteReport(reportPath);
        Console.WriteLine(new string('─', 72));
        Console.WriteLine($"结果：{runner.Passed} 通过 / {runner.Failed} 失败 / {runner.Results.Count} 总计");
        Console.WriteLine($"报告：{Path.GetFullPath(reportPath)}");
        return runner.Failed == 0 ? 0 : 1;
    }

    private static async Task RegisterLive(TestRunner runner)
    {
        await runner.RunAsync("Live：扫描本机应用，经 Winget 官方清单与官网直连源检查更新", async () =>
        {
            using var temp = new TempDir("live-check");
            var icons = new IconService(Path.Combine(temp.Path, "icons"));
            icons.DisableExtraction();
            var started = DateTimeOffset.Now;
            var apps = await new RegistryAppScanner(icons).ScanAsync();
            using var http = Http.CreateClient();
            var winget = new WingetClient();
            var service = new UpdateCheckService(winget, OfficialSources.CreateDefault(http));
            var stages = new List<string>();
            var report = await service.CheckAsync(apps, new ActionProgress<string>(stages.Add));
            var elapsed = DateTimeOffset.Now - started;
            var updateApps = apps.Where(a => a.HasUpdate).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var officialApps = updateApps.Where(a => a.SourceKind == InstallSourceKind.Official).ToList();

            Console.WriteLine($"  扫描到 {apps.Count} 个 Win32 应用；{report.WingetStatus}");
            Console.WriteLine($"  可更新 {report.AvailableCount}，已是最新 {report.UpToDateCount}，暂无更新源 {report.UnknownCount}；用时 {elapsed.TotalSeconds:F1}s");
            if (report.Notices.Count > 0)
            {
                Console.WriteLine("  提示：" + string.Join(" | ", report.Notices.Take(4)));
            }

            Console.WriteLine("  ── 官网直连命中 ──");
            foreach (var app in officialApps)
            {
                Console.WriteLine($"  {app.Name}: {app.InstalledVersion} → {app.LatestVersion}  [{app.SourceName}]");
                Console.WriteLine($"      {app.UpdatePlan?.InstallerUrl}");
            }

            Console.WriteLine("  ── 更新列表（前 20）──");
            foreach (var app in updateApps.Take(20))
            {
                Console.WriteLine($"  {app.Name}: {app.InstalledVersion} → {app.LatestVersion}  [{app.SourceName}] {app.WingetId}");
            }

            Check.True(apps.Count >= 10, $"应扫描到本机真实应用，实际 {apps.Count}");
            Check.True(report.WingetAvailable, "Winget 应可用：" + report.WingetStatus);
            Check.True(report.AvailableCount > 0, "本机应能检出可用更新");
            Check.True(officialApps.Count > 0, "至少应有一个应用通过内置官网直连源发现更新");
            Check.True(officialApps.Any(a => TextNormalizer.NormalizeName(a.Name) == "git"), "内置 Git for Windows 官网源应命中");
            Check.True(officialApps.All(a => a.UpdatePlan is { Mode: InstallMode.DirectDownload } && !string.IsNullOrWhiteSpace(a.UpdatePlan.Sha256)),
                "官网直连方案应带有安装包 URL 与 SHA-256");

            var detailPath = Path.Combine(Repo.Root, "artifacts", "live-check-detail.json");
            JsonFile.Write(detailPath, new
            {
                executedAt = DateTimeOffset.Now,
                elapsedSeconds = Math.Round(elapsed.TotalSeconds, 1),
                appCount = apps.Count,
                report,
                stages,
                officialUpdates = officialApps.Select(a => new
                {
                    a.Name,
                    installed = a.InstalledVersion,
                    latest = a.LatestVersion,
                    a.SourceName,
                    url = a.UpdatePlan?.InstallerUrl,
                    sha256 = a.UpdatePlan?.Sha256,
                }),
                updates = updateApps.Select(a => new
                {
                    a.Name,
                    a.Publisher,
                    installed = a.InstalledVersion,
                    latest = a.LatestVersion,
                    a.WingetId,
                    a.SourceName,
                    sourceKind = a.SourceKind.ToString(),
                    a.InstallLocation,
                    a.RegistryPath,
                }),
            });
            Console.WriteLine($"  实时明细：{detailPath}");
        });
    }
}
