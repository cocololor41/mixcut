using System.Globalization;
using System.Windows.Data;

namespace Mixcut.App;

/// <summary>秒数 -> 更易读的时长文本。</summary>
public class DurationConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not double seconds || seconds <= 0)
            return "0s";

        if (seconds < 10)
            return $"{seconds:F1}s";

        if (seconds < 60)
            return $"{seconds:F0}s";

        var duration = TimeSpan.FromSeconds(seconds);
        return duration.TotalHours >= 1
            ? duration.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : duration.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
