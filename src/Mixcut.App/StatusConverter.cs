using System.Globalization;
using System.Windows.Data;
using Mixcut.Core.Models;

namespace Mixcut.App;

/// <summary>MediaInfo → "正常"/"解析中"/"" 状态显示</summary>
public class StatusConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is MediaInfo m)
            return m.Duration > 0 ? "正常" : "解析中";
        return "";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
