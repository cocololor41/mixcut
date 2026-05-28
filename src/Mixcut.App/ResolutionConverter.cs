using System.Globalization;
using System.Windows.Data;
using Mixcut.Core.Models;

namespace Mixcut.App;

/// <summary>MediaInfo → "1920×1080" 分辨率显示</summary>
public class ResolutionConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is MediaInfo m && m.Width > 0 && m.Height > 0)
            return $"{m.Width}×{m.Height}";
        return "";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
