using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using AppButler.Core.Models;
using AppButler.Core.Services;
using AppButler.Core.Utilities;

namespace AppButler.Tests;

internal sealed record TestResult(string Name, bool Passed, double DurationMs, string Error);

internal sealed class TestRunner
{
    private readonly List<TestResult> _results = new();

    public IReadOnlyList<TestResult> Results => _results;
    public int Passed => _results.Count(r => r.Passed);
    public int Failed => _results.Count(r => !r.Passed);

    public async Task RunAsync(string name, Func<Task> body)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await body().ConfigureAwait(false);
            stopwatch.Stop();
            _results.Add(new TestResult(name, true, stopwatch.Elapsed.TotalMilliseconds, string.Empty));
            Console.WriteLine($"  PASS  {name} ({stopwatch.ElapsedMilliseconds} ms)");
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _results.Add(new TestResult(name, false, stopwatch.Elapsed.TotalMilliseconds, ex.Message));
            Console.WriteLine($"  FAIL  {name}: {ex.Message}");
        }
    }

    public void WriteReport(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        JsonFile.Write(path, new
        {
            suite = "AppButler.Tests",
            version = AppInfo.Version,
            executedAt = DateTimeOffset.Now,
            total = _results.Count,
            passed = Passed,
            failed = Failed,
            results = _results,
        });
    }
}

internal static class Check
{
    public static void True(bool condition, string message = "expected condition to be true")
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    public static void False(bool condition, string message = "expected condition to be false") => True(!condition, message);

    public static void Equal<T>(T expected, T actual, string? context = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{context ?? "values differ"}: expected <{expected}> but got <{actual}>");
        }
    }

    public static void Contains(string needle, string haystack, StringComparison comparison = StringComparison.OrdinalIgnoreCase)
    {
        if (haystack is null || !haystack.Contains(needle, comparison))
        {
            throw new InvalidOperationException($"expected text to contain <{needle}> but it was <{haystack}>");
        }
    }

    public static void NotContains(string needle, string haystack, StringComparison comparison = StringComparison.OrdinalIgnoreCase)
    {
        if (haystack is not null && haystack.Contains(needle, comparison))
        {
            throw new InvalidOperationException($"expected text not to contain <{needle}> but it was <{haystack}>");
        }
    }

    public static async Task<T> ThrowsAsync<T>(Func<Task> action) where T : Exception
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (T ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"expected {typeof(T).Name}, but got {ex.GetType().Name}: {ex.Message}");
        }

        throw new InvalidOperationException($"expected {typeof(T).Name}, but no exception was thrown");
    }
}

internal sealed class TempDir : IDisposable
{
    public TempDir(string prefix = "case")
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppButlerTests", prefix + "-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch
        {
            // Temp cleanup is best effort.
        }
    }
}

