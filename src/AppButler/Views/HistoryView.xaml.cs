using System.Windows.Controls;
using System.Windows.Input;
using AppButler.ViewModels;

namespace AppButler.Views;

public partial class HistoryView : UserControl
{
    public HistoryView()
    {
        InitializeComponent();
    }

    private void Backdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.SelectedHistory = null;
        }
    }
}
