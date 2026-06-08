using Mixcut.Core.Models;
using Mixcut.Core.Models.Planning;

namespace Mixcut.Core.Services.Planning;

public interface ITimelineStructurePlanner
{
    IReadOnlyList<TimelineSlot> BuildSlots(
        double targetDurationSeconds,
        MixcutStylePreset preset,
        ContentProfile profile);
}

public sealed class TimelineStructurePlanner : ITimelineStructurePlanner
{
    public IReadOnlyList<TimelineSlot> BuildSlots(
        double targetDurationSeconds,
        MixcutStylePreset preset,
        ContentProfile profile)
    {
        var duration = Math.Max(1, targetDurationSeconds);
        return profile switch
        {
            ContentProfile.NatureMontage => BuildNature(duration),
            ContentProfile.ECommerceSelling => BuildCommerce(duration),
            ContentProfile.ProductShowcase => BuildProductShowcase(duration),
            ContentProfile.TalkingHead => BuildTalkingHead(duration),
            ContentProfile.ShopExploration => BuildShopExploration(duration),
            ContentProfile.Lifestyle => BuildLifestyle(duration),
            ContentProfile.CityFastCut => BuildCityFastCut(duration),
            ContentProfile.SportsEnergy => BuildSportsEnergy(duration),
            ContentProfile.FastMontage => BuildFast(duration),
            _ => BuildGeneral(duration, preset)
        };
    }

    private static IReadOnlyList<TimelineSlot> BuildNature(double duration)
    {
        return new[]
        {
            Slot(0, duration, 0.00, 0.15, ClipRole.Opening, VisualEnergy.Low, "wide", "aerial", "nature", "calm", "sky"),
            Slot(1, duration, 0.15, 0.70, ClipRole.Body, VisualEnergy.Medium, "nature", "forest", "river", "beach", "ocean", "outdoor"),
            Slot(2, duration, 0.70, 0.90, ClipRole.Climax, VisualEnergy.High, "high_motion", "waterfall", "wave", "fast"),
            Slot(3, duration, 0.90, 1.00, ClipRole.Ending, VisualEnergy.Low, "calm", "sunset", "sky", "wide", "ocean")
        };
    }

    private static IReadOnlyList<TimelineSlot> BuildCommerce(double duration)
    {
        return new[]
        {
            Slot(0, duration, 0.00, 0.10, ClipRole.Hook, VisualEnergy.High, "product", "person", "high_motion", "text_overlay"),
            Slot(1, duration, 0.10, 0.30, ClipRole.Body, VisualEnergy.Medium, true, false, "product"),
            Slot(2, duration, 0.30, 0.55, ClipRole.Detail, VisualEnergy.Medium, false, false, "closeup", "detail", "text_overlay"),
            Slot(3, duration, 0.55, 0.75, ClipRole.Proof, VisualEnergy.Medium, false, true, "person", "hand", "usage", "product"),
            Slot(4, duration, 0.75, 0.90, ClipRole.Price, VisualEnergy.High, false, false, "price", "offer", "discount", "text_overlay"),
            Slot(5, duration, 0.90, 1.00, ClipRole.CTA, VisualEnergy.High, false, true, "product", "person", "call_to_action", "text_overlay")
        };
    }

    private static IReadOnlyList<TimelineSlot> BuildProductShowcase(double duration)
    {
        return new[]
        {
            Slot(0, duration, 0.00, 0.18, ClipRole.Opening, VisualEnergy.Medium, true, false, "product", "wide"),
            Slot(1, duration, 0.18, 0.45, ClipRole.Detail, VisualEnergy.Low, true, false, "product", "closeup", "detail"),
            Slot(2, duration, 0.45, 0.70, ClipRole.Proof, VisualEnergy.Medium, true, true, "usage", "hand", "product"),
            Slot(3, duration, 0.70, 0.88, ClipRole.Climax, VisualEnergy.Medium, true, false, "comparison", "sharp", "detail"),
            Slot(4, duration, 0.88, 1.00, ClipRole.Ending, VisualEnergy.Low, true, false, "product", "brand")
        };
    }

    private static IReadOnlyList<TimelineSlot> BuildTalkingHead(double duration)
    {
        return new[]
        {
            Slot(0, duration, 0.00, 0.15, ClipRole.Hook, VisualEnergy.Medium, false, true, true, "speech", "person"),
            Slot(1, duration, 0.15, 0.70, ClipRole.Body, VisualEnergy.Medium, false, true, true, "speech", "person"),
            Slot(2, duration, 0.70, 0.88, ClipRole.Broll, VisualEnergy.Medium, false, false, "broll", "detail"),
            Slot(3, duration, 0.88, 1.00, ClipRole.CTA, VisualEnergy.Medium, false, true, true, "speech", "call_to_action")
        };
    }

    private static IReadOnlyList<TimelineSlot> BuildShopExploration(double duration)
    {
        return new[]
        {
            Slot(0, duration, 0.00, 0.12, ClipRole.Hook, VisualEnergy.Medium, "storefront", "shop", "restaurant", "street", "sign"),
            Slot(1, duration, 0.12, 0.32, ClipRole.Opening, VisualEnergy.Medium, "interior", "environment", "wide", "store", "restaurant"),
            Slot(2, duration, 0.32, 0.58, ClipRole.Detail, VisualEnergy.Low, "food", "product", "detail", "closeup", "menu"),
            Slot(3, duration, 0.58, 0.80, ClipRole.Proof, VisualEnergy.Medium, false, true, "person", "hand", "usage", "service"),
            Slot(4, duration, 0.80, 1.00, ClipRole.CTA, VisualEnergy.Medium, "location", "recommend", "call_to_action", "text_overlay")
        };
    }

