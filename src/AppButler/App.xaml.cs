using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using AppButler.Core.Services;
using AppButler.Core.Utilities;
using AppButler.ViewModels;
#if UI_FIXTURE
using AppButler.Fixtures;
#endif

namespace AppButler;

public partial class App : System.Windows.Application
{
    private Mutex? _instanceMutex;
    private bool _ownsMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        var paths = AppPaths.CreateDefault();
#if UI_FIXTURE
        // Acceptance harness: an isolated, deterministic profile. Never part of release builds.
        Environment.SetEnvironmentVariable(ElevationHelper.AllowNonElevatedEnvironmentVariable, "1");
        paths = new AppPaths(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AppButlerUiFixture"));
#endif
        paths.EnsureCreated();
        Log.Initialize(paths);
        if (!ElevationHelper.CanInstallUpdates)
        {
            var preflight = new PreflightWindow();
            MainWindow = preflight;
            preflight.ShowDialog();
            Shutdown();
            return;
        }

        try
        {
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(paths.DataDir.ToLowerInvariant())))[..14];
            _instanceMutex = new Mutex(initiallyOwned: true, @"Local\AppButler-" + key, out _ownsMutex);
            if (!_ownsMutex)
            {
                System.Windows.MessageBox.Show(
                    "应用管家已经在运行。\n可以在任务栏右下角的系统托盘中找到它。",
                    "应用管家",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                Shutdown();
                return;
            }

            var settingsStore = new SettingsStore(paths.SettingsFile);
            var stateStore = new StateStore(paths.StateFile);
            var historyStore = new HistoryStore(paths.HistoryFile);
            var customSources = new CustomSourceRegistry(paths.CustomSourcesFile);
            var http = Http.CreateClient();
            var aiClient = new DeepSeekClient(http);
            var aiProvider = new AiOptionsProvider();
            var webSniffer = new WebPageSniffer(http, aiClient, () => aiProvider.Current);
#if UI_FIXTURE
            FixtureScenario.SeedHistory(historyStore);
            var icons = new IconService(paths.IconsDir);
            IAppScanner scanner = new FixtureScanner(new RegistryAppScanner(icons));
            IUpdateChecker checkService = new FixtureChecker(customSources, webSniffer);
            IUpdateRunner runner = new FixtureRunner(historyStore);
            IAppUninstaller uninstaller = new FixtureUninstaller(historyStore);
#else
            var winget = new WingetClient();
            var icons = new IconService(paths.IconsDir);
            IAppScanner scanner = new RegistryAppScanner(icons);
            IUpdateChecker checkService = new UpdateCheckService(winget, OfficialSources.CreateDefault(http), customSources, webSniffer);
            var resolver = new UpdatePlanResolver(http);
            var downloader = new DownloadService(http);
            IUpdateRunner runner = new BatchUpdateRunner(resolver, downloader, winget, historyStore, paths);
            IAppUninstaller uninstaller = new AppUninstallService(winget, historyStore, paths);
#endif
            var viewModel = new MainViewModel(paths, settingsStore, stateStore, historyStore, scanner, checkService, runner,
                customSources, webSniffer, aiClient, aiProvider, uninstaller);
            var startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
            var window = new MainWindow(viewModel, startMinimized);
            MainWindow = window;
            window.Show();
            Log.Info($"应用管家 {AppInfo.Version} 已启动。数据目录：{paths.DataDir}");
        }
        catch (Exception ex)
        {
            Log.Error("启动失败", ex);
            System.Windows.MessageBox.Show("应用管家启动失败：\n" + ex.Message, "应用管家", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_instanceMutex is not null)
            {
                if (_ownsMutex)
                {
                    _instanceMutex.ReleaseMutex();
                }

                _instanceMutex.Dispose();
            }
        }
        catch
        {
            // The mutex is an optimization, not a reason to fail shutdown.
        }

        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("界面线程未处理异常", e.Exception);
        if (MainWindow?.DataContext is MainViewModel viewModel)
        {
            viewModel.ShowToast("出现了一个未预期的错误：" + e.Exception.Message, ToastKind.Error);
            e.Handled = true;
        }
        else
        {
            System.Windows.MessageBox.Show("应用管家遇到未预期的错误：\n" + e.Exception.Message, "应用管家", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var exception = e.ExceptionObject as Exception;
        Log.Error("后台线程未处理异常", exception);
    }
}
