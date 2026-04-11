using NAudio.CoreAudioApi;
using NAudio.Wave;
using ScreenStudio.Core.Clock;

namespace ScreenStudio.Core.Audio;

/// <summary>
/// Captures microphone audio via the default WASAPI capture device and writes it to a WAV file.
/// Gracefully handles machines with no microphone or disabled capture devices.
/// </summary>
public sealed class MicrophoneCapture : IDisposable
{
    private WasapiCapture? _capture;
    private WaveFileWriter? _writer;
    private readonly HighResolutionClock _clock;
    private long _startTicks;

    public bool IsRecording { get; private set; }

    /// <summary>Clock ticks at the moment recording actually started.</summary>
    public long StartOffsetTicks => _startTicks;

    /// <summary>Wave format negotiated by WASAPI (null if not started).</summary>
    public WaveFormat? WaveFormat => _capture?.WaveFormat;

    public MicrophoneCapture(HighResolutionClock clock) => _clock = clock;

    /// <summary>
    /// Starts microphone recording to the specified WAV output path.
    /// Returns true if recording started, false if no microphone is available.
    /// </summary>
    public bool Start(string outputPath)
    {
        try
        {
            // Get the default capture (microphone) endpoint
            using var enumerator = new MMDeviceEnumerator();
            var mic = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);

            _capture = new WasapiCapture(mic);
            _writer  = new WaveFileWriter(outputPath, _capture.WaveFormat);

            _capture.DataAvailable += (_, e) =>
            {
                if (e.BytesRecorded > 0)
                    _writer.Write(e.Buffer, 0, e.BytesRecorded);
            };

            _capture.RecordingStopped += (_, _) =>
            {
                _writer?.Dispose();
                _writer = null;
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
                $"[MicrophoneCapture] Failed to start: {ex.Message}");
            IsRecording = false;
            return false;
        }
    }

    public void Stop() => _capture?.StopRecording();

    public void Dispose()
    {
        _capture?.Dispose();
        _writer?.Dispose();
    }
}
