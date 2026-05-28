using System.Windows;
using Mixcut.App.ViewModels;

namespace Mixcut.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();
        _vm = new MainViewModel();
        DataContext = _vm;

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
        };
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

    /// <summary>拖拽文件到音频素材区</summary>
    private void AudioArea_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            _vm.ImportAudioFromDrop(files);
    }
}