    private static IReadOnlyList<TimelineSlot> BuildLifestyle(double duration)
    {
        return new[]
        {
            Slot(0, duration, 0.00, 0.14, ClipRole.Opening, VisualEnergy.Low, "daily", "home", "travel", "wide", "calm"),
            Slot(1, duration, 0.14, 0.42, ClipRole.Body, VisualEnergy.Medium, "person", "food", "life", "outdoor", "activity"),
            Slot(2, duration, 0.42, 0.70, ClipRole.Detail, VisualEnergy.Medium, "detail", "closeup", "hand", "food", "object"),
            Slot(3, duration, 0.70, 0.88, ClipRole.Climax, VisualEnergy.High, "smile", "high_motion", "moment", "reaction"),
            Slot(4, duration, 0.88, 1.00, ClipRole.Ending, VisualEnergy.Low, "calm", "wide", "ending", "sunset")
        };
    }

    private static IReadOnlyList<TimelineSlot> BuildFast(double duration)
    {
        return new[]
        {
            Slot(0, duration, 0.00, 0.15, ClipRole.Hook, VisualEnergy.High, "fast", "high_motion", "action"),
            Slot(1, duration, 0.15, 0.65, ClipRole.Body, VisualEnergy.High, "high_motion", "city", "sport", "cut"),
            Slot(2, duration, 0.65, 0.90, ClipRole.Climax, VisualEnergy.High, "peak", "impact", "fast"),
            Slot(3, duration, 0.90, 1.00, ClipRole.Ending, VisualEnergy.Medium, "ending", "wide")
        };
    }

    private static IReadOnlyList<TimelineSlot> BuildCityFastCut(double duration)
    {
        return new[]
        {
            Slot(0, duration, 0.00, 0.12, ClipRole.Hook, VisualEnergy.High, "city", "street", "traffic", "night", "high_motion"),
            Slot(1, duration, 0.12, 0.38, ClipRole.Opening, VisualEnergy.Medium, "skyline", "architecture", "wide", "city"),
            Slot(2, duration, 0.38, 0.68, ClipRole.Body, VisualEnergy.High, "street", "crowd", "traffic", "neon", "cut"),
            Slot(3, duration, 0.68, 0.90, ClipRole.Climax, VisualEnergy.High, "timelapse", "neon", "night", "impact", "high_motion"),
            Slot(4, duration, 0.90, 1.00, ClipRole.Ending, VisualEnergy.Medium, "skyline", "wide", "city", "ending")
        };
    }

    private static IReadOnlyList<TimelineSlot> BuildSportsEnergy(double duration)
    {
        return new[]
        {
            Slot(0, duration, 0.00, 0.12, ClipRole.Hook, VisualEnergy.High, "sport", "action", "high_motion", "person"),
            Slot(1, duration, 0.12, 0.36, ClipRole.Opening, VisualEnergy.Medium, false, true, "training", "team", "fitness", "outdoor"),
            Slot(2, duration, 0.36, 0.66, ClipRole.Body, VisualEnergy.High, false, true, "running", "sprint", "jump", "workout", "sport"),
            Slot(3, duration, 0.66, 0.88, ClipRole.Climax, VisualEnergy.High, "peak", "impact", "victory", "high_motion", "action"),
            Slot(4, duration, 0.88, 1.00, ClipRole.Ending, VisualEnergy.Medium, false, true, "celebration", "team", "wide", "ending")
        };
    }

    private static IReadOnlyList<TimelineSlot> BuildGeneral(double duration, MixcutStylePreset preset)
    {
        var clip = Math.Clamp((preset.MinClipSeconds + preset.MaxClipSeconds) / 2.0, 1.0, duration);
        var count = Math.Max(1, (int)Math.Ceiling(duration / clip));
        return Enumerable.Range(0, count)
            .Select(i =>
            {
                var start = Math.Min(duration, i * clip);
                return new TimelineSlot
                {
                    Index = i,
                    StartSeconds = start,
                    TargetDurationSeconds = Math.Min(clip, Math.Max(0.1, duration - start)),
                    Role = i == 0 ? ClipRole.Opening : i == count - 1 ? ClipRole.Ending : ClipRole.Body,
                    ExpectedEnergy = VisualEnergy.Medium,
                    Purpose = "General montage fallback slot"
                };
            })
            .ToList();
    }

    private static TimelineSlot Slot(
        int index,
        double duration,
        double startRatio,
        double endRatio,
        ClipRole role,
        VisualEnergy energy,
        params string[] tags)
    {
        return Slot(index, duration, startRatio, endRatio, role, energy, false, false, tags);
    }

    private static TimelineSlot Slot(
        int index,
        double duration,
        double startRatio,
        double endRatio,
        ClipRole role,
        VisualEnergy energy,
        bool requiresProduct,
        bool requiresPerson,
        params string[] tags)
    {
        return new TimelineSlot
        {
            Index = index,
            StartSeconds = duration * startRatio,
            TargetDurationSeconds = Math.Max(0.1, duration * (endRatio - startRatio)),
            Role = role,
            ExpectedEnergy = energy,
            PreferredTags = tags.ToList(),
            RequiresProduct = requiresProduct,
            RequiresPerson = requiresPerson,
            Purpose = $"{role} slot for profile planning"
        };
    }

    private static TimelineSlot Slot(
        int index,
        double duration,
        double startRatio,
        double endRatio,
        ClipRole role,
        VisualEnergy energy,
        bool requiresProduct,
        bool requiresSpeech,
        bool requiresPerson,
        params string[] tags)
    {
        var slot = Slot(index, duration, startRatio, endRatio, role, energy, requiresProduct, requiresPerson, tags);
        slot.RequiresSpeech = requiresSpeech;
        return slot;
    }
}
