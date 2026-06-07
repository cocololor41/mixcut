using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
        var samplePath = GetSampleVideoPath();
        Assert.True(File.Exists(samplePath), "Preview stress sample video was not found.");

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

                vm.PlayVideoMaterial(new MediaInfo
                {
                    Path = samplePath,
                    FileName = Path.GetFileName(samplePath)
                });

                PumpDispatcher(TimeSpan.FromSeconds(1.2));

                for (var i = 0; i < 20; i++)
                {
                    vm.PlayPauseCommand.Execute(null);
                    PumpDispatcher(TimeSpan.FromMilliseconds(140));
                    vm.PlayPauseCommand.Execute(null);
                    PumpDispatcher(TimeSpan.FromMilliseconds(140));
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

        Assert.True(completed.Wait(TimeSpan.FromSeconds(20)), "Repeated play/pause stress test timed out.");
        Assert.True(playbackThread.Join(TimeSpan.FromSeconds(2)), "Repeated play/pause stress thread did not exit.");
        Assert.Null(failure);
    }

    [Fact]
    public void PlayStopVideoStress_DoesNotDeadlock()
    {
        var samplePath = GetSampleVideoPath();
        Assert.True(File.Exists(samplePath), "Preview stress sample video was not found.");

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

                var media = new MediaInfo
                {
                    Path = samplePath,
                    FileName = Path.GetFileName(samplePath)
                };

                for (var i = 0; i < 20; i++)
                {
                    vm.PlayVideoMaterial(media);
                    PumpDispatcher(TimeSpan.FromMilliseconds(120));
                    vm.StopCommand.Execute(null);
                    PumpDispatcher(TimeSpan.FromMilliseconds(80));
                }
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

        Assert.True(completed.Wait(TimeSpan.FromSeconds(20)), "Repeated play/stop stress test timed out.");
        Assert.True(playbackThread.Join(TimeSpan.FromSeconds(2)), "Repeated play/stop stress thread did not exit.");
        Assert.Null(failure);
    }

    [Fact]
    public void SwitchVideoStress_DoesNotDeadlock()
    {
        var samples = GetStressVideoSamples();
        Assert.True(samples.Count >= 2, "At least two stress sample videos are required.");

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

                for (var i = 0; i < 24; i++)
                {
                    vm.PlayVideoMaterial(samples[i % samples.Count]);
                    PumpDispatcher(TimeSpan.FromMilliseconds(90));
                }

                PumpDispatcher(TimeSpan.FromMilliseconds(250));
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

        Assert.True(completed.Wait(TimeSpan.FromSeconds(25)), "Video switching stress test timed out.");
        Assert.True(playbackThread.Join(TimeSpan.FromSeconds(2)), "Video switching stress thread did not exit.");
        Assert.Null(failure);
    }

    [Fact]
    public void MixedSwitchPlayPauseSeekStress_DoesNotDeadlock()
    {
        var samples = GetStressVideoSamples();
        Assert.True(samples.Count >= 2, "At least two stress sample videos are required.");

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

                for (var i = 0; i < 12; i++)
                {
                    vm.PlayVideoMaterial(samples[i % samples.Count]);
                    PumpDispatcher(TimeSpan.FromMilliseconds(80));

                    vm.PlayPauseCommand.Execute(null);
                    PumpDispatcher(TimeSpan.FromMilliseconds(140));
                    vm.PlayPauseCommand.Execute(null);
                    PumpDispatcher(TimeSpan.FromMilliseconds(140));

                    PumpUntil(() => vm.DurationSeconds > 0.1 || vm.IsPlaying, TimeSpan.FromSeconds(2));

                    var duration = Math.Max(vm.DurationSeconds, 1.0);
                    vm.BeginUserSeek();
                    vm.Seek(Math.Min(duration * 0.15, Math.Max(duration - 0.05, 0.05)));
                    PumpDispatcher(TimeSpan.FromMilliseconds(35));
                    vm.Seek(Math.Min(duration * 0.55, Math.Max(duration - 0.05, 0.05)));
                    PumpDispatcher(TimeSpan.FromMilliseconds(35));
                    vm.Seek(Math.Min(duration * 0.85, Math.Max(duration - 0.05, 0.05)));
                    vm.EndUserSeek();
                    PumpDispatcher(TimeSpan.FromMilliseconds(120));
                }

                vm.StopCommand.Execute(null);
                PumpDispatcher(TimeSpan.FromMilliseconds(200));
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

        Assert.True(completed.Wait(TimeSpan.FromSeconds(30)), "Mixed playback stress test timed out.");
        Assert.True(playbackThread.Join(TimeSpan.FromSeconds(2)), "Mixed playback stress thread did not exit.");
        Assert.Null(failure);
    }

    private static string GetSampleVideoPath()
    {
        return GetStressVideoSamples().FirstOrDefault()?.Path ?? string.Empty;
    }

    private static IReadOnlyList<MediaInfo> GetStressVideoSamples()
    {
        var repoRoot = FindRepoRoot();

        return Directory
            .EnumerateDirectories(repoRoot, "*", SearchOption.TopDirectoryOnly)
            .SelectMany(dir => Directory.EnumerateFiles(dir)
                .Where(path =>
                    path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".mov", StringComparison.OrdinalIgnoreCase))
                .Take(2))
            .Take(4)
            .Select(path => new MediaInfo
            {
                Path = path,
                FileName = Path.GetFileName(path)
            })
            .ToList();
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Mixcut.sln")))
                return current.FullName;

            current = current.Parent;
        }

        var workingDirectory = Directory.GetCurrentDirectory();
        if (File.Exists(Path.Combine(workingDirectory, "Mixcut.sln")))
            return workingDirectory;

        throw new DirectoryNotFoundException("Could not locate the Mixcut repository root.");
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

    private static void PumpUntil(Func<bool> condition, TimeSpan timeout)
    {
        if (condition())
            return;

        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            PumpDispatcher(TimeSpan.FromMilliseconds(50));
            if (condition())
                return;
        }
    }
}
