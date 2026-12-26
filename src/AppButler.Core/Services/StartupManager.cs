using System.Diagnostics;
using System.Text;
using Microsoft.Win32;

namespace AppButler.Core.Services;

/// <summary>
/// Manages the "start with Windows" option. Because AppButler runs elevated to perform silent installs,
/// it registers a per-user logon scheduled task with highest privileges instead of a Run entry:
/// this starts the app at logon without showing another UAC prompt.
/// </summary>
public static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AppButler";
    private const string TaskName = "AppButler";

    public static bool IsEnabled()
    {
        try
        {
            return RunSchtasks($"/Query /TN \"{TaskName}\"", TimeSpan.FromSeconds(10)).ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(bool enabled, string executablePath)
    {
        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            {
                throw new InvalidOperationException("无法找到应用管家可执行文件。");
            }

            // Escape the inner quotes for schtasks' /TR argument:
            // /TR "\"C:\...\AppButler.exe\" --minimized"
            var taskRun = "\\\"" + executablePath + "\\\" --minimized";
            var result = RunSchtasks(
                $"/Create /TN \"{TaskName}\" /TR \"{taskRun}\" /SC ONLOGON /RL HIGHEST /F",
                TimeSpan.FromSeconds(20));
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException($"无法创建登录启动任务（退出码 {result.ExitCode}），请确认应用管家以管理员身份运行。");
            }

            RemoveLegacyRunEntry();
        }
        else
        {
            if (IsEnabled())
            {
                var result = RunSchtasks($"/Delete /TN \"{TaskName}\" /F", TimeSpan.FromSeconds(20));
                if (result.ExitCode != 0)
                {
                    throw new InvalidOperationException($"无法移除登录启动任务（退出码 {result.ExitCode}），请确认应用管家以管理员身份运行。");
                }
            }

            RemoveLegacyRunEntry();
        }
    }

    private static void RemoveLegacyRunEntry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch
        {
            // A leftover Run value from very old builds should not fail task management.
        }
    }

    private static (int ExitCode, string Error) RunSchtasks(string arguments, TimeSpan timeout)
    {
        var schtasks = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
        var psi = new ProcessStartInfo
        {
            FileName = schtasks,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动任务计划程序。");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit((int)timeout.TotalMilliseconds))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Ignore cleanup races.
            }

            return (-1, "任务计划程序响应超时。");
        }

        var message = string.Join(" ", new[] { stderr, stdout }
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim()));
        if (message.Length > 300)
        {
            message = message[..300] + "…";
        }

        return (process.ExitCode, message);
    }
}
