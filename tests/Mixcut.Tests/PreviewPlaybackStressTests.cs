using System.IO;
using System.Threading;
using System.Windows.Threading;
using LibVLCSharp.WPF;
using Mixcut.App.ViewModels;
using Mixcut.Core.Models;

namespace Mixcut.Tests;

public class PreviewPlaybackStressTests
{
    [Fact]
    public void PlayPauseVideoStress_DoesNotDeadlock()
    {
        Exception? failure = null;
        using var completed = new ManualResetEventSlim(false);

        var playbackThread = new Thread(() =>
        {
            try
            {
                using var vm = new MainViewModel();
                var videoView = new VideoView();
                vm.VideoView = videoView;
                videoView.MediaPlayer = vm.MediaPlayer;

                var samplePath = GetSampleVideoPath();
                Assert.True(File.Exists(samplePath), $"缺少回归样例视频: {samplePath}");

                vm.PlayVideoMaterial(new MediaInfo
                {
                    Path = samplePath,
                    FileName = Path.GetFileName(samplePath)
                });

                PumpDispatcher(TimeSpan.FromSeconds(1.2));

                for (var i = 0; i < 40; i++)
                {
                    vm.PlayPauseCommand.Execute(null);
                    PumpDispatcher(TimeSpan.FromMilliseconds(45));
                }

                PumpDispatcher(TimeSpan.FromSeconds(0.8));
                vm.StopCommand.Execute(null);
                PumpDispatcher(TimeSpan.FromMilliseconds(150));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                completed.Set();
            }
        });

        playbackThread.SetApartmentState(ApartmentState.STA);
        playbackThread.Start();

        Assert.True(completed.Wait(TimeSpan.FromSeconds(20)), "多次播放/暂停压力测试超时，预览链路疑似卡死。");
        Assert.True(playbackThread.Join(TimeSpan.FromSeconds(2)), "播放压力线程未正常退出。");
        Assert.Null(failure);
    }

    private static string GetSampleVideoPath()
    {
        return Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "素材库",
            "2026_05_27_15_03_33_IMG_2754.MOV"));
    }

    private static void PumpDispatcher(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = duration
        };

        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };

        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
