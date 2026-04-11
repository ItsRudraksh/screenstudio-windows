using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Export;

public sealed record PlatformExportPresetDefaults(
    OutputLayoutPreset LayoutPreset,
    int OutputWidth,
    int OutputHeight,
    int OutputFps,
    int OutputBitrateMbps,
    ExportFormat OutputFormat);

public static class PlatformExportPresetResolver
{
    public static PlatformExportPresetDefaults Resolve(PlatformExportPreset preset) =>
        preset switch
        {
            PlatformExportPreset.YouTube => new PlatformExportPresetDefaults(
                OutputLayoutPreset.SourceDefault,
                OutputWidth: 1920,
                OutputHeight: 1080,
                OutputFps: 60,
                OutputBitrateMbps: 20,
                OutputFormat: ExportFormat.Mp4),
            PlatformExportPreset.X => new PlatformExportPresetDefaults(
                OutputLayoutPreset.SourceDefault,
                OutputWidth: 1280,
                OutputHeight: 720,
                OutputFps: 30,
                OutputBitrateMbps: 12,
                OutputFormat: ExportFormat.Mp4),
            PlatformExportPreset.Shorts => new PlatformExportPresetDefaults(
                OutputLayoutPreset.Vertical9x16,
                OutputWidth: 1080,
                OutputHeight: 1920,
                OutputFps: 30,
                OutputBitrateMbps: 14,
                OutputFormat: ExportFormat.Mp4),
            PlatformExportPreset.Reels => new PlatformExportPresetDefaults(
                OutputLayoutPreset.Vertical9x16,
                OutputWidth: 1080,
                OutputHeight: 1920,
                OutputFps: 30,
                OutputBitrateMbps: 14,
                OutputFormat: ExportFormat.Mp4),
            _ => new PlatformExportPresetDefaults(
                OutputLayoutPreset.SourceDefault,
                OutputWidth: 0,
                OutputHeight: 0,
                OutputFps: 0,
                OutputBitrateMbps: 20,
                OutputFormat: ExportFormat.Mp4),
        };
}
