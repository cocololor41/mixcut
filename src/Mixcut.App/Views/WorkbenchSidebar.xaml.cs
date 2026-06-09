using System.Windows;
using System.Windows.Controls;

namespace Mixcut.App.Views;

public partial class WorkbenchSidebar : UserControl
{
    public WorkbenchSidebar()
    {
        InitializeComponent();
    }

    private void FocusAudioSection_Click(object sender, RoutedEventArgs e)
    {
        (Window.GetWindow(this) as MainWindow)?.FocusAudioSection();
    }

    private void FocusSubtitleSection_Click(object sender, RoutedEventArgs e)
    {
        (Window.GetWindow(this) as MainWindow)?.FocusSubtitleSection();
    }

    private void FocusTemplateSection_Click(object sender, RoutedEventArgs e)
    {
        (Window.GetWindow(this) as MainWindow)?.FocusTemplateSection();
    }

    private void FocusOutputSection_Click(object sender, RoutedEventArgs e)
    {
        (Window.GetWindow(this) as MainWindow)?.FocusOutputSection();
    }
}
