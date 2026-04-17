using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Session;

namespace ScreenStudio.Core.Export;

public static class AudioExportPlanBuilder
{
    private const string BuiltInClickSoundRelativePath = "Assets\\audio\\click-default.wav";

    public static AudioExportPlan Build(
        RecordingSessionData session,
        CompiledTimeline timeline,
        ExportSettings settings,
        string? clickSoundAssetPath = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(settings);

        var inputs = new List<AudioExportInput>();
        var warnings = new List<string>();
        double clockFrequency = session.Metadata.ClockFrequency > 0
            ? session.Metadata.ClockFrequency
            : System.Diagnostics.Stopwatch.Frequency;

        if (session.SystemAudioPath is not null && settings.SystemAudioEnabled)
        {
            inputs.Add(new AudioExportInput(
                session.SystemAudioPath,
                session.Metadata.SystemAudioStartOffsetTicks / (clockFrequency / 1000.0),
                Math.Clamp(settings.SystemAudioGain, 0.0f, 2.0f),
                "sys",
                AudioExportInputRole.SystemAudio,
                AudioInputTimingMode.SourceTimeline,
                SegmentVolumeRanges: GetEnabledSegmentVolumeRanges(session)));
        }
        else if (settings.SystemAudioEnabled)
        {
            TryAddSegmentedAudioInputs(
                inputs,
                timeline,
                session.Spans,
                session.Media.SystemAudioSource?.Segments,
                span => span.SystemAudioPath,
                span => span.SystemAudioStartOffsetMs,
                "sys",
                AudioExportInputRole.SystemAudio,
                GetEnabledSegmentVolumeRanges(session));
        }

        if (session.MicAudioPath is not null && settings.MicrophoneAudioEnabled)
        {
            inputs.Add(new AudioExportInput(
                session.MicAudioPath,
                session.Metadata.MicAudioStartOffsetTicks / (clockFrequency / 1000.0),
                Math.Clamp(settings.MicrophoneAudioGain, 0.0f, 2.0f),
                "mic",
                AudioExportInputRole.MicrophoneAudio,
                AudioInputTimingMode.SourceTimeline,
                SegmentVolumeRanges: GetEnabledSegmentVolumeRanges(session)));
        }
        else if (settings.MicrophoneAudioEnabled)
        {
            TryAddSegmentedAudioInputs(
                inputs,
                timeline,
                session.Spans,
                session.Media.MicrophoneAudioSource?.Segments,
                span => span.MicrophoneAudioPath,
                span => span.MicrophoneAudioStartOffsetMs,
                "mic",
                AudioExportInputRole.MicrophoneAudio,
                GetEnabledSegmentVolumeRanges(session));
        }

        TryAddImportedPrimaryAudioInput(inputs, session, timeline);

        TryAddBackgroundMusicInput(inputs, warnings, settings);
        TryAddClickSoundsInput(inputs, warnings, session, timeline, settings, clickSoundAssetPath);

        if (inputs.Count == 0)
            return new AudioExportPlan(Array.Empty<AudioExportInput>(), string.Empty, string.Empty, false, warnings);

        var graphInputs = inputs
            .Select((input, index) => new AudioTrackGraphInput(
                index + 1,
                input.OffsetMs,
                input.Gain,
                input.LabelPrefix,
                input.TimingMode,
                input.TriggerOffsetsMs,
                input.SegmentVolumeRanges,
                input.ValidSourceStartMs,
                input.ValidSourceEndMs,
                input.PlacementEditedStartMs))
            .ToArray();

        var graph = AudioEditGraphBuilder.Build(timeline, graphInputs, settings.AudioPolishMode);
        return new AudioExportPlan(inputs, graph.FilterComplex, graph.FinalLabel, graph.HasAudio, warnings);
    }

    private static void TryAddBackgroundMusicInput(
        List<AudioExportInput> inputs,
        List<string> warnings,
        ExportSettings settings)
    {
        if (!settings.BackgroundMusicEnabled)
            return;

        if (string.IsNullOrWhiteSpace(settings.BackgroundMusicPath))
            return;

        if (!TryValidateReadableFile(settings.BackgroundMusicPath, out string? validationError))
        {
            warnings.Add($"Background music was skipped: {validationError}");
            return;
        }

        inputs.Add(new AudioExportInput(
            settings.BackgroundMusicPath,
            0,
            Math.Clamp(settings.BackgroundMusicGain, 0.0f, 2.0f),
            "bgm",
            AudioExportInputRole.BackgroundMusic,
            AudioInputTimingMode.EditedTimelineLooping,
            LoopEnabled: true));
    }

