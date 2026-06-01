using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Mixcut.App;

public class BoolToVisibilityConverter : IValueConverter
{
    /// <summary>
    /// true → Visible, false → Collapsed。
    /// ConverterParameter="Invert" 时反转：true → Collapsed, false → Visible。
    /// </summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var boolValue = value is true;
        var invert = parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase);
        var visible = invert ? !boolValue : boolValue;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is Visibility.Visible;
    }
}
