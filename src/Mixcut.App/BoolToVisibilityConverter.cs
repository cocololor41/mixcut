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
        var invert = paramet