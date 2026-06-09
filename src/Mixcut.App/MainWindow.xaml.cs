using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Imaging;
using Mixcut.App.ViewModels;

namespace Mixcut.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();

        _viewModel = new MainViewModel();
        DataContext = _viewModel;
        AttachPreviewPlayer();

        SetWindowIcon();

        StateChanged += (_, _) => UpdateWindowControlGlyph();
        Closing += OnMainWindowClosing;
        UpdateWindowControlGlyph();
    }

    public void FocusAudioSection()
    {
        MaterialPane.FocusAudioSection();
    }

    public void FocusSubtitleSection()
    {
        PreviewPane.FocusSubtitleSection();
    }

    public void FocusTemplateSection()
    {
        AiResultsPane.FocusSettingsSection();
    }

    public void FocusOutputSection()
    {
        AiResultsPane.FocusOutputResultsSection();
    }

    private void SetWindowIcon()
    {
        try
        {
            using var stream = Application.GetResourceStream(
                new Uri("pack://application:,,,/mixcut.ico")).Stream;
            Icon = BitmapFrame.Create(stream);
        }
        catch
        {
            // 图标加载失败不阻塞启动。
        }
    }

    private void UpdateWindowControlGlyph()
    {
        TopBar.UpdateWindowControlGlyph(WindowState);
    }

    private void AttachPreviewPlayer()
    {
        PreviewPane.AttachPreviewPlayer(_viewModel);
    }

    private void OnMainWindowClosing(object? sender, CancelEventArgs e)
    {
        PreviewPane.DetachPreviewPlayer();
        _viewModel.Dispose();
    }
}
