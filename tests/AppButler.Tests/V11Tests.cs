using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AppButler.Core.Models;
using AppButler.Core.Services;
using AppButler.Core.Utilities;

namespace AppButler.Tests;

internal static class V11Tests
{
    public static async Task Register(TestRunner runner)
    {
        await runner.RunAsync("VersionGap：按主版本、次版本、修订、构建的差距降序排序", () =>
        {
            var major = VersionGap.Compute("1.0.0", "3.0.0");
            var minor = VersionGap.Compute("1.2.0", "1.5.2");
            var patch = VersionGap.Compute("2.0.0", "2.0.3");
            var build = VersionGap.Compute("2.0.0", "2.0.0.5");
            var unknown = VersionGap.Compute("", "2.0.0");
            Check.Equal(2L, major.Major);
            Check.Equal(3L, minor.Minor);
            Check.Equal(2L, minor.Patch);
            Check.Equal(3L, patch.Patch);
            Check.Equal(5L, build.Build);
            Check.False(unknown.IsKnown);
            Check.Contains("主版本", major.BadgeText);
            Check.Contains("次版本", minor.BadgeText);

            var list = new List<VersionGap> { build, patch, unknown, minor, major };
            list.Sort((a, b) => VersionGap.ComparePriorityDescending(a, b));
            Check.Equal(major, list[0], "主版本差距最大应排最前");
            Check.Equal(minor, list[1], "其次次版本差距");
            Check.Equal(patch, list[2]);
            Check.Equal(build, list[3]);
            Check.Equal(unknown, list[4], "无法解析的已装版本排最后");
            return Task.CompletedTask;
        });

        await runner.RunAsync("AppIdentity：排除键跨版本稳定并区分发布者", () =>
        {
            var a = UnitTests.App("Git", "2.40.1", "The Git Development Community", "id-old");
            var b = UnitTests.App("Git", "2.56.1.2", "The Git Development Community", "id-new");
            var c = UnitTests.App("Git", "2.40.1", "Another Publisher", "id-old");
            Check.Equal(AppIdentity.ExclusionKey(a), AppIdentity.ExclusionKey(b));
            Check.True(AppIdentity.ExclusionKey(a) != AppIdentity.ExclusionKey(c));
            return Task.CompletedTask;
        });

        await runner.RunAsync("SecretProtector：DPAPI 加密后可解密且不保存明文", () =>
        {
            const string secret = "sk-appbutler-test-not-a-real-key-123456";
            var protectedText = SecretProtector.Protect(secret);
            Check.False(string.IsNullOrWhiteSpace(protectedText));
            Check.NotContains("sk-appbutler", protectedText);
            Check.Equal(secret, SecretProtector.Unprotect(protectedText));
            Check.Equal(string.Empty, SecretProtector.Unprotect("not-valid-base64"));
            Check.Equal(string.Empty, SecretProtector.Unprotect(string.Empty));
            return Task.CompletedTask;
        });

        await runner.RunAsync("CustomSourceRegistry：新增、覆盖、删除与持久化", () =>
        {
            using var temp = new TempDir("custom-sources");
            var path = Path.Combine(temp.Path, "custom-sources.json");
            var registry = new CustomSourceRegistry(path);
            registry.Upsert(new CustomWebSource { AppId = "a1", AppName = "Example", PageUrl = "https://example.test/download", LatestVersion = "1.0.0" });
            registry.Upsert(new CustomWebSource { AppId = "a1", AppName = "Example", PageUrl = "https://example.test/download", LatestVersion = "2.0.0" });
            registry.Upsert(new CustomWebSource { AppId = "a2", AppName = "Other", PageUrl = "https://other.test/" });
            Check.Equal(2, registry.GetAll().Count);
            var reloaded = new CustomSourceRegistry(path);
            Check.Equal("2.0.0", reloaded.FindByAppId("a1")!.LatestVersion);
            reloaded.Remove("a1");
            Check.True(new CustomSourceRegistry(path).FindByAppId("a1") is null);
            Check.True(new CustomSourceRegistry(path).FindByAppId("a2") is not null);
            return Task.CompletedTask;
        });

        await runner.RunAsync("SettingsStore：排除列表与 DeepSeek 配置可持久化", () =>
        {
            using var temp = new TempDir("settings-v11");
            var path = Path.Combine(temp.Path, "settings.json");
            var store = new SettingsStore(path);
            var settings = store.Load();
            Check.Equal("https://api.deepseek.com", settings.DeepSeekApiBaseUrl);
            Check.Equal("deepseek-chat", settings.DeepSeekModel);
            settings.ExcludedApps.Add("git|thegitdevelopmentcommunity");
            settings.WebSniffAiEnabled = true;
            settings.DeepSeekApiBaseUrl = "https://api.deepseek.com/v1";
            settings.DeepSeekModel = "deepseek-reasoner";
            settings.DeepSeekApiKeyProtected = SecretProtector.Protect("sk-test");
            store.Save(settings);
            var loaded = new SettingsStore(path).Load();
            Check.True(loaded.WebSniffAiEnabled);
            Check.Equal("https://api.deepseek.com/v1", loaded.DeepSeekApiBaseUrl);
            Check.Equal("deepseek-reasoner", loaded.DeepSeekModel);
            Check.True(loaded.ExcludedApps.Contains("git|thegitdevelopmentcommunity"));
            Check.Equal("sk-test", SecretProtector.Unprotect(loaded.DeepSeekApiKeyProtected));
            Check.NotContains("sk-test", File.ReadAllText(path));
            return Task.CompletedTask;
        });

        await runner.RunAsync("DeepSeekClient：OpenAI 兼容请求、JSON 解析、鉴权与测试连接", async () =>
        {
            await using var server = new TestHttpServer();
            using var http = Http.CreateClient();
            var analysisJson = JsonSerializer.Serialize(new
            {
                latestVersion = "v3.2.1",
                downloadUrl = "https://example.test/App-3.2.1-x64.exe",
                sha256 = new string('a', 64),
                installerType = "inno",
                confidence = "0.88",
                evidence = "Latest version 3.2.1",
            });
            server.MapHandler("/ai/chat/completions", _ => new TestResponse(200, Encoding.UTF8.GetBytes(ChatBody("```json\n" + analysisJson + "\n```")), "application/json"));
            server.MapHandler("/bad/chat/completions", _ => new TestResponse(401, Encoding.UTF8.GetBytes("{\"error\":\"bad key\"}"), "application/json"));
            server.MapHandler("/ping/chat/completions", _ => new TestResponse(200, Encoding.UTF8.GetBytes("{\"choices\":[{\"message\":{\"content\":\"OK\"}}]}"), "application/json"));

            var client = new DeepSeekClient(http);
            var options = new AiOptions(true, "sk-test-secret", server.BaseUrl + "/ai", "deepseek-chat");
            var result = await client.AnalyzePageAsync("Demo App", "2.0.0", "Demo Publisher", "https://example.test/download",
                "Demo download", "Latest version 3.2.1 ...", new[] { new PageLink("Download", "https://example.test/App-3.2.1-x64.exe") }, options);
            Check.Equal("3.2.1", result!.LatestVersion);
            Check.Equal("https://example.test/App-3.2.1-x64.exe", result.DownloadUrl);
            Check.Equal(new string('a', 64), result.Sha256);
            Check.Equal("inno", result.InstallerType);
            Check.True(result.Confidence > 0.8);
            var captured = server.Requests.First();
            Check.Equal("POST", captured.Method);
            Check.Equal("Bearer sk-test-secret", captured.Headers["Authorization"]);
            Check.Contains("deepseek-chat", captured.Body);
            Check.Contains("response_format", captured.Body);
            Check.Contains("json_object", captured.Body);

            var bad = await Check.ThrowsAsync<InvalidOperationException>(() => client.AnalyzePageAsync(
                "Demo", "1.0", "Pub", "https://example.test", "t", "t", Array.Empty<PageLink>(),
                new AiOptions(true, "sk-do-not-leak", server.BaseUrl + "/bad", "deepseek-chat")));
            Check.Contains("401", bad.Message);
            Check.Contains("API Key", bad.Message);
            Check.NotContains("sk-do-not-leak", bad.Message);

            Check.Equal("OK", await client.TestConnectionAsync(new AiOptions(true, "sk-test", server.BaseUrl + "/ping", "deepseek-chat")));
            Check.Equal("https://api.deepseek.com/chat/completions", DeepSeekClient.BuildEndpoint(null).AbsoluteUri);
            Check.Equal("https://api.deepseek.com/v1/chat/completions", DeepSeekClient.BuildEndpoint("https://api.deepseek.com/v1/").AbsoluteUri);
        });

        await runner.RunAsync("WebPageSniffer：规则解析版本、x64 安装包、过滤旧版/便携版/ARM", async () =>
        {
            await using var server = new TestHttpServer();
            using var http = Http.CreateClient();
            server.Map("/download", """
                <html><head><title>Demo App 下载</title></head><body>
                <h1>Demo App</h1><p>最新版本：2.5.0</p>
                <a href="/files/DemoApp-2.4.0-x64.exe">旧版本 2.4.0 下载</a>
                <a href="/files/DemoApp-2.5.0-x64.exe">Download for Windows 64-bit</a>
                <a href="/files/DemoApp-2.5.0-x86.exe">Download 32-bit</a>
                <a href="/files/DemoApp-2.5.0-portable.exe">Portable</a>
                <a href="/files/DemoApp-2.5.0-arm64.exe">ARM64</a>
                <a href="/download">更多下载</a>
                </body></html>
                """, "text/html; charset=utf-8");
            var app = UnitTests.App("Demo App", "2.0.0", "Demo Publisher");
            var source = new CustomWebSource { AppId = app.Id, AppName = app.Name, PageUrl = server.BaseUrl + "/download" };
            var sniffer = new WebPageSniffer(http, new DeepSeekClient(http), () => new AiOptions(false, "", "", ""));
            var result = await sniffer.ProbeAsync(app, source);
            Check.True(result is not null);
            Check.Equal("2.5.0", result!.LatestVersion);
            Check.True(result.DownloadUrl.EndsWith("/files/DemoApp-2.5.0-x64.exe", StringComparison.Ordinal));
            Check.Equal("auto", result.InstallerType);
            Check.Equal("规则解析", result.ExtractMethod);
            Check.True(result.Confidence >= 0.8, $"规则置信度应较高，实际 {result.Confidence}");
            Check.Equal("2.5.0", source.LatestVersion);
            Check.Equal(result.DownloadUrl, source.DownloadUrl);
            Check.Equal(string.Empty, source.LastError);
        });

        await runner.RunAsync("WebPageSniffer：DeepSeek 结果需来自当前页面链接；拒绝幻觉 URL", async () =>
        {
            await using var server = new TestHttpServer();
            using var http = Http.CreateClient();
            const string html = """
                <html><head><title>Demo App 3.0</title></head><body>
                <p>Latest version: 3.0.0</p>
                <a href="/files/DemoApp-3.0.0-x64.exe">Download Windows x64</a>
                <a href="/files/DemoApp-Full-3.0.0-x64.exe">Full installer x64</a>
                <p>SHA-256: cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc</p>
                </body></html>
                """;
            server.Map("/download", html, "text/html; charset=utf-8");
            var aiJson = JsonSerializer.Serialize(new
            {
                latestVersion = "3.0.0",
                downloadUrl = server.BaseUrl + "/files/DemoApp-Full-3.0.0-x64.exe",
                sha256 = new string('c', 64),
                installerType = "inno",
                confidence = 0.93,
                evidence = "Full installer x64",
            });
            server.MapHandler("/ai/chat/completions", _ => new TestResponse(200, Encoding.UTF8.GetBytes(ChatBody(aiJson)), "application/json"));
            server.MapHandler("/bad/chat/completions", _ => new TestResponse(200,
                Encoding.UTF8.GetBytes(ChatBody("{\"latestVersion\":\"3.0.0\",\"downloadUrl\":\"https://evil.example/fake.exe\",\"confidence\":0.99}")), "application/json"));

            var app = UnitTests.App("Demo App", "2.0.0", "Demo Publisher");
            var source = new CustomWebSource { AppId = app.Id, AppName = app.Name, PageUrl = server.BaseUrl + "/download" };
            var enabled = new WebPageSniffer(http, new DeepSeekClient(http), () => new AiOptions(true, "sk-test", server.BaseUrl + "/ai", "deepseek-chat"));
            var ai = await enabled.ProbeAsync(app, source);
            Check.Equal("DeepSeek 分析", ai!.ExtractMethod);
            Check.True(ai.DownloadUrl.EndsWith("/files/DemoApp-Full-3.0.0-x64.exe", StringComparison.Ordinal));
            Check.Equal(new string('c', 64), ai.Sha256);
            Check.Equal("inno", ai.InstallerType);

            var groundedPage = new CustomWebSource { AppId = app.Id, AppName = app.Name, PageUrl = server.BaseUrl + "/download" };
            var hallucination = new WebPageSniffer(http, new DeepSeekClient(http), () => new AiOptions(true, "sk-test", server.BaseUrl + "/bad", "deepseek-chat"));
            var fallback = await hallucination.ProbeAsync(app, groundedPage);
            Check.Equal("规则解析", fallback!.ExtractMethod);
            Check.False(fallback.DownloadUrl.Contains("evil.example", StringComparison.OrdinalIgnoreCase));
            Check.Equal("3.0.0", fallback.LatestVersion);
        });

        await runner.RunAsync("UpdateCheckService：绑定官网页面后自动发现更新，失败时保留错误", async () =>
        {
            await using var server = new TestHttpServer();
            using var http = Http.CreateClient();
            server.Map("/download", """
                <html><body><p>最新版本：2.5.0</p>
                <a href="/files/DemoApp-2.5.0-x64.exe">Windows x64 下载</a></body></html>
                """, "text/html; charset=utf-8");
            using var temp = new TempDir("web-check");
            var registry = new CustomSourceRegistry(Path.Combine(temp.Path, "custom-sources.json"));
            var app = UnitTests.App("Demo App", "2.0.0", "Demo Publisher");
            var source = new CustomWebSource { AppId = app.Id, AppName = app.Name, PageUrl = server.BaseUrl + "/download" };
            registry.Upsert(source);
            var sniffer = new WebPageSniffer(http, new DeepSeekClient(http), () => new AiOptions(false, "", "", ""));
            var service = new UpdateCheckService(new FakeWingetClient(), Array.Empty<IOfficialUpdateSource>(), registry, sniffer);
            var report = await service.CheckAsync(new[] { app });
            Check.Equal(UpdateState.Available, app.UpdateState);
            Check.Equal(InstallSourceKind.CustomWeb, app.SourceKind);
            Check.Equal("2.5.0", app.LatestVersion);
            Check.Contains("网页嗅探", app.SourceName);
            Check.True(app.UpdatePlan is not null && app.UpdatePlan.InferInstallerType && app.UpdatePlan.AllowSignatureFallback);
            Check.Equal("auto", app.UpdatePlan!.InstallerType);
            Check.True(app.UpdatePlan.InstallerUrl.EndsWith("/files/DemoApp-2.5.0-x64.exe", StringComparison.Ordinal));
            Check.Equal(1, report.AvailableCount);
            Check.Equal("2.5.0", registry.FindByAppId(app.Id)!.LatestVersion);

            app.InstalledVersion = "2.5.0";
            var upToDateReport = await service.CheckAsync(new[] { app });
            Check.Equal(UpdateState.UpToDate, app.UpdateState);
            Check.Equal(InstallSourceKind.CustomWeb, app.SourceKind);
            Check.Equal(1, upToDateReport.UpToDateCount);

            var missing = UnitTests.App("Missing Page App", "1.0.0", "Demo Publisher");
            registry.Upsert(new CustomWebSource { AppId = missing.Id, AppName = missing.Name, PageUrl = server.BaseUrl + "/not-found" });
            var failing = await service.CheckAsync(new[] { missing });
            Check.Equal(UpdateState.Unknown, missing.UpdateState);
            Check.Contains("网页源暂不可用", missing.UpdateError);
            Check.Contains("404", missing.UpdateError);
            Check.Contains("404", registry.FindByAppId(missing.Id)!.LastError);
            Check.Equal(1, failing.UnknownCount);
        });

        await runner.RunAsync("SilentUninstallCommandBuilder：MSI、QuietUninstallString、Inno 与 NSIS 参数", () =>
        {
            var msi = SilentUninstallCommandBuilder.Build(new InstalledApp { Name = "MSI App", UninstallString = "MsiExec.exe /I{12345678-1234-1234-1234-1234567890AB}" })!;
            Check.Equal("msiexec.exe", msi.FileName);
            Check.Contains("/X{12345678-1234-1234-1234-1234567890AB}", msi.Arguments);
            Check.Contains("/qn", msi.Arguments);
            Check.Contains("/norestart", msi.Arguments);
            Check.NotContains("/I{", msi.Arguments);

            var quiet = SilentUninstallCommandBuilder.Build(new InstalledApp
            {
                Name = "Quiet App",
                UninstallString = "\"C:\\Program Files\\Quiet\\unins000.exe\"",
                QuietUninstallString = "\"C:\\Program Files\\Quiet\\unins000.exe\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART",
            })!;
            Check.Equal("C:\\Program Files\\Quiet\\unins000.exe", quiet.FileName);
            Check.Contains("/VERYSILENT", quiet.Arguments);
            Check.Contains("QuietUninstallString", quiet.Description);

            var inno = SilentUninstallCommandBuilder.Build(new InstalledApp { Name = "Inno App", UninstallString = "\"C:\\Program Files\\Inno\\unins000.exe\"" })!;
            Check.Contains("/VERYSILENT", inno.Arguments);
            Check.Contains("/SUPPRESSMSGBOXES", inno.Arguments);

            var nsis = SilentUninstallCommandBuilder.Build(new InstalledApp { Name = "NSIS App", UninstallString = "\"C:\\Program Files\\NSIS\\uninst.exe\"" })!;
            Check.Equal("/S", nsis.Arguments);

            var alreadySilent = SilentUninstallCommandBuilder.Build(new InstalledApp { Name = "NSIS App", UninstallString = "\"C:\\Program Files\\NSIS\\uninst.exe\" /S" })!;
            Check.Equal("/S", alreadySilent.Arguments);

            Check.True(SilentUninstallCommandBuilder.Build(new InstalledApp { Name = "No Command" }) is null);
            return Task.CompletedTask;
        });

        await runner.RunAsync("AppUninstallService：Winget 优先，失败后回退自带卸载器并记录历史", async () =>
        {
            var previous = Environment.GetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable);
            Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, "1");
            try
            {
                using var temp = new TempDir("uninstall-service");
                var paths = new AppPaths(Path.Combine(temp.Path, "profile"));
                paths.EnsureCreated();
                Log.Initialize(paths);
                var winget = new FakeWingetClient();
                var history = new HistoryStore(paths.HistoryFile);
                var service = new AppUninstallService(winget, history, paths);

                var appA = UnitTests.App("Contoso Winget Uninstall", "1.0.0", "Contoso");
                appA.WingetId = "Contoso.WingetUninstall";
                var progress = new List<string>();
                var recordA = await service.RunAsync(appA, progress.Add);
                Check.Equal(OperationKind.Uninstall, recordA.Operation);
                Check.Equal(UpdateOutcome.Success, recordA.Outcome);
                Check.Equal("winget 静默卸载", recordA.SourceName);
                Check.Equal(InstallSourceKind.WingetCli, recordA.SourceKind);
                Check.Equal(0, recordA.ExitCode);
                Check.Equal(string.Empty, recordA.ToVersion);
                Check.True(winget.UninstalledPackages.Contains("Contoso.WingetUninstall"));
                Check.True(progress.Count > 0);

                winget.UninstallExitCode = 5;
                var marker = Path.Combine(temp.Path, "app-to-remove.marker");
                await File.WriteAllTextAsync(marker, "installed");
                var appB = UnitTests.App("Contoso Fallback Uninstall", "2.0.0", "Contoso");
                appB.WingetId = "Contoso.FallbackUninstall";
                appB.QuietUninstallString = $"\"{Repo.FakeInstallerPath}\" --remove-file \"{marker}\"";
                var recordB = await service.RunAsync(appB);
                Check.Equal(UpdateOutcome.Success, recordB.Outcome, "回退卸载应成功：" + recordB.Error);
                Check.Equal(OperationKind.Uninstall, recordB.Operation);
                Check.Equal(InstallSourceKind.SystemUninstaller, recordB.SourceKind);
                Check.Contains("回退", recordB.SourceName);
                Check.False(File.Exists(marker), "静默卸载进程应实际删除标记文件");
                Check.Contains("[Fallback]", recordB.Log);
                Check.Contains("[Uninstaller] exit=0", recordB.Log);
                Check.Equal(2, winget.UninstallCalls);
                Check.Equal(2, history.GetAll().Count);
                Check.True(new HistoryStore(paths.HistoryFile).GetAll().All(h => h.Operation == OperationKind.Uninstall));
            }
            finally
            {
                Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, previous);
            }
        });

        await runner.RunAsync("AppUninstallService：非零退出码与缺失卸载命令均失败入历史", async () =>
        {
            var previous = Environment.GetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable);
            Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, "1");
            try
            {
                using var temp = new TempDir("uninstall-failures");
                var paths = new AppPaths(Path.Combine(temp.Path, "profile"));
                paths.EnsureCreated();
                var winget = new FakeWingetClient { IsAvailable = false };
                var history = new HistoryStore(paths.HistoryFile);
                var service = new AppUninstallService(winget, history, paths);

                var failing = UnitTests.App("Failing Uninstaller", "1.0.0");
                failing.QuietUninstallString = $"\"{Repo.FakeInstallerPath}\" --exit-code 7";
                var failed = await service.RunAsync(failing);
                Check.Equal(UpdateOutcome.Failed, failed.Outcome);
                Check.Contains("退出码 7", failed.Error);
                Check.Equal(7, failed.ExitCode);
                Check.Equal(OperationKind.Uninstall, failed.Operation);

                var noCommand = UnitTests.App("No Uninstall Command", "1.0.0");
                var missing = await service.RunAsync(noCommand);
                Check.Equal(UpdateOutcome.Failed, missing.Outcome);
                Check.Contains("没有提供可用的卸载命令", missing.Error);
                Check.Equal(2, history.GetAll().Count);
                Check.True(new HistoryStore(paths.HistoryFile).GetAll().All(h => h.Outcome == UpdateOutcome.Failed));
            }
            finally
            {
                Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, previous);
            }
        });

        await runner.RunAsync("安装包类型识别与数字签名验证（WinVerifyTrust）", async () =>
        {
            using var temp = new TempDir("installer-detect");
            var msi = Path.Combine(temp.Path, "setup.msi");
            await File.WriteAllBytesAsync(msi, Array.Empty<byte>());
            Check.Equal("msi", InstallerTypeDetector.ResolveType(msi));
            var inno = Path.Combine(temp.Path, "setup-inno.exe");
            await File.WriteAllTextAsync(inno, "MZ fake stub This installation was built with Inno Setup");
            Check.Equal("inno", InstallerTypeDetector.ResolveType(inno));
            Check.Equal("inno", InstallerTypeDetector.ResolveType(inno, "inno"));
            var nsis = Path.Combine(temp.Path, "setup-nsis.exe");
            await File.WriteAllTextAsync(nsis, "MZ fake Nullsoft.NSIS stub");
            Check.Equal("nullsoft", InstallerTypeDetector.ResolveType(nsis));
            var unknown = Path.Combine(temp.Path, "setup-unknown.exe");
            await File.WriteAllTextAsync(unknown, "MZ just some bytes");
            Check.Equal("unknown", InstallerTypeDetector.ResolveType(unknown));
            Check.True(InstallerTypeDetector.TryBuildSilentArguments("inno", out var msiExec, out var args));
            Check.False(msiExec);
            Check.Contains("/VERYSILENT", args);
            Check.False(InstallerTypeDetector.TryBuildSilentArguments("unknown", out _, out _));

            var unsigned = Path.Combine(temp.Path, "unsigned.exe");
            await File.WriteAllBytesAsync(unsigned, await File.ReadAllBytesAsync(Repo.FakeInstallerPath));
            Check.False(AuthenticodeVerifier.IsTrusted(unsigned, out _, out _), "未签名测试夹具不应通过验证");
            var signed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd", "git.exe");
            if (File.Exists(signed))
            {
                var trusted = AuthenticodeVerifier.IsTrusted(signed, out var signer, out var diagnostic);
                Check.True(trusted, "已签名的 Git for Windows 可执行文件应通过 Authenticode 验证：" + diagnostic);
                Check.True(signer.Length > 0);
            }
        });

        await runner.RunAsync("BatchUpdateRunner：网页源无摘要且未签名时中止安装", async () =>
        {
            var previous = Environment.GetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable);
            Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, "1");
            try
            {
                using var temp = new TempDir("web-runner-unsigned");
                var paths = new AppPaths(Path.Combine(temp.Path, "profile"));
                paths.EnsureCreated();
                await using var server = new TestHttpServer();
                using var http = Http.CreateClient();
                var unsignedBytes = await File.ReadAllBytesAsync(Repo.FakeInstallerPath);
                server.MapBytes("/files/custom-setup.exe", unsignedBytes);
                var marker = Path.Combine(temp.Path, "must-not-exist.marker");
                var app = UnitTests.App("Custom Web App", "1.0.0", "Example Publisher");
                app.LatestVersion = "2.0.0";
                app.UpdateState = UpdateState.Available;
                app.SourceKind = InstallSourceKind.CustomWeb;
                app.SourceName = "网页嗅探 · 127.0.0.1";
                app.UpdatePlan = new UpdatePlan
                {
                    Mode = InstallMode.DirectDownload,
                    SourceKind = InstallSourceKind.CustomWeb,
                    SourceName = app.SourceName,
                    TargetVersion = "2.0.0",
                    InstallerUrl = server.BaseUrl + "/files/custom-setup.exe",
                    Sha256 = string.Empty,
                    InstallerType = "inno",
                    Arguments = string.Empty,
                    InferInstallerType = true,
                    AllowSignatureFallback = true,
                };
                var resolver = new UpdatePlanResolver(http, server.BaseUrl + "/manifests");
                var history = new HistoryStore(paths.HistoryFile);
                var runner = new BatchUpdateRunner(resolver, new DownloadService(http), new FakeWingetClient(), history, paths);
                var record = (await runner.RunAsync(new[] { new UpdateRequest(0, app) })).Single();
                Check.Equal(UpdateOutcome.Failed, record.Outcome);
                Check.Contains("数字签名", record.Error);
                Check.False(File.Exists(marker));
                Check.Contains("computed; no expected checksum", record.Log);
                Check.Equal(1, history.GetAll().Count);
            }
            finally
            {
                Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, previous);
            }
        });
    }

    private static string ChatBody(string content) =>
        JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } });
}
