using System.Text.Json;

namespace ScreenStudio.Core.Session;

public sealed class SessionLibraryDiscoveryService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };
    private static readonly RecordingLifecycleMarkerStore LifecycleMarkerStore = new();

    private readonly string _sessionRoot;

    public SessionLibraryDiscoveryService(string sessionRoot)
    {
        if (string.IsNullOrWhiteSpace(sessionRoot))
            throw new ArgumentException("Session root is required.", nameof(sessionRoot));

        _sessionRoot = sessionRoot;
    }

    public static SessionLibraryDiscoveryService CreateDefault()
        => new(SessionStoragePaths.GetDefaultSessionRoot());

    public string SessionRoot => _sessionRoot;

    public static bool IsSessionDirectoryOpenable(string? sessionDir)
    {
        if (string.IsNullOrWhiteSpace(sessionDir) || !Directory.Exists(sessionDir))
            return false;

        return TryBuildEntry(sessionDir)?.CanOpen == true;
    }

    public static SessionLibraryEntry? InspectSessionDirectory(string? sessionDir)
    {
        if (string.IsNullOrWhiteSpace(sessionDir) || !Directory.Exists(sessionDir))
            return null;

        return TryBuildEntry(sessionDir);
    }

    public IReadOnlyList<SessionLibraryEntry> Discover()
    {
        if (!Directory.Exists(_sessionRoot))
            return Array.Empty<SessionLibraryEntry>();

        var entries = new List<SessionLibraryEntry>();
        foreach (string sessionDir in Directory.GetDirectories(_sessionRoot))
        {
            SessionLibraryEntry? entry = TryBuildEntry(sessionDir);
            if (entry is not null)
                entries.Add(entry);
        }

        return entries
            .OrderByDescending(entry => entry.SortTimestampUtc)
            .ThenByDescending(entry => entry.SessionId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static SessionLibraryEntry? TryBuildEntry(string sessionDir)
    {
        string[] filePaths;
        try
        {
            filePaths = Directory.GetFiles(sessionDir);
        }
        catch
        {
            return new SessionLibraryEntry
            {
                SessionDir = sessionDir,
                SessionId = Path.GetFileName(sessionDir),
                Status = SessionLibraryEntryStatus.Corrupt,
                StatusDetail = "Folder is not accessible.",
                SortTimestampUtc = SafeGetDirectoryTimestampUtc(sessionDir),
            };
        }

        if (!ContainsKnownSessionArtifacts(filePaths))
            return null;

        string metadataPath = Path.Combine(sessionDir, SessionStoragePaths.SessionMetadataFileName);
        bool hasMetadata = File.Exists(metadataPath);
        bool hasLifecycleMarker = LifecycleMarkerStore.Exists(sessionDir);
        ResolvedSessionMedia? media = null;
        bool mediaUnreadable = false;

        try
        {
            media = SessionMediaSourceResolver.Resolve(sessionDir);
        }
        catch
        {
            mediaUnreadable = true;
        }

        SessionMetadata? metadata = null;
        bool metadataUnreadable = false;
        if (hasMetadata)
        {
            try
            {
                metadata = JsonSerializer.Deserialize<SessionMetadata>(File.ReadAllText(metadataPath), JsonOptions)
                    ?? throw new InvalidDataException("Failed to deserialize session metadata.");
            }
            catch
            {
                metadataUnreadable = true;
            }
        }

        RecordingLifecycleMarker? lifecycleMarker = null;
        bool lifecycleMarkerUnreadable = false;
        if (hasLifecycleMarker)
        {
            try
            {
                lifecycleMarker = LifecycleMarkerStore.Load(sessionDir);
            }
            catch
            {
                lifecycleMarkerUnreadable = true;
            }
        }

        RecordingRuntimeDocument? runtime = TryLoadRecordingRuntime(sessionDir, out bool runtimeUnreadable);

        var segmentedInspection = InspectSegmentedPrimary(media, runtime, runtimeUnreadable);
        bool hasVideo = media?.PrimaryScreenSource?.TryGetContinuousPath(out _) == true;
        bool hasPrimary = hasVideo || segmentedInspection.IsOpenablePrimary;
        var status = ResolveStatus(
            hasPrimary,
            metadata,
            metadataUnreadable,
            lifecycleMarkerUnreadable,
            mediaUnreadable,
            runtimeUnreadable,
            lifecycleMarker,
            runtime,
            segmentedInspection);
        return new SessionLibraryEntry
        {
            SessionDir = sessionDir,
            SessionId = Path.GetFileName(sessionDir),
            Status = status,
            StatusDetail = BuildStatusDetail(
                status,
                hasPrimary,
                hasMetadata,
                metadataUnreadable,
                lifecycleMarker,
                lifecycleMarkerUnreadable,
                mediaUnreadable,
                runtimeUnreadable,
                runtime,
                segmentedInspection),
            SortTimestampUtc = metadata?.StartTimeUtc.ToUniversalTime()
                ?? lifecycleMarker?.RecordingStartTimeUtc?.ToUniversalTime()
                ?? lifecycleMarker?.UpdatedUtc.ToUniversalTime()
                ?? SafeGetDirectoryTimestampUtc(sessionDir),
            SessionStartTimeUtc = metadata?.StartTimeUtc ?? lifecycleMarker?.RecordingStartTimeUtc,
            DurationMs = metadata?.DurationMs,
            Width = metadata?.Width,
            Height = metadata?.Height,
            TargetFps = metadata?.TargetFps,
            HasSystemAudio = media?.SystemAudioSource?.Exists ?? metadata?.SystemAudioCaptured ?? File.Exists(Path.Combine(sessionDir, SessionStoragePaths.SystemAudioFileName)),
            HasMicAudio = media?.MicrophoneAudioSource?.Exists ?? metadata?.MicAudioCaptured ?? File.Exists(Path.Combine(sessionDir, SessionStoragePaths.MicAudioFileName)),
            HasWebcam = media?.WebcamSource?.Exists ?? metadata?.WebcamCaptured ?? File.Exists(Path.Combine(sessionDir, SessionStoragePaths.WebcamVideoFileName)),
            HasReusableSettings = TryHasReusableSettings(sessionDir),
            ThumbnailPath = File.Exists(SessionStoragePaths.GetLibraryThumbnailPath(sessionDir))
                ? SessionStoragePaths.GetLibraryThumbnailPath(sessionDir)
                : null,
            IsInterrupted = lifecycleMarker is not null && status == SessionLibraryEntryStatus.Incomplete,
        };
    }

    private static SessionLibraryEntryStatus ResolveStatus(
        bool hasPrimary,
        SessionMetadata? metadata,
        bool metadataUnreadable,
        bool lifecycleMarkerUnreadable,
        bool mediaUnreadable,
        bool runtimeUnreadable,
        RecordingLifecycleMarker? lifecycleMarker,
        RecordingRuntimeDocument? runtime,
        SegmentedPrimaryInspection segmentedInspection)
    {
        if (metadataUnreadable || lifecycleMarkerUnreadable || mediaUnreadable || runtimeUnreadable)
            return SessionLibraryEntryStatus.Corrupt;

        if (lifecycleMarker is not null)
            return SessionLibraryEntryStatus.Incomplete;

        if (segmentedInspection.IsIncomplete)
            return SessionLibraryEntryStatus.Incomplete;

        if (string.Equals(runtime?.FinalizeState, RecordingRuntimeDocument.PendingFinalizeState, StringComparison.OrdinalIgnoreCase))
            return SessionLibraryEntryStatus.Incomplete;

        if (hasPrimary && metadata is not null)
            return SessionLibraryEntryStatus.Valid;

        return SessionLibraryEntryStatus.Incomplete;
    }

    private static string BuildStatusDetail(
        SessionLibraryEntryStatus status,
        bool hasPrimary,
        bool hasMetadata,
        bool metadataUnreadable,
        RecordingLifecycleMarker? lifecycleMarker,
        bool lifecycleMarkerUnreadable,
        bool mediaUnreadable,
        bool runtimeUnreadable,
        RecordingRuntimeDocument? runtime,
        SegmentedPrimaryInspection segmentedInspection)
    {
        return status switch
        {
            SessionLibraryEntryStatus.Valid => "Ready to open.",
            SessionLibraryEntryStatus.Corrupt when metadataUnreadable => "session_metadata.json could not be read.",
            SessionLibraryEntryStatus.Corrupt when lifecycleMarkerUnreadable => "recording_lifecycle.json could not be read.",
            SessionLibraryEntryStatus.Corrupt when mediaUnreadable => "Session media manifest could not be read.",
            SessionLibraryEntryStatus.Corrupt when runtimeUnreadable => "recording_runtime.json could not be read for this session.",
            SessionLibraryEntryStatus.Incomplete when lifecycleMarker is not null => BuildInterruptedStatusDetail(lifecycleMarker.State, hasPrimary, hasMetadata),
            SessionLibraryEntryStatus.Incomplete when !string.IsNullOrWhiteSpace(segmentedInspection.StatusDetail) => segmentedInspection.StatusDetail,
            SessionLibraryEntryStatus.Incomplete when string.Equals(runtime?.FinalizeState, RecordingRuntimeDocument.PendingFinalizeState, StringComparison.OrdinalIgnoreCase)
                => "Recording runtime is still pending finalization.",
            SessionLibraryEntryStatus.Incomplete when !hasPrimary && !hasMetadata => "Missing primary video and session metadata.",
            SessionLibraryEntryStatus.Incomplete when !hasPrimary => "Missing primary video.",
            SessionLibraryEntryStatus.Incomplete when !hasMetadata => "Missing session_metadata.json.",
            _ => "Session is not openable.",
        };
    }

    private static string BuildInterruptedStatusDetail(
        RecordingLifecycleState state,
        bool hasVideo,
        bool hasMetadata)
    {
        return state switch
        {
            RecordingLifecycleState.Starting when !hasVideo && !hasMetadata => "Interrupted while starting recording.",
            RecordingLifecycleState.Starting => "Recording startup did not complete cleanly.",
            RecordingLifecycleState.Recording when hasVideo => "Recording was interrupted before finalization completed.",
            RecordingLifecycleState.Recording => "Recording was interrupted before video finalization completed.",
            RecordingLifecycleState.Paused when hasVideo => "Recording was interrupted while paused.",
            RecordingLifecycleState.Paused => "Recording paused before primary media became openable.",
            RecordingLifecycleState.Resuming when hasVideo => "Recording was interrupted while resuming.",
            RecordingLifecycleState.Resuming => "Recording resume did not complete cleanly.",
            RecordingLifecycleState.Finalizing => "Interrupted while finalizing recording.",
            _ => "Recording was interrupted.",
        };
    }

    private static bool TryHasReusableSettings(string sessionDir)
    {
        string path = SessionProjectSettingsDocument.GetPath(sessionDir);
        if (!File.Exists(path))
            return false;

        try
        {
            SessionProjectSettingsDocument.Load(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool ContainsKnownSessionArtifacts(IEnumerable<string> filePaths)
        => filePaths
            .Select(Path.GetFileName)
            .Any(name => name is not null && SessionStoragePaths.IsKnownSessionArtifact(name));

    private static RecordingRuntimeDocument? TryLoadRecordingRuntime(string sessionDir, out bool unreadable)
    {
        unreadable = false;
        string path = RecordingRuntimeDocument.GetPath(sessionDir);
        if (!File.Exists(path))
            return null;

        try
        {
            return RecordingRuntimeDocument.Load(path);
        }
        catch
        {
            unreadable = true;
            return null;
        }
    }

    private static SegmentedPrimaryInspection InspectSegmentedPrimary(
        ResolvedSessionMedia? media,
        RecordingRuntimeDocument? runtime,
        bool runtimeUnreadable)
    {
        if (media?.PrimaryScreenSource is not ResolvedSessionMediaSource primarySource || !primarySource.IsSegmented)
            return SegmentedPrimaryInspection.NotSegmented;

        if (runtimeUnreadable)
            return new SegmentedPrimaryInspection(false, false, "recording_runtime.json could not be read for this segmented session.");

        if (runtime is null)
            return new SegmentedPrimaryInspection(false, false, "Segmented primary media requires recording_runtime.json.");

        if (string.Equals(runtime.FinalizeState, RecordingRuntimeDocument.PendingFinalizeState, StringComparison.OrdinalIgnoreCase))
            return new SegmentedPrimaryInspection(false, true, "Segmented recording is still pending finalization.");

        var sourcesById = media.Sources.ToDictionary(source => source.Id, StringComparer.OrdinalIgnoreCase);

        foreach (RecordingRuntimeSpanDocument span in runtime.Spans)
        {
            if (!sourcesById.TryGetValue(span.PrimaryVideoSourceId, out ResolvedSessionMediaSource? spanPrimarySource))
            {
                return new SegmentedPrimaryInspection(
                    false,
                    true,
                    $"Segmented primary span '{span.Id}' references an unknown primary source.");
            }

            string? primarySegmentId = span.PrimaryVideoSegmentId;
            if (string.IsNullOrWhiteSpace(primarySegmentId))
            {
                if (spanPrimarySource.Segments.Count != 1)
                {
                    return new SegmentedPrimaryInspection(
                        false,
                        true,
                        $"Segmented primary span '{span.Id}' is missing its primary segment id.");
                }

                primarySegmentId = spanPrimarySource.Segments[0].Id;
            }

            if (!spanPrimarySource.TryGetSegment(primarySegmentId, out ResolvedSessionMediaSegment? segment) || segment is null)
            {
                return new SegmentedPrimaryInspection(
                    false,
                    true,
                    $"Segmented primary span '{span.Id}' references a missing primary segment.");
            }

            if (!segment.Exists)
            {
                return new SegmentedPrimaryInspection(
                    false,
                    true,
                    $"Segmented primary span '{span.Id}' references a primary segment file that is missing.");
            }
        }

        return new SegmentedPrimaryInspection(true, false, null);
    }

    private static DateTime SafeGetDirectoryTimestampUtc(string sessionDir)
    {
        try
        {
            var creationUtc = Directory.GetCreationTimeUtc(sessionDir);
            if (creationUtc > DateTime.MinValue.AddYears(1))
                return creationUtc;
        }
        catch
        {
        }

        try
        {
            return Directory.GetLastWriteTimeUtc(sessionDir);
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private readonly record struct SegmentedPrimaryInspection(
        bool IsOpenablePrimary,
        bool IsIncomplete,
        string? StatusDetail)
    {
        public static SegmentedPrimaryInspection NotSegmented => new(false, false, null);
    }
}
