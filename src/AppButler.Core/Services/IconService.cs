using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using AppButler.Core.Models;
using AppButler.Core.Utilities;

namespace AppButler.Core.Services;

/// <summary>Extracts application icons using the native Win32 icon APIs and caches them as PNG files.</summary>
public sealed class IconService
{
    private const int IconSize = 64;
    private readonly string _cacheDir;
    private readonly HashSet<string> _disabled = new(StringComparer.OrdinalIgnoreCase);

    public IconService(string cacheDir)
    {
        _cacheDir = cacheDir;
        Directory.CreateDirectory(_cacheDir);
    }

    public void DisableExtraction() => _disabled.Add("*");

    public string GetOrCreateIcon(InstalledApp app)
    {
        if (_disabled.Contains("*") || string.IsNullOrWhiteSpace(app.Id))
        {
            return string.Empty;
        }

        try
        {
            var candidates = BuildCandidates(app);
            if (candidates.Count == 0)
            {
                return string.Empty;
            }

            var signature = string.Join("|", candidates);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signature))).ToLowerInvariant()[..10];
            var cachePath = Path.Combine(_cacheDir, $"{app.Id}_{hash}.png");
            if (File.Exists(cachePath) && new FileInfo(cachePath).Length > 0)
            {
                return cachePath;
            }

            foreach (var candidate in candidates)
            {
                var (path, index) = ParseLocation(candidate);
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    continue;
                }

                if (ExtractToPng(path, index, cachePath))
                {
                    return cachePath;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"提取应用图标失败（{app.Name}）：{ex.Message}");
        }

        return string.Empty;
    }

    private static List<string> BuildCandidates(InstalledApp app)
    {
        var result = new List<string>();
        void Add(string? value)
        {
            if (!string.IsNullOrWhiteSpace(value) && !result.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(value);
            }
        }

        Add(app.DisplayIcon);

        foreach (var raw in new[] { app.UninstallString, app.QuietUninstallString })
        {
            var (path, _) = ParseLocation(raw);
            if (!string.IsNullOrEmpty(path) &&
                path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFileName(path).Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase))
            {
                Add(path);
            }
        }

        if (!string.IsNullOrWhiteSpace(app.InstallLocation) && Directory.Exists(app.InstallLocation))
        {
            try
            {
                var appName = TextNormalizer.CompactName(app.Name);
                var executables = Directory.EnumerateFiles(app.InstallLocation, "*.exe", SearchOption.TopDirectoryOnly)
                    .Select(path => new FileInfo(path))
                    .Where(f => f.Length > 0)
                    .Where(f => !IsHelperExecutable(f.Name))
                    .OrderByDescending(f =>
                    {
                        var stem = TextNormalizer.Compact(Path.GetFileNameWithoutExtension(f.Name));
                        var score = appName.Length >= 3 && (stem == appName || appName.Contains(stem) || stem.Contains(appName)) ? 100 : 0;
                        if (appName.Length >= 3 && stem.StartsWith(appName[..Math.Min(4, appName.Length)], StringComparison.Ordinal))
                        {
                            score += 20;
                        }

                        return score * 10_000_000L + f.Length;
                    })
                    .Select(f => f.FullName)
                    .Take(3);

                foreach (var exePath in executables)
                {
                    Add(exePath);
                }
            }
            catch
            {
                // Inaccessible install folders are simply skipped.
            }
        }

        return result;
    }

    private static bool IsHelperExecutable(string fileName)
    {
        var lower = fileName.ToLowerInvariant();
        return lower.Contains("unins") || lower.Contains("uninstall") || lower.Contains("setup") ||
               lower.Contains("update") || lower.Contains("crash") || lower.Contains("helper") ||
               lower.Contains("reporter") || lower.Contains("service") || lower.Contains("repair") ||
               lower.StartsWith("vcredist") || lower.StartsWith("vc_redist");
    }

    internal static (string Path, int Index) ParseLocation(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (string.Empty, 0);
        }

        var text = raw.Trim();
        var comma = text.LastIndexOf(',');
        var index = 0;
        if (comma > 0 && int.TryParse(text[(comma + 1)..].Trim(), out var parsed))
        {
            index = parsed;
            text = text[..comma];
        }

        text = Environment.ExpandEnvironmentVariables(text.Trim().Trim('"').TrimStart('@'));
        return (text, index);
    }

    private static bool ExtractToPng(string path, int index, string outputPath)
    {
        if (path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var fileIcon = new Icon(path, IconSize, IconSize);
                SaveBitmap(fileIcon.ToBitmap(), outputPath);
                return true;
            }
            catch
            {
                try
                {
                    using var fileIcon = new Icon(path);
                    SaveBitmap(fileIcon.ToBitmap(), outputPath);
                    return true;
                }
                catch
                {
                    // Fall through to the shell icon APIs.
                }
            }
        }

        var handles = new IntPtr[1];
        var ids = new uint[1];
        var extracted = PrivateExtractIcons(path, index, IconSize, IconSize, handles, ids, 1, 0);
        if (extracted > 0 && handles[0] != IntPtr.Zero)
        {
            try
            {
                using var icon = Icon.FromHandle(handles[0]);
                SaveBitmap(icon.ToBitmap(), outputPath);
                return true;
            }
            finally
            {
                DestroyIcon(handles[0]);
            }
        }

        var info = new ShFileInfo();
        var result = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiLargeIcon);
        if (result != IntPtr.Zero && info.hIcon != IntPtr.Zero)
        {
            try
            {
                using var icon = Icon.FromHandle(info.hIcon);
                SaveBitmap(icon.ToBitmap(), outputPath);
                return true;
            }
            finally
            {
                DestroyIcon(info.hIcon);
            }
        }

        return false;
    }

    private static void SaveBitmap(Bitmap bitmap, string outputPath)
    {
        using (bitmap)
        {
            var temp = outputPath + ".tmp-" + Guid.NewGuid().ToString("N");
            bitmap.Save(temp, ImageFormat.Png);
            File.Move(temp, outputPath, overwrite: true);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(
        string szFileName,
        int nIconIndex,
        int cxIcon,
        int cyIcon,
        IntPtr[] phicon,
        uint[] piconid,
        uint nIcons,
        uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref ShFileInfo psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }
}
