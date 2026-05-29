using Microsoft.Win32;

namespace Mixcut.App;

public static class FolderBrowser
{
    public static string? ShowDialog(string title = "选择文件夹")
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            Multiselect = false
        };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}
