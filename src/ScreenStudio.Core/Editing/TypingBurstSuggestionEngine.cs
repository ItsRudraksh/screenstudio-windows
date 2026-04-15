using ScreenStudio.Core.Export;
using ScreenStudio.Core.PostProcessing;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Editing;

public static class TypingBurstSuggestionEngine
{
    private const double Epsilon = 0.0001;
    private const double NormalSpeedFactor = 1.0;

    public static IReadOnlyList<TypingBurstSuggestion> Detect(
        IReadOnlyList<KeyboardEventData> keyboardEvents,
        IReadOnlyList<ClickEventData> clickEvents,
        TimelineEditDocument timelineDocument,
        SessionMetadata metadata,
        TypingBurstDetectionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(keyboardEvents);
        ArgumentNullException.ThrowIfNull(clickEvents);
        ArgumentNullException.ThrowIfNull(timelineDocument);
        ArgumentNullException.ThrowIfNull(metadata);

        if (!metadata.KeyboardTypingTelemetryCaptured || keyboardEvents.Count == 0 || metadata.DurationMs <= 0)
            return [];

        options ??= new TypingBurstDetectionOptions();
        var compiledTimeline = TimelineValidator.Compile(timelineDocument);
        var eligibleKeyDowns = BuildEligibleKeyDowns(keyboardEvents, metadata.DurationMs);
        if (eligibleKeyDowns.Count == 0)
            return [];

        double[] eventTimes = eligibleKeyDowns.Select(static ev => ev.TimestampMs).ToArray();
        var denseWindows = BuildDenseWindows(eligibleKeyDowns, metadata.DurationMs, options);
        if (denseWindows.Count == 0)
            return [];

        var mergedDenseWindows = MergeRanges(denseWindows, options.MergeGapMs);
        var clickSuppressionRanges = BuildClickSuppressionRanges(clickEvents, metadata.DurationMs, options.ClickSuppressionPaddingMs);

        var survivingSourceRanges = new List<SourceRange>();
        foreach (var range in mergedDenseWindows)
        {
            survivingSourceRanges.AddRange(SubtractRanges(range, clickSuppressionRanges));
        }

        if (survivingSourceRanges.Count == 0)
            return [];

        var suggestions = new List<TypingBurstSuggestion>();
        foreach (var sourceRange in survivingSourceRanges)
        {
            foreach (var segment in compiledTimeline.Segments)
            {
                double overlapStart = Math.Max(sourceRange.StartMs, segment.SourceStartMs);
                double overlapEnd = Math.Min(sourceRange.EndMs, segment.SourceEndMs);
                if (overlapEnd - overlapStart <= Epsilon)
                    continue;

                if (Math.Abs(segment.SpeedFactor - NormalSpeedFactor) > Epsilon)
                    continue;

                int keyCount = CountEventsInRange(eventTimes, overlapStart, overlapEnd);
                if (keyCount < options.FinalMinKeyCount)
                    continue;

                double durationMs = overlapEnd - overlapStart;
                if (durationMs < options.FinalMinDurationMs)
                    continue;

                double keysPerSecond = keyCount * 1000.0 / durationMs;
                if (keysPerSecond < options.FinalMinKeysPerSecond)
                    continue;

                double editedStartMs = segment.EditedStartMs + (overlapStart - segment.SourceStartMs) / segment.SpeedFactor;
                double editedEndMs = segment.EditedStartMs + (overlapEnd - segment.SourceStartMs) / segment.SpeedFactor;
                suggestions.Add(new TypingBurstSuggestion(
                    SourceStartMs: overlapStart,
                    SourceEndMs: overlapEnd,
                    EditedStartMs: editedStartMs,
                    EditedEndMs: editedEndMs,
                    SuggestedSpeedFactor: options.SuggestedSpeedFactor,
                    KeyCount: keyCount,
                    KeysPerSecond: keysPerSecond));
            }
        }

        return NormalizeSuggestions(suggestions);
    }

    private static List<EligibleKeyDown> BuildEligibleKeyDowns(
        IReadOnlyList<KeyboardEventData> keyboardEvents,
        double sourceDurationMs)
    {
        var sortedEvents = keyboardEvents
            .OrderBy(static ev => ev.TimestampMs)
            .ToArray();

        var activeKeys = new HashSet<int>();
        var eligible = new List<EligibleKeyDown>(sortedEvents.Length);

        foreach (var ev in sortedEvents)
        {
            if (ev.TimestampMs < 0 || ev.TimestampMs > sourceDurationMs + Epsilon)
                continue;

            if (ev.IsDown)
            {
                if (!activeKeys.Add(ev.VkCode))
                    continue;

                if (!IsEligibleTypingKey(ev))
                    continue;

                eligible.Add(new EligibleKeyDown(ev.TimestampMs, ev.VkCode));
                continue;
            }

            activeKeys.Remove(ev.VkCode);
        }

        return eligible;
    }

    private static bool IsEligibleTypingKey(KeyboardEventData ev)
    {
        if (ev.Ctrl || ev.Alt || ev.Win)
            return false;

        int vk = ev.VkCode;
        if (vk is >= 0x41 and <= 0x5A)
            return true;

        if (vk is >= 0x30 and <= 0x39)
            return true;

        if (vk is >= 0x60 and <= 0x69)
            return true;

        if (vk is 0x08 or 0x09 or 0x0D or 0x20 or 0x2E)
            return true;

        if (vk is >= 0xBA and <= 0xC0)
            return true;

        if (vk is >= 0xDB and <= 0xDF)
            return true;

        return false;
    }

