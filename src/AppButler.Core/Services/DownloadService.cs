using System.Buffers;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

public sealed class ChecksumMismatchException : Exception
{
    public ChecksumMismatchException(string expected, string actual)
        : base($"安装包 SHA-256 校验失败（期望 {expected}，实际 {actual}），已中止安装。")
    {
        Expected = expected;
        Actual = actual;
    }

    public string Expected { get; }
    public string Actual { get; }
}

public sealed record DownloadProgress(long BytesReceived, long? TotalBytes, double? Percent);

public sealed record DownloadedFile(
    string FilePath,
    string FileName,
    long Size,
    string Sha256,
    bool ChecksumVerified,
    bool Reused);

/// <summary>Downloads an installer to disk while reporting progress and verifying SHA-256 before use.</summary>
public sealed class DownloadService
{
    private readonly HttpClient _http;

    public DownloadService(HttpClient http)
    {
        _http = http;
    }

    public async Task<DownloadedFile> DownloadAsync(
        string url,
        string destinationDirectory,
        string? expectedSha256,
        string? preferredFileName = null,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, Task>? waitIfPaused = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("下载地址无效，仅支持 http/https 地址。");
        }

        Directory.CreateDirectory(destinationDirectory);
        var normalizedExpected = (expectedSha256 ?? string.Empty).Trim().ToLowerInvariant();
        var fileName = BuildFileName(preferredFileName, uri);
        var finalPath = Path.GetFullPath(Path.Combine(destinationDirectory, fileName));
        EnsureInsideDirectory(finalPath, destinationDirectory);

        if (File.Exists(finalPath))
        {
            var existingHash = await ComputeSha256Async(finalPath, cancellationToken).ConfigureAwait(false);
            if (normalizedExpected.Length > 0 && existingHash.Equals(normalizedExpected, StringComparison.OrdinalIgnoreCase))
            {
                var length = new FileInfo(finalPath).Length;
                progress?.Report(new DownloadProgress(length, length, 100));
                return new DownloadedFile(finalPath, fileName, length, existingHash, true, true);
            }
        }

        var tempPath = Path.Combine(destinationDirectory, $".{fileName}.{Guid.NewGuid():N}.part");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.Clear();
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
            if (waitIfPaused is not null)
            {
                await waitIfPaused(cancellationToken).ConfigureAwait(false);
            }

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"下载失败：服务器返回 HTTP {(int)response.StatusCode}（{response.ReasonPhrase}）。");
            }

            var total = response.Content.Headers.ContentLength;
            if (total is null or <= 0 && response.Headers.TransferEncodingChunked != true)
            {
                total = null;
            }

            long received = 0;
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, useAsync: true))
            {
                var buffer = ArrayPool<byte>.Shared.Rent(131072);
                var stopwatch = Stopwatch.StartNew();
                var lastReport = -1000L;
                try
                {
                    progress?.Report(new DownloadProgress(0, total, total > 0 ? 0 : null));
                    int read;
                    while (true)
                    {
                        if (waitIfPaused is not null)
                        {
                            await waitIfPaused(cancellationToken).ConfigureAwait(false);
                        }

                        read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
                        if (read <= 0)
                        {
                            break;
                        }

                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        hasher.AppendData(buffer, 0, read);
                        received += read;
                        if (stopwatch.ElapsedMilliseconds - lastReport >= 100 || (total.HasValue && received >= total.Value))
                        {
                            lastReport = stopwatch.ElapsedMilliseconds;
                            progress?.Report(new DownloadProgress(
                                received,
                                total,
                                total is > 0 ? Math.Clamp(received * 100.0 / total.Value, 0, 100) : null));
                        }
                    }

                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }

            var actualHash = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
            if (normalizedExpected.Length > 0 && !actualHash.Equals(normalizedExpected, StringComparison.OrdinalIgnoreCase))
            {
                throw new ChecksumMismatchException(normalizedExpected, actualHash);
            }

            File.Move(tempPath, finalPath, overwrite: true);
            progress?.Report(new DownloadProgress(received, total ?? received, 100));
            return new DownloadedFile(finalPath, fileName, received, actualHash, normalizedExpected.Length > 0, false);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    public static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
        using var sha = SHA256.Create();
        var hash = await sha.ComputeHashAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string BuildFileName(string? preferred, Uri uri)
    {
        var raw = !string.IsNullOrWhiteSpace(preferred) ? preferred : Uri.UnescapeDataString(Path.GetFileName(uri.LocalPath));
        if (string.IsNullOrWhiteSpace(raw))
        {
            raw = "installer.exe";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            builder.Append(invalid.Contains(ch) ? '_' : ch);
        }

        var safe = builder.ToString().Trim().TrimEnd('.');
        if (safe.Length > 100)
        {
            var extension = Path.GetExtension(safe);
            safe = safe[..(100 - extension.Length)] + extension;
        }

        return string.IsNullOrWhiteSpace(safe) || safe is "." or ".." ? "installer.exe" : safe;
    }

    private static void EnsureInsideDirectory(string filePath, string directory)
    {
        var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!filePath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("下载文件名无效。");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of a partial download.
        }
    }
}
