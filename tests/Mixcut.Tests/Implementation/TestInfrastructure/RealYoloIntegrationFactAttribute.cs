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

public sealed class RealYoloIntegrationFactAttribute : LocalAiIntegrationFactAttribute
{
    public RealYoloIntegrationFactAttribute()
    {
        if (Skip != null)
            return;

        var testVideoPath = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_AI_TEST_VIDEO");
        if (string.IsNullOrWhiteSpace(testVideoPath) || !File.Exists(testVideoPath))
        {
            Skip = "Set MIXCUT_LOCAL_AI_TEST_VIDEO to an existing video file to run the real YOLO provider integration check.";
            return;
        }

        var modelRoot = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT");
        if (string.IsNullOrWhiteSpace(modelRoot))
        {
            modelRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Mixcut",
                "Models");
        }

        if (!File.Exists(Path.Combine(modelRoot, "detection", "yolov8n.onnx")))
            Skip = "Install the YOLO model or set MIXCUT_LOCAL_MODEL_ROOT to run the real YOLO provider integration check.";

        var env = new FfmpegEnvironment();
        if (!env.Detect() || string.IsNullOrWhiteSpace(env.FfmpegPath))
            Skip = "FFmpeg is required to run the real YOLO provider integration check.";
    }
}

// ==================== ClipSegment ====================
