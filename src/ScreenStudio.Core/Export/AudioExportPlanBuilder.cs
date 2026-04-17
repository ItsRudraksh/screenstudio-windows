using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Export;

public static class AudioExportPlanBuilder
{
    private const string BuiltInClickSoundRelativePath = "Assets\\audio\\click-default.wav";
    private const string SegmentedPrimaryAudioWarning = "Imported primary audio was skipped because segmented primary video is not supported by this build yet.";
    private const string SegmentedSystemAudioWarning = "System audio was skipped because segmented system-audio playback is not supported by this build yet.";
    private const string SegmentedMicrophoneAudioWarning = "Microphone audio was skipped because segmented microphone-audio playback is not supported by this build yet.";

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

        if (settings.SystemAudioEnabled
            && session.SystemAudioPath is null
            && session.Media.SystemAudioSource?.IsSegmented == true)
        {
            warnings.Add(SegmentedSystemAudioWarning);
        }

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

        if (settings.MicrophoneAudioEnabled
            && session.MicAudioPath is null
            && session.Media.MicrophoneAudioSource?.IsSegmented == true)
        {
            warnings.Add(SegmentedMicrophoneAudioWarning);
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

        TryAddImportedPrimaryAudioInput(inputs, warnings, session);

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
                input.SegmentVolumeRanges))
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
        List<string> warnings,
        RecordingSessionData session)
    {
        if (session.UsesSegmentedPrimaryVideo)
        {
            if (session.Capabilities.HasImportedMedia && session.Metadata.ImportedPrimaryAudioAvailable)
                warnings.Add(SegmentedPrimaryAudioWarning);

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
