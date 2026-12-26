using System.Diagnostics;
using System.Text;

namespace AppButler.Core.Utilities;

public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, bool TimedOut)
{
    public string CombinedOutput
    {
        get
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(StdOut))
            {
                sb.Append(StdOut.TrimEnd());
            }

            if (!string.IsNullOrWhiteSpace(StdErr))
            {
                if (sb.Length > 0)
                {
                    sb.AppendLine();
                }

                sb.Append(StdErr.TrimEnd());
            }

            return sb.ToString();
        }
    }
}

public static class ProcessRunner
{
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        string arguments,
        string? workingDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var gate = new object();

        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            WorkingDirectory = string.IsNullOrEmpty(workingDirectory) ? Environment.CurrentDirectory : workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        if (environment is not null)
        {
            foreach (var pair in environment)
            {
                psi.Environment[pair.Key] = pair.Value;
            }
        }

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

        void AppendLine(StringBuilder target, string? line)
        {
            if (line is null)
            {
                return;
            }

            lock (gate)
            {
                target.AppendLine(line);
            }

            if (onOutput is not null)
            {
                try
                {
                    onOutput(line);
                }
                catch
                {
                    // Logging callbacks must not kill an installer.
                }
            }
        }

        process.OutputDataReceived += (_, e) => AppendLine(stdout, e.Data);
        process.ErrorDataReceived += (_, e) => AppendLine(stderr, e.Data);

        if (!process.Start())
        {
            throw new InvalidOperationException($"无法启动进程：{fileName}");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, cancellationToken);
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            process.WaitForExit();
        }
        catch (OperationCanceledException)
        {
            timedOut = timeoutCts.IsCancellationRequested;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // The process may have exited between the check and the kill.
            }

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
        }

        string outText;
        string errText;
        lock (gate)
        {
            outText = stdout.ToString();
            errText = stderr.ToString();
        }

        var exitCode = timedOut ? -1 : process.HasExited ? process.ExitCode : -1;
        return new ProcessResult(exitCode, outText, errText, timedOut);
    }
}
