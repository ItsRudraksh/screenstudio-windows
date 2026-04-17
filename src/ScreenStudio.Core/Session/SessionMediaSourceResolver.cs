namespace ScreenStudio.Core.Session;

public static class SessionMediaSourceResolver
{
    public const string ScreenRole = "screen";
    public const string WebcamRole = "webcam";
    public const string SystemAudioRole = "system-audio";
    public const string MicrophoneAudioRole = "microphone-audio";

    public const string RecordedOrigin = "recorded";
    public const string ImportedOrigin = "imported";

    public static ResolvedSessionMedia Resolve(string sessionDir)
    {
        if (string.IsNullOrWhiteSpace(sessionDir))
            throw new ArgumentException("Session directory is required.", nameof(sessionDir));

        var capabilityDocument = TryLoadCapabilities(sessionDir);
        var mediaSourcesDocument = TryLoadMediaSources(sessionDir);

        ResolvedSessionMediaSource[] sources = mediaSourcesDocument is not null
            ? ResolveManifestSources(sessionDir, mediaSourcesDocument)
            : ResolveLegacySources(sessionDir);

        return new ResolvedSessionMedia
        {
            SessionDir = sessionDir,
            CapabilityDocument = capabilityDocument,
            MediaSourcesDocument = mediaSourcesDocument,
            Capabilities = BuildCapabilities(capabilityDocument, mediaSourcesDocument, sources),
            Sources = sources,
        };
    }

    public static SessionCapabilitiesDocument CreateCapabilityDocument(SessionMediaSourcesDocument mediaSourcesDocument)
    {
        ArgumentNullException.ThrowIfNull(mediaSourcesDocument);

        bool hasImportedMedia = mediaSourcesDocument.Sources.Any(source =>
            string.Equals(source.Origin, ImportedOrigin, StringComparison.OrdinalIgnoreCase));
        bool hasRecordedMedia = mediaSourcesDocument.Sources.Any(source =>
            string.Equals(source.Origin, RecordedOrigin, StringComparison.OrdinalIgnoreCase));
        bool hasSegmentedMedia = mediaSourcesDocument.Sources.Any(source => source.Segments.Count > 1);

        return new SessionCapabilitiesDocument
        {
            Media = new SessionMediaCapabilityFlags
            {
                UsesMediaSourceManifest = true,
                HasRecordedMedia = hasRecordedMedia,
                HasImportedMedia = hasImportedMedia,
                HasSegmentedMedia = hasSegmentedMedia,
            },
        };
    }

    public static SessionMediaSourcesDocument CreateRecordedSessionDocument(
        bool includeWebcam,
        bool includeSystemAudio,
        bool includeMicAudio)
    {
        var sources = new List<SessionMediaSource>
        {
            CreateSingleSegmentSource("screen-recording", ScreenRole, RecordedOrigin, SessionStoragePaths.ScreenVideoFileName),
        };

        if (includeWebcam)
            sources.Add(CreateSingleSegmentSource("webcam-recording", WebcamRole, RecordedOrigin, SessionStoragePaths.WebcamVideoFileName));

        if (includeSystemAudio)
            sources.Add(CreateSingleSegmentSource("system-audio-recording", SystemAudioRole, RecordedOrigin, SessionStoragePaths.SystemAudioFileName));

        if (includeMicAudio)
            sources.Add(CreateSingleSegmentSource("microphone-audio-recording", MicrophoneAudioRole, RecordedOrigin, SessionStoragePaths.MicAudioFileName));

        return new SessionMediaSourcesDocument
        {
            Sources = sources,
        };
    }

    public static SessionMediaSource CreateSingleSegmentSource(string id, string role, string origin, string relativePath)
        => new()
        {
            Id = id,
            Role = role,
            Origin = origin,
            Segments =
            [
                new SessionMediaSegment
                {
                    Id = $"{id}-segment-001",
                    RelativePath = relativePath,
                    StartMs = 0,
                },
            ],
        };

    private static SessionCapabilitiesDocument? TryLoadCapabilities(string sessionDir)
    {
        string path = SessionCapabilitiesDocument.GetPath(sessionDir);
        return File.Exists(path) ? SessionCapabilitiesDocument.Load(path) : null;
    }

    private static SessionMediaSourcesDocument? TryLoadMediaSources(string sessionDir)
    {
        string path = SessionMediaSourcesDocument.GetPath(sessionDir);
        return File.Exists(path) ? SessionMediaSourcesDocument.Load(path) : null;
    }

