namespace ScreenStudio.Core.Session;

public sealed class SessionLibraryEntry
{
    public required string SessionDir { get; init; }
    public required string SessionId { get; init; }
    public required SessionLibraryEntryStatus Status { get; init; }
    public required DateTime SortTimestampUtc { get; init; }
    public required string StatusDetail { get; init; }
    public bool IsInterrupted { get; init; }

    public DateTime? SessionStartTimeUtc { get; init; }
    public double? DurationMs { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public int? TargetFps { get; init; }
    public bool HasSystemAudio { get; init; }
    public bool HasMicAudio { get; init; }
    public bool HasWebcam { get; init; }
    public bool HasReusableSettings { get; init; }
    public string? ThumbnailPath { get; init; }

    public bool CanOpen => Status == SessionLibraryEntryStatus.Valid;

    public string DisplayTimestamp
        => SessionStartTimeUtc?.ToLocalTime().ToString("MMM d, yyyy h:mm tt") ?? SessionId.Replace('_', ' ');

    public string DisplaySummary
    {
        get
        {
            var parts = new List<string>();

            if (Width is > 0 && Height is > 0)
                parts.Add($"{Width} x {Height}");

            if (DurationMs is > 0)
                parts.Add(FormatDuration(DurationMs.Value));

            if (HasWebcam)
                parts.Add("Webcam");

            if (HasSystemAudio || HasMicAudio)
            {
                string audioSummary = HasSystemAudio && HasMicAudio
                    ? "System + Mic"
                    : HasSystemAudio
                        ? "System audio"
                        : "Mic audio";
                parts.Add(audioSummary);
            }

            return parts.Count == 0 ? "No session details available." : string.Join(" · ", parts);
        }
    }

    public string DisplayStatus
        => Status switch
        {
            SessionLibraryEntryStatus.Valid => "Ready",
            SessionLibraryEntryStatus.Incomplete when IsInterrupted => "Interrupted",
            SessionLibraryEntryStatus.Incomplete => "Incomplete",
            SessionLibraryEntryStatus.Corrupt => "Corrupt",
            _ => "Unknown",
        };

    private static string FormatDuration(double durationMs)
    {
        var duration = TimeSpan.FromMilliseconds(durationMs);
        return duration.TotalHours >= 1
            ? duration.ToString(@"h\:mm\:ss")
            : duration.ToString(@"m\:ss");
    }
}
