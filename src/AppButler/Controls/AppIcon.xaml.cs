using System.Windows;
using System.Windows.Controls;

namespace AppButler.Controls;

public partial class AppIcon : UserControl
{
    public static readonly DependencyProperty IconPathProperty = DependencyProperty.Register(
        nameof(IconPath), typeof(string), typeof(AppIcon), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty InitialProperty = DependencyProperty.Register(
        nameof(Initial), typeof(string), typeof(AppIcon), new PropertyMetadata("A"));

    public AppIcon()
    {
        InitializeComponent();
    }

    public string IconPath
    {
        get => (string)GetValue(IconPathProperty);
        set => SetValue(IconPathProperty, value);
    }

    public string Initial
    {
        get => (string)GetValue(InitialProperty);
        set => SetValue(InitialProperty, value);
    }
}
