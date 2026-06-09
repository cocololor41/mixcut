using System.Windows;
using System.Windows.Input;

namespace Mixcut.App.Views;

public partial class FullscreenCoverWindow : Window
{
    public FullscreenCoverWindow()
    {
        InitializeComponent();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || e.Key == Key.F11)
        {
            Close();
            e.Handled = true;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
