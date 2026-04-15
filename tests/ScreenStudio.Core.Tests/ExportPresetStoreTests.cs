using ScreenStudio.Core.Export;
using ScreenStudio.Core.Models;
using ScreenStudio.Core.Presets;
using System.Text.Json;

namespace ScreenStudio.Core.Tests;

public sealed class ExportPresetStoreTests
{
    [Fact]
    public void Create_WritesPresetFile_AndListReturnsSortedSummary()
    {
        using var temp = new TemporaryPresetDirectory();
        var store = new ExportPresetStore(temp.Path);

        var created = store.Create("Demo Preset", CreateSettings());
        var list = store.List();

        Assert.Single(list.Presets);
        Assert.Empty(list.Warnings);
        Assert.Equal(created.PresetId, list.Presets[0].PresetId);
        Assert.Equal("Demo Preset", list.Presets[0].Name);
        Assert.True(File.Exists(Path.Combine(temp.Path, $"{created.PresetId}.json")));
    }

    [Fact]
    public void Load_RoundTripsRelevantExportSettings_IncludingGif()
    {
        using var temp = new TemporaryPresetDirectory();
        var store = new ExportPresetStore(temp.Path);

        var settings = CreateSettings();
        settings.OutputFormat = ExportFormat.Gif;
        settings.Gif = new GifExportSettings
        {
            Fps = 15,
            MaxWidth = 720,
            DitherMode = GifDitherMode.Sierra2_4A,
            LoopForever = false,
        };

        var created = store.Create("Gif Preset", settings);
        var loaded = store.Load(created.PresetId);

        Assert.Equal(ExportFormat.Gif, loaded.Settings.OutputFormat);
        Assert.Equal(15, loaded.Settings.Gif.Fps);
        Assert.Equal(720, loaded.Settings.Gif.MaxWidth);
        Assert.Equal(GifDitherMode.Sierra2_4A, loaded.Settings.Gif.DitherMode);
        Assert.False(loaded.Settings.Gif.LoopForever);
        Assert.Equal(settings.Padding, loaded.Settings.Padding);
        Assert.Equal(settings.ZoomLevel, loaded.Settings.ZoomLevel);
        Assert.Equal(settings.ZoomAnimationStyle, loaded.Settings.ZoomAnimationStyle);
        Assert.Equal(settings.ZoomAnimationSpeedPreset, loaded.Settings.ZoomAnimationSpeedPreset);
        Assert.Equal(settings.SystemAudioGain, loaded.Settings.SystemAudioGain);
        Assert.Equal(settings.BackgroundMusicEnabled, loaded.Settings.BackgroundMusicEnabled);
        Assert.Equal(settings.BackgroundMusicPath, loaded.Settings.BackgroundMusicPath);
        Assert.Equal(settings.BackgroundMusicGain, loaded.Settings.BackgroundMusicGain);
        Assert.Equal(settings.ClickSoundsEnabled, loaded.Settings.ClickSoundsEnabled);
        Assert.Equal(settings.ClickSoundGain, loaded.Settings.ClickSoundGain);
        Assert.Equal(settings.OutputBitrateMbps, loaded.Settings.OutputBitrateMbps);
        Assert.Equal(settings.BackgroundKind, loaded.Settings.BackgroundKind);
        Assert.Equal(settings.BackgroundImagePath, loaded.Settings.BackgroundImagePath);
        Assert.Equal(settings.BackgroundImageFitMode, loaded.Settings.BackgroundImageFitMode);
        Assert.Equal(settings.CursorSmoothingEnabled, loaded.Settings.CursorSmoothingEnabled);
        Assert.Equal(settings.CursorScale, loaded.Settings.CursorScale);
        Assert.Equal(settings.CustomCursorImagePath, loaded.Settings.CustomCursorImagePath);
        Assert.Equal(settings.CustomCursorHotspot, loaded.Settings.CustomCursorHotspot);
        Assert.Equal(settings.ClickIndicatorStyle, loaded.Settings.ClickIndicatorStyle);
        Assert.Equal(settings.MotionBlurMode, loaded.Settings.MotionBlurMode);
        Assert.Equal(settings.FocusRegion.Enabled, loaded.Settings.FocusRegion.Enabled);
        Assert.Equal(settings.FocusRegion.Left, loaded.Settings.FocusRegion.Left);
        Assert.Equal(settings.FocusRegion.Top, loaded.Settings.FocusRegion.Top);
        Assert.Equal(settings.FocusRegion.Width, loaded.Settings.FocusRegion.Width);
        Assert.Equal(settings.FocusRegion.Height, loaded.Settings.FocusRegion.Height);
        Assert.Equal(settings.FocusRegion.OutsideDimOpacity, loaded.Settings.FocusRegion.OutsideDimOpacity);
        Assert.Equal(settings.ContentMask.Enabled, loaded.Settings.ContentMask.Enabled);
        Assert.Equal(settings.ContentMask.Left, loaded.Settings.ContentMask.Left);
        Assert.Equal(settings.ContentMask.Top, loaded.Settings.ContentMask.Top);
        Assert.Equal(settings.ContentMask.Width, loaded.Settings.ContentMask.Width);
        Assert.Equal(settings.ContentMask.Height, loaded.Settings.ContentMask.Height);
        Assert.Equal(settings.ContentMask.Opacity, loaded.Settings.ContentMask.Opacity);
        Assert.Equal(settings.CropRegion.Enabled, loaded.Settings.CropRegion.Enabled);
        Assert.Equal(settings.CropRegion.Left, loaded.Settings.CropRegion.Left);
        Assert.Equal(settings.CropRegion.Top, loaded.Settings.CropRegion.Top);
        Assert.Equal(settings.CropRegion.Width, loaded.Settings.CropRegion.Width);
        Assert.Equal(settings.CropRegion.Height, loaded.Settings.CropRegion.Height);
    }

