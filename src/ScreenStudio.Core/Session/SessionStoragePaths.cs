namespace ScreenStudio.Core.Session;

public static class SessionStoragePaths
{
    public const string DefaultRootFolderName = "ScreenStudio";
    public const string SessionPackageFileExtension = ".sspkg";
    public const string SessionPackageManifestFileName = "session_package_manifest.json";
    public const string SessionPackageSessionRootFolderName = "session";
    public const string SessionPackageImportStagingFolderName = "PackageImports";
    public const string ImportedMediaFolderName = "media";
    public const string ScreenVideoFileName = "screen.mp4";
    public const string ImportedPrimaryVideoBaseFileName = "primary";
    public const string SessionMetadataFileName = "session_metadata.json";
    public const string SessionCapabilitiesFileName = "session_capabilities.json";
    public const string MediaSourcesFileName = "media_sources.json";
    public const string RecordingRuntimeFileName = "recording_runtime.json";
    public const string RecordingLifecycleFileName = "recording_lifecycle.json";
    public const string WebcamVideoFileName = "webcam.mp4";
    public const string SystemAudioFileName = "system_audio.wav";
    public const string MicAudioFileName = "mic_audio.wav";
    public const string TimelineEditsFileName = "timeline_edits.json";
    public const string InitialExportSettingsFileName = "initial_export_settings.json";
    public const string LibraryThumbnailFileName = "library_thumbnail.jpg";

    public static string GetDefaultSessionRoot()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            DefaultRootFolderName);

    public static string GetSessionRoot(string? outputBaseDir)
        => string.IsNullOrWhiteSpace(outputBaseDir)
            ? GetDefaultSessionRoot()
            : outputBaseDir;

    public static string GetPackageImportStagingRoot()
        => Path.Combine(
            Path.GetTempPath(),
            DefaultRootFolderName,
            SessionPackageImportStagingFolderName);

    public static string CreateTimestampedSessionDirectoryPath(string? outputBaseDir, DateTime localNow)
        => Path.Combine(
            GetSessionRoot(outputBaseDir),
            localNow.ToString("yyyy-MM-dd_HH-mm-ss"));

    public static string GetLibraryThumbnailPath(string sessionDir)
        => Path.Combine(sessionDir, LibraryThumbnailFileName);

    public static string GetRecordingLifecyclePath(string sessionDir)
        => Path.Combine(sessionDir, RecordingLifecycleFileName);

    public static string GetRecordingRuntimePath(string sessionDir)
        => Path.Combine(sessionDir, RecordingRuntimeFileName);

    public static string GetImportedMediaDirectory(string sessionDir)
        => Path.Combine(sessionDir, ImportedMediaFolderName);

    public static string GetImportedPrimaryVideoRelativePath(string extension)
    {
        string normalizedExtension = string.IsNullOrWhiteSpace(extension)
            ? ".mp4"
            : extension.StartsWith(".", StringComparison.Ordinal) ? extension : $".{extension}";

        return Path.Combine(ImportedMediaFolderName, $"{ImportedPrimaryVideoBaseFileName}{normalizedExtension.ToLowerInvariant()}");
    }

    public static string GetImportedPrimaryVideoPath(string sessionDir, string extension)
        => Path.Combine(sessionDir, GetImportedPrimaryVideoRelativePath(extension));

    public static bool IsKnownSessionArtifact(string fileName)
    {
        return string.Equals(fileName, ScreenVideoFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, ImportedMediaFolderName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, SessionMetadataFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, SessionCapabilitiesFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, MediaSourcesFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, RecordingRuntimeFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, RecordingLifecycleFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, WebcamVideoFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, SystemAudioFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, MicAudioFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, TimelineEditsFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, InitialExportSettingsFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, LibraryThumbnailFileName, StringComparison.OrdinalIgnoreCase);
    }
}
