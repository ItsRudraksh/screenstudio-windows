using System.Text.Json;

namespace ScreenStudio.Core.Session;

public sealed class RecordingRuntimeDocument
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public const int CurrentSchemaVersion = 1;
    public const string CurrentRuntimeGeneration = "v2";
    public const string SingleSpanTimelineModel = "single-span";
    public const string SegmentedSpansTimelineModel = "segmented-spans";
    public const string DisplayCaptureMode = "display";
    public const string RegionCaptureMode = "region";
    public const string PendingFinalizeState = "pending";
    public const string FinalizedFinalizeState = "finalized";

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public string RuntimeGeneration { get; init; } = CurrentRuntimeGeneration;

    public string TimelineModel { get; init; } = SingleSpanTimelineModel;

    public string CaptureMode { get; init; } = DisplayCaptureMode;

    public string? RequestedCaptureMode { get; init; }

    public bool? SelectedRegionAppliedToPrimaryMedia { get; init; }

    public string FinalizeState { get; init; } = PendingFinalizeState;

    public IReadOnlyList<RecordingRuntimeSpanDocument> Spans { get; init; } = Array.Empty<RecordingRuntimeSpanDocument>();

    public static string GetPath(string sessionDir)
        => Path.Combine(sessionDir, SessionStoragePaths.RecordingRuntimeFileName);

    public static RecordingRuntimeDocument Load(string path)
    {
        var document = JsonSerializer.Deserialize<RecordingRuntimeDocument>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Failed to deserialize recording_runtime.json.");

        return Validate(document);
    }

    public void Save(string sessionDir)
    {
        string path = GetPath(sessionDir);
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidDataException("Recording runtime path is invalid.");

        Directory.CreateDirectory(directory);

        string tempPath = $"{fullPath}.tmp";
        string json = JsonSerializer.Serialize(Validate(this), JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, fullPath, overwrite: true);
    }

    private static RecordingRuntimeDocument Validate(RecordingRuntimeDocument document)
    {
        if (document.SchemaVersion <= 0 || document.SchemaVersion > CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported recording runtime schema version '{document.SchemaVersion}'.");

        if (!string.Equals(document.RuntimeGeneration, CurrentRuntimeGeneration, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Unsupported recording runtime generation '{document.RuntimeGeneration}'.");

        bool isSingleSpanTimeline = string.Equals(document.TimelineModel, SingleSpanTimelineModel, StringComparison.OrdinalIgnoreCase);
        bool isSegmentedTimeline = string.Equals(document.TimelineModel, SegmentedSpansTimelineModel, StringComparison.OrdinalIgnoreCase);
        if (!isSingleSpanTimeline && !isSegmentedTimeline)
            throw new InvalidDataException($"Unsupported recording timeline model '{document.TimelineModel}'.");

        bool isDisplayCapture = string.Equals(document.CaptureMode, DisplayCaptureMode, StringComparison.OrdinalIgnoreCase);
        bool isRegionCapture = string.Equals(document.CaptureMode, RegionCaptureMode, StringComparison.OrdinalIgnoreCase);
        if (!isDisplayCapture && !isRegionCapture)
            throw new InvalidDataException($"Unsupported recording capture mode '{document.CaptureMode}'.");

        if (!string.IsNullOrWhiteSpace(document.RequestedCaptureMode)
            && !string.Equals(document.RequestedCaptureMode, RegionCaptureMode, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Unsupported recording requested capture mode '{document.RequestedCaptureMode}'.");
        }

        if (document.SelectedRegionAppliedToPrimaryMedia.HasValue
            && !string.Equals(document.RequestedCaptureMode, RegionCaptureMode, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "selectedRegionAppliedToPrimaryMedia requires requestedCaptureMode to be 'region'.");
        }

        if (document.SelectedRegionAppliedToPrimaryMedia == true && !isRegionCapture)
        {
            throw new InvalidDataException(
                "selectedRegionAppliedToPrimaryMedia cannot be true when captureMode is not 'region'.");
        }

        bool isPending = string.Equals(document.FinalizeState, PendingFinalizeState, StringComparison.OrdinalIgnoreCase);
        bool isFinalized = string.Equals(document.FinalizeState, FinalizedFinalizeState, StringComparison.OrdinalIgnoreCase);
        if (!isPending && !isFinalized)
            throw new InvalidDataException($"Unsupported recording finalize state '{document.FinalizeState}'.");

        var spans = (document.Spans ?? Array.Empty<RecordingRuntimeSpanDocument>())
            .Select(span => ValidateSpan(span, isSegmentedTimeline))
            .ToArray();

        if (spans.Length == 0)
            throw new InvalidDataException("Recording runtime must contain at least one span.");

        if (isSingleSpanTimeline && spans.Length != 1)
            throw new InvalidDataException("Single-span recording runtime must contain exactly one span.");

        var spanIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (RecordingRuntimeSpanDocument span in spans)
        {
            if (!spanIds.Add(span.Id))
                throw new InvalidDataException($"Recording runtime span id '{span.Id}' is duplicated.");
        }

        for (int i = 1; i < spans.Length; i++)
        {
            RecordingRuntimeSpanDocument previous = spans[i - 1];
            RecordingRuntimeSpanDocument current = spans[i];
            if (current.StartOffsetMs < previous.StartOffsetMs)
                throw new InvalidDataException("Recording runtime spans must be ordered by startOffsetMs.");

            if (previous.DurationMs is > 0
                && previous.StartOffsetMs + previous.DurationMs > current.StartOffsetMs)
            {
                throw new InvalidDataException(
                    $"Recording runtime span '{previous.Id}' overlaps span '{current.Id}'.");
            }
        }

        if (isFinalized && spans.Any(span => span.DurationMs is null))
            throw new InvalidDataException("Finalized recording runtime spans must have durationMs.");

        if (isPending)
        {
            int openSpanCount = 0;
            for (int i = 0; i < spans.Length; i++)
            {
                if (spans[i].DurationMs is not null)
                    continue;

                openSpanCount++;
                if (i != spans.Length - 1)
                {
                    throw new InvalidDataException(
                        $"Pending recording runtime span '{spans[i].Id}' is open before the final span.");
                }
            }

            if (openSpanCount > 1)
                throw new InvalidDataException("Pending recording runtime can contain at most one open span.");
        }

        return new RecordingRuntimeDocument
        {
            SchemaVersion = document.SchemaVersion,
            RuntimeGeneration = CurrentRuntimeGeneration,
            TimelineModel = isSegmentedTimeline ? SegmentedSpansTimelineModel : SingleSpanTimelineModel,
            CaptureMode = isRegionCapture ? RegionCaptureMode : DisplayCaptureMode,
            RequestedCaptureMode = string.Equals(document.RequestedCaptureMode, RegionCaptureMode, StringComparison.OrdinalIgnoreCase)
                ? RegionCaptureMode
                : null,
            SelectedRegionAppliedToPrimaryMedia = document.SelectedRegionAppliedToPrimaryMedia,
            FinalizeState = isFinalized ? FinalizedFinalizeState : PendingFinalizeState,
            Spans = spans,
        };
    }

    private static RecordingRuntimeSpanDocument ValidateSpan(RecordingRuntimeSpanDocument span, bool requireSegmentIds)
    {
        if (string.IsNullOrWhiteSpace(span.Id))
            throw new InvalidDataException("Recording runtime span id is required.");

        if (span.StartOffsetMs < 0)
            throw new InvalidDataException($"Recording runtime span '{span.Id}' startOffsetMs cannot be negative.");

        if (span.DurationMs is < 0)
            throw new InvalidDataException($"Recording runtime span '{span.Id}' durationMs cannot be negative.");

        if (string.IsNullOrWhiteSpace(span.PrimaryVideoSourceId))
            throw new InvalidDataException($"Recording runtime span '{span.Id}' primaryVideoSourceId is required.");

        if (requireSegmentIds && string.IsNullOrWhiteSpace(span.PrimaryVideoSegmentId))
            throw new InvalidDataException($"Recording runtime span '{span.Id}' primaryVideoSegmentId is required.");

        if (span.WebcamStartOffsetMs is < 0)
            throw new InvalidDataException($"Recording runtime span '{span.Id}' webcamStartOffsetMs cannot be negative.");

        if (span.SystemAudioStartOffsetMs is < 0)
            throw new InvalidDataException($"Recording runtime span '{span.Id}' systemAudioStartOffsetMs cannot be negative.");

        if (span.MicrophoneAudioStartOffsetMs is < 0)
            throw new InvalidDataException($"Recording runtime span '{span.Id}' microphoneAudioStartOffsetMs cannot be negative.");

        return new RecordingRuntimeSpanDocument
        {
            Id = span.Id.Trim(),
            StartOffsetMs = span.StartOffsetMs,
            DurationMs = span.DurationMs,
            PrimaryVideoSourceId = span.PrimaryVideoSourceId.Trim(),
            PrimaryVideoSegmentId = string.IsNullOrWhiteSpace(span.PrimaryVideoSegmentId) ? null : span.PrimaryVideoSegmentId.Trim(),
            WebcamVideoSourceId = string.IsNullOrWhiteSpace(span.WebcamVideoSourceId) ? null : span.WebcamVideoSourceId.Trim(),
            WebcamVideoSegmentId = string.IsNullOrWhiteSpace(span.WebcamVideoSegmentId) ? null : span.WebcamVideoSegmentId.Trim(),
            WebcamStartOffsetMs = span.WebcamStartOffsetMs,
            SystemAudioSourceId = string.IsNullOrWhiteSpace(span.SystemAudioSourceId) ? null : span.SystemAudioSourceId.Trim(),
            SystemAudioSegmentId = string.IsNullOrWhiteSpace(span.SystemAudioSegmentId) ? null : span.SystemAudioSegmentId.Trim(),
            SystemAudioStartOffsetMs = span.SystemAudioStartOffsetMs,
            MicrophoneAudioSourceId = string.IsNullOrWhiteSpace(span.MicrophoneAudioSourceId) ? null : span.MicrophoneAudioSourceId.Trim(),
            MicrophoneAudioSegmentId = string.IsNullOrWhiteSpace(span.MicrophoneAudioSegmentId) ? null : span.MicrophoneAudioSegmentId.Trim(),
            MicrophoneAudioStartOffsetMs = span.MicrophoneAudioStartOffsetMs,
        };
    }
}

public sealed class RecordingRuntimeSpanDocument
{
    public string Id { get; init; } = string.Empty;

    public double StartOffsetMs { get; init; }

    public double? DurationMs { get; init; }

    public string PrimaryVideoSourceId { get; init; } = string.Empty;

    public string? PrimaryVideoSegmentId { get; init; }

    public string? WebcamVideoSourceId { get; init; }

    public string? WebcamVideoSegmentId { get; init; }

    public double? WebcamStartOffsetMs { get; init; }

    public string? SystemAudioSourceId { get; init; }

    public string? SystemAudioSegmentId { get; init; }

    public double? SystemAudioStartOffsetMs { get; init; }

    public string? MicrophoneAudioSourceId { get; init; }

    public string? MicrophoneAudioSegmentId { get; init; }

    public double? MicrophoneAudioStartOffsetMs { get; init; }
}
