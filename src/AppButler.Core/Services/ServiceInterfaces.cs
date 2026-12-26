using AppButler.Core.Models;

namespace AppButler.Core.Services;

/// <summary>Discovers installed applications. Implemented by the registry scanner and UI test fixtures.</summary>
public interface IAppScanner
{
    Task<List<InstalledApp>> ScanAsync(CancellationToken cancellationToken = default);
}

/// <summary>Checks installed applications against official sources. Implemented by UpdateCheckService and UI test fixtures.</summary>
public interface IUpdateChecker
{
    Task<CheckReport> CheckAsync(
        IReadOnlyList<InstalledApp> apps,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Executes selected updates. Implemented by BatchUpdateRunner and UI test fixtures.</summary>
public interface IUpdateRunner
{
    Task<IReadOnlyList<HistoryRecord>> RunAsync(
        IReadOnlyList<UpdateRequest> requests,
        Action<UpdateProgress>? onProgress = null,
        CancellationToken cancellationToken = default,
        UpdateRunOptions? options = null);
}
