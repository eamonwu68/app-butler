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
    private readonly CustomSourceRegistry _customSources;
    private readonly WebPageSniffer _webSniffer;
    private readonly DeepSeekClient _aiClient;
    private readonly AiOptionsProvider _aiOptionsProvider;
    private readonly IAppUninstaller _uninstaller;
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
    private CancellationTokenSource? _batchCts;
    private UpdatePauseGate? _batchPauseGate;
    private int _activeBatchConcurrency = UpdateRunOptions.DefaultMaxConcurrency;
    private bool _isBatchPaused;
    private bool _isBatchCancelling;
    private bool _isBatchExitRequested;
    private bool _isUninstalling;
    private AppItemViewModel? _pendingUninstall;
    private string _uninstallStatusText = string.Empty;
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
    private string _customSourceUrlInput = string.Empty;
    private CustomWebSource? _selectedCustomSource;
    private bool _isSniffingSource;
    private string _sniffStatusText = string.Empty;
    private string _aiApiKey = string.Empty;
    private string _aiApiKeyDraft = string.Empty;
    private string _aiStatusText = "尚未测试连接。";
    private bool _isTestingAi;

    public MainViewModel(
        AppPaths paths,
        SettingsStore settingsStore,
        StateStore stateStore,
        HistoryStore historyStore,
        IAppScanner scanner,
        IUpdateChecker checkService,
        IUpdateRunner updateRunner,
        CustomSourceRegistry customSources,
        WebPageSniffer webSniffer,
        DeepSeekClient aiClient,
        AiOptionsProvider aiOptionsProvider,
        IAppUninstaller uninstaller)
    {
        _paths = paths;
        _settingsStore = settingsStore;
        _stateStore = stateStore;
        _historyStore = historyStore;
        _scanner = scanner;
        _checkService = checkService;
        _updateRunner = updateRunner;
        _customSources = customSources;
        _webSniffer = webSniffer;
        _aiClient = aiClient;
        _aiOptionsProvider = aiOptionsProvider;
        _uninstaller = uninstaller;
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
        _aiApiKey = SecretProtector.Unprotect(_settings.DeepSeekApiKeyProtected);
        _aiApiKeyDraft = _aiApiKey;
        _aiOptionsProvider.Update(GetAiOptions());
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
    /// <summary>Raised on the UI thread once a requested exit has finished cancelling the batch.</summary>
    public event Action? ExitReady;

    public ObservableCollection<AppItemViewModel> Apps { get; } = new();
    public ObservableCollection<UpdateItemViewModel> UpdateItems { get; } = new();
    public ObservableCollection<UpdateItemViewModel> DashboardUpdates { get; } = new();
    public ObservableCollection<AppItemViewModel> ExcludedApps { get; } = new();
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
    public RelayCommand RequestUninstallCommand { get; private set; } = null!;
    public AsyncRelayCommand ConfirmUninstallCommand { get; private set; } = null!;
    public RelayCommand CancelUninstallCommand { get; private set; } = null!;
    public RelayCommand TogglePauseBatchCommand { get; private set; } = null!;
    public RelayCommand ToggleExclusionCommand { get; private set; } = null!;
    public RelayCommand ExcludeUpdateCommand { get; private set; } = null!;
    public RelayCommand RestoreUpdateCommand { get; private set; } = null!;
    public RelayCommand OpenBingSearchCommand { get; private set; } = null!;
    public AsyncRelayCommand SniffCustomSourceCommand { get; private set; } = null!;
    public AsyncRelayCommand RemoveCustomSourceCommand { get; private set; } = null!;
    public AsyncRelayCommand SaveAiSettingsCommand { get; private set; } = null!;

    private void InitializeCommands()
    {
        NavigateCommand = new RelayCommand(parameter => Navigate(parameter as string));
        CheckUpdatesCommand = new AsyncRelayCommand(() => CheckUpdatesAsync(true), () => IsIdle, OnCommandError);
        SelectAllCommand = new RelayCommand(ToggleSelectAll, () => IsIdle && UpdateItems.Count > 0);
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
        RequestUninstallCommand = new RelayCommand(RequestUninstall, parameter => IsIdle && (parameter is AppItemViewModel || SelectedApp is not null));
        ConfirmUninstallCommand = new AsyncRelayCommand(ConfirmUninstallAsync, () => IsIdle && PendingUninstall is not null, OnCommandError);
        CancelUninstallCommand = new RelayCommand(CancelUninstall, () => !IsUninstalling);
        TogglePauseBatchCommand = new RelayCommand(TogglePauseBatch, () => IsApplying && !IsBatchCancelling);
        ToggleExclusionCommand = new RelayCommand(ToggleExclusion, parameter => IsIdle && parameter is AppItemViewModel);
        ExcludeUpdateCommand = new RelayCommand(ExcludeUpdate, parameter => IsIdle && parameter is UpdateItemViewModel);
        RestoreUpdateCommand = new RelayCommand(RestoreUpdate, parameter => IsIdle && parameter is AppItemViewModel);
        OpenBingSearchCommand = new RelayCommand(OpenBingSearch, parameter => (parameter as AppItemViewModel ?? SelectedApp) is not null);
        SniffCustomSourceCommand = new AsyncRelayCommand(SniffAndSaveCustomSourceAsync, () => IsIdle && SelectedApp is not null && !IsSniffingSource, OnCommandError);
        RemoveCustomSourceCommand = new AsyncRelayCommand(RemoveCustomSourceAsync, () => IsIdle && SelectedApp is not null && _selectedCustomSource is not null, OnCommandError);
        SaveAiSettingsCommand = new AsyncRelayCommand(SaveAndTestAiAsync, () => !IsTestingAi, OnCommandError);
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
                nameof(IsHistoryPage), nameof(IsSettingsPage), nameof(IsGlobalBatchBannerVisible));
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
        if (IsUninstalling && key != CurrentNav)
        {
            ShowToast("正在静默卸载应用，请稍候…", ToastKind.Info);
            OnPropertyChanged(nameof(CurrentNav));
            return;
        }

        PendingUninstall = null;
        SelectedApp = null;
        SelectedHistory = null;
        SetCurrentNav(key);
        (PageTitle, PageSubtitle) = key switch
        {
            "Apps" => ("我的应用", "已发现的 Win32 桌面应用与版本状态"),
            "Updates" => ("可用更新", "按版本差距优先排列，只升级你确认的应用"),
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
                OnPropertiesChanged(nameof(IsIdle), nameof(UpdateButtonLabel), nameof(CheckButtonLabel), nameof(IsApplyOverlayVisible),
                    nameof(IsGlobalBatchBannerVisible), nameof(IsBatchPauseHintVisible), nameof(PauseButtonLabel),
                    nameof(PauseButtonGlyph), nameof(CanToggleBatchPause));
                NotifyCommandStates();
            }
        }
    }

    public bool IsIdle => !IsChecking && !IsApplying && !IsUninstalling;
    public bool IsApplyOverlayVisible => IsApplying;
    public bool IsGlobalBatchBannerVisible => IsApplying && !IsUpdatesPage;
    public bool CanToggleBatchPause => IsApplying && !IsBatchCancelling;
    public bool IsBatchPaused
    {
        get => _isBatchPaused;
        private set
        {
            if (SetProperty(ref _isBatchPaused, value))
            {
                OnPropertiesChanged(nameof(PauseButtonLabel), nameof(PauseButtonGlyph), nameof(IsBatchPauseHintVisible));
                NotifyCommandStates();
            }
        }
    }

    public bool IsBatchCancelling
    {
        get => _isBatchCancelling;
        private set
        {
            if (SetProperty(ref _isBatchCancelling, value))
            {
                OnPropertiesChanged(nameof(CanToggleBatchPause), nameof(PauseButtonLabel), nameof(IsBatchPauseHintVisible));
                NotifyCommandStates();
            }
        }
    }

    public string PauseButtonLabel => IsBatchCancelling ? "正在停止…" : IsBatchPaused ? "继续更新" : "暂停";
    public string PauseButtonGlyph => IsBatchPaused ? "\uE768" : "\uE769";
    public bool IsBatchPauseHintVisible => IsApplying && IsBatchPaused && !IsBatchCancelling;
    public string BatchPauseHint => "已暂停：下载会停在当前进度；已经开始运行的安装程序会先完成，之后不再启动新任务。";
    public int ActiveBatchConcurrency => _activeBatchConcurrency;

    public bool IsUninstalling
    {
        get => _isUninstalling;
        private set
        {
            if (SetProperty(ref _isUninstalling, value))
            {
                OnPropertiesChanged(nameof(IsIdle), nameof(CanCancelUninstall), nameof(ConfirmUninstallLabel),
                    nameof(CanConfirmUninstall), nameof(IsUninstallInProgress));
                NotifyCommandStates();
            }
        }
    }

    public AppItemViewModel? PendingUninstall
    {
        get => _pendingUninstall;
        private set
        {
            if (SetProperty(ref _pendingUninstall, value))
            {
                OnPropertiesChanged(nameof(IsUninstallOverlayVisible), nameof(CanConfirmUninstall));
                NotifyCommandStates();
            }
        }
    }

    public bool IsUninstallOverlayVisible => PendingUninstall is not null;
    public bool IsUninstallInProgress => IsUninstalling;
    public bool CanCancelUninstall => !IsUninstalling;
    public bool CanConfirmUninstall => !IsUninstalling && PendingUninstall is not null;
    public string ConfirmUninstallLabel => IsUninstalling ? "正在静默卸载…" : "确认静默卸载";
    public string UninstallStatusText { get => _uninstallStatusText; private set => SetProperty(ref _uninstallStatusText, value); }
    public string CheckStatus { get => _checkStatus; private set => SetProperty(ref _checkStatus, value); }
    public string CheckButtonLabel => IsChecking ? "正在检查…" : "检查更新";
    public string WingetStatusText { get => _wingetStatusText; private set => SetProperty(ref _wingetStatusText, value); }
    public string SourceHealthText => "Winget 官方清单 + 4 个官网直连源 + 自定义网页源";
    public string AppVersion => AppInfo.Version;
    public string DataDirectory => _paths.DataDir;
    public bool IsElevated { get; }
    public string ElevationText => IsElevated
        ? "已获得管理员权限，可直接完成下载、校验、静默安装与卸载。"
        : "当前以普通权限运行；正式版会在进入主界面前引导你完成一次 UAC 授权。";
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
    public int AvailableCount => _allApps.Count(a => a.HasUpdate && !a.IsExcluded);
    public int ExcludedCount => _allApps.Count(a => a.HasExcludedUpdate);
    public int UpToDateCount => _allApps.Count(a => a.Model.UpdateState == UpdateState.UpToDate);
    public int UnknownCount => _allApps.Count(a => a.Model.UpdateState == UpdateState.Unknown);
    public int UpdateCount => AvailableCount;
    public int ScanCoverageCount => AvailableCount + ExcludedCount + UpToDateCount;
    public bool HasUpdateCount => AvailableCount > 0;
    public bool HasExcludedApps => ExcludedCount > 0;
    public string ExcludedSummaryText => ExcludedCount > 0 ? $"已忽略 {ExcludedCount} 个应用的更新" : string.Empty;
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
                return "已核对官网、Winget 与自定义网页源。可更新列表按版本差距优先排序，勾选想升级的应用即可。";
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
    public string ExcludedFilterLabel => $"已忽略 {ExcludedCount}";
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
                LoadCustomSourceForSelectedApp();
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

    public int MaxParallelUpdates
    {
        get => _settings.MaxParallelUpdates;
        set
        {
            var clamped = Math.Clamp(value, UpdateRunOptions.MinMaxConcurrency, UpdateRunOptions.MaxMaxConcurrency);
            if (_settings.MaxParallelUpdates == clamped)
            {
                return;
            }

            _settings.MaxParallelUpdates = clamped;
            SaveSettings();
            OnPropertiesChanged(nameof(MaxParallelUpdates), nameof(ParallelismSummary), nameof(ParallelismInlineText));
        }
    }

    public string ParallelismSummary => $"当前同时进行 {MaxParallelUpdates} 个任务";
    public string ParallelismInlineText => $"并发 {MaxParallelUpdates}";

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

    // ── DeepSeek AI settings ────────────────────────────────────────────────────
    public bool AiEnabled
    {
        get => _settings.WebSniffAiEnabled;
        set
        {
            if (_settings.WebSniffAiEnabled == value)
            {
                return;
            }

            _settings.WebSniffAiEnabled = value;
            SaveSettings();
            UpdateAiProvider();
            OnPropertyChanged();
        }
    }

    public string AiBaseUrl
    {
        get => _settings.DeepSeekApiBaseUrl;
        set
        {
            var text = string.IsNullOrWhiteSpace(value) ? DeepSeekClient.DefaultBaseUrl : value.Trim();
            if (_settings.DeepSeekApiBaseUrl == text)
            {
                return;
            }

            _settings.DeepSeekApiBaseUrl = text;
            SaveSettings();
            UpdateAiProvider();
            OnPropertyChanged();
        }
    }

    public string AiModel
    {
        get => _settings.DeepSeekModel;
        set
        {
            var text = string.IsNullOrWhiteSpace(value) ? DeepSeekClient.DefaultModel : value.Trim();
            if (_settings.DeepSeekModel == text)
            {
                return;
            }

            _settings.DeepSeekModel = text;
            SaveSettings();
            UpdateAiProvider();
            OnPropertyChanged();
        }
    }

    public string AiApiKeyForEditing => _aiApiKey;
    public bool HasAiApiKey => !string.IsNullOrWhiteSpace(_aiApiKey);
    public string AiKeyHint => HasAiApiKey
        ? "API Key 已使用 Windows DPAPI 加密保存在本机；留空不会覆盖已保存的 Key。"
        : "尚未保存 API Key。填写自己的 DeepSeek Key 后启用 AI 辅助；不填写则仅使用规则解析。";
    public string AiStatusText { get => _aiStatusText; private set => SetProperty(ref _aiStatusText, value); }

    public bool IsTestingAi
    {
        get => _isTestingAi;
        private set
        {
            if (SetProperty(ref _isTestingAi, value))
            {
                OnPropertyChanged(nameof(SaveAiButtonLabel));
                NotifyCommandStates();
            }
        }
    }

    public string SaveAiButtonLabel => IsTestingAi ? "正在测试连接…" : "保存并测试连接";

    public void SetAiApiKeyDraft(string? value)
    {
        _aiApiKeyDraft = (value ?? string.Empty).Trim();
    }

    public void CommitAiApiKeyDraft()
    {
        if (string.IsNullOrWhiteSpace(_aiApiKeyDraft) || _aiApiKeyDraft == _aiApiKey)
        {
            return;
        }

        try
        {
            _aiApiKey = _aiApiKeyDraft;
            _settings.DeepSeekApiKeyProtected = SecretProtector.Protect(_aiApiKey);
            SaveSettings();
            UpdateAiProvider();
            OnPropertiesChanged(nameof(HasAiApiKey), nameof(AiKeyHint));
        }
        catch (Exception ex)
        {
            Log.Error("保存 DeepSeek API Key 失败", ex);
            ShowToast("保存 API Key 失败：" + ex.Message, ToastKind.Error);
        }
    }

    public void ClearAiApiKey()
    {
        _aiApiKey = string.Empty;
        _aiApiKeyDraft = string.Empty;
        _settings.DeepSeekApiKeyProtected = string.Empty;
        SaveSettings();
        UpdateAiProvider();
        AiStatusText = "已清除本机保存的 API Key，将仅使用规则解析。";
        OnPropertiesChanged(nameof(HasAiApiKey), nameof(AiKeyHint));
        ShowToast("已清除 DeepSeek API Key。", ToastKind.Info);
    }

    private AiOptions GetAiOptions() =>
        new(_settings.WebSniffAiEnabled, _aiApiKey, _settings.DeepSeekApiBaseUrl, _settings.DeepSeekModel);

    private void UpdateAiProvider() => _aiOptionsProvider.Update(GetAiOptions());

    private async Task SaveAndTestAiAsync()
    {
        CommitAiApiKeyDraft();
        if (string.IsNullOrWhiteSpace(_aiApiKey))
        {
            AiStatusText = "设置已保存；未填写 API Key，将仅使用规则解析。";
            ShowToast("AI 配置已保存；未填写 API Key。", ToastKind.Info);
            return;
        }

        if (!_settings.WebSniffAiEnabled)
        {
            AiStatusText = "配置已保存；AI 辅助当前处于关闭状态。";
            ShowToast("AI 配置已保存（当前关闭 AI 辅助）。", ToastKind.Info);
            return;
        }

        IsTestingAi = true;
        AiStatusText = "正在连接 DeepSeek 并验证模型…";
        try
        {
            var reply = await _aiClient.TestConnectionAsync(GetAiOptions());
            AiStatusText = "连接成功：" + (string.IsNullOrWhiteSpace(reply) ? "模型已响应。" : "模型已响应。");
            ShowToast("DeepSeek 配置已保存，连接测试成功。", ToastKind.Success);
        }
        catch (Exception ex)
        {
            Log.Warn("DeepSeek 连接测试失败：" + ex.Message);
            AiStatusText = "连接测试失败：" + ex.Message;
            ShowToast("AI 配置已保存，但连接测试失败：" + ex.Message, ToastKind.Warning);
        }
        finally
        {
            IsTestingAi = false;
        }
    }

    // ── Custom web sources for previously uncovered applications ────────────────
    public string CustomSourceUrlInput
    {
        get => _customSourceUrlInput;
        set => SetProperty(ref _customSourceUrlInput, value ?? string.Empty);
    }

    public CustomWebSource? SelectedCustomSource => _selectedCustomSource;
    public bool HasSelectedCustomSource => _selectedCustomSource is not null;
    public string SniffButtonLabel => IsSniffingSource ? "正在嗅探…" : HasSelectedCustomSource ? "重新嗅探" : "嗅探并保存";

    public string CustomSourceStatusText
    {
        get
        {
            if (_selectedCustomSource is null)
            {
                return "尚未绑定官网页面。用 Bing 搜索官网，再把官网地址粘贴到这里；之后每次检查都会重新读取该页面。";
            }

            var source = _selectedCustomSource;
            var text = "已绑定：" + source.PageUrl;
            if (!string.IsNullOrWhiteSpace(source.LastError))
            {
                return text + " · 最近失败：" + source.LastError;
            }

            if (!string.IsNullOrWhiteSpace(source.LatestVersion))
            {
                return text + $" · 识别到 {source.LatestVersion}" +
                       (source.Confidence > 0 ? $"（{source.ExtractMethod}，置信度 {source.Confidence:P0}）" : string.Empty);
            }

            return text + " · 等待下一次嗅探。";
        }
    }

    public bool IsSniffingSource
    {
        get => _isSniffingSource;
        private set
        {
            if (SetProperty(ref _isSniffingSource, value))
            {
                OnPropertiesChanged(nameof(SniffButtonLabel));
                NotifyCommandStates();
            }
        }
    }

    public string SniffStatusText
    {
        get => _sniffStatusText;
        private set
        {
            if (SetProperty(ref _sniffStatusText, value))
            {
                OnPropertyChanged(nameof(HasSniffStatus));
            }
        }
    }

    public bool HasSniffStatus => !string.IsNullOrWhiteSpace(SniffStatusText);

    private void LoadCustomSourceForSelectedApp()
    {
        _selectedCustomSource = _selectedApp is null ? null : _customSources.FindByAppId(_selectedApp.Id);
        _customSourceUrlInput = _selectedCustomSource?.PageUrl ?? string.Empty;
        _sniffStatusText = string.Empty;
        OnPropertiesChanged(nameof(CustomSourceUrlInput), nameof(SelectedCustomSource), nameof(HasSelectedCustomSource),
            nameof(CustomSourceStatusText), nameof(SniffButtonLabel), nameof(SniffStatusText), nameof(HasSniffStatus),
            nameof(CanRemoveCustomSource));
    }

    public bool CanRemoveCustomSource => HasSelectedCustomSource;

    private void OpenBingSearch(object? parameter)
    {
        var app = parameter as AppItemViewModel ?? SelectedApp;
        if (app is null)
        {
            return;
        }

        OpenUrl(WebPageSniffer.BuildBingSearchUrl(app.Name));
    }

    private async Task SniffAndSaveCustomSourceAsync()
    {
        var app = SelectedApp;
        if (app is null || IsSniffingSource)
        {
            return;
        }

        var url = CustomSourceUrlInput.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            SniffStatusText = "请输入有效的官网地址（以 http:// 或 https:// 开头）。";
            ShowToast("请输入有效的官网地址。", ToastKind.Error);
            return;
        }

        IsSniffingSource = true;
        SniffStatusText = "已保存官网地址，正在读取页面并重新检查…";
        try
        {
            var source = _customSources.FindByAppId(app.Id) ?? new CustomWebSource
            {
                AppId = app.Id,
                AppName = app.Name,
                CreatedAt = DateTimeOffset.Now,
            };
            source.PageUrl = uri.AbsoluteUri;
            source.AppName = app.Name;
            _customSources.Upsert(source);

            await CheckUpdatesAsync(manual: false, silentToast: true);
            var freshApp = _allApps.FirstOrDefault(a => a.Id == app.Id);
            SelectedApp = freshApp;

            var latestSource = _customSources.FindByAppId(app.Id);
            if (latestSource is not null && !string.IsNullOrWhiteSpace(latestSource.LastError))
            {
                SniffStatusText = "嗅探失败：" + latestSource.LastError;
                ShowToast("官网页面读取失败：" + latestSource.LastError, ToastKind.Warning);
            }
            else if (latestSource is not null && !string.IsNullOrWhiteSpace(latestSource.LatestVersion))
            {
                SniffStatusText = $"已识别 {latestSource.LatestVersion}（{latestSource.ExtractMethod}，置信度 {latestSource.Confidence:P0}）。之后每次检查都会重新读取该页面。";
                ShowToast($"官网源已生效：识别到版本 {latestSource.LatestVersion}。", ToastKind.Success);
            }
            else
            {
                SniffStatusText = "官网地址已保存，但尚未识别到版本信息。";
                ShowToast("官网地址已保存，但尚未识别到版本信息。", ToastKind.Warning);
            }
        }
        catch (Exception ex)
        {
            Log.Error("嗅探并保存官网源失败", ex);
            SniffStatusText = "嗅探失败：" + ex.Message;
            ShowToast("网页嗅探失败：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            IsSniffingSource = false;
            NotifyCommandStates();
        }
    }

    private async Task RemoveCustomSourceAsync()
    {
        var app = SelectedApp;
        if (app is null)
        {
            return;
        }

        IsSniffingSource = true;
        try
        {
            _customSources.Remove(app.Id);
            await CheckUpdatesAsync(manual: false, silentToast: true);
            SelectedApp = _allApps.FirstOrDefault(a => a.Id == app.Id);
            SniffStatusText = "已移除自定义官网源。";
            ShowToast("已移除自定义官网源。", ToastKind.Info);
        }
        finally
        {
            IsSniffingSource = false;
            NotifyCommandStates();
        }
    }

    // ── Exclusions ──────────────────────────────────────────────────────────────
    private void ToggleExclusion(object? parameter)
    {
        if (parameter is AppItemViewModel app)
        {
            SetExcluded(app, !app.IsExcluded);
        }
    }

    private void ExcludeUpdate(object? parameter)
    {
        if (parameter is UpdateItemViewModel item)
        {
            SetExcluded(item.App, true);
        }
    }

    private void RestoreUpdate(object? parameter)
    {
        if (parameter is AppItemViewModel app)
        {
            SetExcluded(app, false);
        }
    }

    private void SetExcluded(AppItemViewModel app, bool excluded)
    {
        if (!app.HasUpdate)
        {
            return;
        }

        var key = AppIdentity.ExclusionKey(app.Model);
        var list = _settings.ExcludedApps;
        if (excluded)
        {
            if (!list.Contains(key, StringComparer.Ordinal))
            {
                list.Add(key);
            }
        }
        else
        {
            list.RemoveAll(k => k.Equals(key, StringComparison.Ordinal));
        }

        SaveSettings();
        var models = _allApps.Select(a => a.Model).ToList();
        ApplyApps(models);
        ShowToast(excluded
                ? $"已排除「{app.Name}」的更新，可在「设置 → 已忽略的更新」中恢复。"
                : $"已恢复「{app.Name}」的更新提醒。",
            excluded ? ToastKind.Info : ToastKind.Success);
    }

    // ── Silent uninstall ────────────────────────────────────────────────────────
    private void RequestUninstall(object? parameter)
    {
        if (!IsIdle)
        {
            return;
        }

        var app = parameter as AppItemViewModel ?? SelectedApp;
        if (app is null)
        {
            return;
        }

        PendingUninstall = app;
        UninstallStatusText = "将调用 winget 或应用自带的静默卸载程序，全程不会弹出卸载界面。";
    }

    private void CancelUninstall()
    {
        if (IsUninstalling)
        {
            return;
        }

        PendingUninstall = null;
    }

    private async Task ConfirmUninstallAsync()
    {
        var app = PendingUninstall;
        if (app is null || IsUninstalling)
        {
            return;
        }

        if (!ElevationHelper.CanInstallUpdates)
        {
            ShowToast("静默卸载需要管理员权限，请以管理员身份启动应用管家后重试。", ToastKind.Error);
            return;
        }

        IsUninstalling = true;
        UninstallStatusText = $"正在准备静默卸载 {app.Name}…";
        try
        {
            var record = await _uninstaller.RunAsync(app.Model, message => OnUi(() => UninstallStatusText = message));
            RefreshHistoryInternal();
            if (record.Outcome == UpdateOutcome.Success)
            {
                ShowToast($"已静默卸载「{app.Name}」。", ToastKind.Success);
            }
            else
            {
                ShowToast($"卸载「{app.Name}」未完成：{record.Error}", ToastKind.Error);
            }
        }
        catch (Exception ex)
        {
            Log.Error("静默卸载失败", ex);
            ShowToast("静默卸载失败：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            IsUninstalling = false;
            PendingUninstall = null;
            NotifyCommandStates();
        }

        await Task.Delay(500);
        await CheckUpdatesAsync(manual: false, silentToast: true);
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
        if (IsChecking || IsApplying || IsUninstalling)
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
        if (IsChecking || IsApplying || IsUninstalling)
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
        var excludedKeys = new HashSet<string>(_settings.ExcludedApps, StringComparer.Ordinal);
        bool IsExcludedModel(InstalledApp app) => app.HasUpdate && excludedKeys.Contains(AppIdentity.ExclusionKey(app));
        var gapComparer = Comparer<VersionGap>.Create(VersionGap.ComparePriorityDescending);
        var sorted = models
            .OrderBy(a => a.HasUpdate ? (IsExcludedModel(a) ? 1 : 0) : (a.UpdateState == UpdateState.UpToDate ? 2 : 3))
            .ThenBy(a => a.HasUpdate ? VersionGap.Compute(a.InstalledVersion, a.LatestVersion) : VersionGap.None, gapComparer)
            .ThenBy(a => a.Name, StringComparer.Create(_zhCulture, ignoreCase: true))
            .ThenBy(a => a.InstalledVersion, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var hasBeenChecked = _lastCheckTime.HasValue || _cachedApps.Any(a => a.UpdateState != UpdateState.Unknown);
        _allApps = sorted.Select(a => new AppItemViewModel(a, hasBeenChecked, IsExcludedModel(a))).ToList();
        SelectedApp = null;
        RebuildVisibleApps();
        RaiseAppMetrics();
        RebuildUpdateItems();
    }

    private void RaiseAppMetrics()
    {
        OnPropertiesChanged(nameof(TotalCount), nameof(AvailableCount), nameof(UpToDateCount), nameof(UnknownCount),
            nameof(ExcludedCount), nameof(UpdateCount), nameof(ScanCoverageCount), nameof(HasUpdateCount), nameof(CoverageText),
            nameof(HasExcludedApps), nameof(ExcludedSummaryText),
            nameof(AllFilterLabel), nameof(AvailableFilterLabel), nameof(UpToDateFilterLabel), nameof(UnknownFilterLabel), nameof(ExcludedFilterLabel),
            nameof(AllAppsEmpty), nameof(HeroTitle), nameof(HeroSubtitle), nameof(FilteredAppsCountLabel));
    }

    private void RebuildVisibleApps()
    {
        IEnumerable<AppItemViewModel> query = _allApps;
        query = AppFilter switch
        {
            "Available" => query.Where(a => a.HasUpdate && !a.IsExcluded),
            "Excluded" => query.Where(a => a.HasExcludedUpdate),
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
        ExcludedApps.Clear();
        foreach (var app in _allApps.Where(a => a.HasExcludedUpdate))
        {
            ExcludedApps.Add(app);
        }
        foreach (var app in _allApps.Where(a => a.HasUpdate && !a.IsExcluded))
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
            nameof(NoDashboardUpdates), nameof(HasMoreDashboardUpdates), nameof(DashboardMoreLabel),
            nameof(HasExcludedApps), nameof(ExcludedSummaryText));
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

    private bool CanUpdateSelected() => IsIdle && SelectedUpdateCount > 0;

    private void TogglePauseBatch()
    {
        if (!IsApplying || IsBatchCancelling || _batchPauseGate is null)
        {
            return;
        }

        if (_batchPauseGate.IsPaused)
        {
            _batchPauseGate.Resume();
            IsBatchPaused = false;
            BatchStatusText = "已继续更新，正在恢复下载与安装队列…";
            ShowToast("已继续下载与安装。", ToastKind.Info);
        }
        else
        {
            _batchPauseGate.Pause();
            IsBatchPaused = true;
            BatchStatusText = "已暂停 · 下载停在当前进度，已启动的安装程序会先完成";
            ShowToast("已暂停批量更新。下载已暂停；已启动的安装程序会先完成，然后等待继续。", ToastKind.Info);
        }
    }

    /// <summary>
    /// Called when the user closes the window or chooses Exit from the tray while a batch is active.
    /// Cancelling the run makes the runner kill its current child processes, record cancelled history,
    /// and raise <see cref="ExitReady"/> so the window can then close normally.
    /// </summary>
    public void CancelBatchForExit()
    {
        if (!IsApplying || _batchCts is null || IsBatchCancelling)
        {
            return;
        }

        _isBatchExitRequested = true;
        IsBatchCancelling = true;
        BatchStatusText = "正在停止下载与安装，马上退出…";
        try
        {
            _batchCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The batch finished between the click and this call.
        }

        _batchPauseGate?.Resume();
        IsBatchPaused = false;
    }

    // ── Update execution ────────────────────────────────────────────────────────
    private async Task UpdateSelectedAsync()
    {
        if (IsApplying || IsUninstalling)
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
        _isBatchExitRequested = false;
        var batchCts = new CancellationTokenSource();
        var pauseGate = new UpdatePauseGate();
        _batchCts = batchCts;
        _batchPauseGate = pauseGate;
        IsBatchCancelling = false;
        IsBatchPaused = false;
        var options = new UpdateRunOptions
        {
            MaxConcurrency = Math.Clamp(_settings.MaxParallelUpdates, UpdateRunOptions.MinMaxConcurrency, UpdateRunOptions.MaxMaxConcurrency),
            PauseGate = pauseGate,
        };
        _activeBatchConcurrency = options.NormalizedMaxConcurrency;
        OnPropertyChanged(nameof(ActiveBatchConcurrency));
        foreach (var item in selected)
        {
            item.BeginBatch();
        }

        BatchProgressValue = 0;
        BatchProgressText = $"并发 {_activeBatchConcurrency} · 已处理 0 / {selected.Count}";
        BatchStatusText = $"正在准备更新方案…最多 {_activeBatchConcurrency} 个任务同时进行";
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
            var active = selected.Count(i => i.IsBusy);
            BatchProgressValue = Math.Clamp(selected.Average(i => i.IsFinished ? 100 : i.ProgressValue), 0, 100);
            BatchProgressText = $"并发 {_activeBatchConcurrency} · 已处理 {finished} / {selected.Count}";
            if (IsBatchCancelling)
            {
                BatchStatusText = "正在停止下载与安装，马上退出…";
            }
            else if (IsBatchPaused || update.Stage == "Paused")
            {
                BatchStatusText = "已暂停 · 下载停在当前进度，已启动的安装程序会先完成";
            }
            else
            {
                BatchStatusText = $"并发 {_activeBatchConcurrency} · {active} 个进行中 · {item.Name} · {item.ProgressText}";
            }
        }));

        try
        {
            var results = await _updateRunner.RunAsync(requests, update => progress.Report(update), batchCts.Token, options);
            records.AddRange(results);
            for (var i = 0; i < records.Count && i < selected.Count; i++)
            {
                selected[i].ApplyResult(records[i]);
            }

            RefreshHistoryInternal();
            BatchProgressValue = 100;
            BatchProgressText = $"并发 {_activeBatchConcurrency} · 已处理 {selected.Count} / {selected.Count}";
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
            if (!_isBatchExitRequested)
            {
                ShowToast($"批量更新结束：{summary}。",
                    failed > 0 || cancelled > 0 ? (success > 0 ? ToastKind.Warning : ToastKind.Error) : ToastKind.Success);
            }
        }
        catch (OperationCanceledException) when (batchCts.IsCancellationRequested)
        {
            for (var i = 0; i < selected.Count; i++)
            {
                if (!selected[i].IsFinished)
                {
                    selected[i].ApplyResult(new HistoryRecord
                    {
                        Outcome = UpdateOutcome.Cancelled,
                        Error = "批量更新已取消。",
                    });
                }
            }

            RefreshHistoryInternal();
            BatchProgressValue = 100;
            BatchProgressText = $"并发 {_activeBatchConcurrency} · 已处理 {selected.Count} / {selected.Count}";
            LastBatchSummary = "上次批量更新已取消，未完成的任务已停止。详情见更新记录。";
        }
        catch (Exception ex)
        {
            Log.Error("批量更新流程异常", ex);
            LastBatchSummary = "上次批量更新未完成：" + ex.Message;
            ShowToast("批量更新流程异常：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            IsBatchCancelling = false;
            IsBatchPaused = false;
            IsApplying = false;
            _batchPauseGate = null;
            _batchCts = null;
            batchCts.Dispose();
            NotifyCommandStates();
        }

        var exitRequested = _isBatchExitRequested;
        _isBatchExitRequested = false;
        if (exitRequested)
        {
            ExitReady?.Invoke();
            return;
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
        if (target is null || IsChecking || IsApplying || IsUninstalling)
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
        if (IsChecking || IsApplying || IsUninstalling || _settings.CheckIntervalHours <= 0)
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
            builder.AppendLine("操作类型,开始时间,结束时间,应用,原版本,新版本,结果,来源,耗时(秒),退出码,需要重启,下载大小(字节),错误,备注");
            foreach (var item in _allHistory.OrderBy(h => h.Model.StartedAt))
            {
                var r = item.Model;
                var fields = new[]
                {
                    r.Operation == OperationKind.Uninstall ? "静默卸载" : "更新",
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
        RequestUninstallCommand?.RaiseCanExecuteChanged();
        ConfirmUninstallCommand?.RaiseCanExecuteChanged();
        CancelUninstallCommand?.RaiseCanExecuteChanged();
        TogglePauseBatchCommand?.RaiseCanExecuteChanged();
        ToggleExclusionCommand?.RaiseCanExecuteChanged();
        ExcludeUpdateCommand?.RaiseCanExecuteChanged();
        RestoreUpdateCommand?.RaiseCanExecuteChanged();
        OpenBingSearchCommand?.RaiseCanExecuteChanged();
        SniffCustomSourceCommand?.RaiseCanExecuteChanged();
        RemoveCustomSourceCommand?.RaiseCanExecuteChanged();
        SaveAiSettingsCommand?.RaiseCanExecuteChanged();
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
