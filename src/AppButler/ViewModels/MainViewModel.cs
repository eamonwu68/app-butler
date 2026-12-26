using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using AppButler.Core.Models;
using AppButler.Core.Services;
using AppButler.Core.Utilities;
using Microsoft.Win32;

namespace AppButler.ViewModels;

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error,
}

public sealed class MainViewModel : ObservableObject
{
    private readonly AppPaths _paths;
    private readonly SettingsStore _settingsStore;
    private readonly StateStore _stateStore;
    private readonly HistoryStore _historyStore;
    private readonly IAppScanner _scanner;
    private readonly IUpdateChecker _checkService;
    private readonly IUpdateRunner _updateRunner;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _checkTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly CultureInfo _zhCulture = CultureInfo.GetCultureInfo("zh-CN");

    private List<InstalledApp> _cachedApps = new();
    private List<AppItemViewModel> _allApps = new();
    private List<HistoryItemViewModel> _allHistory = new();
    private DateTimeOffset? _lastCheckTime;
    private bool _initialized;
    private bool _isChecking;
    private bool _isApplying;
    private string _checkStatus = string.Empty;
    private string _appFilter = "All";
    private string _historyFilter = "All";
    private string _searchText = string.Empty;
    private AppItemViewModel? _selectedApp;
    private HistoryItemViewModel? _selectedHistory;
    private string _currentNav = "Dashboard";
    private string _pageTitle = "概览";
    private string _pageSubtitle = "今天也保持从容，更新交给应用管家";
    private string _wingetStatusText = "尚未检查";
    private string _batchStatusText = string.Empty;
    private string _batchProgressText = string.Empty;
    private double _batchProgressValue;
    private string _lastBatchSummary = string.Empty;
    private string _toastText = string.Empty;
    private string _toastGlyph = "\uE946";
    private string _toastBackground = "#14231E";
    private bool _isToastVisible;

