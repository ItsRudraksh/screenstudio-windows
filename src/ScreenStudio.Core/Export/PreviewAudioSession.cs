using NAudio.Wave;

namespace ScreenStudio.Core.Export;

public sealed class PreviewAudioSession : IDisposable
{
    private readonly AudioFileReader _reader;
    private readonly WaveOutEvent _waveOut;

    public PreviewAudioSession(PreviewAudioMixAsset asset, double startEditedMs)
    {
        ArgumentNullException.ThrowIfNull(asset);

        _reader = new AudioFileReader(asset.MixedAudioPath);
        _waveOut = new WaveOutEvent
        {
            DesiredLatency = 80,
            NumberOfBuffers = 2,
        };

        double clampedStartMs = Math.Clamp(startEditedMs, 0, asset.DurationMs);
        _reader.CurrentTime = TimeSpan.FromMilliseconds(clampedStartMs);
        _waveOut.Init(_reader);
        _waveOut.Play();
        StartEditedMs = clampedStartMs;
        DurationMs = asset.DurationMs;
    }

    public double StartEditedMs { get; }

    public double DurationMs { get; }

    public double GetEditedPositionMs()
        => Math.Min(DurationMs, Math.Max(StartEditedMs, _reader.CurrentTime.TotalMilliseconds));

    public void Dispose()
    {
        _waveOut.Stop();
        _waveOut.Dispose();
        _reader.Dispose();
    }
}