    [Fact]
    public void Create_FromPlatformDerivedState_ClearsPlatformPreset_AndPreservesConcreteOutputFields()
    {
        using var temp = new TemporaryPresetDirectory();
        var store = new ExportPresetStore(temp.Path);

        var settings = CreateSettings();
        settings.PlatformExportPreset = PlatformExportPreset.Shorts;
        settings.OutputLayoutPreset = OutputLayoutPreset.Vertical9x16;
        settings.OutputWidth = 1080;
        settings.OutputHeight = 1920;
        settings.OutputFps = 30;
        settings.OutputBitrateMbps = 14;
        settings.OutputFormat = ExportFormat.Mp4;

        var created = store.Create("Shorts Snapshot", settings);
        var loaded = store.Load(created.PresetId);

        Assert.Equal(PlatformExportPreset.Custom, loaded.Settings.PlatformExportPreset);
        Assert.Equal(OutputLayoutPreset.Vertical9x16, loaded.Settings.OutputLayoutPreset);
        Assert.Equal(1080, loaded.Settings.OutputWidth);
        Assert.Equal(1920, loaded.Settings.OutputHeight);
        Assert.Equal(30, loaded.Settings.OutputFps);
        Assert.Equal(14, loaded.Settings.OutputBitrateMbps);
        Assert.Equal(ExportFormat.Mp4, loaded.Settings.OutputFormat);
    }

    [Fact]
    public void Create_WithOneOffCustomDimensions_RoundTripsExactCanvasSize()
    {
        using var temp = new TemporaryPresetDirectory();
        var store = new ExportPresetStore(temp.Path);

        var settings = CreateSettings();
        settings.PlatformExportPreset = PlatformExportPreset.Custom;
        settings.OutputLayoutPreset = OutputLayoutPreset.SourceDefault;
        settings.OutputWidth = 1440;
        settings.OutputHeight = 1440;

        var created = store.Create("Square Snapshot", settings);
        var loaded = store.Load(created.PresetId);

        Assert.Equal(PlatformExportPreset.Custom, loaded.Settings.PlatformExportPreset);
        Assert.Equal(1440, loaded.Settings.OutputWidth);
        Assert.Equal(1440, loaded.Settings.OutputHeight);
    }

