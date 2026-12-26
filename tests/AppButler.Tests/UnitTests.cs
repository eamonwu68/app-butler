using AppButler.Core.Models;
using AppButler.Core.Services;
using AppButler.Core.Utilities;

namespace AppButler.Tests;

internal static class UnitTests
{
    public static async Task Register(TestRunner runner)
    {
        await runner.RunAsync("VersionComparer：真实版本号与预发布版本排序", () =>
        {
            Check.True(VersionComparer.Compare("26.003.22210", "22.001.20085") > 0);
            Check.True(VersionComparer.Compare("2.56.1.2", "2.40.1") > 0);
            Check.True(VersionComparer.Compare("1.10", "1.9") > 0);
            Check.True(VersionComparer.Compare("8.9.9.1", "8.9.9") > 0);
            Check.True(VersionComparer.Compare("1.0.0", "1.0.0-rc.1") > 0);
            Check.True(VersionComparer.Compare("1.0.0-rc.1", "1.0.0-beta.2") > 0);
            Check.True(VersionComparer.Compare("1.0.0-beta.2", "1.0.0-beta.1") > 0);
            Check.True(VersionComparer.Compare("v1.2.3", "1.2.3") == 0);
            Check.True(VersionComparer.Compare("1.0", "1.0.0") == 0);
            Check.True(VersionComparer.Compare("14.51.36247.0", "14.51.36247") == 0);
            Check.True(VersionComparer.Compare("14.52.37029.0", "14.51.36247.0") > 0);
            Check.False(VersionComparer.Compare("1.0.0", "1.0.0") > 0);
            Check.False(VersionComparer.IsKnown("Unknown"));
            Check.True(VersionComparer.IsKnown("3.0.15.202965"));
            Check.True(VersionComparer.SameVersion("22.001.20085", "22.1.20085"));
            Check.False(VersionComparer.SameVersion("1.0", "1.0.1"));
            return Task.CompletedTask;
        });

        await runner.RunAsync("VersionComparer：回退自然排序不抛异常", () =>
        {
            Check.True(VersionComparer.Compare("build-17", "build-9") > 0);
            Check.True(VersionComparer.Compare("2026.12-r2", "2026.11-r10") > 0);
            Check.Equal(0, VersionComparer.Compare("", ""));
            Check.True(VersionComparer.Compare("1.0", "") > 0);
            return Task.CompletedTask;
        });

        await runner.RunAsync("TextNormalizer：去掉版本、架构与非关键修饰", () =>
        {
            Check.Equal("git", TextNormalizer.NormalizeName("Git"));
            Check.Equal("7 zip", TextNormalizer.NormalizeName("7-Zip 26.00 (x64)"));
            Check.Equal("notepad++", TextNormalizer.NormalizeName("Notepad++ (64-bit x64)"));
            Check.Equal("microsoft visual studio code", TextNormalizer.NormalizeName("Microsoft Visual Studio Code (User)"));
            Check.Equal("ollama", TextNormalizer.NormalizeName("Ollama version 0.40.24"));
            Check.Equal("microsoft visual c++ redistributable", TextNormalizer.NormalizeName("Microsoft Visual C++ v14 Redistributable (x64) - 14.51.36247"));
            Check.Equal("python", TextNormalizer.NormalizeName("Python 3.12.3 (64-bit)"));
            Check.Equal("telegramdesktop", TextNormalizer.CompactName("Telegram Desktop"));
            var candidates = TextNormalizer.PackageNameCandidates("Python.Python.3.12");
            Check.True(candidates.Contains("python"), "Python 包名候选应包含 python");
            Check.True(TextNormalizer.PackageNameCandidates("Notepad++.Notepad++").Contains("notepad"));
            Check.True(TextNormalizer.PackageNameCandidates("Telegram.TelegramDesktop").Contains("telegramdesktop"));
            return Task.CompletedTask;
        });

        await runner.RunAsync("WingetTableParser：解析中英文、缺失可用版本与含双空格名称", () =>
        {
            var table = string.Join('\n', new[]
            {
                "Name                                                                   Id                                     Version            Available",
                "--------------------------------------------------------------------------------------------------------------------------------------",
                "Git                                                                    Git.Git                                2.40.1             2.56.1.2",
                "7-Zip 26.00 (x64)                                                      7zip.7zip                              26.00              26.06",
                "网易云音乐                                                              NetEase.CloudMusic                     3.0.15.202965      3.1.46.205697",
                "Captura v8.0.0                                                         Captura.Captura                        8.0.0",
                "Some  App                                                              Example.SomeApp                        1.2.3",
                "MSIX\\StoreApp                                                          MSIX\\Foo.Bar_123                        1.0.0              2.0.0",
                "",
            });
            var rows = WingetTableParser.ParseList(table);
            Check.Equal(5, rows.Count, "应跳过 MSIX 行");
            Check.Equal("Git.Git", rows[0].Id);
            Check.Equal("2.56.1.2", rows[0].Available);
            Check.Equal("网易云音乐", rows[2].Name);
            Check.Equal("NetEase.CloudMusic", rows[2].Id);
            Check.Equal("3.1.46.205697", rows[2].Available);
            Check.Equal("Captura.Captura", rows[3].Id);
            Check.Equal(string.Empty, rows[3].Available);
            Check.Equal("Some  App", rows[4].Name);
            Check.Equal("Example.SomeApp", rows[4].Id);
            return Task.CompletedTask;
        });

        await runner.RunAsync("WingetMatcher：按版本、包名与发布者正确关联", () =>
        {
            var apps = new List<InstalledApp>
            {
                App("Git", "2.40.1", "The Git Development Community"),
                App("7-Zip 26.00 (x64)", "26.00", "Igor Pavlov"),
                App("Microsoft Visual Studio Code (User)", "1.150.0", "Microsoft Corporation"),
                App("Microsoft Visual C++ v14 Redistributable (x64) - 14.51.36247", "14.51.36247.0", "Microsoft Corporation"),
                App("Microsoft Visual C++ v14 Redistributable (x64) - 14.44.35211", "14.44.35211.0", "Microsoft Corporation"),
                App("My Custom Internal Tool", "1.0.0", "My Company"),
            };
            var rows = new List<WingetRow>
            {
                new("Microsoft Visual C++ v14 Redistributable (x64) - 14.44.35211", "Microsoft.VCRedist.2015+.x64", "14.44.35211.0", "14.52.37029.0"),
                new("Microsoft Visual C++ v14 Redistributable (x64) - 14.51.36247", "Microsoft.VCRedist.2015+.x64", "14.51.36247.0", "14.52.37029.0"),
                new("Git", "Git.Git", "2.40.1", "2.56.1.2"),
                new("7-Zip", "7zip.7zip", "26.00", "26.06"),
                new("Microsoft Visual Studio Code (User)", "Microsoft.VisualStudioCode", "1.150.0", "1.151.1"),
                new("网易云音乐", "NetEase.CloudMusic", "3.0.15.202965", "3.1.46.205697"),
            };

            var matches = WingetMatcher.Match(apps, rows);
            Check.Equal("Git.Git", matches[apps[0].Id].Id);
            Check.Equal("7zip.7zip", matches[apps[1].Id].Id);
            Check.Equal("Microsoft.VisualStudioCode", matches[apps[2].Id].Id);
            Check.Equal("14.51.36247.0", matches[apps[3].Id].Version, "14.51 应匹配同版本行");
            Check.Equal("14.44.35211.0", matches[apps[4].Id].Version, "14.44 应匹配同版本行");
            Check.False(matches.ContainsKey(apps[5].Id), "自定义工具不应被错误映射");
            return Task.CompletedTask;
        });

        await runner.RunAsync("WingetManifestParser：解析全局/安装器开关、MSI 与嵌套列表", () =>
        {
            const string yaml = """
                # yaml-language-server: $schema=https://aka.ms/winget-manifest.installer.1.28.0.schema.json
                PackageIdentifier: Example.App
                PackageVersion: 2.0.0
                InstallerType: inno
                InstallerSwitches:
                  Silent: /VERYSILENT /NORESTART
                  Custom: /MERGETASKS=!runcode
                Installers:
                - Architecture: x64
                  Scope: user
                  InstallerUrl: https://example.test/app-user.exe
                  InstallerSha256: AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA
                - Architecture: x64
                  Scope: machine
                  InstallerType: wix
                  InstallerSwitches:
                    Custom: ALLUSERS=1
                  InstallerUrl: "https://example.test/app-machine.msi"
                  InstallerSha256: BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB
                  AppsAndFeaturesEntries:
                  - DisplayName: Example App
                    DisplayVersion: 2.0.0
                - Architecture: x64
                  InstallerType: exe
                  InstallerSwitches:
                    Silent: --silent --no-launch
                    Custom: --force
                  InstallerUrl: https://example.test/app-custom.exe
                  InstallerSha256: CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC
                ManifestType: installer
                ManifestVersion: 1.28.0
                """;

            var manifest = WingetManifestParser.Parse(yaml);
            Check.Equal("Example.App", manifest.PackageIdentifier);
            Check.Equal("2.0.0", manifest.PackageVersion);
            Check.Equal("inno", manifest.InstallerType);
            Check.Equal("/MERGETASKS=!runcode", manifest.GlobalSwitches.Custom);
            Check.Equal(3, manifest.Installers.Count);
            Check.Equal("wix", manifest.Installers[1].InstallerType);
            Check.Equal("ALLUSERS=1", manifest.Installers[1].Switches.Custom);
            Check.Equal("https://example.test/app-machine.msi", manifest.Installers[1].InstallerUrl);
            Check.Equal("--silent --no-launch", manifest.Installers[2].Switches.Silent);
            Check.Equal("--force", manifest.Installers[2].Switches.Custom);

            var userPlan = WingetPlanBuilder.BuildPlan(manifest, App("Example App", "1.0.0", "Example"), "2.0.0");
            Check.True(userPlan is not null);
            Check.Equal(InstallMode.DirectDownload, userPlan!.Mode);
            Check.Equal("https://example.test/app-user.exe", userPlan.InstallerUrl);
            Check.Contains("/VERYSILENT", userPlan.Arguments);
            Check.Contains("/MERGETASKS=!runcode", userPlan.Arguments);
            Check.False(userPlan.UsesMsiExec);

            var machineApp = App("Example App", "1.0.0", "Example");
            machineApp.IsMachineScope = true;
            var machinePlan = WingetPlanBuilder.BuildPlan(manifest, machineApp, "2.0.0");
            Check.True(machinePlan is not null);
            Check.Equal("https://example.test/app-machine.msi", machinePlan!.InstallerUrl);
            Check.True(machinePlan.UsesMsiExec);
            Check.Contains("/i \"{file}\" /qn /norestart", machinePlan.Arguments);
            Check.Contains("ALLUSERS=1", machinePlan.Arguments);
            Check.Equal("wix", machinePlan.InstallerType);
            return Task.CompletedTask;
        });

        await runner.RunAsync("WingetPlanBuilder：不支持的类型与无静默参数的 exe 回退", () =>
        {
            var exeWithoutSilent = WingetManifestParser.Parse("""
                PackageIdentifier: Example.Exe
                PackageVersion: 1.0
                InstallerType: exe
                Installers:
                - Architecture: x64
                  InstallerUrl: https://example.test/setup.exe
                  InstallerSha256: AAAA
                """);
            Check.True(WingetPlanBuilder.BuildPlan(exeWithoutSilent, App("Exe", "0.9", "Example"), "1.0") is null);

            var msix = WingetManifestParser.Parse("""
                PackageIdentifier: Example.Msix
                PackageVersion: 1.0
                InstallerType: msix
                Installers:
                - Architecture: x64
                  InstallerUrl: https://example.test/setup.msix
                  InstallerSha256: AAAA
                """);
            Check.True(WingetPlanBuilder.BuildPlan(msix, App("Msix", "0.9", "Example"), "1.0") is null);

            var armOnly = WingetManifestParser.Parse("""
                PackageIdentifier: Example.Arm
                PackageVersion: 1.0
                InstallerType: nullsoft
                Installers:
                - Architecture: arm64
                  InstallerUrl: https://example.test/setup-arm64.exe
                  InstallerSha256: AAAA
                """);
            Check.True(WingetPlanBuilder.BuildPlan(armOnly, App("Arm", "0.9", "Example"), "1.0") is null);
            return Task.CompletedTask;
        });

        await runner.RunAsync("SettingsStore：默认值、持久化与非法间隔回退", () =>
        {
            using var temp = new TempDir();
            var path = Path.Combine(temp.Path, "settings.json");
            var store = new SettingsStore(path);
            var defaults = store.Load();
            Check.True(defaults.AutoCheckOnLaunch);
            Check.Equal(6, defaults.CheckIntervalHours);
            Check.False(defaults.MinimizeToTray);
            defaults.AutoCheckOnLaunch = false;
            defaults.CheckIntervalHours = 12;
            defaults.MinimizeToTray = true;
            store.Save(defaults);
            var loaded = new SettingsStore(path).Load();
            Check.False(loaded.AutoCheckOnLaunch);
            Check.Equal(12, loaded.CheckIntervalHours);
            Check.True(loaded.MinimizeToTray);
            File.WriteAllText(path, "{\"CheckIntervalHours\": 99, \"AutoCheckOnLaunch\": true}");
            Check.Equal(6, new SettingsStore(path).Load().CheckIntervalHours);
            return Task.CompletedTask;
        });

        await runner.RunAsync("HistoryStore：新增、更新、排序与重新加载", () =>
        {
            using var temp = new TempDir();
            var path = Path.Combine(temp.Path, "history.json");
            var store = new HistoryStore(path);
            var first = Record("Git", "2.40.1", "2.56.1.2", UpdateOutcome.Success, DateTimeOffset.Now.AddMinutes(-5));
            var second = Record("7-Zip", "26.00", "26.06", UpdateOutcome.Failed, DateTimeOffset.Now);
            store.Add(first);
            store.Add(second);
            Check.Equal(2, store.GetAll().Count);
            Check.Equal("7-Zip", store.GetAll()[0].AppName);
            first.Note = "已补充验证信息";
            store.Update(first);
            var reloaded = new HistoryStore(path).GetAll();
            Check.Equal(2, reloaded.Count);
            Check.Equal("已补充验证信息", reloaded.First(r => r.Id == first.Id).Note);
            Check.Equal(UpdateOutcome.Failed, reloaded[0].Outcome);
            store.Clear();
            Check.Equal(0, new HistoryStore(path).GetAll().Count);
            return Task.CompletedTask;
        });

        await runner.RunAsync("StateStore：应用与更新时间可往返序列化", () =>
        {
            using var temp = new TempDir();
            var path = Path.Combine(temp.Path, "state.json");
            var state = new PersistedState
            {
                LastCheckTime = DateTimeOffset.Parse("2026-12-26T12:00:00+08:00"),
                Apps =
                {
                    new InstalledApp
                    {
                        Id = "app_test",
                        Name = "Demo",
                        InstalledVersion = "1.0.0",
                        UpdateState = UpdateState.Available,
                        LatestVersion = "2.0.0",
                        SourceKind = InstallSourceKind.WingetManifest,
                        UpdatePlan = new UpdatePlan
                        {
                            Mode = InstallMode.DirectDownload,
                            InstallerUrl = "https://example.test/setup.exe",
                            Sha256 = "abc",
                            Arguments = "/S",
                        },
                    },
                },
            };
            new StateStore(path).Save(state);
            var loaded = new StateStore(path).Load();
            Check.Equal(1, loaded.Apps.Count);
            Check.Equal(UpdateState.Available, loaded.Apps[0].UpdateState);
            Check.Equal("https://example.test/setup.exe", loaded.Apps[0].UpdatePlan!.InstallerUrl);
            Check.Equal(state.LastCheckTime, loaded.LastCheckTime);
            return Task.CompletedTask;
        });
    }

    internal static InstalledApp App(string name, string version, string publisher = "Test Publisher", string id = "")
    {
        var stableId = string.IsNullOrEmpty(id)
            ? "app_" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes($"{name}|{version}|{publisher}"))).ToLowerInvariant()[..16]
            : id;
        return new InstalledApp
        {
            Id = stableId,
            Name = name,
            InstalledVersion = version,
            Publisher = publisher,
            Architecture = "x64",
            RegistryPath = "HKLM\\SOFTWARE\\Test\\" + name,
        };
    }

    internal static HistoryRecord Record(string name, string from, string to, UpdateOutcome outcome, DateTimeOffset started)
    {
        return new HistoryRecord
        {
            AppId = "app_" + TextNormalizer.CompactName(name),
            AppName = name,
            FromVersion = from,
            ToVersion = to,
            Outcome = outcome,
            StartedAt = started,
            FinishedAt = started.AddSeconds(8),
            SourceName = "winget 官方清单",
            SourceKind = InstallSourceKind.WingetManifest,
            Log = "test log",
        };
    }
}
