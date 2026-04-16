using ScreenStudio.Core.Editing;

namespace ScreenStudio.Core.Export;

public static class WaveformProjectionBuilder
{
    public static float[] ProjectSourceTimelineEnvelope(
        WaveformEnvelope sourceEnvelope,
        CompiledTimeline timeline,
        double sourceOffsetMs,
        IReadOnlyList<SegmentVolumeRange>? segmentVolumeRanges,
        int binCount)
    {
        ArgumentNullException.ThrowIfNull(sourceEnvelope);
        ArgumentNullException.ThrowIfNull(timeline);

        if (binCount <= 0)
            return Array.Empty<float>();

        if (timeline.EditedDurationMs <= 0
            || sourceEnvelope.DurationMs <= 0
            || sourceEnvelope.Peaks.Count == 0)
        {
            return new float[binCount];
        }

        var mapper = new TimelineMapper(timeline);
        var projected = new float[binCount];
        for (int index = 0; index < binCount; index++)
        {
            double editedMs = ((index + 0.5) / binCount) * timeline.EditedDurationMs;
            double sourceSessionMs = mapper.MapEditedToSource(editedMs);
            double trackSourceMs = sourceSessionMs - sourceOffsetMs;
            if (trackSourceMs < 0 || trackSourceMs > sourceEnvelope.DurationMs)
                continue;

            int sourceIndex = (int)Math.Clamp(
                Math.Round((trackSourceMs / sourceEnvelope.DurationMs) * (sourceEnvelope.Peaks.Count - 1)),
                0,
                sourceEnvelope.Peaks.Count - 1);

            float gain = (float)ResolveGainAtEditedTime(segmentVolumeRanges, editedMs);
            projected[index] = Math.Clamp(sourceEnvelope.Peaks[sourceIndex] * gain, 0, 1);
        }

        return projected;
    }

    private static double ResolveGainAtEditedTime(IReadOnlyList<SegmentVolumeRange>? ranges, double editedMs)
    {
        if (ranges is null)
            return 1.0;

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
}
