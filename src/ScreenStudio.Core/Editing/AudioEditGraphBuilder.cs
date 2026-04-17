using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Editing;

public sealed record AudioGraphBuildResult(
    string FilterComplex,
    string FinalLabel,
    bool HasAudio);

public sealed record AudioTrackGraphInput(
    int InputIndex,
    double OffsetMs,
    double Gain,
    string LabelPrefix,
    AudioInputTimingMode TimingMode,
    IReadOnlyList<double>? TriggerOffsetsMs = null,
    IReadOnlyList<SegmentVolumeRange>? SegmentVolumeRanges = null,
    double? ValidSourceStartMs = null,
    double? ValidSourceEndMs = null,
    double? PlacementEditedStartMs = null);

public static class AudioEditGraphBuilder
{
    public static AudioGraphBuildResult Build(
        CompiledTimeline timeline,
        IReadOnlyList<AudioTrackGraphInput> tracks,
        AudioPolishMode polishMode)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(tracks);

        var filters = new List<string>();
        var outputLabels = new List<string>();

        foreach (var track in tracks)
        {
            string? label = BuildTrackFilter(
                filters,
                timeline,
                track);

            if (label is not null)
                outputLabels.Add(label);
        }

        if (outputLabels.Count == 0)
            return new AudioGraphBuildResult(string.Empty, string.Empty, false);

        string mixedLabel;
        if (outputLabels.Count == 1)
        {
            mixedLabel = outputLabels[0];
        }
        else
        {
            string normalizeArg = polishMode == AudioPolishMode.None ? "0" : "1";
            mixedLabel = "amix_out";
            filters.Add(
                $"{string.Concat(outputLabels.Select(label => $"[{label}]"))}" +
                $"amix=inputs={outputLabels.Count}:duration=longest:dropout_transition=0:normalize={normalizeArg}[{mixedLabel}]");
        }

