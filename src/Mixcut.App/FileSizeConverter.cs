using System.Globalization;
using System.Windows.Data;

namespace Mixcut.App;

/// <summary>字节数 -> 更易读的大小文本。</summary>
public class FileSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not long bytes || bytes <= 0)
            return "0 KB";

        const double kb = 1024d;
        const double mb = kb * 1024d;

        if (bytes < mb)
            return $"{bytes / kb:F1} KB";

        return $"{bytes / mb:F1} MB";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
