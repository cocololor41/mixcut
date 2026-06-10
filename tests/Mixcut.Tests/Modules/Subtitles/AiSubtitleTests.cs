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

public class AiSubtitleTests
{
    [Fact]
    public void OcrSubtitleRegionDetector_DetectsBottomSubtitleArea()
    {
        var analysis = new AiAnalysisResult
        {
            OcrBlocks = new List<OcrTextBlock>
            {
                new()
                {
                    Text = "这是画面底部字幕",
                    Confidence = 0.92,
                    NormalizedTop = 0.82,
                    NormalizedHeight = 0.06
                },
                new()
                {
                    Text = "顶部标题不应参与字幕裁切",
                    Confidence = 0.95,
                    NormalizedTop = 0.08,
                    NormalizedHeight = 0.05
                }
            }
        };

        var result = new OcrSubtitleRegionDetector().Detect(analysis);

        Assert.True(result.IsDetected);
        Assert.Equal(1, result.MatchedBlockCount);
        Assert.InRange(result.BottomAreaRatio, 0.18, 0.23);
        Assert.NotNull(result.ToSubtitleProcessOptions());
    }

    [Fact]
    public void OcrSubtitleRegionDetector_ReturnsNoDetection_WhenBlocksAreNotNearBottom()
    {
        var analysis = new AiAnalysisResult
        {
            OcrBlocks = new List<OcrTextBlock>
            {
                new()
                {
                    Text = "中部说明文字",
                    Confidence = 0.9,
                    NormalizedTop = 0.42,
                    NormalizedHeight = 0.08
                }
            }
        };

        var result = new OcrSubtitleRegionDetector().Detect(analysis);

        Assert.False(result.IsDetected);
        Assert.Null(result.ToSubtitleProcessOptions());
    }

    [Fact]
    public void TranscriptSubtitleWriter_BuildsValidSrt_FromAiTranscriptSegments()
    {
        var srt = TranscriptSubtitleWriter.BuildSrt(new[]
        {
            new TranscriptSegment
            {
                Text = "第一句台词",
                StartSeconds = 0.2,
                EndSeconds = 1.8,
                Language = "zh"
            },
            new TranscriptSegment
            {
                Text = "第二句台词",
                StartSeconds = 2.0,
                EndSeconds = 4.25,
                Language = "zh"
            }
        });

        Assert.Contains("1", srt);
        Assert.Contains("00:00:00,200 --> 00:00:01,800", srt);
        Assert.Contains("第一句台词", srt);
        Assert.Contains("00:00:02,000 --> 00:00:04,250", srt);
    }
}

// ==================== Whisper 自动字幕 ====================