        string finalLabel = ApplyPolish(filters, mixedLabel, polishMode);
        return new AudioGraphBuildResult(string.Join(";", filters), finalLabel, true);
    }

    private static string? BuildTrackFilter(
        List<string> filters,
        CompiledTimeline timeline,
        AudioTrackGraphInput track)
        => track.TimingMode switch
        {
            AudioInputTimingMode.SourceTimeline => BuildSourceTimelineTrackFilter(filters, timeline, track),
            AudioInputTimingMode.EditedTimelineLooping => BuildEditedTimelineLoopingTrackFilter(filters, timeline, track),
            AudioInputTimingMode.EditedTimelineOneShot => BuildEditedTimelineOneShotTrackFilter(filters, timeline, track),
            _ => throw new ArgumentOutOfRangeException(nameof(track), track.TimingMode, "Unsupported audio timing mode."),
        };

    private static string? BuildSourceTimelineTrackFilter(
        List<string> filters,
        CompiledTimeline timeline,
        AudioTrackGraphInput track)
    {
        var segmentLabels = new List<string>();
        int segmentIndex = 0;

        foreach (var segment in timeline.Segments)
        {
            foreach (var fragment in SplitSegmentByGainRanges(segment, track.SegmentVolumeRanges))
            {
                double sourceStartMs = fragment.SourceStartMs + ((fragment.EditedStartMs - segment.EditedStartMs) * segment.SpeedFactor);
                double sourceEndMs = fragment.SourceStartMs + ((fragment.EditedEndMs - segment.EditedStartMs) * segment.SpeedFactor);
                if (track.ValidSourceStartMs is double validSourceStartMs)
                {
                    sourceStartMs = Math.Max(sourceStartMs, validSourceStartMs);
                }

                if (track.ValidSourceEndMs is double validSourceEndMs)
                {
                    sourceEndMs = Math.Min(sourceEndMs, validSourceEndMs);
                }

                double trackStartMs = Math.Max(0, sourceStartMs - track.OffsetMs);
                double trackEndMs = Math.Max(0, sourceEndMs - track.OffsetMs);

                if (trackEndMs - trackStartMs <= 0.0001)
                    continue;

                string baseLabel = $"{track.LabelPrefix}{segmentIndex}";
                string atempo = segment.SpeedFactor.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                string trimStart = (trackStartMs / 1000.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                string trimEnd = (trackEndMs / 1000.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                filters.Add($"[{track.InputIndex}:a]atrim=start={trimStart}:end={trimEnd},asetpts=PTS-STARTPTS,atempo={atempo}[{baseLabel}]");

                string fragmentLabel = baseLabel;
                if (Math.Abs(fragment.Gain - 1.0) > 0.0001)
                {
                    fragmentLabel = $"{baseLabel}_vol";
                    string fragmentGainValue = fragment.Gain.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                    filters.Add($"[{baseLabel}]volume={fragmentGainValue}[{fragmentLabel}]");
                }

                segmentLabels.Add($"[{fragmentLabel}]");
                segmentIndex++;
            }
        }

        if (segmentLabels.Count == 0)
            return null;

        string outputLabel = $"{track.LabelPrefix}_out";
        if (segmentLabels.Count == 1)
        {
            filters.Add($"{segmentLabels[0]}anull[{outputLabel}]");
        }
        else
        {
            filters.Add($"{string.Concat(segmentLabels)}concat=n={segmentLabels.Count}:v=0:a=1[{outputLabel}]");
        }

        string gainLabel = $"{track.LabelPrefix}_gain";
        string gainValue = Math.Clamp(track.Gain, 0.0, 2.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        filters.Add($"[{outputLabel}]volume={gainValue}[{gainLabel}]");
        if (track.PlacementEditedStartMs is > 0.5)
        {
            string placedLabel = $"{track.LabelPrefix}_placed";
            string delayValue = track.PlacementEditedStartMs.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            filters.Add($"[{gainLabel}]adelay={delayValue}:all=1[{placedLabel}]");
            return placedLabel;
        }

        return gainLabel;
    }

    private static IReadOnlyList<SegmentAudioFragment> SplitSegmentByGainRanges(
        CompiledTimelineSegment segment,
        IReadOnlyList<SegmentVolumeRange>? ranges)
    {
        if (ranges is null || ranges.Count == 0)
        {
            return
            [
                new SegmentAudioFragment(
                    segment.SourceStartMs,
                    segment.EditedStartMs,
                    segment.EditedEndMs,
                    1.0),
            ];
        }

        var boundaries = new List<double> { segment.EditedStartMs, segment.EditedEndMs };
        foreach (SegmentVolumeRange range in ranges)
        {
            if (range.EditedEndMs <= segment.EditedStartMs + 0.0001
                || range.EditedStartMs >= segment.EditedEndMs - 0.0001)
            {
                continue;
            }

            if (range.EditedStartMs > segment.EditedStartMs + 0.0001
                && range.EditedStartMs < segment.EditedEndMs - 0.0001)
            {
                boundaries.Add(range.EditedStartMs);
            }

            if (range.EditedEndMs > segment.EditedStartMs + 0.0001
                && range.EditedEndMs < segment.EditedEndMs - 0.0001)
            {
                boundaries.Add(range.EditedEndMs);
            }
        }

        boundaries.Sort();

        var fragments = new List<SegmentAudioFragment>();
        for (int i = 0; i < boundaries.Count - 1; i++)
        {
            double startMs = boundaries[i];
            double endMs = boundaries[i + 1];
            if (endMs - startMs <= 0.0001)
                continue;

            double midpointMs = startMs + ((endMs - startMs) / 2.0);
            double gain = ResolveGainAtEditedTime(ranges, midpointMs);
            fragments.Add(new SegmentAudioFragment(segment.SourceStartMs, startMs, endMs, gain));
        }

        return fragments;
    }

    private static double ResolveGainAtEditedTime(IReadOnlyList<SegmentVolumeRange> ranges, double editedMs)
    {
        foreach (SegmentVolumeRange range in ranges)
        {
            if (!range.Enabled)
                continue;

            if (editedMs >= range.EditedStartMs - 0.0001
                && editedMs < range.EditedEndMs - 0.0001)
            {
                return Math.Clamp(range.Gain, 0.0, 2.0);
            }
        }

        return 1.0;
    }

    private readonly record struct SegmentAudioFragment(
        double SourceStartMs,
        double EditedStartMs,
        double EditedEndMs,
        double Gain);

    private static string? BuildEditedTimelineLoopingTrackFilter(
        List<string> filters,
        CompiledTimeline timeline,
        AudioTrackGraphInput track)
    {
        if (timeline.EditedDurationMs <= 0.0001)
            return null;

        string durationSeconds = (timeline.EditedDurationMs / 1000.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        string outputLabel = $"{track.LabelPrefix}_out";
        string gainLabel = $"{track.LabelPrefix}_gain";
        string gainValue = Math.Clamp(track.Gain, 0.0, 2.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        filters.Add($"[{track.InputIndex}:a]atrim=start=0:end={durationSeconds},asetpts=PTS-STARTPTS[{outputLabel}]");
        filters.Add($"[{outputLabel}]volume={gainValue}[{gainLabel}]");
        return gainLabel;
    }

    private static string? BuildEditedTimelineOneShotTrackFilter(
        List<string> filters,
        CompiledTimeline timeline,
        AudioTrackGraphInput track)
    {
        if (timeline.EditedDurationMs <= 0.0001 || track.TriggerOffsetsMs is null || track.TriggerOffsetsMs.Count == 0)
            return null;

        var triggerLabels = new List<string>(track.TriggerOffsetsMs.Count);
        for (int triggerIndex = 0; triggerIndex < track.TriggerOffsetsMs.Count; triggerIndex++)
        {
            double delayMs = Math.Clamp(track.TriggerOffsetsMs[triggerIndex], 0, timeline.EditedDurationMs);
            string delayText = Math.Round(delayMs).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string triggerLabel = $"{track.LabelPrefix}{triggerIndex}";
            filters.Add($"[{track.InputIndex}:a]asetpts=PTS-STARTPTS,adelay={delayText}:all=1[{triggerLabel}]");
            triggerLabels.Add($"[{triggerLabel}]");
        }

        string outputLabel = $"{track.LabelPrefix}_out";
        if (triggerLabels.Count == 1)
        {
            filters.Add($"{triggerLabels[0]}anull[{outputLabel}]");
        }
        else
        {
            filters.Add($"{string.Concat(triggerLabels)}amix=inputs={triggerLabels.Count}:duration=longest:dropout_transition=0:normalize=0[{outputLabel}]");
        }

        string gainLabel = $"{track.LabelPrefix}_gain";
        string gainValue = Math.Clamp(track.Gain, 0.0, 2.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        filters.Add($"[{outputLabel}]volume={gainValue}[{gainLabel}]");
        return gainLabel;
    }

    private static string ApplyPolish(
        List<string> filters,
        string inputLabel,
        AudioPolishMode polishMode)
    {
        if (polishMode != AudioPolishMode.BalancedAndNormalized)
            return inputLabel;

        const string loudnormArgs = "I=-16:LRA=11:TP=-1.5";
        string polishedLabel = "audio_polished";
        filters.Add($"[{inputLabel}]loudnorm={loudnormArgs}[{polishedLabel}]");
        return polishedLabel;
    }
}
