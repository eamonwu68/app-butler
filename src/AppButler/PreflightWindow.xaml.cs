using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AppButler.Core.Utilities;

namespace AppButler;

/// <summary>
/// Shown before the main UI whenever the process is not elevated. Explains why administrator rights
/// are needed and asks Windows for consent through the standard UAC flow.
/// </summary>
public partial class PreflightWindow : Window
{
    private bool _requesting;

    public PreflightWindow()
    {
        InitializeComponent();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch
            {
                // Mouse button released during the drag.
            }
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void ElevateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_requesting)
        {
            return;
        }

        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable))
        {
            ShowError("无法确定应用管家可执行文件的位置，请从安装目录重新启动。");
            return;
        }

        _requesting = true;
        ElevateButton.IsEnabled = false;
        ElevateButtonText.Text = "正在等待 Windows 授权…";
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            var arguments = string.Join(" ", Environment.GetCommandLineArgs().Skip(1).Select(QuoteArgument));
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = System.IO.Path.GetDirectoryName(executable) ?? Environment.CurrentDirectory,
            };
            Process.Start(startInfo);
            DialogResult = true;
            Close();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            ShowError("你取消了管理员授权。需要允许 UAC 提示，应用管家才能继续安装、卸载或使用其他功能。");
        }
        catch (Exception ex)
        {
            Log.Error("请求提权失败", ex);
            ShowError("无法以管理员身份启动：" + ex.Message);
        }
        finally
        {
            _requesting = false;
            ElevateButton.IsEnabled = true;
            ElevateButtonText.Text = "以管理员身份启动";
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private static string QuoteArgument(string argument)
    {
        if (argument.Length == 0)
        {
            return "\"\"";
        }

        return argument.Any(char.IsWhiteSpace) ? "\"" + argument.Replace("\"", "\\\"") + "\"" : argument;
    }
}
