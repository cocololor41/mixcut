using System.Collections.ObjectModel;
using System.Windows.Media;

namespace Mixcut.App.ViewModels;

public sealed class DesignMaterialSample
{
    public required string Title { get; init; }
    public required string Category { get; init; }
    public required string DurationText { get; init; }
    public required string ResolutionText { get; init; }
    public required string StatusText { get; init; }
    public required string ThumbnailSource { get; init; }
    public required Brush ThumbnailBrush { get; init; }
    public required Brush AccentBrush { get; init; }
    public ObservableCollection<string> Tags { get; } = new();
}

public sealed class DesignTimelineSample
{
    public required string Label { get; init; }
    public required string Detail { get; init; }
    public required string DurationText { get; init; }
    public required string ThumbnailSource { get; init; }
    public required double Width { get; init; }
    public required Brush FillBrush { get; init; }
    public required Brush BorderBrush { get; init; }
}

public sealed class DesignTaskSample
{
    public required string Title { get; init; }
    public required string StatusText { get; init; }
    public required string Detail { get; init; }
    public required double ProgressPercent { get; init; }
    public required Brush AccentBrush { get; init; }
}

public sealed class DesignResultSample
{
    public required string Title { get; init; }
    public required string Meta { get; init; }
    public required string ValidationText { get; init; }
    public required string StatusText { get; init; }
    public required Brush AccentBrush { get; init; }
}

public sealed class DesignLogSample
{
    public required string TimeText { get; init; }
    public required string LevelText { get; init; }
    public required string Message { get; init; }
    public required Brush AccentBrush { get; init; }
}

public sealed class DesignAudioSample
{
    public required string Title { get; init; }
    public required string Meta { get; init; }
    public required string Mood { get; init; }
    public required string DurationText { get; init; }
    public required Brush AccentBrush { get; init; }
}

public sealed class DesignWaveformSample
{
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required double Opacity { get; init; }
}

public partial class MainViewModel
{
    private const string ImageBase = "pack://application:,,,/Mixcut.App;component/Resources/Images/";

    public ObservableCollection<DesignMaterialSample> DesignMaterialSamples { get; } = new()
    {
        new()
        {
            Title = "coastal_walk_01.mp4",
            Category = "Travel / steady shot",
            DurationText = "00:42",
            ResolutionText = "4K 60",
            StatusText = "Ready",
            ThumbnailSource = ImageBase + "design-thumb-coast-1.png",
            ThumbnailBrush = CreateGradient("#163A5E", "#2BB6D6", "#E9B26B"),
            AccentBrush = CreateBrush("#28D7F5"),
            Tags = { "coast", "sunset", "stable" }
        },
        new()
        {
            Title = "island_resort_broll.mp4",
            Category = "Travel / b-roll",
            DurationText = "01:18",
            ResolutionText = "1080P",
            StatusText = "Review",
            ThumbnailSource = ImageBase + "design-thumb-coast-2.png",
            ThumbnailBrush = CreateGradient("#2C1720", "#AF3E63", "#F5C36A"),
            AccentBrush = CreateBrush("#F3B94B"),
            Tags = { "warm", "cover", "detail" }
        },
        new()
        {
            Title = "lagoon_closeup_pack.mp4",
            Category = "Pack / water detail",
            DurationText = "00:29",
            ResolutionText = "2K",
            StatusText = "Match",
            ThumbnailSource = ImageBase + "design-thumb-coast-3.png",
            ThumbnailBrush = CreateGradient("#0D1219", "#48576A", "#7A5CFF"),
            AccentBrush = CreateBrush("#7A5CFF"),
            Tags = { "slow", "texture", "clear" }
        },
        new()
        {
            Title = "sunset_transition_broll.mp4",
            Category = "Transition / rhythm",
            DurationText = "00:35",
            ResolutionText = "4K",
            StatusText = "Ready",
            ThumbnailSource = ImageBase + "design-thumb-coast-4.png",
            ThumbnailBrush = CreateGradient("#16213B", "#2E86FF", "#28D17C"),
            AccentBrush = CreateBrush("#2E86FF"),
            Tags = { "cut", "sunset", "beat" }
        },
        new()
        {
            Title = "shore_voice_clean.wav",
            Category = "Voice / subtitle ref",
            DurationText = "02:06",
            ResolutionText = "Audio",
            StatusText = "Clean",
            ThumbnailSource = ImageBase + "design-thumb-coast-5.png",
            ThumbnailBrush = CreateGradient("#12352E", "#0B7A65", "#28D17C"),
            AccentBrush = CreateBrush("#28D17C"),
            Tags = { "voice", "caption", "clear" }
        },
        new()
        {
            Title = "detail_macro_pack.mp4",
            Category = "Pack / macro detail",
            DurationText = "00:57",
            ResolutionText = "4K",
            StatusText = "Cached",
            ThumbnailSource = ImageBase + "design-thumb-coast-6.png",
            ThumbnailBrush = CreateGradient("#2E1D12", "#8B5C2F", "#F3B94B"),
            AccentBrush = CreateBrush("#F3B94B"),
            Tags = { "macro", "texture", "slow" }
        }
    };

