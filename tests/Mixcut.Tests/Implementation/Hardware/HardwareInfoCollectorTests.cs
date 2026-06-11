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

public class HardwareInfoCollectorTests
{
    [Fact]
    public void PathPrivacySanitizer_CreateSourceReference_UsesQuickHashByDefault()
    {
        var root = CreateTempDirectory();
        try
        {
            var sourcePath = Path.Combine(root, "clip.mp4");
            File.WriteAllBytes(sourcePath, Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray());

            var source = PathPrivacySanitizer.CreateSourceReference(sourcePath);
            var deep = PathPrivacySanitizer.CreateSourceReference(sourcePath, includeFullSha256: true);

            Assert.Equal(source.QuickHash, source.FileHash);
            Assert.Null(source.FullSha256);
            Assert.NotNull(deep.FullSha256);
            Assert.Equal(PathPrivacySanitizer.ComputeFullSha256(sourcePath), deep.FullSha256);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void PathPrivacySanitizer_SanitizeText_CoversUncLongPathAndFileUri()
    {
        var text = @"unc=\\server\share\素材\clip.mp4 long=\\?\C:\private\video.mov uri=file:///C:/Users/GSH/Desktop/a.mp4";

        var sanitized = PathPrivacySanitizer.SanitizeText(text);

        Assert.DoesNotContain(@"\\server\share", sanitized);
        Assert.DoesNotContain(@"\\?\C:\private", sanitized);
        Assert.DoesNotContain("file:///C:/Users/GSH", sanitized);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(sanitized, "<path:").Count);
    }

    [Fact]
    public void LogManager_LogEvent_SanitizesExceptionPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var privatePath = Path.Combine(root, "private", "missing-model.onnx");

            logManager.LogEvent(
                DiagnosticLogLevel.Warning,
                "diagnostic.exception.path_test",
                "path test",
                "diagnostic",
                exception: new FileNotFoundException($"missing {privatePath}", privatePath));

            var eventJson = File.ReadAllText(Directory.EnumerateFiles(Path.Combine(root, "logs", "events"), "*.jsonl").Single());
            Assert.Contains("\"event_name\":\"diagnostic.exception.path_test\"", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(privatePath, eventJson);
            Assert.DoesNotContain(root, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SegmentFeatureBuilder_ComputesKeyFramesSpeechAndClusters()
    {
        var analysis = new VideoAnalysisResult
        {
            VideoPath = @"C:\media\forest-a.mp4",
            FrameInterval = 1,
            SpeechSegments = new List<SpeechSegment>
            {
                new() { StartSeconds = 1.2, EndSeconds = 2.8 }
            },
            SceneChangeTimestamps = new List<double> { 2.0 },
            FrameDifferences = new List<double> { 0.1, 0.2, 0.3, 0.4 }
        };
        for (var i = 0; i < 5; i++)
        {
            analysis.Frames.Add(new FrameFeatures
            {
                Timestamp = i,
                Brightness = 0.4 + i * 0.02,
                Sharpness = 0.7,
                ColorVariance = 0.2,
                EdgeDensity = 0.3,
                AverageHash = (ulong)(100 + i),
                PerceptualHash = (ulong)(200 + i),
                ColorHistogram = Enumerable.Repeat(1.0 / 12.0, 12).ToList()
            });
        }

        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 4
            }
        };

        new SegmentFeatureBuilder().ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var segment = segments.Single();
        Assert.NotNull(segment.Features);
        Assert.InRange(segment.Features!.KeyFrames.Count, 1, 3);
        Assert.Equal(12, segment.Features.MeanColorHistogram.Count);
        Assert.NotEqual(0UL, segment.Features.RepresentativePerceptualHash);
        Assert.Equal("Forest", segment.SemanticInfo!.Category);
        Assert.True(segment.SemanticInfo!.HasSpeech);
        Assert.True(segment.SemanticInfo.SpeechOverlapSeconds > 0);
        var speech = Assert.Single(segment.SemanticInfo.SpeechSegments);
        Assert.Equal(1.2, speech.StartSeconds, precision: 6);
        Assert.Equal(2.8, speech.EndSeconds, precision: 6);
        Assert.True(segment.SemanticInfo.ClusterId >= 0);
    }

    [Fact]
    public void SegmentFeatureBuilder_NoAudioSegment_DoesNotMarkSpeech()
    {
        var analysis = BuildAnalysisWithFrames(
            @"C:\media\ocean-wave.mp4",
            new SpeechSegment { StartSeconds = 0, EndSeconds = 10 });
        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 1,
                DurationSeconds = 2,
                HasAudio = false
            }
        };

