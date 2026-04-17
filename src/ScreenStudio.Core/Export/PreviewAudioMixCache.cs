using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScreenStudio.Core.Editing;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Export;

public sealed record PreviewAudioMixAsset(
    string MixedAudioPath,
    double DurationMs,
    IReadOnlyList<string> Warnings);

public static class PreviewAudioMixCache
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly object CacheGate = new();

    public static async Task<PreviewAudioMixAsset?> GetOrCreateAsync(
        RecordingSessionData session,
        CompiledTimeline timeline,
        ExportSettings settings,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(settings);

        AudioExportPlan audioPlan = AudioExportPlanBuilder.Build(session, timeline, settings);
        if (!audioPlan.HasAudio)
            return null;

        string cacheDir = GetCacheDirectory(session.SessionDir);
        Directory.CreateDirectory(cacheDir);

        string hash = ComputeCacheKey(session, timeline, settings, audioPlan);
        string mixedAudioPath = Path.Combine(cacheDir, $"preview-audio-{hash}.wav");
        if (!File.Exists(mixedAudioPath))
        {
            string ffmpegPath = ExportPipeline.ResolveFfmpegPath();
            string args = BuildAudioRenderArguments(mixedAudioPath, timeline.EditedDurationMs, audioPlan);

            lock (CacheGate)
            {
                if (File.Exists(mixedAudioPath))
                    return new PreviewAudioMixAsset(mixedAudioPath, timeline.EditedDurationMs, audioPlan.Warnings ?? Array.Empty<string>());
            }

            await ExportPipeline.RunFfmpegAsync(ffmpegPath, args, ct);
        }

        return new PreviewAudioMixAsset(
            mixedAudioPath,
            timeline.EditedDurationMs,
            audioPlan.Warnings ?? Array.Empty<string>());
    }

    internal static string GetCacheDirectory(string sessionDir)
        => Path.Combine(sessionDir, "_preview_cache");

    internal static string BuildAudioRenderArguments(
        string outputPath,
        double editedDurationMs,
        AudioExportPlan audioPlan)
    {
        ArgumentNullException.ThrowIfNull(outputPath);
        ArgumentNullException.ThrowIfNull(audioPlan);

        if (!audioPlan.HasAudio)
            throw new InvalidOperationException("Cannot render a preview audio asset when no audio inputs are available.");

        string durationSeconds = (Math.Max(0, editedDurationMs) / 1000.0)
            .ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        var sb = new StringBuilder("-y ");
        sb.Append("-f lavfi -i anullsrc=r=48000:cl=stereo ");

        foreach (AudioExportInput input in audioPlan.Inputs)
        {
            if (input.LoopEnabled)
                sb.Append("-stream_loop -1 ");

            sb.Append($"-i \"{input.Path}\" ");
        }

        sb.Append("-filter_complex \"");
        sb.Append(audioPlan.FilterComplex);
        sb.Append($";[{audioPlan.FinalLabel}]atrim=start=0:end={durationSeconds},asetpts=PTS-STARTPTS[preview_audio]\" ");
        sb.Append("-map \"[preview_audio]\" ");
        sb.Append("-c:a pcm_s16le ");
        sb.Append($"\"{outputPath}\"");
        return sb.ToString();
    }

    private static string ComputeCacheKey(
        RecordingSessionData session,
        CompiledTimeline timeline,
        ExportSettings settings,
        AudioExportPlan audioPlan)
    {
        var payload = new
        {
            timeline.EditedDurationMs,
            AudioInputs = audioPlan.Inputs.Select(input => new
            {
                input.Path,
                FileStamp = TryGetFileStamp(input.Path),
                input.OffsetMs,
                input.Gain,
                input.LabelPrefix,
                input.Role,
                input.TimingMode,
                input.LoopEnabled,
                TriggerOffsetsMs = input.TriggerOffsetsMs,
                input.ValidSourceStartMs,
                input.ValidSourceEndMs,
                input.PlacementEditedStartMs,
                SegmentVolumeRanges = input.SegmentVolumeRanges?.Select(range => new
                {
                    range.Id,
                    range.Enabled,
                    range.EditedStartMs,
                    range.EditedEndMs,
                    range.Gain,
                }),
            }),
            audioPlan.FilterComplex,
            audioPlan.FinalLabel,
            settings.SystemAudioEnabled,
            settings.SystemAudioGain,
            settings.MicrophoneAudioEnabled,
            settings.MicrophoneAudioGain,
            settings.BackgroundMusicEnabled,
            settings.BackgroundMusicPath,
            settings.BackgroundMusicGain,
            settings.ClickSoundsEnabled,
            settings.ClickSoundGain,
            settings.AudioPolishMode,
            SessionFileStamp = TryGetFileStamp(session.ScreenVideoPath),
        };

        byte[] json = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        byte[] hash = SHA256.HashData(json);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static object? TryGetFileStamp(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists
                ? new { info.Length, LastWriteUtcTicks = info.LastWriteTimeUtc.Ticks }
                : null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PreviewAudioMixCache] Failed to stat '{path}': {ex.Message}");
            return null;
        }
    }
}