internal static class Repo
{
    public static string Root { get; } = FindRoot();
    public static string FakeInstallerPath => FindFakeInstaller();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "version.txt")) &&
                Directory.Exists(System.IO.Path.Combine(dir.FullName, "src", "AppButler.Core")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("找不到项目根目录（version.txt）。");
    }

    private static string FindFakeInstaller()
    {
        var bin = System.IO.Path.Combine(Root, "tests", "Fixtures", "FakeInstaller", "bin");
        if (Directory.Exists(bin))
        {
            var exe = Directory.EnumerateFiles(bin, "FakeInstaller.exe", SearchOption.AllDirectories)
                .OrderByDescending(p => p.Contains("publish", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (exe is not null)
            {
                return exe;
            }
        }

        throw new InvalidOperationException("找不到 FakeInstaller.exe，请先发布 tests/Fixtures/FakeInstaller（单文件自包含）。");
    }
}

internal sealed record CapturedRequest(string Method, string Path, string Body, IReadOnlyDictionary<string, string> Headers);

internal sealed record TestResponse(int StatusCode, byte[] Body, string ContentType, int DelayMs = 0);

/// <summary>A tiny loopback HTTP/1.1 server for deterministic network tests. No admin URL ACL required.</summary>
internal sealed class TestHttpServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, Func<CapturedRequest, TestResponse>> _routes = new(StringComparer.Ordinal);
    private readonly Task _acceptLoop;
    private int _requestCount;
    public ConcurrentQueue<CapturedRequest> Requests { get; } = new();

    public TestHttpServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        BaseUrl = $"http://127.0.0.1:{port}";
        _acceptLoop = AcceptLoopAsync();
    }

    public string BaseUrl { get; }
    public int RequestCount => Volatile.Read(ref _requestCount);

    public void Map(string path, string body, string contentType = "text/plain; charset=utf-8", int statusCode = 200, int delayMs = 0) =>
        _routes[path] = _ => new TestResponse(statusCode, Encoding.UTF8.GetBytes(body), contentType, delayMs);

    public void MapBytes(string path, byte[] body, string contentType = "application/octet-stream", int statusCode = 200, int delayMs = 0) =>
        _routes[path] = _ => new TestResponse(statusCode, body, contentType, delayMs);

    public void MapHandler(string path, Func<CapturedRequest, TestResponse> handler) =>
        _routes[path] = handler;

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch
            {
                break;
            }

            _ = HandleAsync(client);
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                await using var stream = client.GetStream();
                var accumulated = new MemoryStream();
                var buffer = new byte[8192];
                var headerEnd = -1;
                while (headerEnd < 0)
                {
                    var read = await stream.ReadAsync(buffer, _cts.Token).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        return;
                    }

                    accumulated.Write(buffer, 0, read);
                    if (accumulated.Length > 1_000_000)
                    {
                        return;
                    }

                    headerEnd = FindHeaderEnd(accumulated.GetBuffer(), (int)accumulated.Length);
                }

                var raw = accumulated.ToArray();
                var headerText = Encoding.ASCII.GetString(raw, 0, headerEnd);
                var lines = headerText.Split("\r\n");
                var firstLine = lines[0].Split(' ');
                var method = firstLine.Length > 0 ? firstLine[0] : "GET";
                var path = firstLine.Length > 1 ? firstLine[1] : "/";
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var contentLength = 0;
                for (var i = 1; i < lines.Length; i++)
                {
                    var colon = lines[i].IndexOf(':');
                    if (colon <= 0)
                    {
                        continue;
                    }

                    var name = lines[i][..colon].Trim();
                    var value = lines[i][(colon + 1)..].Trim();
                    headers[name] = value;
                    if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                    {
                        int.TryParse(value, out contentLength);
                    }
                }

                var bodyStart = headerEnd + 4;
                var already = Math.Max(0, raw.Length - bodyStart);
                var body = new byte[contentLength];
                if (already > 0)
                {
                    Array.Copy(raw, bodyStart, body, 0, Math.Min(already, contentLength));
                }

                var remaining = contentLength - Math.Min(already, contentLength);
                var offset = Math.Min(already, contentLength);
                while (remaining > 0)
                {
                    var read = await stream.ReadAsync(body.AsMemory(offset, remaining), _cts.Token).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }

                    offset += read;
                    remaining -= read;
                }

                var captured = new CapturedRequest(method, path, Encoding.UTF8.GetString(body), headers);
                Requests.Enqueue(captured);
                Interlocked.Increment(ref _requestCount);
                var response = _routes.TryGetValue(path, out var handler)
                    ? handler(captured)
                    : new TestResponse(404, Encoding.UTF8.GetBytes("not found"), "text/plain");
                if (response.DelayMs > 0)
                {
                    await Task.Delay(response.DelayMs, _cts.Token).ConfigureAwait(false);
                }

                var reason = response.StatusCode switch
                {
                    200 => "OK",
                    401 => "Unauthorized",
                    402 => "Payment Required",
                    404 => "Not Found",
                    429 => "Too Many Requests",
                    500 => "Internal Server Error",
                    _ => "Status",
                };
                var header = $"HTTP/1.1 {response.StatusCode} {reason}\r\n" +
                             $"Content-Type: {response.ContentType}\r\n" +
                             $"Content-Length: {response.Body.Length}\r\n" +
                             "Connection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(header), _cts.Token).ConfigureAwait(false);
                await stream.WriteAsync(response.Body, _cts.Token).ConfigureAwait(false);
                await stream.FlushAsync(_cts.Token).ConfigureAwait(false);
            }
            catch
            {
                // A closed client connection must not break the test server.
            }
        }
    }

    private static int FindHeaderEnd(byte[] buffer, int length)
    {
        for (var i = 0; i + 3 < length; i++)
        {
            if (buffer[i] == (byte)'\r' && buffer[i + 1] == (byte)'\n' &&
                buffer[i + 2] == (byte)'\r' && buffer[i + 3] == (byte)'\n')
            {
                return i;
            }
        }

        return -1;
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        try
        {
            await _acceptLoop.ConfigureAwait(false);
        }
        catch
        {
            // Ignore shutdown cancellation.
        }

        _cts.Dispose();
    }
}

