using System.Windows;
using System.Windows.Controls;
using AppButler.ViewModels;

namespace AppButler.Views;

public partial class SettingsView : UserControl
{
    private bool _loadingKey;

    public SettingsView()
    {
        InitializeComponent();
        Loaded += (_, _) => LoadKeyFromViewModel();
        DataContextChanged += (_, _) =>
        {
            if (IsLoaded)
            {
                LoadKeyFromViewModel();
            }
        };
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private void LoadKeyFromViewModel()
    {
        if (AiKeyBox is null || ViewModel is null)
        {
            return;
        }

        _loadingKey = true;
        try
        {
            AiKeyBox.Password = ViewModel.AiApiKeyForEditing;
        }
        finally
        {
            _loadingKey = false;
        }
    }

    private void AiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (!_loadingKey)
        {
            ViewModel?.SetAiApiKeyDraft(AiKeyBox.Password);
        }
    }

    private void AiKeyBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_loadingKey)
        {
            ViewModel?.CommitAiApiKeyDraft();
        }
    }

    private void ClearAiKey_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        _loadingKey = true;
        try
        {
            AiKeyBox.Password = string.Empty;
        }
        finally
        {
            _loadingKey = false;
        }

        ViewModel.SetAiApiKeyDraft(string.Empty);
        ViewModel.ClearAiApiKey();
    }
}
