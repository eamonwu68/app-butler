using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AppButler.Core.Models;
using AppButler.Core.Services;
using AppButler.Core.Utilities;

namespace AppButler.Tests;

internal static class IntegrationTests
{
    public static async Task Register(TestRunner runner)
    {
        await runner.RunAsync("UpdateCheckService：合并官网、Winget 与不可用源", async () =>
        {
            var apps = new List<InstalledApp>
            {
                UnitTests.App("Git", "2.40.1", "The Git Development Community"),
                UnitTests.App("Example Tool", "1.0.0", "Example Publisher"),
                UnitTests.App("Latest Tool", "3.0.0", "Latest Publisher"),
                UnitTests.App("Offline App", "1.0.0", "Nobody"),
                UnitTests.App("Broken Official", "1.0.0", "Broken Publisher"),
            };
            var winget = new FakeWingetClient
            {
                Rows =
                {
                    new WingetRow("Git", "Git.Git", "2.40.1", "2.56.1.2"),
                    new WingetRow("Example Tool", "Example.Tool", "1.0.0", "2.0.0"),
                    new WingetRow("Latest Tool", "Latest.Tool", "3.0.0", ""),
                    new WingetRow("Broken Official", "Broken.App", "1.0.0", "1.5.0"),
                },
            };
            var sources = new IOfficialUpdateSource[]
            {
                new FakeOfficialSource(
                    "git",
                    "Git 官方源",
                    a => a.Name == "Git",
                    a => new OfficialProbeResult
                    {
                        LatestVersion = "2.56.1.2",
                        SourceName = "Git 官方源",
                        Plan = DirectPlan("https://git.example.test/git.exe", "aa", "2.56.1.2", InstallSourceKind.Official, "Git 官方源"),
                    }),
                new FakeOfficialSource(
                    "broken",
                    "故障官网源",
                    a => a.Name == "Broken Official",
                    _ => throw new HttpRequestException("simulated upstream failure")),
            };
            var service = new UpdateCheckService(winget, sources);
            var updates = new List<string>();
            var report = await service.CheckAsync(apps, new ActionProgress<string>(updates.Add));

            Check.True(report.WingetAvailable);
            Check.Contains("v9.9.9-test", report.WingetStatus);
            Check.Equal(3, report.AvailableCount);
            Check.Equal(1, report.UpToDateCount);
            Check.Equal(1, report.UnknownCount);
            Check.Equal(1, report.OfficialSourceErrors);
            Check.True(updates.Count > 0, "检查过程应报告进度");

            var git = apps[0];
            Check.Equal(UpdateState.Available, git.UpdateState);
            Check.Equal("2.56.1.2", git.LatestVersion);
            Check.Equal(InstallSourceKind.Official, git.SourceKind, "官网直连应在同版本时优先");
            Check.Equal("Git.Git", git.WingetId);
            Check.True(git.UpdatePlan is not null);
            Check.Equal("https://git.example.test/git.exe", git.UpdatePlan!.InstallerUrl);

            var example = apps[1];
            Check.Equal(UpdateState.Available, example.UpdateState);
            Check.Equal("2.0.0", example.LatestVersion);
            Check.Equal(InstallSourceKind.WingetManifest, example.SourceKind);
            Check.Equal("Example.Tool", example.WingetId);
            Check.True(example.UpdatePlan is null, "Winget 更新方案应在执行时按需解析");

            var latest = apps[2];
            Check.Equal(UpdateState.UpToDate, latest.UpdateState);
            Check.Equal("Latest.Tool", latest.WingetId);
            Check.Equal("winget 官方清单", latest.SourceName);

            Check.Equal(UpdateState.Unknown, apps[3].UpdateState);
            Check.Equal(string.Empty, apps[3].SourceName);

            var broken = apps[4];
            Check.Equal(UpdateState.Available, broken.UpdateState, "官网源失败不应遮蔽 Winget 的可用更新");
            Check.Equal("1.5.0", broken.LatestVersion);
            Check.Equal(InstallSourceKind.WingetManifest, broken.SourceKind);
            Check.Contains("simulated upstream failure", broken.UpdateError);
        });

        await runner.RunAsync("UpdateCheckService：Winget 不可用时官网直连仍可工作", async () =>
        {
            var apps = new List<InstalledApp>
            {
                UnitTests.App("Microsoft Visual Studio Code (User)", "1.150.0", "Microsoft Corporation"),
            };
            var winget = new FakeWingetClient { IsAvailable = false };
            var source = new FakeOfficialSource(
                "vscode",
                "VS Code 官方更新接口",
                a => a.Name.Contains("Visual Studio Code"),
                a => new OfficialProbeResult
                {
                    LatestVersion = "1.151.1",
                    SourceName = "VS Code 官方更新接口",
                    Plan = DirectPlan("https://code.example.test/vscode.exe", "bb", "1.151.1", InstallSourceKind.Official, "VS Code 官方更新接口"),
                });
            var report = await new UpdateCheckService(winget, new[] { source }).CheckAsync(apps);
            Check.False(report.WingetAvailable);
            Check.True(report.Notices.Count > 0);
            Check.Equal(UpdateState.Available, apps[0].UpdateState);
            Check.Equal("1.151.1", apps[0].LatestVersion);
            Check.Equal(InstallSourceKind.Official, apps[0].SourceKind);
        });

        await runner.RunAsync("UpdatePlanResolver：官方方案优先、清单直连与 Winget 回退", async () =>
        {
            await using var server = new TestHttpServer();
            using var http = Http.CreateClient();
            var resolver = new UpdatePlanResolver(http, server.BaseUrl + "/manifests");
            var manifestUrl = resolver.BuildManifestUrl("Contoso.Test", "2.0.0");
            server.Map(new Uri(manifestUrl).PathAndQuery, BuildManifestYaml(
                "Contoso.Test",
                "2.0.0",
                server.BaseUrl + "/files/contoso-setup.exe",
                new string('a', 64),
                "--target \"C:\\Temp\\Contoso Target\" --to 2.0.0"));

            var app = UnitTests.App("Contoso Test", "1.0.0", "Contoso");
            app.WingetId = "Contoso.Test";
            app.LatestVersion = "2.0.0";
            app.UpdateState = UpdateState.Available;
            var plan = await resolver.ResolveAsync(app);
            Check.True(plan is not null);
            Check.Equal(InstallMode.DirectDownload, plan!.Mode);
            Check.Equal(InstallSourceKind.WingetManifest, plan.SourceKind);
            Check.Equal(server.BaseUrl + "/files/contoso-setup.exe", plan.InstallerUrl);
            Check.Contains("--target", plan.Arguments);
            Check.Contains("--to 2.0.0", plan.Arguments);
            Check.Equal("contoso-setup.exe", Path.GetFileName(new Uri(plan.InstallerUrl).LocalPath));

            var missing = UnitTests.App("Missing App", "1.0.0", "Contoso");
            missing.WingetId = "Contoso.Missing";
            missing.LatestVersion = "9.9.9";
            var fallback = await resolver.ResolveAsync(missing);
            Check.True(fallback is not null);
            Check.Equal(InstallMode.WingetFallback, fallback!.Mode);
            Check.Equal(InstallSourceKind.WingetCli, fallback.SourceKind);
            Check.Equal("Contoso.Missing", fallback.WingetId);

            var official = UnitTests.App("Git", "2.40.1", "The Git Development Community");
            official.WingetId = "Git.Git";
            official.LatestVersion = "2.56.1.2";
            official.UpdatePlan = DirectPlan("https://git.example.test/git.exe", new string('c', 64), "2.56.1.2", InstallSourceKind.Official, "Git 官方源");
            var resolvedOfficial = await resolver.ResolveAsync(official);
            Check.Equal(InstallSourceKind.Official, resolvedOfficial!.SourceKind);
            Check.Equal("https://git.example.test/git.exe", resolvedOfficial.InstallerUrl);
        });

        await runner.RunAsync("DownloadService：进度、SHA-256 校验与缓存复用", async () =>
        {
            await using var server = new TestHttpServer();
            using var http = Http.CreateClient();
            var payload = new byte[300_000];
            new Random(42).NextBytes(payload);
            var hash = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
            server.MapBytes("/files/demo-setup.exe", payload);
            using var temp = new TempDir("download");
            var service = new DownloadService(http);
            var reports = new List<DownloadProgress>();
            var result = await service.DownloadAsync(
                server.BaseUrl + "/files/demo-setup.exe",
                temp.Path,
                hash,
                progress: new ActionProgress<DownloadProgress>(p => { lock (reports) { reports.Add(p); } }));

            Check.True(File.Exists(result.FilePath));
            Check.True(reports.Count > 0, "至少应有进度回调");
            Check.True(reports.Any(p => p.Percent is >= 99.9), "最终进度应达到 100%");
            Check.Equal((long)payload.Length, result.Size);
            Check.Equal(hash, result.Sha256);
            Check.True(result.ChecksumVerified);
            Check.False(result.Reused);
            Check.Equal("demo-setup.exe", result.FileName);

            var requestCountAfterFirst = server.RequestCount;
            reports.Clear();
            var second = await service.DownloadAsync(server.BaseUrl + "/files/demo-setup.exe", temp.Path, hash);
            Check.True(second.Reused, "校验一致的已下载文件应复用");
            Check.Equal(requestCountAfterFirst, server.RequestCount, "复用缓存不应再次发起 HTTP 请求");
            Check.True(reports.Count == 0 || reports.All(p => p.Percent == 100));
        });

        await runner.RunAsync("DownloadService：错误摘要、404 与无残留 .part", async () =>
        {
            await using var server = new TestHttpServer();
            using var http = Http.CreateClient();
            var payload = Encoding.UTF8.GetBytes("a small installer payload");
            server.MapBytes("/files/tampered.exe", payload);
            using var temp = new TempDir("download-errors");
            var service = new DownloadService(http);
            var wrong = new string('0', 64);
            var mismatch = await Check.ThrowsAsync<ChecksumMismatchException>(() =>
                service.DownloadAsync(server.BaseUrl + "/files/tampered.exe", temp.Path, wrong));
            Check.Contains("SHA-256", mismatch.Message);
            Check.Equal(0, Directory.GetFiles(temp.Path).Length, "校验失败不应留下安装包或 .part 文件");

            var notFound = await Check.ThrowsAsync<HttpRequestException>(() =>
                service.DownloadAsync(server.BaseUrl + "/files/missing.exe", temp.Path, wrong));
            Check.Contains("404", notFound.Message);
            Check.Equal(0, Directory.GetFiles(temp.Path).Length);
        });

        await runner.RunAsync("BatchUpdateRunner：真实下载 → 校验 → 静默安装 → 历史记录（全流程）", async () =>
        {
            var previous = Environment.GetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable);
            Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, "1");
            try
            {
                using var temp = new TempDir("runner-e2e");
                var paths = new AppPaths(Path.Combine(temp.Path, "profile"));
                paths.EnsureCreated();
                Log.Initialize(paths);
                await using var server = new TestHttpServer();
                using var http = Http.CreateClient();
                var installerBytes = await File.ReadAllBytesAsync(Repo.FakeInstallerPath);
                var installerSha = Convert.ToHexString(SHA256.HashData(installerBytes)).ToLowerInvariant();
                server.MapBytes("/files/widget-setup.exe", installerBytes);

                var targetWithSpaces = Path.Combine(temp.Path, "target with spaces");
                var installerLog = Path.Combine(temp.Path, "installer-invocation.log");
                var silent = $"--target \"{targetWithSpaces}\" --to 2.0.0 --log \"{installerLog}\"";
                var yaml = BuildManifestYaml("Contoso.Widget", "2.0.0", server.BaseUrl + "/files/widget-setup.exe", installerSha, silent, "exe");
                var resolver = new UpdatePlanResolver(http, server.BaseUrl + "/manifests");
                server.Map(new Uri(resolver.BuildManifestUrl("Contoso.Widget", "2.0.0")).PathAndQuery, yaml);
                var history = new HistoryStore(paths.HistoryFile);
                var runner = new BatchUpdateRunner(resolver, new DownloadService(http), new FakeWingetClient(), history, paths);
                var app = UnitTests.App("Contoso Widget", "1.0.0", "Contoso");
                app.WingetId = "Contoso.Widget";
                app.LatestVersion = "2.0.0";
                app.UpdateState = UpdateState.Available;
                app.SourceKind = InstallSourceKind.WingetManifest;
                app.SourceName = "winget 官方清单";

                var progress = new List<UpdateProgress>();
                var records = await runner.RunAsync(new[] { new UpdateRequest(0, app) }, p => { lock (progress) { progress.Add(p); } });
                Check.Equal(1, records.Count);
                var record = records[0];
                Check.Equal(UpdateOutcome.Success, record.Outcome, "更新应成功：" + record.Error);
                Check.Equal("1.0.0", record.FromVersion);
                Check.Equal("2.0.0", record.ToVersion);
                Check.Equal("winget 官方清单", record.SourceName);
                Check.Equal(InstallSourceKind.WingetManifest, record.SourceKind);
                Check.Equal(installerSha, record.Sha256);
                Check.Equal((long)installerBytes.Length, record.DownloadedBytes);
                Check.Equal(server.BaseUrl + "/files/widget-setup.exe", record.DownloadUrl);
                Check.True(record.Log.Contains("[SHA-256]", StringComparison.Ordinal));
                Check.True(record.Log.Contains("[Installer] exit=0", StringComparison.Ordinal));
                Check.True(File.Exists(targetWithSpaces + Path.DirectorySeparatorChar + "installed-version.txt"), "静默安装应实际执行 FakeInstaller");
                Check.Contains("installed-version=2.0.0", await File.ReadAllTextAsync(Path.Combine(targetWithSpaces, "installed-version.txt")));
                Check.True(File.Exists(installerLog), "FakeInstaller 应收到带空格的参数");
                Check.Equal(1, history.GetAll().Count, "历史应持久化");
                Check.Equal(1, new HistoryStore(paths.HistoryFile).GetAll().Count, "重新加载后历史仍存在");
                Check.True(progress.Any(p => p.Stage == "Downloading"));
                Check.True(progress.Any(p => p.Stage == "Installing"));
                Check.True(progress.Any(p => p.Stage == "Completed"));
                Check.True(progress.Any(p => p.Percent is >= 99.9), "应汇报下载完成进度");
                Check.Equal(0, Directory.Exists(paths.DownloadsDir) ? Directory.GetFiles(paths.DownloadsDir, "*", SearchOption.AllDirectories).Length : 0, "成功后应清理安装包");
                var logPathLine = record.Log.Split('\n').LastOrDefault(l => l.Contains("[完整日志]", StringComparison.Ordinal));
                Check.True(logPathLine is not null && File.Exists(logPathLine.Split("[完整日志] ")[1].Trim()), "应写出完整更新日志文件");
            }
            finally
            {
                Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, previous);
            }
        });

        await runner.RunAsync("BatchUpdateRunner：摘要不匹配时中止安装并记录失败", async () =>
        {
            var previous = Environment.GetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable);
            Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, "1");
            try
            {
                using var temp = new TempDir("runner-badhash");
                var paths = new AppPaths(Path.Combine(temp.Path, "profile"));
                paths.EnsureCreated();
                Log.Initialize(paths);
                await using var server = new TestHttpServer();
                using var http = Http.CreateClient();
                var installerBytes = await File.ReadAllBytesAsync(Repo.FakeInstallerPath);
                server.MapBytes("/files/bad-setup.exe", installerBytes);
                var target = Path.Combine(temp.Path, "should-not-exist");
                var silent = $"--target \"{target}\" --to 2.0.0";
                var yaml = BuildManifestYaml("Contoso.Bad", "2.0.0", server.BaseUrl + "/files/bad-setup.exe", new string('f', 64), silent, "exe");
                var resolver = new UpdatePlanResolver(http, server.BaseUrl + "/manifests");
                server.Map(new Uri(resolver.BuildManifestUrl("Contoso.Bad", "2.0.0")).PathAndQuery, yaml);
                var history = new HistoryStore(paths.HistoryFile);
                var runner = new BatchUpdateRunner(resolver, new DownloadService(http), new FakeWingetClient(), history, paths);
                var app = UnitTests.App("Contoso Bad", "1.0.0", "Contoso");
                app.WingetId = "Contoso.Bad";
                app.LatestVersion = "2.0.0";
                app.UpdateState = UpdateState.Available;
                var progress = new List<UpdateProgress>();
                var records = await runner.RunAsync(new[] { new UpdateRequest(0, app) }, p => { lock (progress) { progress.Add(p); } });
                Check.Equal(1, records.Count);
                Check.Equal(UpdateOutcome.Failed, records[0].Outcome);
                Check.Contains("SHA-256", records[0].Error);
                Check.False(Directory.Exists(target), "校验失败时不得执行安装器");
                Check.Equal(1, history.GetAll().Count);
                Check.Equal(UpdateOutcome.Failed, history.GetAll()[0].Outcome);
                Check.True(progress.Any(p => p.Stage == "Failed"));
                Check.Equal(0, Directory.GetFiles(paths.DownloadsDir, "*", SearchOption.AllDirectories).Length, "失败下载不应残留");
            }
            finally
            {
                Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, previous);
            }
        });

        await runner.RunAsync("BatchUpdateRunner：Winget 回退路径成功与失败均入历史", async () =>
        {
            var previous = Environment.GetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable);
            Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, "1");
            try
            {
                using var temp = new TempDir("runner-winget");
                var paths = new AppPaths(Path.Combine(temp.Path, "profile"));
                paths.EnsureCreated();
                Log.Initialize(paths);
                await using var server = new TestHttpServer();
                using var http = Http.CreateClient();
                var resolver = new UpdatePlanResolver(http, server.BaseUrl + "/manifests");
                var winget = new FakeWingetClient();
                var history = new HistoryStore(paths.HistoryFile);
                var runner = new BatchUpdateRunner(resolver, new DownloadService(http), winget, history, paths);

                var appA = UnitTests.App("Contoso Winget A", "1.0.0", "Contoso");
                appA.WingetId = "Contoso.WingetA";
                appA.LatestVersion = "2.0.0";
                appA.UpdateState = UpdateState.Available;
                var success = (await runner.RunAsync(new[] { new UpdateRequest(0, appA) })).Single();
                Check.Equal(UpdateOutcome.Success, success.Outcome);
                Check.Equal(InstallSourceKind.WingetCli, success.SourceKind);
                Check.Equal("Winget 自动更新", success.SourceName);
                Check.Contains("Successfully installed", success.Log);
                Check.True(winget.UpgradedPackages.Contains("Contoso.WingetA@2.0.0"));

                winget.UpgradeExitCode = 5;
                winget.UpgradeOutput = "simulated failure from winget";
                var appB = UnitTests.App("Contoso Winget B", "1.0.0", "Contoso");
                appB.WingetId = "Contoso.WingetB";
                appB.LatestVersion = "3.0.0";
                appB.UpdateState = UpdateState.Available;
                var failed = (await runner.RunAsync(new[] { new UpdateRequest(0, appB) })).Single();
                Check.Equal(UpdateOutcome.Failed, failed.Outcome);
                Check.Contains("退出码 5", failed.Error);
                Check.Contains("simulated failure", failed.Error);
                Check.Equal(2, history.GetAll().Count);
            }
            finally
            {
                Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, previous);
            }
        });

        await runner.RunAsync("BatchUpdateRunner：无管理员权限且非测试模式时拒绝静默安装", async () =>
        {
            if (ElevationHelper.IsAdministrator())
            {
                return; // The guard only has an observable effect in a non-elevated session.
            }

            var previous = Environment.GetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable);
            Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, null);
            try
            {
                using var temp = new TempDir("runner-elevation");
                var paths = new AppPaths(Path.Combine(temp.Path, "profile"));
                paths.EnsureCreated();
                using var http = Http.CreateClient();
                var resolver = new UpdatePlanResolver(http);
                var runner = new BatchUpdateRunner(resolver, new DownloadService(http), new FakeWingetClient(), new HistoryStore(paths.HistoryFile), paths);
                var app = UnitTests.App("Needs Admin", "1.0.0");
                app.WingetId = "Needs.Admin";
                app.LatestVersion = "2.0.0";
                var ex = await Check.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(new[] { new UpdateRequest(0, app) }));
                Check.Contains("管理员权限", ex.Message);
            }
            finally
            {
                Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, previous);
            }
        });

        await runner.RunAsync("RegistryAppScanner：扫描本机真实 Win32 应用并过滤更新项", async () =>
        {
            using var temp = new TempDir("registry");
            var icons = new IconService(Path.Combine(temp.Path, "icons"));
            icons.DisableExtraction();
            var scanner = new RegistryAppScanner(icons);
            var apps = await scanner.ScanAsync();
            Check.True(apps.Count >= 10, $"应扫描到真实应用，实际 {apps.Count}");
            Check.True(apps.Any(a => TextNormalizer.NormalizeName(a.Name) == "git"), "当前机器应扫描到 Git");
            Check.True(apps.All(a => !string.IsNullOrWhiteSpace(a.Name)));
            Check.True(apps.Select(a => a.Id).Distinct().Count() == apps.Count, "应用 ID 应唯一（去重生效）");
            Check.True(apps.All(a => a.UpdateState == UpdateState.Unknown));
            Check.True(apps.All(a => !a.Name.StartsWith("Update for", StringComparison.OrdinalIgnoreCase)));
            Check.True(apps.All(a => !a.Name.StartsWith("Security Update", StringComparison.OrdinalIgnoreCase)));
            var git = apps.First(a => TextNormalizer.NormalizeName(a.Name) == "git");
            Check.True(git.InstalledVersion.Length > 0);
            Check.True(git.UninstallString.Length > 0 || git.QuietUninstallString.Length > 0);
        });

        await runner.RunAsync("IconService：为真实应用提取并缓存 PNG 图标", async () =>
        {
            using var temp = new TempDir("icons");
            var icons = new IconService(Path.Combine(temp.Path, "icons"));
            var app = new InstalledApp
            {
                Id = "app_icon_test",
                Name = "Windows PowerShell",
                DisplayIcon = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            };
            var iconPath = icons.GetOrCreateIcon(app);
            Check.True(File.Exists(iconPath), "应生成缓存 PNG");
            var bytes = await File.ReadAllBytesAsync(iconPath);
            Check.True(bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50, "输出应为 PNG 文件");
            Check.Equal(iconPath, icons.GetOrCreateIcon(app), "第二次调用应复用相同缓存文件");
        });
    }

    internal static string BuildManifestYaml(
        string packageId,
        string version,
        string installerUrl,
        string installerSha,
        string silentSwitches,
        string installerType = "exe")
    {
        return string.Join('\n', new[]
        {
            $"PackageIdentifier: {packageId}",
            $"PackageVersion: {version}",
            $"InstallerType: {installerType}",
            "Installers:",
            "- Architecture: x64",
            "  Scope: user",
            "  InstallerType: exe",
            "  InstallerSwitches:",
            $"    Silent: {silentSwitches}",
            $"  InstallerUrl: {installerUrl}",
            $"  InstallerSha256: {installerSha}",
            "ManifestType: installer",
            "ManifestVersion: 1.28.0",
            "",
        });
    }

    internal static UpdatePlan DirectPlan(
        string url,
        string sha,
        string version,
        InstallSourceKind kind,
        string sourceName)
    {
        return new UpdatePlan
        {
            Mode = InstallMode.DirectDownload,
            SourceKind = kind,
            SourceName = sourceName,
            TargetVersion = version,
            InstallerUrl = url,
            Sha256 = sha,
            InstallerType = "inno",
            Arguments = "/VERYSILENT /NORESTART",
        };
    }
}