    private static ResolvedSessionMediaSource[] ResolveLegacySources(string sessionDir)
    {
        var sources = new List<ResolvedSessionMediaSource>();

        TryAddLegacySource(sources, sessionDir, "screen-recording", ScreenRole, RecordedOrigin, SessionStoragePaths.ScreenVideoFileName);
        TryAddLegacySource(sources, sessionDir, "webcam-recording", WebcamRole, RecordedOrigin, SessionStoragePaths.WebcamVideoFileName);
        TryAddLegacySource(sources, sessionDir, "system-audio-recording", SystemAudioRole, RecordedOrigin, SessionStoragePaths.SystemAudioFileName);
        TryAddLegacySource(sources, sessionDir, "microphone-audio-recording", MicrophoneAudioRole, RecordedOrigin, SessionStoragePaths.MicAudioFileName);

        return sources.ToArray();
    }

    private static void TryAddLegacySource(
        List<ResolvedSessionMediaSource> sources,
        string sessionDir,
        string id,
        string role,
        string origin,
        string fileName)
    {
        string fullPath = Path.Combine(sessionDir, fileName);
        if (!File.Exists(fullPath))
            return;

        sources.Add(new ResolvedSessionMediaSource
        {
            Id = id,
            Role = role,
            Origin = origin,
            Segments =
            [
                new ResolvedSessionMediaSegment
                {
                    Id = $"{id}-segment-001",
                    RelativePath = fileName,
                    FullPath = fullPath,
                    Exists = true,
                    StartMs = 0,
                },
            ],
        });
    }

    private static ResolvedSessionMediaSource[] ResolveManifestSources(string sessionDir, SessionMediaSourcesDocument document)
    {
        return document.Sources
            .Select(source => new ResolvedSessionMediaSource
            {
                Id = source.Id,
                Role = source.Role,
                Origin = source.Origin,
                DisplayName = source.DisplayName,
                Segments = source.Segments
                    .Select(segment =>
                    {
                        string fullPath = Path.GetFullPath(Path.Combine(sessionDir, segment.RelativePath));
                        return new ResolvedSessionMediaSegment
                        {
                            Id = segment.Id,
                            RelativePath = segment.RelativePath,
                            FullPath = fullPath,
                            Exists = File.Exists(fullPath),
                            StartMs = segment.StartMs,
                            DurationMs = segment.DurationMs,
                        };
                    })
                    .ToArray(),
            })
            .ToArray();
    }

    private static ResolvedSessionCapabilities BuildCapabilities(
        SessionCapabilitiesDocument? capabilityDocument,
        SessionMediaSourcesDocument? mediaSourcesDocument,
        IReadOnlyList<ResolvedSessionMediaSource> sources)
    {
        bool hasManifest = mediaSourcesDocument is not null;
        bool hasImportedMedia = sources.Any(source => source.IsImported);
        bool hasRecordedMedia = sources.Any(source => source.IsRecorded);
        bool hasSegmentedMedia = sources.Any(source => source.Segments.Count > 1);

        var primaryScreen = sources.FirstOrDefault(source => source.IsScreen);
        var webcam = sources.FirstOrDefault(source => source.IsWebcam);
        var systemAudio = sources.FirstOrDefault(source => source.IsSystemAudio);
        var micAudio = sources.FirstOrDefault(source => source.IsMicrophoneAudio);

        return new ResolvedSessionCapabilities
        {
            HasMediaSourceManifest = capabilityDocument?.Media.UsesMediaSourceManifest ?? hasManifest,
            HasRecordedMedia = capabilityDocument?.Media.HasRecordedMedia ?? hasRecordedMedia,
            HasImportedMedia = capabilityDocument?.Media.HasImportedMedia ?? hasImportedMedia,
            HasSegmentedMedia = capabilityDocument?.Media.HasSegmentedMedia ?? hasSegmentedMedia,
            SupportsContinuousPrimaryVideo = primaryScreen?.TryGetContinuousPath(out _) == true,
            SupportsContinuousWebcamVideo = webcam?.TryGetContinuousPath(out _) == true,
            SupportsContinuousSystemAudio = systemAudio?.TryGetContinuousPath(out _) == true,
            SupportsContinuousMicAudio = micAudio?.TryGetContinuousPath(out _) == true,
            SupportsSegmentedPrimaryVideo = primaryScreen?.HasAllSegmentsPresent == true && primaryScreen.IsSegmented,
            SupportsSegmentedWebcamVideo = webcam?.HasAllSegmentsPresent == true && webcam.IsSegmented,
            SupportsSegmentedSystemAudio = systemAudio?.HasAllSegmentsPresent == true && systemAudio.IsSegmented,
            SupportsSegmentedMicAudio = micAudio?.HasAllSegmentsPresent == true && micAudio.IsSegmented,
        };
    }
}

