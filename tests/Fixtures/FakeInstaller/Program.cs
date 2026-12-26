// A harmless stand-in for a vendor installer. It never touches real application files:
// it only writes a version marker inside the directory supplied by the test manifest.
var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
for (var i = 0; i < args.Length; i++)
{
    if (!args[i].StartsWith("--", StringComparison.Ordinal))
    {
        continue;
    }

    var key = args[i][2..];
    var value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "true";
    options[key] = value;
}

if (options.TryGetValue("log", out var logPath) && !string.IsNullOrWhiteSpace(logPath))
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(logPath))!);
    await File.AppendAllTextAsync(logPath, $"{DateTimeOffset.Now:O} FakeInstaller {string.Join(" ", args)}{Environment.NewLine}");
}

if (options.TryGetValue("sleep-ms", out var sleepText) && int.TryParse(sleepText, out var sleepMs) && sleepMs > 0)
{
    await Task.Delay(sleepMs);
}

if (options.TryGetValue("target", out var targetDir) && !string.IsNullOrWhiteSpace(targetDir))
{
    Directory.CreateDirectory(targetDir);
    var version = options.TryGetValue("to", out var to) ? to : "0.0.0";
    var payload = $"installed-version={version}{Environment.NewLine}" +
                  $"installer-args={string.Join(" ", args)}{Environment.NewLine}" +
                  $"installed-at={DateTimeOffset.Now:O}{Environment.NewLine}";
    await File.WriteAllTextAsync(Path.Combine(targetDir, "installed-version.txt"), payload);
}

if (options.TryGetValue("remove-file", out var removeFile) && !string.IsNullOrWhiteSpace(removeFile) && File.Exists(removeFile))
{
    File.Delete(removeFile);
}

return options.TryGetValue("exit-code", out var exitText) && int.TryParse(exitText, out var exitCode) ? exitCode : 0;