    public MainViewModel(
        AppPaths paths,
        SettingsStore settingsStore,
        StateStore stateStore,
        HistoryStore historyStore,
        IAppScanner scanner,
        IUpdateChecker checkService,
        IUpdateRunner updateRunner)
    {
        _paths = paths;
        _settingsStore = settingsStore;
        _stateStore = stateStore;
        _historyStore = historyStore;
        _scanner = scanner;
        _checkService = checkService;
        _updateRunner = updateRunner;
        _settings = _settingsStore.Load();
        try
        {
            _settings.StartWithWindows = StartupManager.IsEnabled();
        }
        catch (Exception ex)
        {
            Log.Warn("读取开机启动设置失败：" + ex.Message);
        }

        IsElevated = ElevationHelper.IsAdministrator();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.8) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            IsToastVisible = false;
        };
        _checkTimer = new DispatcherTimer();
        _checkTimer.Tick += OnCheckTimerTick;

        InitializeCommands();
        _historyStore.Changed += OnHistoryStoreChanged;
        RefreshHistoryInternal();
    }

    // ── Collections ─────────────────────────────────────────────────────────────
    public ObservableCollection<AppItemViewModel> Apps { get; } = new();
    public ObservableCollection<UpdateItemViewModel> UpdateItems { get; } = new();
    public ObservableCollection<UpdateItemViewModel> DashboardUpdates { get; } = new();
    public ObservableCollection<HistoryItemViewModel> HistoryItems { get; } = new();
    public ObservableCollection<HistoryItemViewModel> RecentHistory { get; } = new();

    // ── Commands ────────────────────────────────────────────────────────────────
    public RelayCommand NavigateCommand { get; private set; } = null!;
    public AsyncRelayCommand CheckUpdatesCommand { get; private set; } = null!;
    public RelayCommand SelectAllCommand { get; private set; } = null!;
    public AsyncRelayCommand UpdateSelectedCommand { get; private set; } = null!;
    public AsyncRelayCommand CheckSelectedAppCommand { get; private set; } = null!;
    public RelayCommand CloseAppDrawerCommand { get; private set; } = null!;
    public RelayCommand CloseHistoryDrawerCommand { get; private set; } = null!;
    public RelayCommand OpenDataFolderCommand { get; private set; } = null!;
    public RelayCommand OpenInstallFolderCommand { get; private set; } = null!;
    public RelayCommand CopyInstallPathCommand { get; private set; } = null!;
    public RelayCommand OpenUrlCommand { get; private set; } = null!;
    public RelayCommand ExportHistoryCommand { get; private set; } = null!;
    public RelayCommand CopyHistoryLogCommand { get; private set; } = null!;

    private void InitializeCommands()
    {
        NavigateCommand = new RelayCommand(parameter => Navigate(parameter as string));
        CheckUpdatesCommand = new AsyncRelayCommand(() => CheckUpdatesAsync(true), () => IsIdle, OnCommandError);
        SelectAllCommand = new RelayCommand(ToggleSelectAll, () => !IsChecking && !IsApplying && UpdateItems.Count > 0);
        UpdateSelectedCommand = new AsyncRelayCommand(UpdateSelectedAsync, CanUpdateSelected, OnCommandError);
        CheckSelectedAppCommand = new AsyncRelayCommand(CheckSelectedAppAsync, () => IsIdle && SelectedApp is not null, OnCommandError);
        CloseAppDrawerCommand = new RelayCommand(() => SelectedApp = null);
        CloseHistoryDrawerCommand = new RelayCommand(() => SelectedHistory = null);
        OpenDataFolderCommand = new RelayCommand(OpenDataFolder);
        OpenInstallFolderCommand = new RelayCommand(OpenSelectedAppFolder, () => SelectedApp?.CanOpenInstallFolder == true);
        CopyInstallPathCommand = new RelayCommand(CopySelectedAppPath, () => SelectedApp is not null);
        OpenUrlCommand = new RelayCommand(parameter => OpenUrl(parameter as string));
        ExportHistoryCommand = new RelayCommand(ExportHistory, () => _allHistory.Count > 0);
        CopyHistoryLogCommand = new RelayCommand(CopySelectedHistoryLog, () => SelectedHistory is not null);
    }

    // ── Navigation ──────────────────────────────────────────────────────────────
    public string CurrentNav
    {
        get => _currentNav;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && value != _currentNav)
            {
                Navigate(value);
            }
        }
    }

    private void SetCurrentNav(string key)
    {
        if (SetProperty(ref _currentNav, key, nameof(CurrentNav)))
        {
            OnPropertiesChanged(nameof(IsDashboardPage), nameof(IsAppsPage), nameof(IsUpdatesPage),
                nameof(IsHistoryPage), nameof(IsSettingsPage));
        }
    }

    public bool IsDashboardPage => CurrentNav == "Dashboard";
    public bool IsAppsPage => CurrentNav == "Apps";
    public bool IsUpdatesPage => CurrentNav == "Updates";
    public bool IsHistoryPage => CurrentNav == "History";
    public bool IsSettingsPage => CurrentNav == "Settings";
    public string PageTitle { get => _pageTitle; private set => SetProperty(ref _pageTitle, value); }
    public string PageSubtitle { get => _pageSubtitle; private set => SetProperty(ref _pageSubtitle, value); }

    public void Navigate(string? key)
    {
        key = key switch
        {
            "Apps" or "Updates" or "History" or "Settings" or "Dashboard" => key,
            _ => "Dashboard",
        };
        if (IsApplying && key != CurrentNav)
        {
            ShowToast("更新正在进行中，完成的进度会保留在当前页面。", ToastKind.Info);
            OnPropertyChanged(nameof(CurrentNav));
            return;
        }

        SelectedApp = null;
        SelectedHistory = null;
        SetCurrentNav(key);
        (PageTitle, PageSubtitle) = key switch
        {
            "Apps" => ("我的应用", "已发现的 Win32 桌面应用与版本状态"),
            "Updates" => ("可用更新", "只升级你确认的应用，其余保持原样"),
            "History" => ("更新记录", "每一次下载、校验与安装都有迹可循"),
            "Settings" => ("设置", "检查节奏、启动方式与数据位置"),
            _ => ("概览", "今天也保持从容，更新交给应用管家"),
        };
    }

    // ── Run state ───────────────────────────────────────────────────────────────
    public bool IsChecking
    {
        get => _isChecking;
        private set
        {
            if (SetProperty(ref _isChecking, value))
            {
                OnPropertiesChanged(nameof(IsIdle), nameof(CheckButtonLabel), nameof(HeroTitle), nameof(HeroSubtitle));
                NotifyCommandStates();
            }
        }
    }

    public bool IsApplying
    {
        get => _isApplying;
        private set
        {
            if (SetProperty(ref _isApplying, value))
            {
                OnPropertiesChanged(nameof(IsIdle), nameof(UpdateButtonLabel), nameof(CheckButtonLabel), nameof(IsApplyOverlayVisible));
                NotifyCommandStates();
            }
        }
    }

    public bool IsIdle => !IsChecking && !IsApplying;
    public bool IsApplyOverlayVisible => IsApplying;
    public string CheckStatus { get => _checkStatus; private set => SetProperty(ref _checkStatus, value); }
    public string CheckButtonLabel => IsChecking ? "正在检查…" : "检查更新";
    public string WingetStatusText { get => _wingetStatusText; private set => SetProperty(ref _wingetStatusText, value); }
    public string SourceHealthText => "Winget 官方清单 + 4 个官网直连源";
    public string AppVersion => AppInfo.Version;
    public string DataDirectory => _paths.DataDir;
    public bool IsElevated { get; }
    public string ElevationText => IsElevated
        ? "已获得管理员权限，可直接完成下载、校验与静默安装。"
        : "当前以普通权限运行；正式版启动时会请求一次 UAC 授权，以便静默安装更新。";
    public string ElevationGlyph => IsElevated ? "\uE73E" : "\uE7BA";
    public string ElevationForeground => IsElevated ? "#0B8F5C" : "#B45309";
    public string ElevationBackground => IsElevated ? "#E4F7EE" : "#FFF4DE";

    public void ShowToast(string message, ToastKind kind = ToastKind.Info)
    {
        ToastText = message;
        (ToastGlyph, ToastBackground) = kind switch
        {
            ToastKind.Success => ("\uE73E", "#0D3E2F"),
            ToastKind.Warning => ("\uE7BA", "#6F4612"),
            ToastKind.Error => ("\uE783", "#7A2626"),
            _ => ("\uE946", "#14231E"),
        };
        IsToastVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    public string ToastText { get => _toastText; private set => SetProperty(ref _toastText, value); }
    public string ToastGlyph { get => _toastGlyph; private set => SetProperty(ref _toastGlyph, value); }
    public string ToastBackground { get => _toastBackground; private set => SetProperty(ref _toastBackground, value); }

    public bool IsToastVisible
    {
        get => _isToastVisible;
        private set => SetProperty(ref _isToastVisible, value);
    }

    // ── Header / overview metrics ────────────────────────────────────────────────
    public int TotalCount => _allApps.Count;
    public int AvailableCount => _allApps.Count(a => a.HasUpdate);
    public int UpToDateCount => _allApps.Count(a => a.Model.UpdateState == UpdateState.UpToDate);
    public int UnknownCount => _allApps.Count(a => a.Model.UpdateState == UpdateState.Unknown);
    public int UpdateCount => AvailableCount;
    public int ScanCoverageCount => AvailableCount + UpToDateCount;
    public bool HasUpdateCount => AvailableCount > 0;
    public string CoverageText => TotalCount == 0 ? "等待首次扫描" : $"已核对 {ScanCoverageCount} / {TotalCount} 个应用";
    public string HeroBadgeText => _settings.AutoCheckOnLaunch ? "自动检查已开启" : "手动检查模式";

    public string HeroTitle
    {
        get
        {
            if (IsChecking && TotalCount == 0)
            {
                return "正在扫描本机应用…";
            }

            return AvailableCount > 0 ? $"发现 {AvailableCount} 个可用更新。" : "你的软件，\n都在最新版。";
        }
    }

    public string HeroSubtitle
    {
        get
        {
            if (IsChecking)
            {
                return string.IsNullOrWhiteSpace(CheckStatus) ? "正在核对本机应用与官方更新源…" : CheckStatus;
            }

            if (AvailableCount > 0)
            {
                return "已从官网直连与 Winget 官方清单核对版本。勾选想升级的应用，其余交给应用管家。";
            }

            if (TotalCount == 0)
            {
                return "应用管家会自动发现本机应用，并核对官方更新源的最新版本。";
            }

            return $"已核对 {ScanCoverageCount} 个应用的版本；暂未发现需要处理的更新。";
        }
    }

    public string LastCheckText => _lastCheckTime is null
        ? "尚未检查过更新"
        : $"上次检查：{_lastCheckTime.Value.ToLocalTime():yyyy-MM-dd HH:mm}";

    public string LastCheckShortText
    {
        get
        {
            if (_lastCheckTime is null)
            {
                return "尚未检查";
            }

            var local = _lastCheckTime.Value.ToLocalTime();
            return local.Date == DateTime.Today ? $"今天 {local:HH:mm} 已检查" : $"{local:MM-dd HH:mm} 已检查";
        }
    }

    // ── Apps page ───────────────────────────────────────────────────────────────
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                RebuildVisibleApps();
            }
        }
    }

    public string AppFilter
    {
        get => _appFilter;
        set
        {
            if (SetProperty(ref _appFilter, string.IsNullOrWhiteSpace(value) ? "All" : value))
            {
                RebuildVisibleApps();
            }
        }
    }

    public string AllFilterLabel => $"全部 {TotalCount}";
    public string AvailableFilterLabel => $"可更新 {AvailableCount}";
    public string UpToDateFilterLabel => $"已是最新 {UpToDateCount}";
    public string UnknownFilterLabel => $"暂无来源 {UnknownCount}";
    public string FilteredAppsCountLabel => $"显示 {Apps.Count} / {TotalCount} 个应用";
    public bool VisibleAppsEmpty => Apps.Count == 0;
    public bool AllAppsEmpty => TotalCount == 0;

    public AppItemViewModel? SelectedApp
    {
        get => _selectedApp;
        set
        {
            if (SetProperty(ref _selectedApp, value))
            {
                OnPropertiesChanged(nameof(HasSelectedApp));
                NotifyCommandStates();
            }
        }
    }

    public bool HasSelectedApp => SelectedApp is not null;

    // ── Updates page ─────────────────────────────────────────────────────────────
    public bool HasUpdates => UpdateItems.Count > 0;
    public bool NoUpdates => UpdateItems.Count == 0;
    public bool HasDashboardUpdates => DashboardUpdates.Count > 0;
    public bool NoDashboardUpdates => DashboardUpdates.Count == 0;
    public bool HasMoreDashboardUpdates => UpdateItems.Count > DashboardUpdates.Count;
    public string DashboardMoreLabel => HasMoreDashboardUpdates ? $"还有 {UpdateItems.Count - DashboardUpdates.Count} 项，前往「可更新」查看全部" : string.Empty;
    public int SelectedUpdateCount => UpdateItems.Count(i => i.IsSelected);
    public bool AreAllUpdatesSelected => UpdateItems.Count > 0 && UpdateItems.All(i => i.IsSelected);
    public string SelectAllLabel => AreAllUpdatesSelected ? "取消全选" : "全选";
    public string SelectionSummary => UpdateItems.Count == 0
        ? "暂无可用更新"
        : $"已选择 {SelectedUpdateCount} / {UpdateItems.Count} 项";
    public string UpdateButtonLabel => IsApplying ? "更新进行中…" : SelectedUpdateCount > 0 ? $"更新所选（{SelectedUpdateCount}）" : "更新所选";
    public string BatchStatusText { get => _batchStatusText; private set => SetProperty(ref _batchStatusText, value); }
    public string BatchProgressText { get => _batchProgressText; private set => SetProperty(ref _batchProgressText, value); }
    public double BatchProgressValue { get => _batchProgressValue; private set => SetProperty(ref _batchProgressValue, value); }
    public string LastBatchSummary { get => _lastBatchSummary; private set { if (SetProperty(ref _lastBatchSummary, value)) { OnPropertyChanged(nameof(HasLastBatchSummary)); } } }
    public bool HasLastBatchSummary => !string.IsNullOrWhiteSpace(LastBatchSummary);

    // ── History page ─────────────────────────────────────────────────────────────
    public string HistoryFilter
    {
        get => _historyFilter;
        set
        {
            if (SetProperty(ref _historyFilter, string.IsNullOrWhiteSpace(value) ? "All" : value))
            {
                ApplyHistoryFilter();
            }
        }
    }

    public int HistorySuccessCount => _allHistory.Count(h => h.Model.Outcome is UpdateOutcome.Success or UpdateOutcome.Warning);
    public int HistoryFailedCount => _allHistory.Count(h => h.Model.Outcome == UpdateOutcome.Failed);
    public int HistoryCancelledCount => _allHistory.Count(h => h.Model.Outcome == UpdateOutcome.Cancelled);
    public string HistoryAllLabel => $"全部 {_allHistory.Count}";
    public string HistorySuccessLabel => $"成功 {HistorySuccessCount}";
    public string HistoryFailedLabel => $"失败 {HistoryFailedCount}";
    public string HistoryCancelledLabel => $"已取消 {HistoryCancelledCount}";
    public bool HasAnyHistory => _allHistory.Count > 0;
    public bool NoHistoryVisible => HistoryItems.Count == 0;
    public bool HasRecentHistory => RecentHistory.Count > 0;
    public bool NoRecentHistory => RecentHistory.Count == 0;

    public HistoryItemViewModel? SelectedHistory
    {
        get => _selectedHistory;
        set
        {
            if (SetProperty(ref _selectedHistory, value))
            {
                OnPropertiesChanged(nameof(HasSelectedHistory));
                NotifyCommandStates();
            }
        }
    }

    public bool HasSelectedHistory => SelectedHistory is not null;

    // ── Settings ────────────────────────────────────────────────────────────────
    public bool AutoCheckOnLaunch
    {
        get => _settings.AutoCheckOnLaunch;
        set
        {
            if (_settings.AutoCheckOnLaunch == value)
            {
                return;
            }

            _settings.AutoCheckOnLaunch = value;
            SaveSettings();
            OnPropertiesChanged(nameof(AutoCheckOnLaunch), nameof(AutoCheckSummary), nameof(HeroBadgeText));
        }
    }

    public string AutoCheckSummary => _settings.AutoCheckOnLaunch
        ? "应用启动后会立刻扫描本机应用并检查一次更新。"
        : "应用启动后只扫描本机应用，联网检查由你手动触发。";

    public int CheckIntervalHours
    {
        get => _settings.CheckIntervalHours;
        set
        {
            if (value is not (0 or 1 or 6 or 12 or 24) || _settings.CheckIntervalHours == value)
            {
                return;
            }

            _settings.CheckIntervalHours = value;
            SaveSettings();
            RestartCheckTimer();
            OnPropertiesChanged(nameof(CheckIntervalHours), nameof(CheckIntervalSummary));
        }
    }

    public string CheckIntervalSummary => _settings.CheckIntervalHours == 0
        ? "仅手动检查"
        : $"每 {_settings.CheckIntervalHours} 小时自动检查一次";

    public bool MinimizeToTray
    {
        get => _settings.MinimizeToTray;
        set
        {
            if (_settings.MinimizeToTray == value)
            {
                return;
            }

            _settings.MinimizeToTray = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set
        {
            if (_settings.StartWithWindows == value)
            {
                return;
            }

            try
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                {
                    throw new InvalidOperationException("无法确定应用管家可执行文件的位置。");
                }

                StartupManager.SetEnabled(value, exe);
                _settings.StartWithWindows = value;
                SaveSettings();
                OnPropertyChanged();
                ShowToast(value ? "已开启开机启动，登录 Windows 后会在托盘静默运行。" : "已关闭开机启动。", ToastKind.Success);
            }
            catch (Exception ex)
            {
                Log.Error("修改开机启动失败", ex);
                ShowToast("无法修改开机启动：" + ex.Message, ToastKind.Error);
                OnPropertyChanged();
            }
        }
    }

    // ── Initialization / scanning ───────────────────────────────────────────────
    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        try
        {
            var cached = _stateStore.Load();
            _cachedApps = cached.Apps ?? new List<InstalledApp>();
            _lastCheckTime = cached.LastCheckTime;
            if (_cachedApps.Count > 0)
            {
                ApplyApps(_cachedApps.ToList());
            }

            OnPropertiesChanged(nameof(LastCheckText), nameof(LastCheckShortText), nameof(HeroTitle), nameof(HeroSubtitle));

            if (_settings.AutoCheckOnLaunch)
            {
                await CheckUpdatesAsync(manual: false, silentToast: true);
            }
            else
            {
                await ScanOnlyAsync();
            }
        }
        catch (Exception ex)
        {
            Log.Error("初始化失败", ex);
            ShowToast("初始化失败：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            RestartCheckTimer();
        }
    }

    private async Task ScanOnlyAsync()
    {
        if (IsChecking || IsApplying)
        {
            return;
        }

        IsChecking = true;
        CheckStatus = "正在扫描本机应用…";
        try
        {
            var installed = await _scanner.ScanAsync();
            MergeCachedResults(installed);
            _cachedApps = installed.ToList();
            _stateStore.Save(new PersistedState { LastCheckTime = _lastCheckTime, Apps = installed });
            ApplyApps(installed);
            OnPropertiesChanged(nameof(LastCheckText), nameof(LastCheckShortText));
        }
        catch (Exception ex)
        {
            Log.Error("扫描本机应用失败", ex);
            ShowToast("扫描本机应用失败：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            IsChecking = false;
            CheckStatus = string.Empty;
        }
    }

    public async Task CheckUpdatesAsync(bool manual = true, bool silentToast = false)
    {
        if (IsChecking || IsApplying)
        {
            return;
        }

        IsChecking = true;
        CheckStatus = "正在扫描本机应用…";
        try
        {
            var installed = await _scanner.ScanAsync();
            MergeCachedResults(installed);
            ApplyApps(installed);
            CheckStatus = "正在读取 winget 官方清单…";
            var progress = new ActionProgress<string>(message => OnUi(() =>
            {
                if (IsChecking)
                {
                    CheckStatus = message;
                }
            }));
            var report = await _checkService.CheckAsync(installed, progress);
            _lastCheckTime = report.CheckedAt;
            _cachedApps = installed.ToList();
            _stateStore.Save(new PersistedState { LastCheckTime = _lastCheckTime, Apps = installed });
            WingetStatusText = report.WingetStatus;
            ApplyApps(installed);
            OnPropertiesChanged(nameof(LastCheckText), nameof(LastCheckShortText));

            if (!silentToast)
            {
                if (report.AvailableCount > 0)
                {
                    ShowToast($"检查完成，发现 {report.AvailableCount} 个可用更新。", ToastKind.Success);
                }
                else
                {
                    ShowToast("检查完成，暂时没有发现可用更新。", ToastKind.Success);
                }
            }
            else if (report.AvailableCount > 0 && _initialized)
            {
                // Background checks surface their result through the sidebar badge and hero.
                Log.Info($"后台检查完成：发现 {report.AvailableCount} 个可用更新。");
            }
        }
        catch (Exception ex)
        {
            Log.Error("检查更新失败", ex);
            ShowToast("检查更新失败：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            IsChecking = false;
            CheckStatus = string.Empty;
        }
    }

    private void MergeCachedResults(List<InstalledApp> installed)
    {
        if (_cachedApps.Count == 0)
        {
            return;
        }

        var cachedById = _cachedApps
            .GroupBy(a => a.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var app in installed)
        {
            if (!cachedById.TryGetValue(app.Id, out var cached) ||
                !VersionComparer.SameVersion(app.InstalledVersion, cached.InstalledVersion))
            {
                continue;
            }

            app.UpdateState = cached.UpdateState;
            app.LatestVersion = cached.LatestVersion;
            app.WingetId = cached.WingetId;
            app.SourceName = cached.SourceName;
            app.SourceKind = cached.SourceKind;
            app.ReleaseNotesUrl = cached.ReleaseNotesUrl;
            app.UpdatePlan = cached.UpdatePlan;
            app.UpdateError = cached.UpdateError;
        }
    }

    private void ApplyApps(List<InstalledApp> models)
    {
        var sorted = models
            .OrderByDescending(a => a.HasUpdate)
            .ThenBy(a => a.Name, StringComparer.Create(_zhCulture, ignoreCase: true))
            .ThenBy(a => a.InstalledVersion, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var hasBeenChecked = _lastCheckTime.HasValue || _cachedApps.Any(a => a.UpdateState != UpdateState.Unknown);
        _allApps = sorted.Select(a => new AppItemViewModel(a, hasBeenChecked)).ToList();
        SelectedApp = null;
        RebuildVisibleApps();
        RaiseAppMetrics();
        RebuildUpdateItems();
    }

    private void RaiseAppMetrics()
    {
        OnPropertiesChanged(nameof(TotalCount), nameof(AvailableCount), nameof(UpToDateCount), nameof(UnknownCount),
            nameof(UpdateCount), nameof(ScanCoverageCount), nameof(HasUpdateCount), nameof(CoverageText),
            nameof(AllFilterLabel), nameof(AvailableFilterLabel), nameof(UpToDateFilterLabel), nameof(UnknownFilterLabel),
            nameof(AllAppsEmpty), nameof(HeroTitle), nameof(HeroSubtitle), nameof(FilteredAppsCountLabel));
    }

    private void RebuildVisibleApps()
    {
        IEnumerable<AppItemViewModel> query = _allApps;
        query = AppFilter switch
        {
            "Available" => query.Where(a => a.Model.UpdateState == UpdateState.Available),
            "UpToDate" => query.Where(a => a.Model.UpdateState == UpdateState.UpToDate),
            "Unknown" => query.Where(a => a.Model.UpdateState == UpdateState.Unknown),
            _ => query,
        };
        var search = SearchText.Trim();
        if (search.Length > 0)
        {
            query = query.Where(a =>
                a.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                a.PublisherDisplay.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                a.InstalledVersionDisplay.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                (a.Model.WingetId?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        Apps.Clear();
        foreach (var app in query)
        {
            Apps.Add(app);
        }

        OnPropertiesChanged(nameof(VisibleAppsEmpty), nameof(FilteredAppsCountLabel), nameof(AllAppsEmpty));
    }

    private void RebuildUpdateItems()
    {
        foreach (var old in UpdateItems)
        {
            old.SelectionChanged -= OnUpdateSelectionChanged;
        }

        UpdateItems.Clear();
        DashboardUpdates.Clear();
        foreach (var app in _allApps.Where(a => a.HasUpdate)
                     .OrderBy(a => a.Name, StringComparer.Create(_zhCulture, ignoreCase: true)))
        {
            var item = new UpdateItemViewModel(app);
            item.SelectionChanged += OnUpdateSelectionChanged;
            UpdateItems.Add(item);
        }
        foreach (var item in UpdateItems.Take(4))
        {
            DashboardUpdates.Add(item);
        }

        OnUpdateSelectionChanged();
        OnPropertiesChanged(nameof(HasUpdates), nameof(NoUpdates), nameof(HasDashboardUpdates),
            nameof(NoDashboardUpdates), nameof(HasMoreDashboardUpdates), nameof(DashboardMoreLabel));
    }

    private void OnUpdateSelectionChanged()
    {
        OnPropertiesChanged(nameof(SelectedUpdateCount), nameof(AreAllUpdatesSelected), nameof(SelectAllLabel),
            nameof(SelectionSummary), nameof(UpdateButtonLabel));
        NotifyCommandStates();
    }

    private void ToggleSelectAll()
    {
        var selectAll = !AreAllUpdatesSelected;
        foreach (var item in UpdateItems)
        {
            item.IsSelected = selectAll;
        }
    }

    private bool CanUpdateSelected() => !IsApplying && !IsChecking && SelectedUpdateCount > 0;

    // ── Update execution ────────────────────────────────────────────────────────
    private async Task UpdateSelectedAsync()
    {
        if (IsApplying)
        {
            return;
        }

        if (IsChecking)
        {
            ShowToast("正在检查更新，请等检查结束再开始升级。", ToastKind.Info);
            return;
        }

        var selected = UpdateItems.Where(i => i.IsSelected && i.State == UpdateItemState.Pending).ToList();
        if (selected.Count == 0)
        {
            ShowToast("请先勾选要更新的应用。", ToastKind.Info);
            return;
        }

        if (!ElevationHelper.CanInstallUpdates)
        {
            ShowToast("静默安装需要管理员权限。请退出应用管家，右键选择「以管理员身份运行」后重试。", ToastKind.Error);
            return;
        }

        IsApplying = true;
        LastBatchSummary = string.Empty;
        SelectedApp = null;
        foreach (var item in selected)
        {
            item.BeginBatch();
        }

        BatchProgressValue = 2;
        BatchProgressText = $"已处理 0 / {selected.Count}";
        BatchStatusText = "正在准备更新方案…";
        var requests = selected.Select((item, index) => new UpdateRequest(index, item.Model)).ToList();
        var records = new List<HistoryRecord>();

        var progress = new ActionProgress<UpdateProgress>(update => OnUi(() =>
        {
            if (update.Index < 0 || update.Index >= selected.Count)
            {
                return;
            }

            var item = selected[update.Index];
            item.ApplyProgress(update);
            var finished = selected.Count(i => i.IsFinished);
            var currentWeight = item.State switch
            {
                UpdateItemState.Preparing => 8,
                UpdateItemState.Downloading => Math.Clamp((update.Percent ?? 30) * 0.62, 8, 62),
                UpdateItemState.Installing => 82,
                _ when item.IsFinished => 100,
                _ => 0,
            };
            BatchProgressValue = Math.Clamp((finished * 100 + (item.IsFinished ? 0 : currentWeight)) / selected.Count, 0, 100);
            BatchStatusText = $"{item.Name} · {item.ProgressText}";
            BatchProgressText = $"已处理 {finished} / {selected.Count}";
        }));

        try
        {
            var results = await _updateRunner.RunAsync(requests, update => progress.Report(update));
            records.AddRange(results);
            for (var i = 0; i < records.Count && i < selected.Count; i++)
            {
                selected[i].ApplyResult(records[i]);
            }

            RefreshHistoryInternal();
            BatchProgressValue = 100;
            BatchProgressText = $"已处理 {selected.Count} / {selected.Count}";
            var success = records.Count(r => r.Outcome is UpdateOutcome.Success or UpdateOutcome.Warning);
            var failed = records.Count(r => r.Outcome == UpdateOutcome.Failed);
            var cancelled = records.Count(r => r.Outcome == UpdateOutcome.Cancelled);
            var parts = new List<string> { $"{success} 项成功" };
            if (failed > 0)
            {
                parts.Add($"{failed} 项失败");
            }

            if (cancelled > 0)
            {
                parts.Add($"{cancelled} 项已取消");
            }

            var summary = string.Join("，", parts);
            LastBatchSummary = $"上次批量更新：{summary}。详情见更新记录。";
            ShowToast($"批量更新结束：{summary}。",
                failed > 0 || cancelled > 0 ? (success > 0 ? ToastKind.Warning : ToastKind.Error) : ToastKind.Success);
        }
        catch (Exception ex)
        {
            Log.Error("批量更新流程异常", ex);
            LastBatchSummary = "上次批量更新未完成：" + ex.Message;
            ShowToast("批量更新流程异常：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            IsApplying = false;
        }

        if (records.Count > 0)
        {
            await Task.Delay(700);
            await CheckUpdatesAsync(manual: false, silentToast: true);
        }
    }

    private async Task CheckSelectedAppAsync()
    {
        var target = SelectedApp;
        if (target is null || IsChecking || IsApplying)
        {
            return;
        }

        var appId = target.Id;
        IsChecking = true;
        CheckStatus = $"正在检查 {target.Name}…";
        try
        {
            var progress = new ActionProgress<string>(message => OnUi(() =>
            {
                if (IsChecking)
                {
                    CheckStatus = message;
                }
            }));
            var report = await _checkService.CheckAsync(new[] { target.Model }, progress);
            var all = _allApps.Select(a => a.Model).ToList();
            _cachedApps = all;
            _stateStore.Save(new PersistedState { LastCheckTime = _lastCheckTime, Apps = all });
            WingetStatusText = report.WingetStatus;
            ApplyApps(all);
            SelectedApp = _allApps.FirstOrDefault(a => a.Id == appId);
            if (target.Model.UpdateState == UpdateState.Available)
            {
                ShowToast($"{target.Name} 有可用更新：{target.Model.LatestVersion}。", ToastKind.Success);
            }
            else if (target.Model.UpdateState == UpdateState.UpToDate)
            {
                ShowToast($"{target.Name} 已是最新版本。", ToastKind.Success);
            }
            else
            {
                ShowToast($"没有为 {target.Name} 找到可用的自动更新源。", ToastKind.Info);
            }
        }
        catch (Exception ex)
        {
            Log.Error("单独检查应用失败", ex);
            ShowToast("检查该应用失败：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            IsChecking = false;
            CheckStatus = string.Empty;
        }
    }

    // ── History ─────────────────────────────────────────────────────────────────
    private void OnHistoryStoreChanged()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            RefreshHistoryInternal();
        }
        else
        {
            dispatcher.BeginInvoke(new Action(RefreshHistoryInternal));
        }
    }

    private void RefreshHistoryInternal()
    {
        var previousSelectionId = SelectedHistory?.Model.Id;
        _allHistory = _historyStore.GetAll().Select(r => new HistoryItemViewModel(r)).ToList();
        RecentHistory.Clear();
        foreach (var item in _allHistory.Take(4))
        {
            RecentHistory.Add(item);
        }

        OnPropertiesChanged(nameof(HasAnyHistory), nameof(HasRecentHistory), nameof(NoRecentHistory),
            nameof(HistoryAllLabel), nameof(HistorySuccessLabel), nameof(HistoryFailedLabel), nameof(HistoryCancelledLabel),
            nameof(HistorySuccessCount), nameof(HistoryFailedCount), nameof(HistoryCancelledCount));
        ApplyHistoryFilter();
        if (previousSelectionId is not null)
        {
            SelectedHistory = _allHistory.FirstOrDefault(h => h.Model.Id == previousSelectionId);
        }
    }

    private void ApplyHistoryFilter()
    {
        IEnumerable<HistoryItemViewModel> query = _allHistory;
        query = HistoryFilter switch
        {
            "Success" => query.Where(h => h.Model.Outcome is UpdateOutcome.Success or UpdateOutcome.Warning),
            "Failed" => query.Where(h => h.Model.Outcome == UpdateOutcome.Failed),
            "Cancelled" => query.Where(h => h.Model.Outcome == UpdateOutcome.Cancelled),
            _ => query,
        };
        HistoryItems.Clear();
        foreach (var item in query)
        {
            HistoryItems.Add(item);
        }

        if (SelectedHistory is not null && !HistoryItems.Contains(SelectedHistory))
        {
            SelectedHistory = null;
        }

        OnPropertiesChanged(nameof(NoHistoryVisible), nameof(HasAnyHistory));
        ExportHistoryCommand?.RaiseCanExecuteChanged();
    }

    // ── Settings / timers ───────────────────────────────────────────────────────
    private void SaveSettings()
    {
        try
        {
            _settingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            Log.Error("保存设置失败", ex);
            ShowToast("保存设置失败：" + ex.Message, ToastKind.Error);
        }
    }

    private void RestartCheckTimer()
    {
        _checkTimer.Stop();
        if (!_initialized || _settings.CheckIntervalHours <= 0)
        {
            return;
        }

        _checkTimer.Interval = TimeSpan.FromHours(_settings.CheckIntervalHours);
        _checkTimer.Start();
    }

    private async void OnCheckTimerTick(object? sender, EventArgs e)
    {
        if (IsChecking || IsApplying || _settings.CheckIntervalHours <= 0)
        {
            return;
        }

        await CheckUpdatesAsync(manual: false, silentToast: true);
    }

    // ── UI helpers / external actions ───────────────────────────────────────────
    private void ExportHistory()
    {
        if (_allHistory.Count == 0)
        {
            ShowToast("还没有可导出的更新记录。", ToastKind.Info);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "导出更新记录",
            Filter = "CSV 文件 (*.csv)|*.csv",
            FileName = $"AppButler-更新记录-{DateTime.Now:yyyyMMdd-HHmm}.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var builder = new StringBuilder();
            builder.AppendLine("开始时间,结束时间,应用,原版本,新版本,结果,更新源,耗时(秒),退出码,需要重启,下载大小(字节),错误,备注");
            foreach (var item in _allHistory.OrderBy(h => h.Model.StartedAt))
            {
                var r = item.Model;
                var fields = new[]
                {
                    r.StartedAt.ToString("yyyy-MM-dd HH:mm:ss"),
                    r.FinishedAt.ToString("yyyy-MM-dd HH:mm:ss"),
                    r.AppName,
                    r.FromVersion,
                    r.ToVersion,
                    item.OutcomeText,
                    r.SourceName,
                    r.DurationSeconds.ToString("F1", CultureInfo.InvariantCulture),
                    r.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                    r.RebootRequired ? "是" : "否",
                    r.DownloadedBytes.ToString(CultureInfo.InvariantCulture),
                    r.Error,
                    r.Note,
                };
                builder.AppendLine(string.Join(",", fields.Select(CsvEscape)));
            }

            File.WriteAllText(dialog.FileName, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            ShowToast($"已导出 {_allHistory.Count} 条更新记录。", ToastKind.Success);
        }
        catch (Exception ex)
        {
            Log.Error("导出更新记录失败", ex);
            ShowToast("导出失败：" + ex.Message, ToastKind.Error);
        }
    }

    private static string CsvEscape(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Contains('"') || text.Contains(',') || text.Contains('\n') || text.Contains('\r'))
        {
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        return text;
    }

    private void CopySelectedHistoryLog()
    {
        if (SelectedHistory is null)
        {
            return;
        }

        CopyToClipboard(SelectedHistory.LogText, "更新日志已复制。");
    }

    private void CopySelectedAppPath()
    {
        if (SelectedApp is null)
        {
            return;
        }

        var path = SelectedApp.Model.InstallLocation;
        if (string.IsNullOrWhiteSpace(path))
        {
            path = SelectedApp.Model.RegistryPath;
        }

        CopyToClipboard(path, "已复制应用路径。");
    }

    private void CopyToClipboard(string text, string successMessage)
    {
        try
        {
            Clipboard.SetText(text);
            ShowToast(successMessage, ToastKind.Success);
        }
        catch (Exception ex)
        {
            ShowToast("复制失败：" + ex.Message, ToastKind.Error);
        }
    }

    private void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(_paths.DataDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_paths.DataDir}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast("无法打开数据目录：" + ex.Message, ToastKind.Error);
        }
    }

    private void OpenSelectedAppFolder()
    {
        var path = SelectedApp?.Model.InstallLocation;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            ShowToast("没有找到该应用的安装目录。", ToastKind.Info);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast("无法打开安装目录：" + ex.Message, ToastKind.Error);
        }
    }

    private void OpenUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            ShowToast("这个应用暂时没有可打开的发布页。", ToastKind.Info);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast("无法打开浏览器：" + ex.Message, ToastKind.Error);
        }
    }

    private void OnCommandError(Exception ex)
    {
        Log.Error("命令执行失败", ex);
        ShowToast("操作未完成：" + ex.Message, ToastKind.Error);
    }

    private void NotifyCommandStates()
    {
        CheckUpdatesCommand?.RaiseCanExecuteChanged();
        SelectAllCommand?.RaiseCanExecuteChanged();
        UpdateSelectedCommand?.RaiseCanExecuteChanged();
        CheckSelectedAppCommand?.RaiseCanExecuteChanged();
        OpenInstallFolderCommand?.RaiseCanExecuteChanged();
        CopyInstallPathCommand?.RaiseCanExecuteChanged();
        ExportHistoryCommand?.RaiseCanExecuteChanged();
        CopyHistoryLogCommand?.RaiseCanExecuteChanged();
    }

    private static void OnUi(Action action)
    {
        var application = Application.Current;
        if (application is null)
        {
            action();
            return;
        }

        if (application.Dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            application.Dispatcher.Invoke(action);
        }
    }
}
