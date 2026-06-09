using Mixcut.Core.Models.Audio;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Planning;

namespace Mixcut.Core.Services.Audio;

public interface IBgmMatcher
{
    AudioAssetMetadata? SelectBgm(
        ContentProfile profile,
        IReadOnlyList<AudioAssetMetadata> bgmAssets,
        BgmMatchContext context,
        out string reason);
}

public sealed class BgmMatcher : IBgmMatcher
{
    public AudioAssetMetadata? SelectBgm(
        ContentProfile profile,
        IReadOnlyList<AudioAssetMetadata> bgmAssets,
        BgmMatchContext context,
        out string reason)
    {
        var assets = bgmAssets.Where(asset => asset.Type == AudioAssetType.Bgm).ToList();
        if (assets.Count == 0)
        {
            reason = "NoBgmAssets";
            return null;
        }

        var profileRule = AudioProfileRules.ResolveBgm(profile);
        var strict = Rank(assets, profileRule, context, requireMood: true, requireEnergy: true, requireBpm: true);
        if (strict.Count > 0)
        {
            reason = "ProfileMoodEnergyBpmMatch";
            return strict[0].asset;
        }

        var relaxedBpm = Rank(assets, profileRule, context, requireMood: true, requireEnergy: true, requireBpm: false);
        if (relaxedBpm.Count > 0)
        {
            reason = "RelaxedBpmBgmFallback";
            return relaxedBpm[0].asset;
        }

        var relaxedMood = Rank(assets, profileRule, context, requireMood: false, requireEnergy: true, requireBpm: false);
        if (relaxedMood.Count > 0)
        {
            reason = "RelaxedMoodBgmFallback";
            return relaxedMood[0].asset;
        }

        var relaxedEnergy = Rank(assets, profileRule, context, requireMood: true, requireEnergy: false, requireBpm: false);
        if (relaxedEnergy.Count > 0)
        {
            reason = "RelaxedEnergyBgmFallback";
            return relaxedEnergy[0].asset;
        }

        var relaxedAny = Rank(assets, profileRule, context, requireMood: false, requireEnergy: false, requireBpm: false);
        reason = "AnyBgmFallback";
        return relaxedAny[0].asset;
    }

