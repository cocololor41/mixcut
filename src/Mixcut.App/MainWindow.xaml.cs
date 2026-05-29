using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Mixcut.App.ViewModels;
using Mixcut.Core.Models;

namespace Mixcut.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();
        _vm = new MainViewModel();
        DataContext = _vm;

        StateChanged += (_, _) => UpdateWindowControlGlyph();
        UpdateWindowControlGlyph();

        // 注入 VideoView 并绑定 MediaPlayer
        _vm.VideoView = PlayerView;
        PlayerView.Background = Brushes.Black;
        PlayerView.Visibility = Visibility.Hidden;
        PlayerView.MediaPlayer = _vm.MediaPlayer;

        // 监听视频素材变化，切换空状态/DataGrid
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.HasVideoMaterials))
            {
                VideoEmptyGuide.Visibility = _vm.HasVideoMaterials ? Visibility.Collapsed : Visibility.Visible;
                VideoGrid.Visibility = _vm.HasVideoMaterials ? Visibility.Visible : Visibility.Collapsed;
            }
            if (e.PropertyName == nameof(MainViewModel.HasAudioMaterials))
            {
                AudioEmptyGuide.Visibility = _vm.HasAudioMaterials ? Visibility.Collapsed : Visibility.Visible;
                AudioGrid.Visibility = _vm.HasAudioMaterials ? Visibility.Visible : Visibility.Collapsed;
            }
            if (e.PropertyName == nameof(MainViewModel.HasTasks))
            {
                TaskEmptyCard.Visibility = _vm.HasTasks ? Visibility.Collapsed : Visibility.Visible;
                TaskGrid.Visibility = _vm.HasTasks ? Visibility.Visible : Visibility.Collapsed;
            }
            if (e.PropertyName == nameof(MainViewModel.HasPreviewMedia))
            {
                SyncPreviewSurfaceVisibility();
            }
            if (e.PropertyName == nameof(MainViewModel.ShowVideoSurface))
            {
                SyncPreviewSurfaceVisibility();
            }
        };

        // 视频列表双击播放
        VideoGrid.MouseDoubleClick += (_, _) =>
        {
            if (VideoGrid.SelectedItem is MediaInfo media)
                _vm.PlayVideoMaterial(media);
        };

        // 音频列表双击试听
        AudioGrid.MouseDoubleClick += (_, _) =>
        {
            if (AudioGrid.SelectedItem is AudioAsset audio)
                _vm.PlayAudioMaterial(audio);
        };
    }

    private void SyncPreviewSurfaceVisibility()
    {
        var shouldShowVideoSurface = _vm.HasPreviewMedia && _vm.ShowVideoSurface;
        PlayerView.Visibility = shouldShowVideoSurface ? Visibility.Visible : Visibility.Hidden;
        PreviewEmptyGuide.Visibility = shouldShowVideoSurface ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>拖拽文件到视频素材区</summary>
    private void VideoArea_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void VideoArea_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            _vm.ImportFromDrop(files);
    }

    /// <summary>整个左侧面板拖拽，根据文件类型路由到视频或音频导入。</summary>
    private void PanelArea_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;

        var videoExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".mov", ".mkv", ".avi", ".webm", ".m4v"
        };
        var audioExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".wav", ".aac", ".m4a", ".flac", ".ogg"
        };

        var videoFiles = files.Where(f => videoExts.Contains(Path.GetExtension(f))).ToArray();
        var audioFiles = files.Where(f => audioExts.Contains(Path.GetExtension(f))).ToArray();

        if (videoFiles.Length > 0)
        {
            VideoTab.IsSelected = true;
            _vm.ImportFromDrop(videoFiles);
        }

        if (audioFiles.Length > 0)
        {
            if (videoFiles.Length == 0)
                AudioTab.IsSelected = true;

            _vm.ImportAudioFromDrop(audioFiles);
        }
    }

    private void AudioArea_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            _vm.ImportAudioFromDrop(files);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        if (e.ClickCount == 2)
        {
            ToggleWindowState();
            return;
        }

        DragMove();
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void ToggleMaximizeWindow_Click(object sender, RoutedEventArgs e)
    {
        ToggleWindowState();
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ToggleWindowState()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void UpdateWindowControlGlyph()
    {
        TitleBarMaximizeGlyph.Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }
}
