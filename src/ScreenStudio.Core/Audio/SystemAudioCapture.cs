using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using ScreenStudio.Core.Clock;

namespace ScreenStudio.Core.Audio;

/// <summary>
/// Captures system audio (all applications) via WASAPI loopback and writes it to a WAV file.
/// Uses a silent keep-alive stream to ensure WASAPI loopback delivers continuous buffers,
/// even when no application is actively playing audio. This guarantees the WAV file duration
/// matches the full recording session, preventing audio/video sync drift.
/// </summary>
public sealed class SystemAudioCapture : IDisposable
{
    private WasapiLoopbackCapture? _capture;
    private WaveFileWriter? _writer;
    private WasapiOut? _silencePlayer;
    private readonly HighResolutionClock _clock;
    private long _startTicks;

    public bool IsRecording { get; private set; }

    /// <summary>Clock ticks at the moment recording actually started (WASAPI began).</summary>
    public long StartOffsetTicks => _startTicks;

    /// <summary>Wave format negotiated by WASAPI (null if not started).</summary>
    public WaveFormat? WaveFormat => _capture?.WaveFormat;

    public SystemAudioCapture(HighResolutionClock clock) => _clock = clock;

    /// <summary>
    /// Starts loopback recording to the specified WAV output path.
    /// Returns true if recording started, false if no audio device is available.
    /// </summary>
    public bool Start(string outputPath)
    {
        try
        {
            // Get the default render device so both capture and silence playback
            // target the exact same audio endpoint.
            using var enumerator = new MMDeviceEnumerator();
            var renderDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            // --- Silent keep-alive stream ---
            // WASAPI loopback only delivers buffers when an app is sending audio to the
            // Windows audio engine. By playing inaudible digital silence (all zeros) to
            // the same render device, we ensure the loopback capture always has data to
            // deliver, producing a WAV file that spans the full recording duration.
            _silencePlayer = new WasapiOut(renderDevice, AudioClientShareMode.Shared,
                                           useEventSync: true, latency: 200);
            var silence = new SilenceProvider(renderDevice.AudioClient.MixFormat);
            _silencePlayer.Init(silence);
            _silencePlayer.Play();

            // --- Loopback capture targeting the same device ---
            _capture = new WasapiLoopbackCapture(renderDevice);
            _writer  = new WaveFileWriter(outputPath, _capture.WaveFormat);

            _capture.DataAvailable += (_, e) =>
            {
                // With the silent keep-alive active, WASAPI always delivers buffers
                // (zeros during silence, real mixed audio otherwise). Write everything.
                if (e.BytesRecorded > 0)
                    _writer.Write(e.Buffer, 0, e.BytesRecorded);
            };

            _capture.RecordingStopped += (_, _) =>
            {
                _writer?.Dispose();
                _writer = null;
                // Do not dispose _capture here — Stop() caller owns lifecycle
                IsRecording = false;
            };

            _startTicks = _clock.ElapsedTicks;
            _capture.StartRecording();
            IsRecording = true;
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"[SystemAudioCapture] Failed to start: {ex.Message}");

            // Clean up partially initialized resources on failure
            _silencePlayer?.Stop();
            _silencePlayer?.Dispose();
            _silencePlayer = null;

            IsRecording = false;
            return false;
        }
    }

    public void Stop()
    {
        // Stop capture first, then the keep-alive stream.
        // This ordering ensures loopback still has data flowing while it finalizes.
        _capture?.StopRecording();
        _silencePlayer?.Stop();
    }

    public void Dispose()
    {
        _capture?.Dispose();
        _writer?.Dispose();
        _silencePlayer?.Dispose();
    }
}
