using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using AppButler.ViewModels;
using WinForms = System.Windows.Forms;

namespace AppButler;

public partial class MainWindow : Window
{
    private readonly bool _startMinimized;
    private readonly MainViewModel _viewModel;
    private WinForms.NotifyIcon? _trayIcon;
    private bool _allowClose;
    private bool _hiddenToTray;
    private bool _exitPendingAfterBatch;
    private bool _isCustomMaximized;
    private bool _handlingNativeMaximize;
    private Rect _restoreBounds;

    public MainWindow(MainViewModel viewModel, bool startMinimized)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _startMinimized = startMinimized;
        DataContext = viewModel;
        Loaded += OnLoaded;
        Closing += OnClosing;
        StateChanged += OnStateChanged;
        InitializeTrayIcon();
        _viewModel.ExitReady += OnExitReady;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        source?.AddHook(WndProc);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_startMinimized)
        {
            HideToTray();
        }

        await _viewModel.InitializeAsync();
        if (_startMinimized)
        {
            HideToTray();
        }
    }

    private void InitializeTrayIcon()
    {
        try
        {
            var menu = new WinForms.ContextMenuStrip();
            var openItem = new WinForms.ToolStripMenuItem("打开应用管家");
            openItem.Click += (_, _) => ShowFromTray();
            var checkItem = new WinForms.ToolStripMenuItem("立即检查更新");
            checkItem.Click += (_, _) =>
            {
                ShowFromTray();
                if (_viewModel.CheckUpdatesCommand.CanExecute(null))
                {
                    _viewModel.CheckUpdatesCommand.Execute(null);
                }
            };
            var exitItem = new WinForms.ToolStripMenuItem("退出应用管家");
            exitItem.Click += (_, _) => ExitFromTray();
            menu.Items.Add(openItem);
            menu.Items.Add(checkItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add(exitItem);

            var icon = LoadTrayIcon();
            _trayIcon = new WinForms.NotifyIcon
            {
                Icon = icon,
                Text = "应用管家",
                ContextMenuStrip = menu,
                Visible = true,
            };
            _trayIcon.DoubleClick += (_, _) => ShowFromTray();
        }
        catch (Exception ex)
        {
            Core.Utilities.Log.Warn("创建系统托盘图标失败：" + ex.Message);
        }
    }

    private static System.Drawing.Icon LoadTrayIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path) && System.IO.File.Exists(path))
            {
                var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon is not null)
                {
                    return icon;
                }
            }
        }
        catch
        {
            // Fall back to the generic application icon.
        }

        return System.Drawing.SystemIcons.Application.Clone() as System.Drawing.Icon ?? System.Drawing.SystemIcons.Application;
    }

    private void HideToTray()
    {
        _hiddenToTray = true;
        Hide();
        ShowInTaskbar = false;
    }

    private void ShowFromTray()
    {
        _hiddenToTray = false;
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void ExitFromTray()
    {
        if (_viewModel.IsUninstalling)
        {
            ShowFromTray();
            _viewModel.ShowToast("正在静默卸载应用，请等卸载完成后再退出。", ToastKind.Warning);
            return;
        }

        if (_viewModel.IsApplying)
        {
            if (!_exitPendingAfterBatch)
            {
                _exitPendingAfterBatch = true;
                _viewModel.CancelBatchForExit();
            }
            return;
        }

        _allowClose = true;
        DisposeTray();
        System.Windows.Application.Current.Shutdown();
    }

    private void OnExitReady()
    {
        if (!_exitPendingAfterBatch)
        {
            return;
        }

        _exitPendingAfterBatch = false;
        _allowClose = true;
        DisposeTray();
        if (_hiddenToTray)
        {
            System.Windows.Application.Current.Shutdown();
        }
        else
        {
            Close();
        }
    }

    private void DisposeTray()
    {
        if (_trayIcon is null)
        {
            return;
        }

        try
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        catch
        {
            // Shutdown should never fail because of tray cleanup.
        }

        _trayIcon = null;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            DisposeTray();
            return;
        }

        if (_viewModel.MinimizeToTray)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        if (_viewModel.IsUninstalling)
        {
            e.Cancel = true;
            _viewModel.ShowToast("正在静默卸载应用，请等卸载完成后再退出。", ToastKind.Warning);
            return;
        }

        if (_viewModel.IsApplying)
        {
            e.Cancel = true;
            if (!_exitPendingAfterBatch)
            {
                _exitPendingAfterBatch = true;
                _viewModel.CancelBatchForExit();
            }
            return;
        }

        DisposeTray();
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _viewModel.MinimizeToTray && !_hiddenToTray)
        {
            HideToTray();
        }

        if (WindowState == WindowState.Maximized && !_handlingNativeMaximize)
        {
            // WindowChrome + WindowStyle=None can size maximized windows incorrectly (especially on
            // high-resolution or mixed-DPI desktops). Convert native maximize into a work-area fill.
            _handlingNativeMaximize = true;
            var previous = RestoreBounds;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (WindowState == WindowState.Maximized)
                    {
                        WindowState = WindowState.Normal;
                        ApplyCustomMaximize(previous);
                    }
                }
                finally
                {
                    _handlingNativeMaximize = false;
                }
            }), DispatcherPriority.Send);
            return;
        }

        UpdateMaximizeButton();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch
            {
                // DragMove can throw if the mouse button was released during the call.
            }
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize()
    {
        if (_isCustomMaximized)
        {
            RestoreFromMaximize();
        }
        else
        {
            ApplyCustomMaximize();
        }
    }

    private void ApplyCustomMaximize(Rect? restoreBounds = null)
    {
        if (_isCustomMaximized)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        _restoreBounds = restoreBounds ?? new Rect(Left, Top, Width, Height);
        var workArea = GetWorkAreaInDips(handle);
        if (workArea.Width < MinWidth || workArea.Height < MinHeight)
        {
            return;
        }

        _isCustomMaximized = true;
        Left = workArea.Left;
        Top = workArea.Top;
        Width = workArea.Width;
        Height = workArea.Height;
        UpdateMaximizeButton();
    }

    private void RestoreFromMaximize()
    {
        if (!_isCustomMaximized)
        {
            return;
        }

        _isCustomMaximized = false;
        var width = Math.Max(MinWidth, _restoreBounds.Width);
        var height = Math.Max(MinHeight, _restoreBounds.Height);
        Width = width;
        Height = height;
        Left = Math.Clamp(_restoreBounds.Left, SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - width);
        Top = Math.Clamp(_restoreBounds.Top, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - height);
        UpdateMaximizeButton();
    }

    private void UpdateMaximizeButton()
    {
        if (MaximizeButton is null)
        {
            return;
        }

        MaximizeButton.Content = _isCustomMaximized ? "\uE923" : "\uE922";
        MaximizeButton.ToolTip = _isCustomMaximized ? "还原" : "最大化";
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int wmSysCommand = 0x0112;
        const int scMaximize = 0xF030;
        if (msg == wmSysCommand && (wParam.ToInt32() & 0xFFF0) == scMaximize)
        {
            handled = true;
            Dispatcher.BeginInvoke(new Action(() => ApplyCustomMaximize()), DispatcherPriority.Input);
        }

        return IntPtr.Zero;
    }

    private static Rect GetWorkAreaInDips(IntPtr handle)
    {
        var monitor = MonitorFromWindow(handle, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            return SystemParameters.WorkArea;
        }

        var dpi = GetDpiForWindow(handle);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        return new Rect(
            info.Work.Left / scale,
            info.Work.Top / scale,
            (info.Work.Right - info.Work.Left) / scale,
            (info.Work.Bottom - info.Work.Top) / scale);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }
}
