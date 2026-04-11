using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Export;

public static class AudioExportPlanBuilder
{
    public static AudioExportPlan Build(
        RecordingSessionData session,
        CompiledTimeline timeline,
        ExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(settings);

        var inputs = new List<AudioExportInput>();
        double clockFrequency = session.Metadata.ClockFrequency > 0
            ? session.Metadata.ClockFrequency
            : System.Diagnostics.Stopwatch.Frequency;

        if (session.SystemAudioPath is not null && settings.SystemAudioEnabled)
        {
            inputs.Add(new AudioExportInput(
                session.SystemAudioPath,
                session.Metadata.SystemAudioStartOffsetTicks / (clockFrequency / 1000.0),
                Math.Clamp(settings.SystemAudioGain, 0.0f, 2.0f),
                "sys"));
        }

        if (session.MicAudioPath is not null && settings.MicrophoneAudioEnabled)
        {
            inputs.Add(new AudioExportInput(
                session.MicAudioPath,
                session.Metadata.MicAudioStartOffsetTicks / (clockFrequency / 1000.0),
                Math.Clamp(settings.MicrophoneAudioGain, 0.0f, 2.0f),
                "mic"));
        }

        if (inputs.Count == 0)
            return new AudioExportPlan(Array.Empty<AudioExportInput>(), string.Empty, string.Empty, false);

        var graphInputs = inputs
            .Select((input, index) => new AudioTrackGraphInput(index + 1, input.OffsetMs, input.Gain, input.LabelPrefix))
            .ToArray();

        var graph = AudioEditGraphBuilder.Build(timeline, graphInputs, settings.AudioPolishMode);
        return new AudioExportPlan(inputs, graph.FilterComplex, graph.FinalLabel, graph.HasAudio);
    }
}