    private static List<SourceRange> BuildDenseWindows(
        IReadOnlyList<EligibleKeyDown> eligibleKeyDowns,
        double sourceDurationMs,
        TypingBurstDetectionOptions options)
    {
        var windows = new List<SourceRange>();
        if (eligibleKeyDowns.Count == 0)
            return windows;

        int left = 0;
        int right = 0;

        for (double startMs = 0; startMs < sourceDurationMs + Epsilon; startMs += options.WindowStepMs)
        {
            double endMs = Math.Min(sourceDurationMs, startMs + options.WindowDurationMs);
            if (endMs - startMs <= Epsilon)
                break;

            while (left < eligibleKeyDowns.Count && eligibleKeyDowns[left].TimestampMs < startMs - Epsilon)
                left++;

            while (right < eligibleKeyDowns.Count && eligibleKeyDowns[right].TimestampMs < endMs - Epsilon)
                right++;

            int keyCount = right - left;
            if (keyCount < options.DenseWindowMinKeyCount)
                continue;

            double keysPerSecond = keyCount * 1000.0 / (endMs - startMs);
            if (keysPerSecond < options.DenseWindowMinKeysPerSecond)
                continue;

            windows.Add(new SourceRange(startMs, endMs));
        }

        return windows;
    }

    private static List<SourceRange> BuildClickSuppressionRanges(
        IReadOnlyList<ClickEventData> clickEvents,
        double sourceDurationMs,
        double paddingMs)
    {
        var suppressionRanges = clickEvents
            .Where(static click => click.IsDown)
            .Select(click => new SourceRange(
                StartMs: Math.Max(0, click.TimestampMs - paddingMs),
                EndMs: Math.Min(sourceDurationMs, click.TimestampMs + paddingMs)))
            .Where(static range => range.EndMs - range.StartMs > Epsilon)
            .ToList();

        return MergeRanges(suppressionRanges, 0);
    }

    private static List<SourceRange> MergeRanges(IReadOnlyList<SourceRange> ranges, double allowedGapMs)
    {
        if (ranges.Count == 0)
            return [];

        var ordered = ranges.OrderBy(static range => range.StartMs).ToArray();
        var merged = new List<SourceRange> { ordered[0] };

        for (int i = 1; i < ordered.Length; i++)
        {
            var previous = merged[^1];
            var current = ordered[i];
            if (current.StartMs <= previous.EndMs + allowedGapMs + Epsilon)
            {
                merged[^1] = new SourceRange(previous.StartMs, Math.Max(previous.EndMs, current.EndMs));
                continue;
            }

            merged.Add(current);
        }

        return merged;
    }

    private static IEnumerable<SourceRange> SubtractRanges(SourceRange range, IReadOnlyList<SourceRange> suppressions)
    {
        var survivors = new List<SourceRange> { range };

        foreach (var suppression in suppressions)
        {
            if (survivors.Count == 0)
                break;

            var next = new List<SourceRange>();
            foreach (var survivor in survivors)
            {
                if (suppression.EndMs <= survivor.StartMs + Epsilon || suppression.StartMs >= survivor.EndMs - Epsilon)
                {
                    next.Add(survivor);
                    continue;
                }

                if (suppression.StartMs > survivor.StartMs + Epsilon)
                {
                    next.Add(new SourceRange(survivor.StartMs, Math.Min(suppression.StartMs, survivor.EndMs)));
                }

                if (suppression.EndMs < survivor.EndMs - Epsilon)
                {
                    next.Add(new SourceRange(Math.Max(suppression.EndMs, survivor.StartMs), survivor.EndMs));
                }
            }

            survivors = next;
        }

        return survivors.Where(static survivor => survivor.EndMs - survivor.StartMs > Epsilon);
    }

    private static int CountEventsInRange(double[] eventTimes, double startMs, double endMs)
    {
        int startIndex = LowerBound(eventTimes, startMs - Epsilon);
        int endIndex = UpperBound(eventTimes, endMs + Epsilon);
        return Math.Max(0, endIndex - startIndex);
    }

    private static int LowerBound(double[] values, double target)
    {
        int lo = 0;
        int hi = values.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (values[mid] < target)
                lo = mid + 1;
            else
                hi = mid;
        }

        return lo;
    }

    private static int UpperBound(double[] values, double target)
    {
        int lo = 0;
        int hi = values.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (values[mid] <= target)
                lo = mid + 1;
            else
                hi = mid;
        }

        return lo;
    }

    private static IReadOnlyList<TypingBurstSuggestion> NormalizeSuggestions(IReadOnlyList<TypingBurstSuggestion> suggestions)
    {
        if (suggestions.Count == 0)
            return [];

        var ordered = suggestions
            .OrderBy(static suggestion => suggestion.EditedStartMs)
            .ThenBy(static suggestion => suggestion.EditedEndMs)
            .ThenBy(static suggestion => suggestion.SourceStartMs)
            .ToList();

        var normalized = new List<TypingBurstSuggestion>(ordered.Count);
        foreach (var suggestion in ordered)
        {
            if (normalized.Count > 0)
            {
                var previous = normalized[^1];
                bool duplicate = Math.Abs(previous.SourceStartMs - suggestion.SourceStartMs) <= Epsilon
                    && Math.Abs(previous.SourceEndMs - suggestion.SourceEndMs) <= Epsilon
                    && Math.Abs(previous.EditedStartMs - suggestion.EditedStartMs) <= Epsilon
                    && Math.Abs(previous.EditedEndMs - suggestion.EditedEndMs) <= Epsilon;
                if (duplicate)
                    continue;

                if (suggestion.EditedStartMs < previous.EditedEndMs - Epsilon)
                    continue;
            }

            normalized.Add(suggestion);
        }

        return normalized;
    }

    private readonly record struct EligibleKeyDown(double TimestampMs, int VkCode);

    private readonly record struct SourceRange(double StartMs, double EndMs);
}
