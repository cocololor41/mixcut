using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models.Audit;
using Mixcut.Core.Models.Audio;
using Mixcut.Core.Models.Dedup;
using Mixcut.Core.Models.Evaluation;
using Mixcut.Core.Models.Planning;
using Mixcut.Core.Models.Quality;
using Mixcut.Core.Models.Scoring;
using Mixcut.Core.Enums;
using Mixcut.Core.Services.Rhythm;
using Mixcut.Core.Services.Subtitles;
using Mixcut.Core.Services.Scoring;
using Mixcut.Core.Services;
using Mixcut.Core.Services.Analysis;
using Mixcut.Core.Services.Audio;
using Mixcut.Core.Services.Evaluation;
using Mixcut.Core.Services.Planning;
using Mixcut.AI;
using Mixcut.AI.Ocr;
using Mixcut.AI.Vision;
using Mixcut.App.Services;
using Mixcut.App.ViewModels;
using Mixcut.FFmpeg;
using Mixcut.FFmpeg.Analysis;
using Mixcut.Infrastructure.Logging;
using Mixcut.Infrastructure.Persistence;
using License.Managed;
using System.Reflection;

namespace Mixcut.Tests;

public class ClipSegmentTests
{
    [Fact]
    public void Duration_ReturnsSourceEndMinusSourceStart()
    {
        var segment = new ClipSegment
        {
            SourceStartSeconds = 2.5,
            SourceEndSeconds = 7.3
        };
        Assert.Equal(4.8, segment.Duration, precision: 6);
    }

    [Fact]
    public void Duration_IsZeroWhenStartEqualsEnd()
    {
        var segment = new ClipSegment
        {
            SourceStartSeconds = 5.0,
            SourceEndSeconds = 5.0
        };
        Assert.Equal(0, segment.Duration);
    }

    [Fact]
    public void Duration_IsNegativeWhenStartAfterEnd()
    {
        var segment = new ClipSegment
        {
            SourceStartSeconds = 10.0,
            SourceEndSeconds = 3.0
        };
        Assert.Equal(-7.0, segment.Duration);
    }

    [Fact]
    public void SlotMetadata_SerializesWithClipSegment()
    {
        var segment = new ClipSegment
        {
            MediaPath = "city.mp4",
            SourceStartSeconds = 1,
            SourceEndSeconds = 3,
            SlotIndex = 2,
            SlotRole = "Body",
            SlotPurpose = "city street sequence",
            ProfileScoreBreakdown = new ClipSegmentProfileScoreBreakdown
            {
                QualityScore = 0.91,
                RoleFitScore = 0.82,
                TagFitScore = 0.73,
                ClusterDiversityScore = 0.64,
                SemanticDiversityScore = 0.55,
                EnergyFitScore = 0.46,
                SpeechFitScore = 0.37,
                ProductFitScore = 0.28,
                DurationFitScore = 0.19,
                TotalScore = 0.88,
                FallbackReasons = new List<string> { "RelaxedRequiredSignals" }
            }
        };

        var json = System.Text.Json.JsonSerializer.Serialize(segment);
        var restored = System.Text.Json.JsonSerializer.Deserialize<ClipSegment>(json);

        Assert.Contains("\"slot_index\":2", json);
        Assert.Contains("\"profile_score_breakdown\"", json);
        Assert.Contains("\"total_score\":0.88", json);
        Assert.Equal(2, restored!.SlotIndex);
        Assert.Equal("Body", restored.SlotRole);
        Assert.Equal("city street sequence", restored.SlotPurpose);
        Assert.NotNull(restored.ProfileScoreBreakdown);
        Assert.Equal(0.82, restored.ProfileScoreBreakdown!.RoleFitScore);
        Assert.Contains("RelaxedRequiredSignals", restored.ProfileScoreBreakdown.FallbackReasons);
    }
}

// ==================== SegmentDeduplicator ====================
