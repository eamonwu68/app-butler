using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using AppButler.Core.Models;
using AppButler.Core.Services;
using AppButler.Core.Utilities;

namespace AppButler.Tests;

/// <summary>v1.2 batch concurrency, pause/resume, and cancellation coverage.</summary>
internal static class V12Tests
{
    public static async Task Register(TestRunner runner)
    {
        await runner.RunAsync("UpdatePauseGate：暂停/继续等待与取消语义", async () =>
        {
            var gate = new UpdatePauseGate();
            Check.False(gate.IsPaused);
            Check.False(await gate.WaitWhilePausedAsync());

            gate.Pause();
            Check.True(gate.IsPaused);
            var waiting = gate.WaitWhilePausedAsync();
            await Task.Delay(40);
            Check.False(waiting.IsCompleted, "暂停时等待者不应提前结束");
            gate.Pause(); // idempotent
            gate.Resume();
            Check.False(gate.IsPaused);
            Check.True(await waiting.WaitAsync(TimeSpan.FromSeconds(2)), "继续时应报告确实等待过");
            Check.False(await gate.WaitWhilePausedAsync());

            gate.Pause();
            using var cts = new CancellationTokenSource();
            var cancelledWait = gate.WaitWhilePausedAsync(cts.Token);
            cts.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(() => cancelledWait);
            gate.Resume();
        });

        await runner.RunAsync("UpdateRunOptions：默认 5 并发并限制在 2–10", () =>
        {
            Check.Equal(5, new UpdateRunOptions().MaxConcurrency);
            Check.Equal(5, new UpdateRunOptions().NormalizedMaxConcurrency);
            Check.Equal(2, new UpdateRunOptions { MaxConcurrency = 1 }.NormalizedMaxConcurrency);
            Check.Equal(2, new UpdateRunOptions { MaxConcurrency = -3 }.NormalizedMaxConcurrency);
            Check.Equal(10, new UpdateRunOptions { MaxConcurrency = 11 }.NormalizedMaxConcurrency);
            Check.Equal(10, new UpdateRunOptions { MaxConcurrency = 99 }.NormalizedMaxConcurrency);
            Check.Equal(8, new UpdateRunOptions { MaxConcurrency = 8 }.NormalizedMaxConcurrency);
            return Task.CompletedTask;
        });

        await runner.RunAsync("SettingsStore：并发默认 5、保存后重载，非法值回退 5", async () =>
        {
            using var temp = new TempDir("parallel-settings");
            var path = Path.Combine(temp.Path, "settings.json");
            var store = new SettingsStore(path);
            var settings = store.Load();
            Check.Equal(5, settings.MaxParallelUpdates);
            settings.MaxParallelUpdates = 8;
            store.Save(settings);
            Check.Equal(8, store.Load().MaxParallelUpdates);
            Check.Equal(8, settings.Copy().MaxParallelUpdates);

            await File.WriteAllTextAsync(path, "{\"MaxParallelUpdates\":1}", System.Text.Encoding.UTF8);
            Check.Equal(5, store.Load().MaxParallelUpdates);
            await File.WriteAllTextAsync(path, "{\"MaxParallelUpdates\":99}", System.Text.Encoding.UTF8);
            Check.Equal(5, store.Load().MaxParallelUpdates);
            await File.WriteAllTextAsync(path, "{\"MaxParallelUpdates\":10}", System.Text.Encoding.UTF8);
            Check.Equal(10, store.Load().MaxParallelUpdates);
        });

        await runner.RunAsync("BatchUpdateRunner：默认 5 并发，可按设置限制为 2 或 10", async () =>
        {
            var previous = Environment.GetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable);
            Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, "1");
            try
            {
                using var temp = new TempDir("batch-concurrency");
                await using var server = new TestHttpServer();
                using var http = Http.CreateClient();
                var paths = new AppPaths(Path.Combine(temp.Path, "profile"));
                paths.EnsureCreated();
                var history = new HistoryStore(paths.HistoryFile);
                var probe = new ConcurrencyProbe();
                var winget = new FakeWingetClient
                {
                    UpgradeHandler = async (_, _, token) =>
                    {
                        probe.Enter();
                        try
                        {
                            await Task.Delay(220, token).ConfigureAwait(false);
                            return new WingetCommandResult(0, "ok", false);
                        }
                        finally
                        {
                            probe.Exit();
                        }
                    },
                };
                var runner = new BatchUpdateRunner(
                    new UpdatePlanResolver(http, server.BaseUrl + "/manifests"),
                    new DownloadService(http),
                    winget,
                    history,
                    paths);

                var requests8 = Enumerable.Range(0, 8).Select(i => new UpdateRequest(i, WingetOnlyApp(i))).ToList();
                var records = await runner.RunAsync(requests8);
                Check.Equal(8, records.Count);
                Check.Equal(5, probe.MaxActive, "默认应同时进行 5 个任务");
                Check.True(records.All(r => r.Outcome == UpdateOutcome.Success));
                for (var i = 0; i < records.Count; i++)
                {
                    Check.Equal(requests8[i].App.Name, records[i].AppName, "返回记录应与请求顺序一致");
                }

                probe.Reset();
                var requests5 = Enumerable.Range(20, 5).Select(i => new UpdateRequest(i - 20, WingetOnlyApp(i))).ToList();
                var two = await runner.RunAsync(requests5, options: new UpdateRunOptions { MaxConcurrency = 2 });
                Check.Equal(5, two.Count);
                Check.Equal(2, probe.MaxActive, "设置 2 时应最多同时进行 2 个任务");
                Check.True(two.All(r => r.Outcome == UpdateOutcome.Success));

                probe.Reset();
                var requests3 = Enumerable.Range(40, 3).Select(i => new UpdateRequest(i - 40, WingetOnlyApp(i))).ToList();
                var three = await runner.RunAsync(requests3, options: new UpdateRunOptions { MaxConcurrency = 10 });
                Check.Equal(3, three.Count);
                Check.Equal(3, probe.MaxActive, "任务少于并发上限时只应启动实际任务数");
                Check.Equal(16, history.GetAll().Count);
            }
            finally
            {
                Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, previous);
            }
        });

        await runner.RunAsync("BatchUpdateRunner：暂停不启动新任务，继续后全部完成", async () =>
        {
            var previous = Environment.GetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable);
            Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, "1");
            try
            {
                using var temp = new TempDir("batch-pause");
                await using var server = new TestHttpServer();
                using var http = Http.CreateClient();
                var paths = new AppPaths(Path.Combine(temp.Path, "profile"));
                paths.EnsureCreated();
                var history = new HistoryStore(paths.HistoryFile);
                var calls = 0;
                var probe = new ConcurrencyProbe();
                var winget = new FakeWingetClient
                {
                    UpgradeHandler = async (_, _, token) =>
                    {
                        Interlocked.Increment(ref calls);
                        probe.Enter();
                        try
                        {
                            await Task.Delay(140, token).ConfigureAwait(false);
                            return new WingetCommandResult(0, "ok", false);
                        }
                        finally
                        {
                            probe.Exit();
                        }
                    },
                };
                var runner = new BatchUpdateRunner(
                    new UpdatePlanResolver(http, server.BaseUrl + "/manifests"),
                    new DownloadService(http),
                    winget,
                    history,
                    paths);
                var gate = new UpdatePauseGate();
                var requests = Enumerable.Range(0, 6).Select(i => new UpdateRequest(i, WingetOnlyApp(i))).ToList();
                var progress = new List<UpdateProgress>();
                var runTask = runner.RunAsync(
                    requests,
                    p => { lock (progress) { progress.Add(p); } },
                    CancellationToken.None,
                    new UpdateRunOptions { MaxConcurrency = 2, PauseGate = gate });

                await Task.Delay(45);
                gate.Pause();
                await Task.Delay(320);
                Check.Equal(2, Volatile.Read(ref calls), "暂停后不应启动新任务");
                Check.Equal(0, probe.Active, "暂停时正在运行的两项应已结束");

                gate.Resume();
                var records = await runTask.WaitAsync(TimeSpan.FromSeconds(10));
                Check.Equal(6, records.Count);
                Check.Equal(6, Volatile.Read(ref calls));
                Check.Equal(2, probe.MaxActive);
                Check.True(records.All(r => r.Outcome == UpdateOutcome.Success));
            }
            finally
            {
                Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, previous);
            }
        });

        await runner.RunAsync("DownloadService：暂停后字节不再增长，继续后完成并校验", async () =>
        {
            using var temp = new TempDir("download-pause");
            var payload = new byte[2 * 1024 * 1024 + 123];
            for (var i = 0; i < payload.Length; i++)
            {
                payload[i] = (byte)(i % 251);
            }

            var expected = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
            using var handler = new SlowDownloadHandler(payload);
            using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            var gate = new UpdatePauseGate();
            var firstBytes = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            long lastBytes = 0;
            var progress = new ActionProgress<DownloadProgress>(p =>
            {
                Interlocked.Exchange(ref lastBytes, p.BytesReceived);
                if (p.BytesReceived > 0)
                {
                    firstBytes.TrySetResult(p.BytesReceived);
                }
            });

            var downloader = new DownloadService(http);
            var downloadTask = downloader.DownloadAsync(
                "http://slow.test/files/demo.bin",
                Path.Combine(temp.Path, "downloads"),
                expected,
                progress: progress,
                waitIfPaused: gate.WaitWhilePausedAsync);
            await firstBytes.Task.WaitAsync(TimeSpan.FromSeconds(5));
            gate.Pause();
            await Task.Delay(250);
            var pausedAt = Interlocked.Read(ref lastBytes);
            Check.True(pausedAt > 0);
            await Task.Delay(400);
            var later = Interlocked.Read(ref lastBytes);
            Check.Equal(pausedAt, later, "暂停期间不应继续下载字节");
            Check.False(downloadTask.IsCompleted, "暂停期间下载不应完成");

            gate.Resume();
            var downloaded = await downloadTask.WaitAsync(TimeSpan.FromSeconds(15));
            Check.Equal((long)payload.Length, downloaded.Size);
            Check.Equal(expected, downloaded.Sha256);
            Check.True(downloaded.ChecksumVerified);
            Check.True(File.Exists(downloaded.FilePath));
        });

        await runner.RunAsync("BatchUpdateRunner：取消时停止当前任务，未开始任务也返回已取消记录", async () =>
        {
            var previous = Environment.GetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable);
            Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, "1");
            try
            {
                using var temp = new TempDir("batch-cancel");
                await using var server = new TestHttpServer();
                using var http = Http.CreateClient();
                var paths = new AppPaths(Path.Combine(temp.Path, "profile"));
                paths.EnsureCreated();
                var history = new HistoryStore(paths.HistoryFile);
                var calls = 0;
                var probe = new ConcurrencyProbe();
                var winget = new FakeWingetClient
                {
                    UpgradeHandler = async (_, _, token) =>
                    {
                        Interlocked.Increment(ref calls);
                        probe.Enter();
                        try
                        {
                            await Task.Delay(TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
                            return new WingetCommandResult(0, "ok", false);
                        }
                        finally
                        {
                            probe.Exit();
                        }
                    },
                };
                var runner = new BatchUpdateRunner(
                    new UpdatePlanResolver(http, server.BaseUrl + "/manifests"),
                    new DownloadService(http),
                    winget,
                    history,
                    paths);
                var requests = Enumerable.Range(0, 6).Select(i => new UpdateRequest(i, WingetOnlyApp(i))).ToList();
                using var cts = new CancellationTokenSource();
                var runTask = runner.RunAsync(requests, cancellationToken: cts.Token);
                await WaitUntilAsync(() => Volatile.Read(ref calls) == 5, TimeSpan.FromSeconds(3));
                cts.Cancel();
                var records = await runTask.WaitAsync(TimeSpan.FromSeconds(5));
                Check.Equal(6, records.Count);
                Check.True(records.All(r => r.Outcome == UpdateOutcome.Cancelled), "取消后所有请求都应返回已取消记录");
                Check.Equal(1, records.Count(r => r.Error.Contains("尚未开始", StringComparison.Ordinal)));
                Check.True(records.Take(5).All(r => r.Error.Contains("已取消", StringComparison.Ordinal)));
                Check.Equal(6, history.GetAll().Count);
                await WaitUntilAsync(() => probe.Active == 0, TimeSpan.FromSeconds(2));

                // Cancelling while paused must also release the queue promptly without starting work.
                var callsBefore = Volatile.Read(ref calls);
                var pausedGate = new UpdatePauseGate();
                pausedGate.Pause();
                using var pausedCts = new CancellationTokenSource();
                var pausedTask = runner.RunAsync(
                    Enumerable.Range(10, 4).Select(i => new UpdateRequest(i - 10, WingetOnlyApp(i))).ToList(),
                    cancellationToken: pausedCts.Token,
                    options: new UpdateRunOptions { PauseGate = pausedGate });
                await Task.Delay(120);
                Check.False(pausedTask.IsCompleted, "暂停时应等待继续或取消");
                pausedCts.Cancel();
                var pausedRecords = await pausedTask.WaitAsync(TimeSpan.FromSeconds(3));
                Check.Equal(4, pausedRecords.Count);
                Check.True(pausedRecords.All(r => r.Outcome == UpdateOutcome.Cancelled));
                Check.Equal(callsBefore, Volatile.Read(ref calls), "暂停期间取消不应启动任何任务");
                Check.Equal(10, history.GetAll().Count);
            }
            finally
            {
                Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, previous);
            }
        });
    }

    private static InstalledApp WingetOnlyApp(int index) => new()
    {
        Id = $"v12-app-{index}",
        Name = $"并发应用 {index}",
        Publisher = "V12 Tests",
        InstalledVersion = "1.0.0",
        LatestVersion = string.Empty,
        UpdateState = UpdateState.Available,
        WingetId = $"V12.Tests.App{index}",
        SourceKind = InstallSourceKind.WingetManifest,
        SourceName = "winget 官方清单",
    };

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!predicate())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("等待测试条件超时。");
            }

            await Task.Delay(15);
        }
    }

    private sealed class ConcurrencyProbe
    {
        private int _active;
        private int _maxActive;

        public int Active => Volatile.Read(ref _active);
        public int MaxActive => Volatile.Read(ref _maxActive);

        public void Enter()
        {
            var active = Interlocked.Increment(ref _active);
            while (true)
            {
                var current = Volatile.Read(ref _maxActive);
                if (active <= current || Interlocked.CompareExchange(ref _maxActive, active, current) == current)
                {
                    break;
                }
            }
        }

        public void Exit() => Interlocked.Decrement(ref _active);

        public void Reset()
        {
            Volatile.Write(ref _active, 0);
            Volatile.Write(ref _maxActive, 0);
        }
    }

    /// <summary>Serves a slowly written response stream so a real download can be paused mid-body.</summary>
    private sealed class SlowDownloadHandler : HttpMessageHandler
    {
        private readonly byte[] _payload;

        public SlowDownloadHandler(byte[] payload)
        {
            _payload = payload;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new SlowStreamContent(_payload),
            };
            return Task.FromResult(response);
        }
    }

    private sealed class SlowStreamContent : HttpContent
    {
        private readonly byte[] _payload;

        public SlowStreamContent(byte[] payload)
        {
            _payload = payload;
            Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _payload.Length;
            return true;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            const int chunk = 32 * 1024;
            for (var offset = 0; offset < _payload.Length; offset += chunk)
            {
                var count = Math.Min(chunk, _payload.Length - offset);
                await stream.WriteAsync(_payload.AsMemory(offset, count)).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
                await Task.Delay(12).ConfigureAwait(false);
            }
        }
    }
}