    [Fact]
    public void Create_RejectsDuplicateNames_CaseInsensitively()
    {
        using var temp = new TemporaryPresetDirectory();
        var store = new ExportPresetStore(temp.Path);

        store.Create("Demo Preset", CreateSettings());

        var ex = Assert.Throws<InvalidOperationException>(() => store.Create("demo preset", CreateSettings()));
        Assert.Contains("already exists", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Update_OverwritesSettings_AndDeleteRemovesPreset()
    {
        using var temp = new TemporaryPresetDirectory();
        var store = new ExportPresetStore(temp.Path);

        var created = store.Create("Reusable", CreateSettings());
        var updatedSettings = CreateSettings();
        updatedSettings.Padding = 24;
        updatedSettings.OutputBitrateMbps = 42;

        var updated = store.Update(created.PresetId, updatedSettings);
        var loaded = store.Load(created.PresetId);

        Assert.Equal(24, loaded.Settings.Padding);
        Assert.Equal(42, loaded.Settings.OutputBitrateMbps);
        Assert.True(updated.UpdatedUtc >= created.UpdatedUtc);

        store.Delete(created.PresetId);

        Assert.Empty(store.List().Presets);
    }

    [Fact]
    public void List_SkipsCorruptPresetFiles_WithoutThrowing()
    {
        using var temp = new TemporaryPresetDirectory();
        var store = new ExportPresetStore(temp.Path);

        store.Create("Valid", CreateSettings());
        File.WriteAllText(Path.Combine(temp.Path, "broken.json"), "{ this is not json");

        var result = store.List();

        Assert.Single(result.Presets);
        Assert.Single(result.Warnings);
    }

    [Fact]
    public void ExportToFile_WritesPortablePresetJson()
    {
        using var temp = new TemporaryPresetDirectory();
        using var exportTemp = new TemporaryPresetDirectory();
        var store = new ExportPresetStore(temp.Path);

        var created = store.Create("Portable", CreateSettings());
        string exportPath = Path.Combine(exportTemp.Path, "portable-preset.json");

        var exported = store.ExportToFile(created.PresetId, exportPath);
        var importedStore = new ExportPresetStore(exportTemp.Path);
        var portableDocument = importedStore.ImportFromFile(exportPath);

        Assert.True(File.Exists(exportPath));
        Assert.Equal(exported.Name, created.Name);
        Assert.Equal(PlatformExportPreset.Custom, portableDocument.Settings.PlatformExportPreset);
        Assert.Equal(created.Settings.OutputBitrateMbps, portableDocument.Settings.OutputBitrateMbps);
    }

    [Fact]
    public void ImportFromFile_CreatesNewLocalPreset_AndResolvesDuplicateNames()
    {
        using var sourceTemp = new TemporaryPresetDirectory();
        using var targetTemp = new TemporaryPresetDirectory();
        var sourceStore = new ExportPresetStore(sourceTemp.Path);
        var targetStore = new ExportPresetStore(targetTemp.Path);

        var exported = sourceStore.Create("Shared Preset", CreateSettings());
        string exportPath = Path.Combine(sourceTemp.Path, "shared.json");
        sourceStore.ExportToFile(exported.PresetId, exportPath);

        targetStore.Create("Shared Preset", CreateSettings());
        var imported = targetStore.ImportFromFile(exportPath);

        Assert.NotEqual(exported.PresetId, imported.PresetId);
        Assert.Equal("Shared Preset (Imported)", imported.Name);
        Assert.Equal(PlatformExportPreset.Custom, imported.Settings.PlatformExportPreset);
    }

    [Fact]
    public void ImportPreviewAsCopy_RepeatedConflictAddsIncrementedSuffix()
    {
        using var sourceTemp = new TemporaryPresetDirectory();
        using var targetTemp = new TemporaryPresetDirectory();
        var sourceStore = new ExportPresetStore(sourceTemp.Path);
        var targetStore = new ExportPresetStore(targetTemp.Path);

        var exported = sourceStore.Create("Shared Preset", CreateSettings());
        string exportPath = Path.Combine(sourceTemp.Path, "shared.json");
        sourceStore.ExportToFile(exported.PresetId, exportPath);

        targetStore.Create("Shared Preset", CreateSettings());
        var firstPreview = targetStore.PreviewImportFromFile(exportPath);
        var firstImported = targetStore.ImportPreviewAsCopy(firstPreview);
        var secondPreview = targetStore.PreviewImportFromFile(exportPath);
        var secondImported = targetStore.ImportPreviewAsCopy(secondPreview);

        Assert.Equal("Shared Preset (Imported)", firstImported.Name);
        Assert.Equal("Shared Preset (Imported 2)", secondImported.Name);
    }

    [Fact]
    public void ReplaceFromImportPreview_OverwritesExistingLocalPresetWithoutCreatingDuplicate()
    {
        using var sourceTemp = new TemporaryPresetDirectory();
        using var targetTemp = new TemporaryPresetDirectory();
        var sourceStore = new ExportPresetStore(sourceTemp.Path);
        var targetStore = new ExportPresetStore(targetTemp.Path);

        var sourceSettings = CreateSettings();
        sourceSettings.Padding = 128;
        sourceSettings.OutputBitrateMbps = 42;
        var exported = sourceStore.Create("Shared Preset", sourceSettings);
        string exportPath = Path.Combine(sourceTemp.Path, "shared.json");
        sourceStore.ExportToFile(exported.PresetId, exportPath);

        var localSettings = CreateSettings();
        localSettings.Padding = 24;
        localSettings.OutputBitrateMbps = 10;
        var local = targetStore.Create("Shared Preset", localSettings);

        var preview = targetStore.PreviewImportFromFile(exportPath);
        var replaced = targetStore.ReplaceFromImportPreview(local.PresetId, preview);
        var list = targetStore.List();

        Assert.Single(list.Presets);
        Assert.Equal(local.PresetId, replaced.PresetId);
        Assert.Equal(local.Name, replaced.Name);
        Assert.Equal(local.CreatedUtc, replaced.CreatedUtc);
        Assert.True(replaced.UpdatedUtc >= local.UpdatedUtc);
        Assert.Equal(128, replaced.Settings.Padding);
        Assert.Equal(42, replaced.Settings.OutputBitrateMbps);
        Assert.Equal(local.PresetId, targetStore.Load(local.PresetId).PresetId);
    }

    [Fact]
    public void PreviewImportFromFile_NormalizesInvalidValues_AndReturnsWarnings()
    {
        using var temp = new TemporaryPresetDirectory();
        var store = new ExportPresetStore(temp.Path);
        string importPath = Path.Combine(temp.Path, "portable.json");

        File.WriteAllText(importPath, """
        {
          "schemaVersion": 1,
          "presetId": "portable",
          "name": "Portable Preset",
          "settings": {
            "platformExportPreset": 3,
            "outputBitrateMbps": -5,
            "webcamSizePercent": 0.8,
            "backgroundImagePath": "C:\\Images\\bg.png"
          }
        }
        """);

        var preview = store.PreviewImportFromFile(importPath);

        Assert.Equal("Portable Preset", preview.Document.Name);
        Assert.Equal(PlatformExportPreset.Custom, preview.Document.Settings.PlatformExportPreset);
        Assert.Equal(20, preview.Document.Settings.OutputBitrateMbps);
        Assert.Equal(0.20f, preview.Document.Settings.WebcamSizePercent);
        Assert.Equal(80, preview.Document.Settings.Padding);
        Assert.Contains(preview.Warnings, warning => warning.Contains("out-of-range numeric values", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(preview.Warnings, warning => warning.Contains("local asset paths", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PreviewImportFromFile_ThrowsWhenRequiredFieldsAreMissing()
    {
        using var temp = new TemporaryPresetDirectory();
        var store = new ExportPresetStore(temp.Path);
        string importPath = Path.Combine(temp.Path, "broken.json");

        File.WriteAllText(importPath, """
        {
          "schemaVersion": 1,
          "presetId": "portable",
          "name": "   ",
          "settings": {
            "padding": 12
          }
        }
        """);

        var ex = Assert.Throws<InvalidDataException>(() => store.PreviewImportFromFile(importPath));
        Assert.Contains("Preset name is required", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PreviewImportFromFile_ThrowsOnUnsupportedSchemaVersion()
    {
        using var temp = new TemporaryPresetDirectory();
        var store = new ExportPresetStore(temp.Path);
        string importPath = Path.Combine(temp.Path, "future.json");

        File.WriteAllText(importPath, """
        {
          "schemaVersion": 99,
          "presetId": "portable",
          "name": "Portable Preset",
          "settings": {
            "padding": 12
          }
        }
        """);

        var ex = Assert.Throws<InvalidDataException>(() => store.PreviewImportFromFile(importPath));
        Assert.Contains("Unsupported preset schema version", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SavedAndReappliedPreset_ResolvesSameRenderPlan_AsOriginalSettingsSnapshot()
    {
        using var temp = new TemporaryPresetDirectory();
        var store = new ExportPresetStore(temp.Path);

        var settings = CreateSettings();
        settings.PlatformExportPreset = PlatformExportPreset.Shorts;
        settings.OutputLayoutPreset = OutputLayoutPreset.Vertical9x16;
        settings.OutputWidth = 1080;
        settings.OutputHeight = 1920;
        settings.OutputFps = 30;
        settings.OutputBitrateMbps = 14;

        var originalPlan = ExportRenderPlanResolver.Resolve(settings, sourceFps: 60, sourceWidth: 1920, sourceHeight: 1080);
        var created = store.Create("Plan Parity", settings);
        var reappliedPlan = ExportRenderPlanResolver.Resolve(
            store.Load(created.PresetId).Settings,
            sourceFps: 60,
            sourceWidth: 1920,
            sourceHeight: 1080);

        Assert.Equal(originalPlan, reappliedPlan);
    }

    private static ExportSettings CreateSettings() => new()
    {
        BackgroundKind = BackgroundKind.Image,
        BackgroundImagePath = @"C:\Images\background.png",
        BackgroundImageFitMode = BackgroundImageFitMode.Fit,
        Padding = 96,
        CornerRadius = 18f,
        CursorSmoothingEnabled = false,
        CursorScale = 1.35f,
        CustomCursorImagePath = @"C:\Images\cursor.png",
        CustomCursorHotspot = CustomCursorHotspotMode.Center,
        ZoomEnabled = true,
        ZoomLevel = 1.8f,
        ZoomAnimationStyle = ZoomAnimationStyle.Snappy,
        ZoomAnimationSpeedPreset = ZoomAnimationSpeedPreset.Fast,
        ClickIndicatorEnabled = true,
        ClickIndicatorStyle = ClickIndicatorStyle.Spotlight,
        CursorIdleHideEnabled = true,
        MotionBlurEnabled = true,
        MotionBlurMode = MotionBlurMode.Directional,
        MotionBlurIntensity = 0.65f,
        KeyboardHudEnabled = true,
        KeyboardHudDurationMs = 1750,
        WebcamPipEnabled = true,
        WebcamReactivePipEnabled = true,
        WebcamShape = WebcamShape.RoundedRect,
        WebcamPosition = WebcamPosition.TopRight,
        WebcamSizePercent = 0.24f,
        SystemAudioEnabled = true,
        MicrophoneAudioEnabled = true,
        SystemAudioGain = 0.8f,
        MicrophoneAudioGain = 1.1f,
        BackgroundMusicEnabled = true,
        BackgroundMusicPath = @"C:\Music\bed.wav",
        BackgroundMusicGain = 0.7f,
        ClickSoundsEnabled = true,
        ClickSoundGain = 1.25f,
        AudioPolishMode = AudioPolishMode.BalancedAndNormalized,
        OutputLayoutPreset = OutputLayoutPreset.SourceDefault,
        PlatformExportPreset = PlatformExportPreset.Custom,
        OutputWidth = 1920,
        OutputHeight = 1080,
        OutputFps = 60,
        OutputBitrateMbps = 20,
        OutputFormat = ExportFormat.Mp4,
        FocusRegion = new FocusRegionSettings
        {
            Enabled = true,
            Left = 0.18f,
            Top = 0.22f,
            Width = 0.52f,
            Height = 0.44f,
            OutsideDimOpacity = 0.55f,
        },
        ContentMask = new ContentMaskSettings
        {
            Enabled = true,
            Left = 0.58f,
            Top = 0.12f,
            Width = 0.22f,
            Height = 0.28f,
            Opacity = 1f,
        },
        CropRegion = new CropRegionSettings
        {
            Enabled = true,
            Left = 0.12f,
            Top = 0.08f,
            Width = 0.7f,
            Height = 0.76f,
        },
        Gif = new GifExportSettings
        {
            Fps = 12,
            MaxWidth = 640,
            DitherMode = GifDitherMode.Bayer,
            LoopForever = true,
        },
    };

    private sealed class TemporaryPresetDirectory : IDisposable
    {
        public TemporaryPresetDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "ScreenStudio.Core.Tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
    }
}
