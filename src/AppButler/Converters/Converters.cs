using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AppButler.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        if (parameter is string text && text.Equals("invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

/// <summary>Compares a binding value with ConverterParameter and supports two-way use by RadioButtons.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null || parameter is null)
        {
            return false;
        }

        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not bool flag || !flag || parameter is null)
        {
            return Binding.DoNothing;
        }

        try
        {
            var destination = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (destination == typeof(string))
            {
                return parameter.ToString() ?? string.Empty;
            }

            var text = parameter.ToString();
            if (text is null)
            {
                return Binding.DoNothing;
            }

            return System.Convert.ChangeType(text, destination, CultureInfo.InvariantCulture) ?? Binding.DoNothing;
        }
        catch
        {
            return Binding.DoNothing;
        }
    }
}