        new SegmentFeatureBuilder().ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        Assert.False(segments.Single().SemanticInfo!.HasSpeech);
        Assert.Equal(0, segments.Single().SemanticInfo!.SpeechOverlapSeconds);
    }

    [Fact]
    public void SegmentFeatureBuilder_NoFramesStillKeepsSpeechSegments()
    {
        var analysis = new VideoAnalysisResult
        {
            VideoPath = @"C:\media\talking-head.mp4",
            SpeechSegments = new List<SpeechSegment>
            {
                new() { StartSeconds = 1, EndSeconds = 5, Confidence = 0.88, Source = "test-vad" }
            }
        };
        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 2,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder().ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var semantic = segments.Single().SemanticInfo!;
        Assert.True(semantic.HasSpeech);
        Assert.Equal(2, semantic.SpeechOverlapSeconds, precision: 6);
        var speech = Assert.Single(semantic.SpeechSegments);
        Assert.Equal(1, speech.StartSeconds, precision: 6);
        Assert.Equal(5, speech.EndSeconds, precision: 6);
        Assert.Equal("test-vad", speech.Source);
        Assert.Contains("NoFrameAnalysis", semantic.FallbackReason);
    }

    [Fact]
    public void SegmentFeatureBuilder_ClampsSpeechOverlapToSegmentDuration()
    {
        var analysis = BuildAnalysisWithFrames(
            @"C:\media\river-creek.mp4",
            new SpeechSegment { StartSeconds = 0, EndSeconds = 10 });
        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 1,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder().ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        Assert.True(segments.Single().SemanticInfo!.HasSpeech);
        Assert.Equal(2, segments.Single().SemanticInfo!.SpeechOverlapSeconds, precision: 6);
        var speech = Assert.Single(segments.Single().SemanticInfo!.SpeechSegments);
        Assert.Equal(0, speech.StartSeconds, precision: 6);
        Assert.Equal(10, speech.EndSeconds, precision: 6);
    }

    [Theory]
    [InlineData("mixkit-waterfall-in-forest-2213-full-hd.mp4", "Waterfall")]
    [InlineData("mixkit-aerial-shot-approaches-a-small-stream-of-water-in-the-50574-full-hd.mp4", "Aerial")]
    [InlineData("mixkit-a-small-creek-runs-down-a-rocky-terrain-in-the-50575-full-hd.mp4", "River")]
    [InlineData("mixkit-turquoise-ocean-background-with-foaming-waves-2091-hd-ready.mp4", "Wave")]
    [InlineData("mixkit-touring-a-beach-from-above-42501-full-hd.mp4", "Beach")]
    [InlineData("mixkit-sunset-on-a-beach-44490-full-hd.mp4", "Sunset")]
    [InlineData("mixkit-view-of-the-ocean-from-the-top-of-a-peninsula-42498-full-hd.mp4", "Ocean")]
    public void SegmentFeatureBuilder_AssignsFineGrainedCategory(string fileName, string expectedCategory)
    {
        var analysis = BuildAnalysisWithFrames(Path.Combine(@"C:\media", fileName));
        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder().ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        Assert.Equal(expectedCategory, segments.Single().SemanticInfo!.Category);
    }

    [Fact]
    public void RuleBasedSemanticTagProvider_EmitsPrimaryCategoryAndTags()
    {
        var provider = new RuleBasedSemanticTagProvider();
        var result = provider.Analyze(new SemanticTagProviderContext
        {
            Segment = new VideoSegment { SourceFilePath = @"C:\media\mixkit-waterfall-in-forest.mp4" }
        });

        Assert.Equal("Waterfall", result.PrimaryCategory);
        Assert.Equal("RuleBased", result.CategorySource);
        Assert.Contains("waterfall", result.Tags);
        Assert.Contains("nature", result.Tags);
        Assert.InRange(result.CategoryConfidence, 0.8, 1.0);
    }

    [Fact]
    public void MainViewModel_BuildReadableMaterialAnalysisDetails_UsesReadableRuntimeLabels()
    {
        var media = new MediaInfo
        {
            Path = @"C:\media\demo-product.mp4",
            FileName = "demo-product.mp4",
            AnalysisStatusText = "Done",
            PrimaryCategory = "Product",
            CategorySource = "ManualOverride",
            CategoryConfidence = 0.91,
            SemanticTagsPreview = "product, cta",
            ClusterId = 7,
            HasSpeech = true,
            HasProduct = true,
            HasTextOverlay = true,
            SemanticSummary = new SegmentSemanticInfo
            {
                Objects = new List<string> { "phone" },
                TextTags = new List<string> { "price" },
                ClusterDistance = 0.123,
                SpeechOverlapSeconds = 2.5,
                SpeechSegments = new List<SpeechSegment>
                {
                    new() { StartSeconds = 0, EndSeconds = 2.5 }
                }
            }
        };
        var analysis = new VideoAnalysisResult
        {
            VideoPath = media.Path,
            CacheKey = "cache-product-001",
            SpeechSegments = new List<SpeechSegment>
            {
                new() { StartSeconds = 0, EndSeconds = 2.5 }
            }
        };
        analysis.Frames.Add(new FrameFeatures { PerceptualHash = 0x1234 });
        var source = new SourceReference { QuickHash = "quickhash123" };
        var method = typeof(MainViewModel).GetMethod(
            "BuildReadableMaterialAnalysisDetails",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var details = (string)method.Invoke(null, new object?[] { media, analysis, source })!;

        Assert.Contains("\u6587\u4ef6\u540d: demo-product.mp4", details);
        Assert.Contains("\u5206\u6790\u72b6\u6001: Done", details);
        Assert.Contains("\u5206\u6790\u7f13\u5b58: cache-product-001", details);
        Assert.Contains("AnalysisCacheStatus: Available", details);
        Assert.Contains("QuickHash: quickhash123", details);
        Assert.Contains("PrimaryCategory: Product", details);
        Assert.Contains("CategorySource: Manual", details);
        Assert.DoesNotContain("CategorySource: ManualOverride", details);
        Assert.Contains("Tags: product, cta", details);
        Assert.Contains("Objects: phone", details);
        Assert.Contains("TextTags: price", details);
        Assert.Contains("ClusterDistance: 0.123", details);
        Assert.Contains("KeyFrameCount: 1", details);
        Assert.Contains("pHash: 1234", details);
        Assert.Contains("HasSpeech:", details);
        Assert.Contains("SpeechSegments: 1", details);
        Assert.Contains("SpeechOverlapSeconds: 2.50", details);
        Assert.Contains("HasProduct:", details);
        Assert.Contains("HasTextOverlay:", details);
        Assert.Contains("RecommendedBgmMood: clean, commercial, upbeat", details);
        Assert.Contains("RecommendedBgmEnergy: Medium", details);
        Assert.Contains("RecommendedBgmBpmRange: 90-130", details);
    }

    [Fact]
    public void MainViewModel_BuildReadableMaterialAnalysisDetails_UsesSemanticSpeechSegmentsWhenAnalysisMissing()
    {
        var media = new MediaInfo
        {
            FileName = "manual-only.mp4",
            AnalysisStatusText = "未分析",
            PrimaryCategory = "Nature",
            SemanticSummary = new SegmentSemanticInfo
            {
                SpeechSegments = new List<SpeechSegment>
                {
                    new() { StartSeconds = 1, EndSeconds = 2 },
                    new() { StartSeconds = 4, EndSeconds = 5 }
                }
            }
        };
        var method = typeof(MainViewModel).GetMethod(
            "BuildReadableMaterialAnalysisDetails",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var details = (string)method.Invoke(null, new object?[] { media, null, null })!;

        Assert.Contains("AnalysisCacheStatus: NotAnalyzed", details);
        Assert.Contains("QuickHash: -", details);
        Assert.Contains("SpeechSegments: 2", details);
        Assert.Contains("\u5206\u6790\u7f13\u5b58: -", details);
    }

    [Fact]
    public void MediaInfo_CategorySourceText_ShowsManualForManualOverride()
    {
        Assert.Equal("Manual", new MediaInfo { CategorySource = "ManualOverride" }.CategorySourceText);
        Assert.Equal("RuleBased", new MediaInfo { CategorySource = "RuleBased" }.CategorySourceText);
        Assert.Equal("-", new MediaInfo { CategorySource = "-" }.CategorySourceText);
    }

    [Fact]
    public void MainViewModel_ApplySemanticSummary_ShowsManualOverrideForUnanalyzedMaterial()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), "mixcut-manual-source.mp4");
        var media = new MediaInfo
        {
            Path = sourcePath,
            FileName = "mixcut-manual-source.mp4"
        };
        var manualOverride = new ManualSemanticOverride
        {
            SourcePath = sourcePath,
            PrimaryCategory = "Product",
            CategoryConfidence = 0.96,
            Tags = new List<string> { "manual-product", "cta", "detail" },
            Objects = new List<string> { "phone" },
            TextTags = new List<string> { "price" },
            HasSpeech = false,
            HasProduct = true,
            HasTextOverlay = true,
            Notes = "manual note"
        };
        var method = typeof(MainViewModel).GetMethod(
            "ApplySemanticSummary",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        method.Invoke(null, new object?[] { media, null, new[] { manualOverride } });

        Assert.Equal("未分析", media.AnalysisStatusText);
        Assert.Equal("Product", media.PrimaryCategory);
        Assert.Equal("manual-product, cta, detail", media.SemanticTagsPreview);
        Assert.Equal("ManualOverride", media.CategorySource);
        Assert.Equal("Manual", media.CategorySourceText);
        Assert.Equal(0.96, media.CategoryConfidence);
        Assert.False(media.HasSpeech);
        Assert.True(media.HasProduct);
        Assert.True(media.HasTextOverlay);
        Assert.NotNull(media.SemanticSummary);
        Assert.True(media.SemanticSummary!.IsManualOverride);
        Assert.Equal("ManualOverride", media.SemanticSummary.CategorySource);
        Assert.Contains("manual-product", media.SemanticSummary.ManualTags);
        Assert.Contains("phone", media.SemanticSummary.Objects);
        Assert.Contains("price", media.SemanticSummary.TextTags);
        Assert.Equal("manual note", media.SemanticSummary.ManualNotes);
    }

    [Fact]
    public void MainViewModel_ApplySemanticSummary_ManualOverrideWinsMaterialListSummary()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), "mixcut-manual-analyzed-source.mp4");
        var media = new MediaInfo
        {
            Path = sourcePath,
            FileName = "mixcut-manual-analyzed-source.mp4"
        };
        var analysis = new VideoAnalysisResult
        {
            VideoPath = sourcePath,
            Status = AnalysisStatus.Completed,
            SegmentSemantics = new List<SegmentSemanticCacheItem>
            {
                new()
                {
                    StartSeconds = 0,
                    DurationSeconds = 2,
                    SemanticInfo = new SegmentSemanticInfo
                    {
                        PrimaryCategory = "Product",
                        CategorySource = "ManualOverride",
                        CategoryConfidence = 1,
                        IsManualOverride = true,
                        Tags = new List<string> { "manual-product", "cta" },
                        ManualTags = new List<string> { "manual-product", "cta" },
                        EffectiveTags = new List<string> { "manual-product", "cta", "price" },
                        HasProduct = true,
                        HasTextOverlay = true
                    }
                },
                new()
                {
                    StartSeconds = 2,
                    DurationSeconds = 2,
                    SemanticInfo = new SegmentSemanticInfo
                    {
                        PrimaryCategory = "Nature",
                        CategorySource = "RuleBased",
                        CategoryConfidence = 0.8,
                        Tags = new List<string> { "nature", "forest" }
                    }
                },
                new()
                {
                    StartSeconds = 4,
                    DurationSeconds = 2,
                    SemanticInfo = new SegmentSemanticInfo
                    {
                        PrimaryCategory = "Nature",
                        CategorySource = "RuleBased",
                        CategoryConfidence = 0.7,
                        Tags = new List<string> { "nature", "river" }
                    }
                }
            }
        };
        var method = typeof(MainViewModel).GetMethod(
            "ApplySemanticSummary",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        method.Invoke(null, new object?[] { media, analysis, null });

        Assert.Equal("Product", media.PrimaryCategory);
        Assert.Equal("manual-product, cta, price", media.SemanticTagsPreview);
        Assert.Equal("ManualOverride", media.CategorySource);
        Assert.Equal("Manual", media.CategorySourceText);
        Assert.True(media.HasProduct);
        Assert.True(media.HasTextOverlay);
        Assert.True(media.SemanticSummary!.IsManualOverride);
        Assert.DoesNotContain("nature", media.SemanticTagsPreview, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MainViewModel_BuildMaterialAnalysisDetailsPrompt_OffersEditEntry()
    {
        var method = typeof(MainViewModel).GetMethod(
            "BuildMaterialAnalysisDetailsPrompt",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var prompt = (string)method.Invoke(null, new object?[] { "PrimaryCategory: Product", true })!;

        Assert.Contains("PrimaryCategory: Product", prompt);
        Assert.Contains("是否继续编辑该素材的语义标签？", prompt);
    }

    [Fact]
    public void MainViewModel_BuildMaterialAnalysisDetailsPrompt_ExplainsCachedDetailsWhenSourceFileMissing()
    {
        var method = typeof(MainViewModel).GetMethod(
            "BuildMaterialAnalysisDetailsPrompt",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var prompt = (string)method.Invoke(null, new object?[] { "PrimaryCategory: Product", false })!;

        Assert.Contains("PrimaryCategory: Product", prompt);
        Assert.Contains("已缓存", prompt);
        Assert.Contains("是否继续编辑该素材的语义标签？", prompt);
    }

    [Fact]
    public void MainViewModel_SemanticEditDialogResult_RepresentsSaveAndClearActions()
    {
        var resultType = typeof(MainViewModel).GetNestedType(
            "SemanticEditDialogResult",
            BindingFlags.NonPublic)!;
        var clear = resultType.GetProperty("Clear", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        var clearRequested = resultType.GetProperty("ClearRequested", BindingFlags.Public | BindingFlags.Instance)!;
        var overrideProperty = resultType.GetProperty("Override", BindingFlags.Public | BindingFlags.Instance)!;

        Assert.True((bool)clearRequested.GetValue(clear)!);
        Assert.Null(overrideProperty.GetValue(clear));

        var semanticOverride = new ManualSemanticOverride
        {
            PrimaryCategory = "Product",
            Tags = new List<string> { "manual-product" }
        };
        var save = resultType.GetMethod("Save", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, new object[] { semanticOverride })!;

        Assert.False((bool)clearRequested.GetValue(save)!);
        Assert.Same(semanticOverride, overrideProperty.GetValue(save));
    }

    [Fact]
    public void MainViewModel_SplitSemanticTags_AcceptsChineseAndAsciiDelimiters()
    {
        var method = typeof(MainViewModel).GetMethod(
            "SplitSemanticTags",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var tags = (List<string>)method.Invoke(
            null,
            new object?[] { "product\uff0c closeup; price\uff1bcta\nmanual, Product" })!;

        Assert.Equal(new[] { "product", "closeup", "price", "cta", "manual" }, tags);
    }

    [Fact]
    public void ManualOverrideSemanticTagProvider_ManualTagsWinOverFallback()
    {
        var provider = new ManualOverrideSemanticTagProvider(new[]
        {
            new ManualSemanticOverride
            {
                SegmentId = "seg1",
                PrimaryCategory = "Product",
                Tags = new List<string> { "product-close-up" },
                Objects = new List<string> { "phone" },
                TextTags = new List<string> { "price-text" }
            }
        });

        var result = provider.Analyze(new SemanticTagProviderContext
        {
            Segment = new VideoSegment
            {
                SegmentId = "seg1",
                SourceFilePath = @"C:\media\forest.mp4"
            }
        });

        Assert.Equal("Product", result.PrimaryCategory);
        Assert.Equal("ManualOverride", result.CategorySource);
        Assert.Contains("product-close-up", result.Tags);
        Assert.Contains("phone", result.Objects);
        Assert.Contains("price-text", result.TextTags);
    }

    [Fact]
    public void AiAnalysisSemanticTagProvider_UsesVisualOcrAndTranscriptSignals()
    {
        var analysis = BuildAnalysisWithFrames(@"C:\media\plain-clip.mp4");
        analysis.AiAnalysis = new AiAnalysisResult
        {
            VisualTags = new List<VisualTag>
            {
                new()
                {
                    Name = "phone",
                    Confidence = 0.96,
                    StartSeconds = 0.25,
                    EndSeconds = 1.5
                }
            },
            OcrBlocks = new List<OcrTextBlock>
            {
                new()
                {
                    Text = "$19 buy now",
                    Confidence = 0.91,
                    StartSeconds = 0.5,
                    EndSeconds = 1.8
                }
            },
            TranscriptSegments = new List<TranscriptSegment>
            {
                new()
                {
                    Text = "follow and buy today",
                    StartSeconds = 0.8,
                    EndSeconds = 2.2
                }
            },
            ImageEmbeddings = new List<ImageEmbedding>
            {
                new()
                {
                    Provider = "MobileCLIP",
                    StartSeconds = 0.4,
                    EndSeconds = 1.4,
                    Dimensions = 3,
                    Vector = new List<float> { 1, 0, 0 }
                },
                new()
                {
                    Provider = "MobileCLIP",
                    StartSeconds = 1.4,
                    EndSeconds = 2.4,
                    Dimensions = 3,
                    Vector = new List<float> { 1, 0, 0 }
                }
            }
        };
        var segments = new List<VideoSegment>
        {
            new()
            {
                SegmentId = "ai_seg",
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2.5,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder(new AiAnalysisSemanticTagProvider())
            .ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var semantic = segments.Single().SemanticInfo!;
        Assert.Equal("AiAnalysis", semantic.CategorySource);
        Assert.Equal("Product", semantic.PrimaryCategory);
        Assert.True(semantic.HasProduct);
        Assert.True(semantic.HasTextOverlay);
        Assert.True(semantic.HasSpeech);
        Assert.Equal("MobileCLIP", semantic.ImageEmbeddingProvider);
        Assert.Equal(2, semantic.ImageEmbeddingCount);
        Assert.Equal(new[] { 1.0, 0.0, 0.0 }, semantic.ImageEmbeddingVector);
        Assert.Contains("phone", semantic.Tags);
        Assert.Contains("text_overlay", semantic.Tags);
        Assert.Contains("price", semantic.Tags);
        Assert.Contains("speech", semantic.Tags);
        Assert.Contains("clip_embedding", semantic.Tags);

        var cached = Assert.Single(analysis.SegmentSemantics);
        Assert.Equal("ai_seg", cached.SegmentId);
        Assert.Equal("AiAnalysis", cached.SemanticInfo.CategorySource);
        Assert.True(cached.SemanticInfo.HasProduct);
        Assert.True(cached.SemanticInfo.HasTextOverlay);
        Assert.True(cached.SemanticInfo.HasSpeech);
        Assert.Equal(2, cached.SemanticInfo.ImageEmbeddingCount);
    }

    [Fact]
    public void AiAnalysisSemanticTagProvider_SurfaceLocalAiPolicyFallbackWarnings()
    {
        var analysis = BuildAnalysisWithFrames(@"C:\media\plain-clip.mp4");
        analysis.AiAnalysis = new AiAnalysisResult
        {
            Provider = "LocalAiAnalyzer",
            Warnings = new List<string>
            {
                "LocalAiPolicy:LocalAiModeRulesOnly",
                "LocalAiPolicy:YoloDisabledByRequestedRulesOnlyMode"
            }
        };
        var segments = new List<VideoSegment>
        {
            new()
            {
                SegmentId = "policy_fallback_seg",
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder(new AiAnalysisSemanticTagProvider())
            .ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var semantic = segments.Single().SemanticInfo!;
        Assert.Equal("RuleBased", semantic.CategorySource);
        Assert.Contains("AiAnalysisNoSegmentSignal", semantic.FallbackReason);
        Assert.Contains("LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly", semantic.FallbackReason);
        Assert.Contains("LocalAiFallback:LocalAiPolicy:YoloDisabledByRequestedRulesOnlyMode", semantic.FallbackReason);

        var cached = Assert.Single(analysis.SegmentSemantics);
        Assert.Equal("policy_fallback_seg", cached.SegmentId);
        Assert.Contains("LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly", cached.SemanticInfo.FallbackReason);
    }

    [Fact]
    public void ManualOverrideSemanticTagProvider_InheritsAiFlagsWhenManualOnlySetsTags()
    {
        var analysis = BuildAnalysisWithFrames(@"C:\media\manual-ai-bridge.mp4");
        analysis.AiAnalysis = new AiAnalysisResult
        {
            VisualTags = new List<VisualTag>
            {
                new()
                {
                    Name = "phone",
                    Confidence = 0.94,
                    StartSeconds = 0,
                    EndSeconds = 2
                }
            },
            OcrBlocks = new List<OcrTextBlock>
            {
                new()
                {
                    Text = "buy now",
                    Confidence = 0.88,
                    StartSeconds = 0,
                    EndSeconds = 2
                }
            },
            TranscriptSegments = new List<TranscriptSegment>
            {
                new()
                {
                    Text = "subscribe for more",
                    StartSeconds = 0,
                    EndSeconds = 2
                }
            }
        };
        var provider = new ManualOverrideSemanticTagProvider(
            new[]
            {
                new ManualSemanticOverride
                {
                    SegmentId = "manual_ai_seg",
                    PrimaryCategory = "Lifestyle",
                    Tags = new List<string> { "operator-choice" }
                }
            },
            new AiAnalysisSemanticTagProvider());
        var segments = new List<VideoSegment>
        {
            new()
            {
                SegmentId = "manual_ai_seg",
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder(provider).ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var semantic = segments.Single().SemanticInfo!;
        Assert.Equal("ManualOverride", semantic.CategorySource);
        Assert.Equal("Lifestyle", semantic.PrimaryCategory);
        Assert.True(semantic.IsManualOverride);
        Assert.True(semantic.HasProduct);
        Assert.True(semantic.HasTextOverlay);
        Assert.True(semantic.HasSpeech);
        Assert.Contains("operator-choice", semantic.Tags);
        Assert.Contains("phone", semantic.Tags);
        Assert.Contains("text_overlay", semantic.Tags);
        Assert.Contains("speech", semantic.Tags);
    }

    [Fact]
    public void SegmentFeatureBuilder_ManualOverrideByPathHashWinsAndMergesFallbackTags()
    {
        var analysis = BuildAnalysisWithFrames(
            @"C:\media\forest-demo.mp4",
            new SpeechSegment { StartSeconds = 0, EndSeconds = 5 });
        var provider = new ManualOverrideSemanticTagProvider(new[]
        {
            new ManualSemanticOverride
            {
                PathHash = ManualOverrideSemanticTagProvider.ComputePathHash(analysis.VideoPath),
                PrimaryCategory = "Product",
                Tags = new List<string> { "product-close-up" },
                HasSpeech = false,
                HasProduct = true,
                HasTextOverlay = true,
                Notes = "manual review"
            }
        });
        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder(provider).ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var semantic = segments.Single().SemanticInfo!;
        Assert.Equal("Product", semantic.PrimaryCategory);
        Assert.Equal("ManualOverride", semantic.CategorySource);
        Assert.True(semantic.IsManualOverride);
        Assert.Contains("product-close-up", semantic.ManualTags);
        Assert.Contains("product-close-up", semantic.Tags);
        Assert.Contains("forest", semantic.Tags);
        Assert.False(semantic.HasSpeech);
        Assert.Equal(0, semantic.SpeechOverlapSeconds);
        Assert.True(semantic.HasProduct);
        Assert.True(semantic.HasTextOverlay);
        Assert.Equal("manual review", semantic.ManualNotes);
    }

    [Fact]
    public async Task ManualSemanticOverrideStore_SaveLoadClear_AllowsRuleBasedFallbackAfterClear()
    {
        var root = CreateTempDirectory();
        var sourcePath = Path.Combine(root, "forest-product.mp4");
        try
        {
            var store = new ManualSemanticOverrideStore(root);
            await store.SaveAsync(new ManualSemanticOverride
            {
                SourcePath = sourcePath,
                PrimaryCategory = "Product",
                Tags = new List<string> { "manual-product" },
                HasProduct = true,
                Notes = "operator override"
            });

            var loaded = await store.LoadAllAsync();
            var saved = Assert.Single(loaded);
            Assert.StartsWith("path-", saved.SourceId);
            Assert.False(string.IsNullOrWhiteSpace(saved.PathHash));

            var manualProvider = new ManualOverrideSemanticTagProvider(loaded);
            var manual = manualProvider.Analyze(new SemanticTagProviderContext
            {
                Segment = new VideoSegment { SourceFilePath = sourcePath }
            });
            Assert.Equal("ManualOverride", manual.CategorySource);
            Assert.Equal("Product", manual.PrimaryCategory);
            Assert.Contains("manual-product", manual.Tags);

            await store.ClearAsync(saved);
            var cleared = await store.LoadAllAsync();
            Assert.Empty(cleared);

            var fallbackProvider = new ManualOverrideSemanticTagProvider(cleared);
            var fallback = fallbackProvider.Analyze(new SemanticTagProviderContext
            {
                Segment = new VideoSegment { SourceFilePath = sourcePath }
            });
            Assert.Equal("RuleBased", fallback.CategorySource);
            Assert.Equal("Forest", fallback.PrimaryCategory);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SegmentFeatureBuilder_FallsBackToRuleBasedWhenSemanticProviderFails()
    {
        var analysis = BuildAnalysisWithFrames(@"C:\media\ocean-wave.mp4");
        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder(new ThrowingSemanticTagProvider()).ComputeFeatures(
            segments,
            new List<VideoAnalysisResult> { analysis });

        var semantic = segments.Single().SemanticInfo!;
        Assert.Equal("Wave", semantic.PrimaryCategory);
        Assert.Equal("RuleBased", semantic.CategorySource);
        Assert.Contains("ThrowingProviderFailed", semantic.FallbackReason);
        Assert.Contains("wave", semantic.Tags);
    }

    [Fact]
    public void SegmentFeatureBuilder_WritesSegmentSemanticsIntoAnalysisResult()
    {
        var analysis = BuildAnalysisWithFrames(@"C:\media\forest-a.mp4");
        var segments = new List<VideoSegment>
        {
            new()
            {
                SegmentId = "seg_cache",
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2
            }
        };

        new SegmentFeatureBuilder().ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var cached = Assert.Single(analysis.SegmentSemantics);
        Assert.Equal("seg_cache", cached.SegmentId);
        Assert.Equal("Forest", cached.SemanticInfo.PrimaryCategory);
        Assert.Contains("forest", cached.SemanticInfo.Tags);
    }

    [Fact]
    public void VideoAnalysisService_ParseSilenceRanges_ProducesExpectedRanges()
    {
        var stderr = "[silencedetect] silence_start: 1.25\n[silencedetect] silence_end: 2.5 | silence_duration: 1.25";

        var ranges = VideoAnalysisService.ParseSilenceRanges(stderr, durationSeconds: 5);

        var range = Assert.Single(ranges);
        Assert.Equal(1.25, range.Start, precision: 3);
        Assert.Equal(2.5, range.End, precision: 3);
    }

    private static VideoAnalysisResult BuildAnalysisWithFrames(string path, params SpeechSegment[] speechSegments)
    {
        var analysis = new VideoAnalysisResult
        {
            VideoPath = path,
            FrameInterval = 1,
            SpeechSegments = speechSegments.ToList(),
            FrameDifferences = new List<double> { 0.1, 0.2, 0.1 }
        };

        for (var i = 0; i < 4; i++)
        {
            analysis.Frames.Add(new FrameFeatures
            {
                Timestamp = i,
                Brightness = 0.5,
                Sharpness = 0.7,
                ColorVariance = 0.2,
                EdgeDensity = 0.3,
                AverageHash = (ulong)(100 + i),
                PerceptualHash = (ulong)(200 + i),
                ColorHistogram = Enumerable.Repeat(1.0 / 12.0, 12).ToList()
            });
        }

        return analysis;
    }

    private static VideoSegment MakePlanningSegment(
        string id,
        string path,
        int sourceIndex,
        double start,
        double duration,
        string category,
        string[] tags,
        string energy = "Medium",
        bool hasSpeech = false,
        bool hasProduct = false,
        bool hasText = false)
    {
        return new VideoSegment
        {
            SegmentId = id,
            SourceFilePath = path,
            SourceIndex = sourceIndex,
            StartSeconds = start,
            DurationSeconds = duration,
            Score = 0.8,
            Features = new SegmentFeatures { MeanSharpness = 0.8, TotalFrameCount = 1, BlackFrameCount = 0 },
            SemanticInfo = new SegmentSemanticInfo
            {
                PrimaryCategory = category,
                Category = category,
                Tags = tags.ToList(),
                Objects = tags.Contains("person") ? new List<string> { "person" } : new List<string>(),
                TextTags = hasText ? new List<string> { "text_overlay" } : new List<string>(),
                CategorySource = "Test",
                CategoryConfidence = 1,
                Energy = energy,
                HasSpeech = hasSpeech,
                HasProduct = hasProduct,
                HasTextOverlay = hasText,
                QualityScore = 0.8,
                ClusterId = sourceIndex
            }
        };
    }

    private sealed class ThrowingSemanticTagProvider : ISemanticTagProvider
    {
        public string Name => "ThrowingProvider";

        public SemanticTagProviderResult Analyze(SemanticTagProviderContext context)
        {
            throw new InvalidOperationException("boom");
        }
    }

    [Fact]
    public void MainViewModel_BuildTimedAudioOverlays_PreservesMissingPlacementForValidationAudit()
    {
        var missingSfxPath = Path.Combine(Path.GetTempPath(), $"mixcut_missing_sfx_{Guid.NewGuid():N}.wav");
        var missingVoicePath = Path.Combine(Path.GetTempPath(), $"mixcut_missing_voice_{Guid.NewGuid():N}.m4a");
        var plan = new AudioMixPlan
        {
            SfxPlacements = new List<SfxPlacement>
            {
                new()
                {
                    AudioAssetId = "sfx_missing",
                    AudioFilePath = missingSfxPath,
                    StartSeconds = 1.25,
                    VolumeDb = -10
                }
            },
            VoicePlacements = new List<VoicePlacement>
            {
                new()
                {
                    AudioAssetId = "voice_missing",
                    AudioFilePath = missingVoicePath,
                    StartSeconds = 3.5,
                    VolumeDb = -6
                }
            }
        };
        var method = typeof(MainViewModel).GetMethod(
            "BuildTimedAudioOverlays",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (IReadOnlyList<TimedAudioOverlay>)method.Invoke(
            null,
            new object?[] { plan, Array.Empty<AudioAssetMetadata>() })!;

        Assert.Equal(2, result.Count);
        Assert.Contains(result, overlay => overlay.FilePath == missingSfxPath && Math.Abs(overlay.StartSeconds - 1.25) < 0.001);
        Assert.Contains(result, overlay => overlay.FilePath == missingVoicePath && Math.Abs(overlay.StartSeconds - 3.5) < 0.001);
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mixcut_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void HardwareInfoCollector_Collect_ContainsOsAndDotNetLines()
    {
        // Arrange
        FfmpegEnvironment? env = null;

        // Act
        var text = HardwareInfoCollector.Collect(env);

        // Assert
        Assert.Contains("[OS]", text);
        Assert.Contains(".NET", text);
    }

    [Fact]
    public void HardwareInfoCollector_Collect_ContainsGpuSectionEvenWithoutGpu()
    {
        // Arrange
        FfmpegEnvironment? env = null;

        // Act
        var text = HardwareInfoCollector.Collect(env);

        // Assert
        Assert.Contains("[GPU]", text);
    }

    [Fact]
    public void HardwareInfoCollector_Collect_NullFfmpegDoesNotThrow()
    {
        // Arrange
        FfmpegEnvironment? env = null;

        // Act
        var exception = Record.Exception(() => HardwareInfoCollector.Collect(env));

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public void HardwareInfoCollector_Collect_SanitizesFfmpegPath()
    {
        // Arrange
        var root = CreateTempDirectory();
        try
        {
            var privatePath = Path.Combine(root, "private-bin", "ffmpeg.exe");
            var env = new FfmpegEnvironment();
            typeof(FfmpegEnvironment)
                .GetProperty(nameof(FfmpegEnvironment.FfmpegPath))!
                .SetValue(env, privatePath);

            // Act
            var text = HardwareInfoCollector.Collect(env);

            // Assert
            Assert.Contains("Path: <path:", text);
            Assert.DoesNotContain(privatePath, text);
            Assert.DoesNotContain(root, text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

// ==================== 诊断包 ====================