public sealed class ResolvedSessionMedia
{
    public required string SessionDir { get; init; }

    public required ResolvedSessionCapabilities Capabilities { get; init; }

    public required IReadOnlyList<ResolvedSessionMediaSource> Sources { get; init; }

    public SessionCapabilitiesDocument? CapabilityDocument { get; init; }

    public SessionMediaSourcesDocument? MediaSourcesDocument { get; init; }

    public ResolvedSessionMediaSource? PrimaryScreenSource
        => Sources.FirstOrDefault(source => source.IsScreen);

    public ResolvedSessionMediaSource? WebcamSource
        => Sources.FirstOrDefault(source => source.IsWebcam);

    public ResolvedSessionMediaSource? SystemAudioSource
        => Sources.FirstOrDefault(source => source.IsSystemAudio);

    public ResolvedSessionMediaSource? MicrophoneAudioSource
        => Sources.FirstOrDefault(source => source.IsMicrophoneAudio);

    public bool HasAnyKnownMedia => Sources.Count > 0;

    public bool HasOpenablePrimaryVideo
        => PrimaryScreenSource?.TryGetContinuousPath(out _) == true
            || PrimaryScreenSource?.HasAllSegmentsPresent == true;
}

public sealed class ResolvedSessionCapabilities
{
    public bool HasMediaSourceManifest { get; init; }

    public bool HasRecordedMedia { get; init; }

    public bool HasImportedMedia { get; init; }

    public bool HasSegmentedMedia { get; init; }

    public bool SupportsContinuousPrimaryVideo { get; init; }

    public bool SupportsContinuousWebcamVideo { get; init; }

    public bool SupportsContinuousSystemAudio { get; init; }

    public bool SupportsContinuousMicAudio { get; init; }

    public bool SupportsSegmentedPrimaryVideo { get; init; }

    public bool SupportsSegmentedWebcamVideo { get; init; }

    public bool SupportsSegmentedSystemAudio { get; init; }

    public bool SupportsSegmentedMicAudio { get; init; }
}

public sealed class ResolvedSessionMediaSource
{
    public required string Id { get; init; }

    public required string Role { get; init; }

    public required string Origin { get; init; }

    public string? DisplayName { get; init; }

    public required IReadOnlyList<ResolvedSessionMediaSegment> Segments { get; init; }

    public bool Exists => Segments.Any(segment => segment.Exists);

    public bool HasAllSegmentsPresent => Segments.Count > 0 && Segments.All(segment => segment.Exists);

    public bool IsSegmented => Segments.Count > 1;

    public bool IsScreen => string.Equals(Role, SessionMediaSourceResolver.ScreenRole, StringComparison.OrdinalIgnoreCase);

    public bool IsWebcam => string.Equals(Role, SessionMediaSourceResolver.WebcamRole, StringComparison.OrdinalIgnoreCase);

    public bool IsSystemAudio => string.Equals(Role, SessionMediaSourceResolver.SystemAudioRole, StringComparison.OrdinalIgnoreCase);

    public bool IsMicrophoneAudio => string.Equals(Role, SessionMediaSourceResolver.MicrophoneAudioRole, StringComparison.OrdinalIgnoreCase);

    public bool IsImported => string.Equals(Origin, SessionMediaSourceResolver.ImportedOrigin, StringComparison.OrdinalIgnoreCase);

    public bool IsRecorded => string.Equals(Origin, SessionMediaSourceResolver.RecordedOrigin, StringComparison.OrdinalIgnoreCase);

    public bool TryGetContinuousPath(out string? fullPath)
    {
        fullPath = null;
        if (Segments.Count != 1)
            return false;

        var segment = Segments[0];
        if (!segment.Exists)
            return false;

        fullPath = segment.FullPath;
        return true;
    }

    public bool TryGetSegment(string? segmentId, out ResolvedSessionMediaSegment? segment)
    {
        segment = null;
        if (string.IsNullOrWhiteSpace(segmentId))
            return false;

        segment = Segments.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, segmentId, StringComparison.OrdinalIgnoreCase));
        return segment is not null;
    }
}

public sealed class ResolvedSessionMediaSegment
{
    public required string Id { get; init; }

    public required string RelativePath { get; init; }

    public required string FullPath { get; init; }

    public required bool Exists { get; init; }

    public required double StartMs { get; init; }

    public double? DurationMs { get; init; }
}