    private static List<(AudioAssetMetadata asset, double score)> Rank(
        IReadOnlyList<AudioAssetMetadata> assets,
        BgmProfileRule rule,
        BgmMatchContext context,
        bool requireMood,
        bool requireEnergy,
        bool requireBpm)
    {
        return assets
            .Select(asset => (asset, match: Match(asset, rule, context)))
            .Where(item => !requireMood || item.match.MoodMatched)
            .Where(item => !requireEnergy || item.match.EnergyMatched)
            .Where(item => !requireBpm || item.match.BpmMatched)
            .Select(item => (item.asset, score: Score(item.asset, item.match, context)))
            .OrderByDescending(item => item.score)
            .ThenBy(item => item.asset.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static BgmAssetMatch Match(AudioAssetMetadata asset, BgmProfileRule rule, BgmMatchContext context)
    {
        var values = asset.Mood.Concat(asset.Tags).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var moodMatched = rule.Moods.Any(values.Contains) ||
                          context.PreferredMoods.Any(values.Contains) ||
                          context.PreferredTags.Any(values.Contains);
        var bpmMatched = asset.Bpm is { } bpm && bpm >= rule.MinBpm && bpm <= rule.MaxBpm;
        return new BgmAssetMatch(
            MoodMatched: moodMatched,
            EnergyMatched: rule.AllowedEnergy.Contains(asset.Energy),
            BpmMatched: bpmMatched,
            ProfileMoodMatches: rule.Moods.Count(values.Contains),
            PreferredMoodMatches: context.PreferredMoods.Count(values.Contains),
            PreferredTagMatches: context.PreferredTags.Count(values.Contains));
    }

    private static double Score(AudioAssetMetadata asset, BgmAssetMatch match, BgmMatchContext context)
    {
        var score = 0.0;
        score += match.ProfileMoodMatches * 1.0;
        score += match.PreferredMoodMatches * 0.8;
        score += match.PreferredTagMatches * 0.7;
        if (match.EnergyMatched)
            score += 1.0;
        if (match.BpmMatched)
            score += 1.0;
        if (context.PreferLoopable && asset.Loopable)
            score += 0.4;
        if (context.HasSpeech && asset.Energy == AudioEnergy.Low)
            score += 0.3;
        return score;
    }

}

internal sealed record BgmAssetMatch(
    bool MoodMatched,
    bool EnergyMatched,
    bool BpmMatched,
    int ProfileMoodMatches,
    int PreferredMoodMatches,
    int PreferredTagMatches);

public interface ISfxMatcher
{
    IReadOnlyList<SfxPlacement> PlanSfx(
        ContentProfile profile,
        IReadOnlyList<TimelineSlot> slots,
        IReadOnlyList<SelectedSegment> selectedSegments,
        IReadOnlyList<AudioAssetMetadata> sfxAssets,
        SfxMatchOptions options);
}

public sealed class SfxMatcher : ISfxMatcher
{
    public IReadOnlyList<SfxPlacement> PlanSfx(
        ContentProfile profile,
        IReadOnlyList<TimelineSlot> slots,
        IReadOnlyList<SelectedSegment> selectedSegments,
        IReadOnlyList<AudioAssetMetadata> sfxAssets,
        SfxMatchOptions options)
    {
        if (!options.EnableSfx || options.Intensity == SfxIntensity.Off || profile == ContentProfile.TalkingHead)
            return Array.Empty<SfxPlacement>();

        var preferred = AudioProfileRules.ResolveSfxTags(profile);
        var selectionReason = "ProfileTagMatch";
        var asset = SelectPreferredSfx(sfxAssets, preferred);
        if (asset == null)
        {
            asset = SelectAnySfx(sfxAssets);
            selectionReason = "AnySfxFallback";
        }

        if (asset == null)
            return Array.Empty<SfxPlacement>();

        var maxCount = options.Intensity switch
        {
            SfxIntensity.High => 4,
            SfxIntensity.Medium => 2,
            _ => 1
        };
        return slots
            .Skip(1)
            .Take(maxCount)
            .Select(slot =>
            {
                var slotAsset = SelectSlotSfx(sfxAssets, slot, selectedSegments, preferred, out var slotReason) ?? asset;
                var reason = slotReason ?? selectionReason;
                return new SfxPlacement
                {
                    AudioAssetId = slotAsset.Id,
                    AudioFilePath = slotAsset.RenderableFilePath,
                    Source = slotAsset.Source,
                    License = slotAsset.License,
                    AttributionRequired = slotAsset.AttributionRequired,
                    StartSeconds = slot.StartSeconds,
                    VolumeDb = -10,
                    Reason = $"Profile {profile} transition emphasis ({reason})"
                };
            })
            .ToList();
    }

    private static AudioAssetMetadata? SelectSlotSfx(
        IReadOnlyList<AudioAssetMetadata> sfxAssets,
        TimelineSlot slot,
        IReadOnlyList<SelectedSegment> selectedSegments,
        IReadOnlyList<string> profilePreferred,
        out string? reason)
    {
        var semanticPreferred = BuildSlotSfxPreferredTags(slot, selectedSegments);
        var semanticAsset = SelectPreferredSfx(sfxAssets, semanticPreferred);
        if (semanticAsset != null)
        {
            reason = "SlotSemanticTagMatch";
            return semanticAsset;
        }

        var profileAsset = SelectPreferredSfx(sfxAssets, profilePreferred);
        if (profileAsset != null)
        {
            reason = "ProfileTagMatch";
            return profileAsset;
        }

        reason = null;
        return null;
    }

    private static IReadOnlyList<string> BuildSlotSfxPreferredTags(
        TimelineSlot slot,
        IReadOnlyList<SelectedSegment> selectedSegments)
    {
        var selected = selectedSegments.FirstOrDefault(item => item.SlotIndex == slot.Index);
        return slot.PreferredTags
            .Concat(AudioSemanticValues.Get(selected?.Segment.SemanticInfo))
            .Where(IsSfxCueTag)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static AudioAssetMetadata? SelectPreferredSfx(
        IReadOnlyList<AudioAssetMetadata> sfxAssets,
        IReadOnlyList<string> preferred)
    {
        return sfxAssets
            .Where(asset => asset.Type == AudioAssetType.Sfx)
            .Select(asset => (asset, index: BestPreferredIndex(asset, preferred)))
            .Where(item => item.index >= 0)
            .OrderBy(item => item.index)
            .ThenBy(item => item.asset.Id, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.asset)
            .FirstOrDefault();
    }

    private static AudioAssetMetadata? SelectAnySfx(IReadOnlyList<AudioAssetMetadata> sfxAssets)
    {
        return sfxAssets
            .Where(asset => asset.Type == AudioAssetType.Sfx)
            .OrderBy(asset => asset.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    private static int BestPreferredIndex(AudioAssetMetadata asset, IReadOnlyList<string> preferred)
    {
        var values = asset.Tags.Concat(asset.Mood).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < preferred.Count; i++)
        {
            if (values.Contains(preferred[i]))
                return i;
        }

        return -1;
    }

    private static bool IsSfxCueTag(string value)
    {
        return value.Trim().ToLowerInvariant() is
            "whoosh" or "hit" or "riser" or "click" or "glitch" or "transition" or
            "impact" or "pop" or "soft" or "high_motion" or "fast" or
            "price" or "offer" or "discount" or "text_overlay" or "call_to_action";
    }
}

public interface IVoiceAssetMatcher
{
    IReadOnlyList<VoicePlacement> PlanVoice(
        ContentProfile profile,
        IReadOnlyList<AudioAssetMetadata> voiceAssets,
        VoiceMatchContext context);
}

public sealed class VoiceAssetMatcher : IVoiceAssetMatcher
{
    public IReadOnlyList<VoicePlacement> PlanVoice(
        ContentProfile profile,
        IReadOnlyList<AudioAssetMetadata> voiceAssets,
        VoiceMatchContext context)
    {
        if (profile == ContentProfile.TalkingHead)
            return Array.Empty<VoicePlacement>();

        var preferredTags = ResolveVoiceTags(profile);
        var selected = voiceAssets
            .Where(asset => asset.Type == AudioAssetType.Voice)
            .Select(asset => (asset, target: BestVoiceTarget(asset, preferredTags, context.TimelineSlots)))
            .Where(item => item.target != null)
            .OrderBy(item => item.target!.PreferredIndex)
            .ThenBy(item => item.asset.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        var asset = selected.asset;
        var target = selected.target;
        if (asset == null || target == null)
            return Array.Empty<VoicePlacement>();

        return new[]
        {
            new VoicePlacement
            {
                AudioAssetId = asset.Id,
                AudioFilePath = asset.RenderableFilePath,
                Source = asset.Source,
                License = asset.License,
                AttributionRequired = asset.AttributionRequired,
                StartSeconds = ResolveVoiceStartSeconds(context.TargetDurationSeconds, asset.DurationSeconds, target),
                Reason = $"{profile} {target.Reason} {target.Tag} voice asset"
            }
        };
    }

    private static IReadOnlyList<string> ResolveVoiceTags(ContentProfile profile)
    {
        return profile switch
        {
            ContentProfile.ECommerceSelling => new[] { "cta" },
            ContentProfile.ProductShowcase => new[] { "intro", "outro" },
            _ => new[] { "outro" }
        };
    }

    private static VoiceTarget? BestVoiceTarget(
        AudioAssetMetadata asset,
        IReadOnlyList<string> preferredTags,
        IReadOnlyList<TimelineSlot> slots)
    {
        var values = asset.Tags.Concat(asset.Mood).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return preferredTags
            .Select((tag, index) => values.Contains(tag)
                ? new VoiceTarget(tag, index, ResolveVoiceSlot(tag, slots), ResolveVoiceReason(tag, slots))
                : null)
            .Where(item => item != null)
            .FirstOrDefault();
    }

    private static TimelineSlot? ResolveVoiceSlot(string tag, IReadOnlyList<TimelineSlot> slots)
    {
        var role = tag.ToLowerInvariant() switch
        {
            "intro" => ClipRole.Opening,
            "cta" => ClipRole.CTA,
            "outro" => ClipRole.Ending,
            _ => ClipRole.Ending
        };
        return slots
            .Where(slot => slot.Role == role)
            .OrderBy(slot => slot.StartSeconds)
            .FirstOrDefault();
    }

    private static string ResolveVoiceReason(string tag, IReadOnlyList<TimelineSlot> slots)
    {
        return ResolveVoiceSlot(tag, slots) is { } slot
            ? $"{slot.Role} slot"
            : "fixed fallback";
    }

    private static double ResolveVoiceStartSeconds(
        double targetDurationSeconds,
        double assetDurationSeconds,
        VoiceTarget target)
    {
        if (target.Slot != null)
            return Math.Max(0, target.Slot.StartSeconds);

        return Math.Max(0, targetDurationSeconds - Math.Max(1, assetDurationSeconds));
    }
}

internal sealed record VoiceTarget(
    string Tag,
    int PreferredIndex,
    TimelineSlot? Slot,
    string Reason);

public interface IAudioMixPlanner
{
    AudioMixPlan BuildPlan(
        ContentProfile profile,
        double targetDurationSeconds,
        IReadOnlyList<SelectedSegment> selectedSegments,
        IReadOnlyList<TimelineSlot> slots,
        IReadOnlyList<AudioAssetMetadata> audioAssets,
        AudioMixOptions options);
}

public sealed class AudioMixPlanner : IAudioMixPlanner
{
    private readonly IBgmMatcher _bgmMatcher;
    private readonly ISfxMatcher _sfxMatcher;
    private readonly IVoiceAssetMatcher _voiceMatcher;

    public AudioMixPlanner(
        IBgmMatcher? bgmMatcher = null,
        ISfxMatcher? sfxMatcher = null,
        IVoiceAssetMatcher? voiceMatcher = null)
    {
        _bgmMatcher = bgmMatcher ?? new BgmMatcher();
        _sfxMatcher = sfxMatcher ?? new SfxMatcher();
        _voiceMatcher = voiceMatcher ?? new VoiceAssetMatcher();
    }

    public AudioMixPlan BuildPlan(
        ContentProfile profile,
        double targetDurationSeconds,
        IReadOnlyList<SelectedSegment> selectedSegments,
        IReadOnlyList<TimelineSlot> slots,
        IReadOnlyList<AudioAssetMetadata> audioAssets,
        AudioMixOptions options)
    {
        var renderableAudioAssets = audioAssets.Where(IsRenderableAudioAsset).ToList();
        var hasSpeech = selectedSegments.Any(segment => segment.Segment.SemanticInfo?.HasSpeech == true);
        var expectedEnergy = ResolveExpectedEnergy(profile);
        var bgmRule = AudioProfileRules.ResolveBgm(profile);
        var sfxRuleTags = AudioProfileRules.ResolveSfxTags(profile);
        var semanticBgmContext = BuildSemanticBgmContext(selectedSegments);
        var plan = new AudioMixPlan
        {
            ContentProfile = profile.ToString(),
            ExpectedEnergy = expectedEnergy.ToString(),
            EnableBgm = options.EnableBgm,
            BgmRuleTags = bgmRule.Moods.ToList(),
            BgmSemanticMoods = semanticBgmContext.PreferredMoods.ToList(),
            BgmSemanticTags = semanticBgmContext.PreferredTags.ToList(),
            SfxRuleTags = sfxRuleTags.ToList(),
            BgmVolumeDb = options.ManualBgmVolumeDb ?? ResolveDefaultBgmVolume(profile, hasSpeech),
            FadeInSeconds = options.EnableFadeInOut ? 1.0 : 0,
            FadeOutSeconds = options.EnableFadeInOut ? 1.5 : 0,
            EnableDucking = options.EnableDucking && hasSpeech,
            DuckingVolumeDb = hasSpeech ? -25 : 0
        };

        if (options.EnableBgm)
        {
            var bgmAssets = renderableAudioAssets.Where(asset => asset.Type == AudioAssetType.Bgm).ToList();
            var preferred = !string.IsNullOrWhiteSpace(options.PreferredBgmAssetId)
                ? bgmAssets.FirstOrDefault(asset => string.Equals(asset.Id, options.PreferredBgmAssetId, StringComparison.OrdinalIgnoreCase))
                : null;
            var reason = "PreferredBgmAsset";
            var selected = preferred ?? _bgmMatcher.SelectBgm(
                profile,
                bgmAssets,
                new BgmMatchContext
                {
                    TargetDurationSeconds = targetDurationSeconds,
                    ExpectedEnergy = expectedEnergy,
                    PreferredMoods = semanticBgmContext.PreferredMoods.ToList(),
                    PreferredTags = semanticBgmContext.PreferredTags.ToList(),
                    HasSpeech = hasSpeech,
                    PreferLoopable = true
                },
                out reason);

            if (selected == null)
            {
                plan.Warnings.Add("NoBgmAvailable");
                plan.SelectionReason = reason;
            }
            else
            {
                plan.BgmAssetId = selected.Id;
                plan.BgmFilePath = selected.RenderableFilePath;
                plan.BgmMood = selected.Mood.ToList();
                plan.BgmBpm = selected.Bpm;
                plan.BgmEnergy = selected.Energy;
                plan.BgmSource = selected.Source;
                plan.BgmLicense = selected.License;
                plan.BgmAttributionRequired = selected.AttributionRequired;
                plan.LoopBgm = selected.Loopable && selected.DurationSeconds > 0 && selected.DurationSeconds < targetDurationSeconds;
                plan.SelectionReason = preferred == null ? reason : "PreferredBgmAsset";
            }
        }

        plan.SfxPlacements = _sfxMatcher.PlanSfx(
            profile,
            slots,
            selectedSegments,
            renderableAudioAssets.Where(asset => asset.Type == AudioAssetType.Sfx).ToList(),
            new SfxMatchOptions { EnableSfx = options.EnableSfx, Intensity = options.SfxIntensity }).ToList();
        if (options.EnableSfx &&
            options.SfxIntensity != SfxIntensity.Off &&
            profile != ContentProfile.TalkingHead &&
            plan.SfxPlacements.Count == 0)
        {
            plan.Warnings.Add("NoSfxAvailable");
        }

        plan.VoicePlacements = options.EnableVoiceAssets
            ? _voiceMatcher.PlanVoice(
                profile,
                renderableAudioAssets.Where(asset => asset.Type == AudioAssetType.Voice).ToList(),
                new VoiceMatchContext
                {
                    TargetDurationSeconds = targetDurationSeconds,
                    TimelineSlots = slots.ToList()
                }).ToList()
            : new List<VoicePlacement>();
        if (options.EnableVoiceAssets &&
            profile != ContentProfile.TalkingHead &&
            plan.VoicePlacements.Count == 0)
        {
            plan.Warnings.Add("NoVoiceAssetAvailable");
        }

        return plan;
    }

    private static bool IsRenderableAudioAsset(AudioAssetMetadata asset)
    {
        return !asset.IsMissingFile;
    }

    private static BgmSemanticContext BuildSemanticBgmContext(IReadOnlyList<SelectedSegment> selectedSegments)
    {
        var tags = selectedSegments
            .SelectMany(segment => AudioSemanticValues.Get(segment.Segment.SemanticInfo))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(24)
            .ToList();
        var moods = tags
            .Where(IsBgmMoodTag)
            .Take(12)
            .ToList();

        return new BgmSemanticContext(moods, tags);
    }

    private static bool IsBgmMoodTag(string value)
    {
        return value is
            "nature" or "calm" or "travel" or "cinematic" or
            "energetic" or "electronic" or "fast" or "impact" or
            "urban" or "city" or "neon" or
            "sport" or "rock" or "trap" or "victory" or
            "bright" or "commercial" or "upbeat" or
            "clean" or "tech" or "luxury" or "minimal" or
            "soft" or "background" or
            "local" or "warm" or "lifestyle" or "daily";
    }

    private static double ResolveDefaultBgmVolume(ContentProfile profile, bool hasSpeech)
    {
        if (hasSpeech || profile == ContentProfile.TalkingHead)
            return -22;
        return profile switch
        {
            ContentProfile.NatureMontage => -14,
            ContentProfile.FastMontage or ContentProfile.CityFastCut or ContentProfile.SportsEnergy => -10,
            ContentProfile.ECommerceSelling or ContentProfile.ProductShowcase => -14,
            _ => -12
        };
    }

    private static VisualEnergy ResolveExpectedEnergy(ContentProfile profile)
    {
        return profile switch
        {
            ContentProfile.FastMontage or ContentProfile.CityFastCut or ContentProfile.SportsEnergy => VisualEnergy.High,
            ContentProfile.NatureMontage or ContentProfile.TalkingHead => VisualEnergy.Low,
            _ => VisualEnergy.Medium
        };
    }
}

internal sealed record BgmSemanticContext(
    IReadOnlyList<string> PreferredMoods,
    IReadOnlyList<string> PreferredTags);

internal static class AudioSemanticValues
{
    public static IEnumerable<string> Get(SegmentSemanticInfo? semantic)
    {
        if (semantic == null)
            return Array.Empty<string>();

        return semantic.ManualTags
            .Concat(semantic.EffectiveTags)
            .Concat(semantic.Tags)
            .Concat(semantic.Objects)
            .Concat(semantic.TextTags)
            .Concat(new[] { semantic.PrimaryCategory });
    }
}

internal sealed record BgmProfileRule(
    IReadOnlyList<string> Moods,
    double MinBpm,
    double MaxBpm,
    IReadOnlyList<AudioEnergy> AllowedEnergy);

internal static class AudioProfileRules
{
    public static BgmProfileRule ResolveBgm(ContentProfile profile)
    {
        return profile switch
        {
            ContentProfile.NatureMontage => new(new[] { "nature", "calm", "travel", "cinematic" }, 60, 100, new[] { AudioEnergy.Low, AudioEnergy.Medium }),
            ContentProfile.FastMontage => new(new[] { "energetic", "electronic", "fast", "impact" }, 120, 165, new[] { AudioEnergy.High }),
            ContentProfile.CityFastCut => new(new[] { "urban", "city", "neon", "electronic" }, 120, 155, new[] { AudioEnergy.High }),
            ContentProfile.SportsEnergy => new(new[] { "sport", "rock", "trap", "victory" }, 130, 170, new[] { AudioEnergy.High }),
            ContentProfile.ECommerceSelling => new(new[] { "bright", "commercial", "upbeat" }, 90, 130, new[] { AudioEnergy.Medium }),
            ContentProfile.ProductShowcase => new(new[] { "clean", "tech", "luxury", "minimal" }, 70, 120, new[] { AudioEnergy.Low, AudioEnergy.Medium }),
            ContentProfile.TalkingHead => new(new[] { "soft", "background", "minimal" }, 60, 100, new[] { AudioEnergy.Low }),
            ContentProfile.ShopExploration => new(new[] { "local", "warm", "lifestyle", "upbeat" }, 80, 125, new[] { AudioEnergy.Low, AudioEnergy.Medium }),
            ContentProfile.Lifestyle => new(new[] { "lifestyle", "warm", "travel", "daily" }, 75, 120, new[] { AudioEnergy.Low, AudioEnergy.Medium }),
            _ => new(new[] { "background", "upbeat" }, 70, 140, new[] { AudioEnergy.Low, AudioEnergy.Medium, AudioEnergy.High })
        };
    }

    public static IReadOnlyList<string> ResolveSfxTags(ContentProfile profile)
    {
        return profile switch
        {
            ContentProfile.FastMontage => new[] { "whoosh", "transition", "impact" },
            ContentProfile.CityFastCut => new[] { "glitch", "whoosh", "transition" },
            ContentProfile.SportsEnergy => new[] { "impact", "hit", "riser" },
            ContentProfile.ECommerceSelling => new[] { "hit", "riser" },
            ContentProfile.ProductShowcase => new[] { "click", "hit" },
            ContentProfile.NatureMontage => new[] { "riser", "hit" },
            ContentProfile.ShopExploration => new[] { "pop", "click", "transition" },
            ContentProfile.Lifestyle => new[] { "soft", "pop", "transition" },
            _ => new[] { "transition" }
        };
    }
}
