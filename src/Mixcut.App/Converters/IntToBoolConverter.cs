using System.Globalization;
using System.Windows.Data;

namespace Mixcut.App.Converters;

/// <summary>RadioButton 绑定 int 属性的标准转换器</summary>
public class IntToBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int intValue && parameter is string paramStr && int.TryParse(paramStr, out int param))
            return intValue == param;
        return false;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is true && parameter is string paramStr && int.TryParse(paramStr, out int param))
            return param;
        return Binding.DoNothing;
    }
}