    private static void TryAddClickSoundsInput(
        List<AudioExportInput> inputs,
        List<string> warnings,
        RecordingSessionData session,
        CompiledTimeline timeline,
        ExportSettings settings,
        string? clickSoundAssetPath)
    {
        if (!settings.ClickSoundsEnabled || session.ClickEvents.Length == 0)
            return;

        string resolvedClickSoundPath = clickSoundAssetPath ?? ResolveBuiltInClickSoundPath();
        if (!TryValidateReadableFile(resolvedClickSoundPath, out string? validationError))
        {
            warnings.Add($"Click sounds were skipped: {validationError}");
            return;
        }

        var mapper = new TimelineMapper(timeline);
        var triggerOffsets = new List<double>();
        foreach (var click in session.ClickEvents)
        {
            if (!click.IsDown)
                continue;

            if (mapper.TryMapSourceToEdited(click.TimestampMs, out double editedMs))
                triggerOffsets.Add(editedMs);
        }

        if (triggerOffsets.Count == 0)
            return;

        inputs.Add(new AudioExportInput(
            resolvedClickSoundPath,
            0,
            Math.Clamp(settings.ClickSoundGain, 0.0f, 2.0f),
            "click",
            AudioExportInputRole.ClickSounds,
            AudioInputTimingMode.EditedTimelineOneShot,
            TriggerOffsetsMs: triggerOffsets));
    }

    private static void TryAddImportedPrimaryAudioInput(
        List<AudioExportInput> inputs,
        RecordingSessionData session,
        CompiledTimeline timeline)
    {
        if (session.UsesSegmentedPrimaryVideo)
        {
            if (session.Capabilities.HasImportedMedia && session.Metadata.ImportedPrimaryAudioAvailable)
            {
                TryAddSegmentedSpanAudioInputs(
                    inputs,
                    timeline,
                    session.Spans,
                    span => span.PrimaryVideoPath,
                    _ => 0,
                    "src",
                    AudioExportInputRole.ImportedPrimaryAudio,
                    GetEnabledSegmentVolumeRanges(session));
            }
            return;
        }

        if (!session.Capabilities.HasImportedMedia
            || !session.Metadata.ImportedPrimaryAudioAvailable
            || string.IsNullOrWhiteSpace(session.ScreenVideoPath))
        {
            return;
        }

        bool alreadyHasPrimarySourceTimelineAudio = inputs.Any(input =>
            input.TimingMode == AudioInputTimingMode.SourceTimeline
            && string.Equals(input.Path, session.ScreenVideoPath, StringComparison.OrdinalIgnoreCase));
        if (alreadyHasPrimarySourceTimelineAudio)
            return;

            inputs.Add(new AudioExportInput(
                session.ScreenVideoPath,
                0,
                1.0f,
                "src",
                AudioExportInputRole.ImportedPrimaryAudio,
                AudioInputTimingMode.SourceTimeline,
                SegmentVolumeRanges: GetEnabledSegmentVolumeRanges(session)));
    }

    private static void TryAddSegmentedSpanAudioInputs(
        List<AudioExportInput> inputs,
        CompiledTimeline timeline,
        IReadOnlyList<RecordingSessionSpanData> spans,
        Func<RecordingSessionSpanData, string?> pathSelector,
        Func<RecordingSessionSpanData, double?> offsetSelector,
        string labelPrefix,
        AudioExportInputRole role,
        IReadOnlyList<SegmentVolumeRange>? segmentVolumeRanges)
    {
        for (int i = 0; i < spans.Count; i++)
        {
            RecordingSessionSpanData span = spans[i];
            string? path = pathSelector(span);
            if (string.IsNullOrWhiteSpace(path))
                continue;

            double offsetMs = span.StartOffsetMs + Math.Max(0, offsetSelector(span) ?? 0);
            double validSourceStartMs = span.StartOffsetMs;
            double? validSourceEndMs = span.DurationMs is > 0
                ? span.StartOffsetMs + span.DurationMs.Value
                : null;
            double? placementEditedStartMs = TryMapSourceToEditedStart(timeline, span.StartOffsetMs, span.DurationMs);
            inputs.Add(new AudioExportInput(
                path,
                offsetMs,
                1.0f,
                $"{labelPrefix}{i}",
                role,
                AudioInputTimingMode.SourceTimeline,
                SegmentVolumeRanges: segmentVolumeRanges,
                ValidSourceStartMs: validSourceStartMs,
                ValidSourceEndMs: validSourceEndMs,
                PlacementEditedStartMs: placementEditedStartMs));
        }
    }