    public ObservableCollection<DesignTimelineSample> DesignTimelineSamples { get; } = new()
    {
        new() { Label = "Hook", Detail = "Opening hook", DurationText = "0-4s", ThumbnailSource = ImageBase + "design-thumb-coast-1.png", Width = 126, FillBrush = CreateGradient("#1F4A64", "#2E86FF", "#28D7F5"), BorderBrush = CreateBrush("#5EB9E8FF") },
        new() { Label = "Scene A", Detail = "Main scene", DurationText = "4-13s", ThumbnailSource = ImageBase + "design-thumb-coast-2.png", Width = 188, FillBrush = CreateGradient("#26304B", "#7A5CFF", "#2E86FF"), BorderBrush = CreateBrush("#7A5CFF") },
        new() { Label = "Cutaway", Detail = "Detail insert", DurationText = "13-18s", ThumbnailSource = ImageBase + "design-thumb-coast-3.png", Width = 108, FillBrush = CreateGradient("#2B331B", "#28D17C", "#F3B94B"), BorderBrush = CreateBrush("#28D17C") },
        new() { Label = "Voice", Detail = "Caption bridge", DurationText = "18-27s", ThumbnailSource = ImageBase + "design-thumb-coast-4.png", Width = 176, FillBrush = CreateGradient("#2C1720", "#AF3E63", "#F3B94B"), BorderBrush = CreateBrush("#F3B94B") },
        new() { Label = "CTA", Detail = "Ending output", DurationText = "27-35s", ThumbnailSource = ImageBase + "design-thumb-coast-5.png", Width = 152, FillBrush = CreateGradient("#182530", "#28D7F5", "#7A5CFF"), BorderBrush = CreateBrush("#28D7F5") }
    };

    public ObservableCollection<DesignTaskSample> DesignTaskSamples { get; } = new()
    {
        new() { Title = "vertical_mix_01.mp4", StatusText = "Waiting", Detail = "9:16 / 35s / H.264", ProgressPercent = 18, AccentBrush = CreateBrush("#2E86FF") },
        new() { Title = "product_showcase_A.mp4", StatusText = "Preview ready", Detail = "1:1 / 28s / caption review", ProgressPercent = 64, AccentBrush = CreateBrush("#28D7F5") },
        new() { Title = "city_fastcut_03.mp4", StatusText = "Queued", Detail = "16:9 / 42s / GPU ready", ProgressPercent = 8, AccentBrush = CreateBrush("#28D17C") }
    };

