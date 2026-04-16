using System.Diagnostics;
using System.Text.Json;
using NAudio.Wave;

namespace ScreenStudio.Core.Export;

public sealed record WaveformEnvelope(
    IReadOnlyList<float> Peaks,
    double DurationMs);

public static class WaveformEnvelopeCache
{
    private const int DefaultPeakCount = 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<WaveformEnvelope> GetOrCreateAsync(
        string sessionDir,
        string sourcePath,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        string cacheDir = PreviewAudioMixCache.GetCacheDirectory(sessionDir);
        Directory.CreateDirectory(cacheDir);

        string cachePath = Path.Combine(cacheDir, $"waveform-{ComputeStableFileKey(sourcePath)}.json");
        if (TryReadCache(cachePath, sourcePath, out WaveformEnvelope? envelope))
            return envelope;

        envelope = await Task.Run(() => BuildEnvelope(sourcePath, ct), ct);
        TryWriteCache(cachePath, sourcePath, envelope);
        return envelope;
    }

    private static WaveformEnvelope BuildEnvelope(string sourcePath, CancellationToken ct)
    {
        using WaveStream waveStream = OpenWaveStream(sourcePath);
        ISampleProvider sampleProvider = waveStream.ToSampleProvider();
        int channels = sampleProvider.WaveFormat.Channels;
        int sampleRate = sampleProvider.WaveFormat.SampleRate;
        long totalFrames = Math.Max(1, (long)Math.Ceiling(waveStream.TotalTime.TotalSeconds * sampleRate));
        float[] peaks = new float[DefaultPeakCount];
        float[] buffer = new float[4096 * Math.Max(1, channels)];
        long frameIndex = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            int read = sampleProvider.Read(buffer, 0, buffer.Length);
            if (read <= 0)
                break;

            int framesRead = read / channels;
            for (int frame = 0; frame < framesRead; frame++)
            {
                float amplitude = 0;
                int baseIndex = frame * channels;
                for (int channel = 0; channel < channels; channel++)
                    amplitude = Math.Max(amplitude, Math.Abs(buffer[baseIndex + channel]));

                int peakIndex = (int)Math.Min(peaks.Length - 1, (frameIndex * peaks.Length) / totalFrames);
                peaks[peakIndex] = Math.Max(peaks[peakIndex], amplitude);
                frameIndex++;
            }
        }

        return new WaveformEnvelope(peaks, waveStream.TotalTime.TotalMilliseconds);
    }

    internal static WaveStream OpenWaveStream(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".wav" or ".mp3" or ".aiff" or ".wma" => new AudioFileReader(path),
            _ => new MediaFoundationReader(path),
        };
    }

    private static bool TryReadCache(string cachePath, string sourcePath, out WaveformEnvelope? envelope)
    {
        envelope = null;
        try
        {
            if (!File.Exists(cachePath))
                return false;

            WaveformEnvelopeCacheDocument? cached = JsonSerializer.Deserialize<WaveformEnvelopeCacheDocument>(
                File.ReadAllText(cachePath),
                JsonOptions);
            if (cached is null)
                return false;

            FileInfo info = new(sourcePath);
            if (!info.Exists
                || cached.SourceLength != info.Length
                || cached.SourceLastWriteUtcTicks != info.LastWriteTimeUtc.Ticks)
            {
                return false;
            }

            envelope = new WaveformEnvelope(cached.Peaks, cached.DurationMs);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[WaveformEnvelopeCache] Failed to read '{cachePath}': {ex.Message}");
            return false;
        }
    }

    private static void TryWriteCache(string cachePath, string sourcePath, WaveformEnvelope envelope)
    {
        try
        {
            FileInfo info = new(sourcePath);
            var document = new WaveformEnvelopeCacheDocument
            {
                SourceLength = info.Exists ? info.Length : 0,
                SourceLastWriteUtcTicks = info.Exists ? info.LastWriteTimeUtc.Ticks : 0,
                DurationMs = envelope.DurationMs,
                Peaks = envelope.Peaks.ToArray(),
            };

            File.WriteAllText(cachePath, JsonSerializer.Serialize(document, JsonOptions));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[WaveformEnvelopeCache] Failed to write '{cachePath}': {ex.Message}");
        }
    }

    private static string ComputeStableFileKey(string path)
    {
        byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path.ToLowerInvariant()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private sealed class WaveformEnvelopeCacheDocument
    {
        public long SourceLength { get; set; }
        public long SourceLastWriteUtcTicks { get; set; }
        public double DurationMs { get; set; }
        public float[] Peaks { get; set; } = Array.Empty<float>();
    }
}