    private static void TryAddSegmentedAudioInputs(
        List<AudioExportInput> inputs,
        CompiledTimeline timeline,
        IReadOnlyList<RecordingSessionSpanData> spans,
        IReadOnlyList<ResolvedSessionMediaSegment>? segments,
        Func<RecordingSessionSpanData, string?> pathSelector,
        Func<RecordingSessionSpanData, double?> offsetSelector,
        string labelPrefix,
        AudioExportInputRole role,
        IReadOnlyList<SegmentVolumeRange>? segmentVolumeRanges)
    {
        if (spans.Count > 0)
        {
            TryAddSegmentedSpanAudioInputs(
                inputs,
                timeline,
                spans,
                pathSelector,
                offsetSelector,
                labelPrefix,
                role,
                segmentVolumeRanges);
            return;
        }

        if (segments is null || segments.Count == 0)
            return;

        for (int i = 0; i < segments.Count; i++)
        {
            ResolvedSessionMediaSegment segment = segments[i];
            if (!segment.Exists || string.IsNullOrWhiteSpace(segment.FullPath))
                continue;

            inputs.Add(new AudioExportInput(
                segment.FullPath,
                Math.Max(0, segment.StartMs),
                1.0f,
                $"{labelPrefix}{i}",
                role,
                AudioInputTimingMode.SourceTimeline,
                SegmentVolumeRanges: segmentVolumeRanges,
                ValidSourceStartMs: Math.Max(0, segment.StartMs),
                ValidSourceEndMs: segment.DurationMs is > 0
                    ? Math.Max(0, segment.StartMs + segment.DurationMs.Value)
                    : null,
                PlacementEditedStartMs: TryMapSourceToEditedStart(
                    timeline,
                    Math.Max(0, segment.StartMs),
                    segment.DurationMs)));
        }
    }

    private static double? TryMapSourceToEditedStart(
        CompiledTimeline timeline,
        double sourceStartMs,
        double? sourceDurationMs)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        double sourceEndMs = sourceDurationMs is > 0
            ? sourceStartMs + sourceDurationMs.Value
            : double.PositiveInfinity;

        foreach (CompiledTimelineSegment segment in timeline.Segments)
        {
            double overlapStartMs = Math.Max(sourceStartMs, segment.SourceStartMs);
            double overlapEndMs = Math.Min(sourceEndMs, segment.SourceEndMs);
            if (overlapEndMs - overlapStartMs <= 0.0001)
                continue;

            double editedStartMs = segment.EditedStartMs
                + ((overlapStartMs - segment.SourceStartMs) / segment.SpeedFactor);
            return Math.Max(0, editedStartMs);
        }

        return null;
    }

    private static IReadOnlyList<SegmentVolumeRange>? GetEnabledSegmentVolumeRanges(RecordingSessionData session)
    {
        IReadOnlyList<SegmentVolumeRange> ranges = session.SegmentVolume.Ranges
            .Where(range => range.Enabled)
            .OrderBy(range => range.EditedStartMs)
            .ToArray();

        return ranges.Count == 0 ? null : ranges;
    }

    private static bool TryValidateReadableFile(string path, out string? error)
    {
        error = null;

        try
        {
            if (!File.Exists(path))
            {
                error = $"file not found ({path})";
                return false;
            }

            using FileStream _ = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    internal static string ResolveBuiltInClickSoundPath()
        => Path.Combine(AppContext.BaseDirectory, BuiltInClickSoundRelativePath);
}