internal sealed class FakeWingetClient : IWingetClient
{
    public List<WingetRow> Rows { get; set; } = new();
    public bool IsAvailable { get; set; } = true;
    public string? ExecutablePath => IsAvailable ? "fake-winget.exe" : null;
    public bool ListSucceeds { get; set; } = true;
    public int UpgradeExitCode { get; set; }
    public string UpgradeOutput { get; set; } = "Successfully installed";
    public int UpgradeCalls { get; private set; }
    public List<string> UpgradedPackages { get; } = new();
    /// <summary>Optional async override used by concurrency/pause tests.</summary>
    public Func<string, string, CancellationToken, Task<WingetCommandResult>>? UpgradeHandler { get; set; }
    public int UninstallExitCode { get; set; }
    public string UninstallOutput { get; set; } = "Successfully uninstalled";
    public int UninstallCalls { get; private set; }
    public List<string> UninstalledPackages { get; } = new();

    public Task<string> GetVersionAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(IsAvailable ? "v9.9.9-test" : string.Empty);

    public Task<WingetListResult> ListInstalledAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(IsAvailable && ListSucceeds
            ? new WingetListResult { Success = true, Rows = Rows.ToList() }
            : new WingetListResult { Success = false, Error = "模拟 winget 不可用" });

    public async Task<WingetCommandResult> UpgradeAsync(
        string packageId,
        string version,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        UpgradeCalls++;
        lock (UpgradedPackages)
        {
            UpgradedPackages.Add($"{packageId}@{version}");
        }
        onOutput?.Invoke(UpgradeOutput);
        if (UpgradeHandler is not null)
        {
            return await UpgradeHandler(packageId, version, cancellationToken).ConfigureAwait(false);
        }

        return new WingetCommandResult(UpgradeExitCode, UpgradeOutput, false);
    }

    public Task<WingetCommandResult> UninstallAsync(
        string packageId,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        UninstallCalls++;
        UninstalledPackages.Add(packageId);
        onOutput?.Invoke(UninstallOutput);
        return Task.FromResult(new WingetCommandResult(UninstallExitCode, UninstallOutput, false));
    }
}

internal sealed class FakeOfficialSource : IOfficialUpdateSource
{
    private readonly Func<InstalledApp, OfficialProbeResult?> _probe;

    public FakeOfficialSource(string id, string sourceName, Func<InstalledApp, bool> applies, Func<InstalledApp, OfficialProbeResult?> probe)
    {
        Id = id;
        SourceName = sourceName;
        _probe = probe;
        Applies = applies;
    }

    public Func<InstalledApp, bool> Applies { get; }
    public string Id { get; }
    public string SourceName { get; }
    public bool AppliesTo(InstalledApp app) => Applies(app);
    public Task<OfficialProbeResult?> ProbeAsync(InstalledApp app, CancellationToken cancellationToken = default) => Task.FromResult(_probe(app));
}
