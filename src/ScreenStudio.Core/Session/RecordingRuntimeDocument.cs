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

        if (!string.Equals(document.TimelineModel, SingleSpanTimelineModel, StringComparison.OrdinalIgnoreCase))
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

        bool isPending = string.Equals(document.FinalizeState, PendingFinalizeState, StringComparison.OrdinalIgnoreCase);
        bool isFinalized = string.Equals(document.FinalizeState, FinalizedFinalizeState, StringComparison.OrdinalIgnoreCase);
        if (!isPending && !isFinalized)
            throw new InvalidDataException($"Unsupported recording finalize state '{document.FinalizeState}'.");

        var spans = (document.Spans ?? Array.Empty<RecordingRuntimeSpanDocument>())
            .Select(ValidateSpan)
            .ToArray();

        if (spans.Length == 0)
            throw new InvalidDataException("Recording runtime must contain at least one span.");

        return new RecordingRuntimeDocument
        {
            SchemaVersion = document.SchemaVersion,
            RuntimeGeneration = CurrentRuntimeGeneration,
            TimelineModel = SingleSpanTimelineModel,
            CaptureMode = isRegionCapture ? RegionCaptureMode : DisplayCaptureMode,
            RequestedCaptureMode = string.Equals(document.RequestedCaptureMode, RegionCaptureMode, StringComparison.OrdinalIgnoreCase)
                ? RegionCaptureMode
                : null,
            SelectedRegionAppliedToPrimaryMedia = document.SelectedRegionAppliedToPrimaryMedia,
            FinalizeState = isFinalized ? FinalizedFinalizeState : PendingFinalizeState,
            Spans = spans,
        };
    }

    private static RecordingRuntimeSpanDocument ValidateSpan(RecordingRuntimeSpanDocument span)
    {
        if (string.IsNullOrWhiteSpace(span.Id))
            throw new InvalidDataException("Recording runtime span id is required.");

        if (span.StartOffsetMs < 0)
            throw new InvalidDataException($"Recording runtime span '{span.Id}' startOffsetMs cannot be negative.");

        if (span.DurationMs is < 0)
            throw new InvalidDataException($"Recording runtime span '{span.Id}' durationMs cannot be negative.");

        if (string.IsNullOrWhiteSpace(span.PrimaryVideoSourceId))
            throw new InvalidDataException($"Recording runtime span '{span.Id}' primaryVideoSourceId is required.");

        return new RecordingRuntimeSpanDocument
        {
            Id = span.Id.Trim(),
            StartOffsetMs = span.StartOffsetMs,
            DurationMs = span.DurationMs,
            PrimaryVideoSourceId = span.PrimaryVideoSourceId.Trim(),
            WebcamVideoSourceId = string.IsNullOrWhiteSpace(span.WebcamVideoSourceId) ? null : span.WebcamVideoSourceId.Trim(),
            SystemAudioSourceId = string.IsNullOrWhiteSpace(span.SystemAudioSourceId) ? null : span.SystemAudioSourceId.Trim(),
            MicrophoneAudioSourceId = string.IsNullOrWhiteSpace(span.MicrophoneAudioSourceId) ? null : span.MicrophoneAudioSourceId.Trim(),
        };
    }
}

public sealed class RecordingRuntimeSpanDocument
{
    public string Id { get; init; } = string.Empty;

    public double StartOffsetMs { get; init; }

    public double? DurationMs { get; init; }

    public string PrimaryVideoSourceId { get; init; } = string.Empty;

    public string? WebcamVideoSourceId { get; init; }

    public string? SystemAudioSourceId { get; init; }

    public string? MicrophoneAudioSourceId { get; init; }
}
