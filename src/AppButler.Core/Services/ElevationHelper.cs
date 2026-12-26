using System.Security.Principal;

namespace AppButler.Core.Services;

public static class ElevationHelper
{
    public const string AllowNonElevatedEnvironmentVariable = "APPBUTLER_ALLOW_NON_ELEVATED_UPDATES";

    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Release builds run elevated via the application manifest. The override exists for test fixtures only.</summary>
    public static bool CanInstallUpdates =>
        IsAdministrator() ||
        Environment.GetEnvironmentVariable(AllowNonElevatedEnvironmentVariable) == "1";
}
