namespace AppButler.Core.Models;

public enum UpdateState
{
    Unknown = 0,
    UpToDate = 1,
    Available = 2,
}

public enum InstallMode
{
    DirectDownload = 0,
    WingetFallback = 1,
}

public enum InstallSourceKind
{
    None = 0,
    Official = 1,
    WingetManifest = 2,
    WingetCli = 3,
    CustomWeb = 4,
    SystemUninstaller = 5,
}

public enum UpdateOutcome
{
    Success = 0,
    Warning = 1,
    Failed = 2,
    Cancelled = 3,
}

public enum OperationKind
{
    Update = 0,
    Uninstall = 1,
}
