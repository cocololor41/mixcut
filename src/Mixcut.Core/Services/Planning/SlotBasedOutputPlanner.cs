using Mixcut.Core.Models;
using Mixcut.Core.Models.Planning;

namespace Mixcut.Core.Services.Planning;

public sealed class SlotBasedOutputPlanner
{
    private readonly ITimelineStructurePlanner _timelinePlanner;
    private readonly ISlotBasedSegmentSelector _selector;

    public SlotBasedOutputPlanner(
        ITimelineStructurePlanner? timelinePlanner = null,
        ISlotBasedSegmentSelector? selector = null)
    {
        _timelinePlanner = timelinePlanner ?? new TimelineStructurePlanner();
        _selector = selector ?? new SlotBasedSegmentSelector();
    }

    public SlotBasedPlanResult BuildPlan(
        IReadOnlyList<VideoSegment> candidates,
        double targetDurationSeconds,
        MixcutStylePreset preset,
        ContentProfile profile)
    {
        var slots = _timelinePlanner.BuildSlots(targetDurationSeconds, preset, profile);
        if (profile == ContentProfile.TalkingHead && candidates.All(candidate => candidate.SemanticInfo?.HasSpeech != true))
        {
            return new SlotBasedPlanResult
            {
                Enabled = false,
                FallbackReason = "TalkingHeadNoSpeech",
                TimelineSlots = slots.ToList()
            };
        }

        var selected = new List<SelectedSegment>();
        var outputCursor = 0.0;
        foreach (var slot in slots)
        {
            var segment = _selector.SelectBestSegment(
                slot,
                candidates,
                selected,
                preset,
                profile,
                out var score);
            if (segment == null && selected.Count > 0)
            {
                segment = _selector.SelectBestSegment(
                    slot,
                    candidates,
                    selected,
                    preset,
                    profile,
                    out score,
                    allowReuse: true);
            }

            if (segment == null)
            {
                return new SlotBasedPlanResult
                {
                    Enabled = false,
                    FallbackReason = $"NoSegmentForSlot:{slot.Index}",
                    TimelineSlots = slots.ToList(),
                    SelectedSegments = selected
                };
            }

            segment = ProtectTalkingHeadSpeechBoundary(profile, segment, score);

            selected.Add(new SelectedSegment
            {
                Segment = segment,
                SlotIndex = slot.Index,
                OutputStartSeconds = outputCursor,
                ScoreBreakdown = score
            });
            outputCursor += segment.DurationSeconds;
        }

        return new SlotBasedPlanResult
        {
            Enabled = true,
            TimelineSlots = slots.ToList(),
            SelectedSegments = selected,
            OutputPlan = new OutputVideoPlan
            {
                Segments = selected.Select(item => item.Segment).ToList(),
                TotalDurationSeconds = selected.Sum(item => item.Segment.DurationSeconds)
            }
        };
    }

    private static VideoSegment ProtectTalkingHeadSpeechBoundary(
        ContentProfile profile,
        VideoSegment segment,
        SlotScoreBreakdown score)
    {
        if (profile != ContentProfile.TalkingHead || segment.SemanticInfo?.HasSpeech != true)
            return segment;

        var speech = segment.SemanticInfo.SpeechSegments
            .Where(item => item.EndSeconds > item.StartSeconds)
            .Where(item => item.EndSeconds > segment.StartSeconds &&
                           item.StartSeconds < segment.StartSeconds + segment.DurationSeconds)
            .OrderBy(item => item.StartSeconds)
            .ToList();
        if (speech.Count == 0)
            return segment;

        var start = segment.StartSeconds;
        var end = segment.StartSeconds + segment.DurationSeconds;
        var adjustedStart = Math.Min(start, speech.Min(item => item.StartSeconds));
        var adjustedEnd = Math.Max(end, speech.Max(item => item.EndSeconds));
        if (Math.Abs(adjustedStart - start) < 0.001 &&
            Math.Abs(adjustedEnd - end) < 0.001)
        {
            return segment;
        }

        score.FallbackReasons.Add("SpeechBoundaryAdjusted");
        return segment.CloneWithTimeline(
            Math.Max(0, adjustedStart),
            Math.Max(0.1, adjustedEnd - Math.Max(0, adjustedStart)));
    }
}

public sealed class SlotBasedPlanResult
{
    public bool Enabled { get; init; }
    public string? FallbackReason { get; init; }
    public List<TimelineSlot> TimelineSlots { get; init; } = new();
    public List<SelectedSegment> SelectedSegments { get; init; } = new();
    public OutputVideoPlan? OutputPlan { get; init; }
}