    public ObservableCollection<DesignResultSample> DesignResultSamples { get; } = new()
    {
        new() { Title = "mixcut_output_001.mp4", Meta = "35s / 1080x1920 / 42 MB", ValidationText = "Target mode passed, rhythm 86%", StatusText = "Pass", AccentBrush = CreateBrush("#28D17C") },
        new() { Title = "mixcut_output_002.mp4", Meta = "29s / 1080x1080 / 31 MB", ValidationText = "Caption safe area needs review", StatusText = "Warn", AccentBrush = CreateBrush("#F3B94B") },
        new() { Title = "mixcut_preview_003.mp4", Meta = "18s / 720x1280 / 9 MB", ValidationText = "Low-res preview, render pending", StatusText = "Preview", AccentBrush = CreateBrush("#28D7F5") },
        new() { Title = "mixcut_output_004.mp4", Meta = "41s / 1920x1080 / 56 MB", ValidationText = "Audio ducking applied", StatusText = "Pass", AccentBrush = CreateBrush("#28D17C") }
    };

    public ObservableCollection<DesignLogSample> DesignLogSamples { get; } = new()
    {
        new() { TimeText = "09:42:16", LevelText = "INFO", Message = "Design sample media entered the analysis queue.", AccentBrush = CreateBrush("#28D7F5") },
        new() { TimeText = "09:42:22", LevelText = "AI", Message = "Visual tags, caption candidates, and beat points are ready.", AccentBrush = CreateBrush("#7A5CFF") },
        new() { TimeText = "09:42:31", LevelText = "WARN", Message = "Some future features are marked as TODO-BACKEND.", AccentBrush = CreateBrush("#F3B94B") },
        new() { TimeText = "09:42:40", LevelText = "READY", Message = "Real bindings stay active; sample data is replaced when user media exists.", AccentBrush = CreateBrush("#28D17C") }
    };

    public ObservableCollection<DesignWaveformSample> DesignWaveformSamples { get; } = new()
    {
        new() { Width = 4, Height = 12, Opacity = .50 }, new() { Width = 4, Height = 20, Opacity = .72 },
        new() { Width = 4, Height = 28, Opacity = .95 }, new() { Width = 4, Height = 16, Opacity = .58 },
        new() { Width = 4, Height = 34, Opacity = 1.0 }, new() { Width = 4, Height = 22, Opacity = .74 },
        new() { Width = 4, Height = 14, Opacity = .45 }, new() { Width = 4, Height = 30, Opacity = .92 },
        new() { Width = 4, Height = 24, Opacity = .76 }, new() { Width = 4, Height = 36, Opacity = 1.0 },
        new() { Width = 4, Height = 18, Opacity = .62 }, new() { Width = 4, Height = 26, Opacity = .84 },
        new() { Width = 4, Height = 12, Opacity = .46 }, new() { Width = 4, Height = 32, Opacity = .96 },
        new() { Width = 4, Height = 20, Opacity = .68 }, new() { Width = 4, Height = 28, Opacity = .88 },
        new() { Width = 4, Height = 16, Opacity = .56 }, new() { Width = 4, Height = 34, Opacity = .98 }
    };

    public ObservableCollection<DesignAudioSample> DesignAudioSamples { get; } = new()
    {
        new() { Title = "clean_bgm_motion.wav", Meta = "BGM / 92 BPM / loop", Mood = "calm drive", DurationText = "02:18", AccentBrush = CreateBrush("#28D7F5") },
        new() { Title = "product_click_pack.wav", Meta = "SFX / short hits", Mood = "detail cues", DurationText = "00:36", AccentBrush = CreateBrush("#F3B94B") },
        new() { Title = "voice_over_soft.wav", Meta = "Voice / mono clean", Mood = "narration", DurationText = "01:05", AccentBrush = CreateBrush("#28D17C") }
    };

    private static SolidColorBrush CreateBrush(string color)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(color)!;
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateGradient(string first, string second, string third)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(first), 0));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(second), .54));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(third), 1));
        brush.Freeze();
        return brush;
    }
}
