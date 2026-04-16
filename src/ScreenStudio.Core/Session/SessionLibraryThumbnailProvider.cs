using SkiaSharp;

namespace ScreenStudio.Core.Session;

public sealed class SessionLibraryThumbnailProvider
{
    private readonly int _targetWidth;
    private readonly int _jpegQuality;

    public SessionLibraryThumbnailProvider(int targetWidth = 320, int jpegQuality = 80)
    {
        _targetWidth = Math.Max(96, targetWidth);
        _jpegQuality = Math.Clamp(jpegQuality, 50, 100);
    }

    public async Task<string?> EnsureThumbnailAsync(SessionLibraryEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (entry.ThumbnailPath is not null && File.Exists(entry.ThumbnailPath))
            return entry.ThumbnailPath;

        if (!entry.CanOpen || entry.Width is null || entry.Height is null || entry.TargetFps is null)
            return null;

        return await Task.Run(() => TryGenerateThumbnail(entry), cancellationToken);
    }

    private string? TryGenerateThumbnail(SessionLibraryEntry entry)
    {
        string thumbnailPath = SessionStoragePaths.GetLibraryThumbnailPath(entry.SessionDir);
        if (File.Exists(thumbnailPath))
            return thumbnailPath;

        ResolvedSessionMedia media;
        try
        {
            media = SessionMediaSourceResolver.Resolve(entry.SessionDir);
        }
        catch
        {
            return null;
        }

        if (media.PrimaryScreenSource?.TryGetContinuousPath(out string? screenVideoPath) != true
            || string.IsNullOrWhiteSpace(screenVideoPath)
            || !File.Exists(screenVideoPath))
        {
            return null;
        }

        try
        {
            using var reader = new Export.FFmpegFrameReader(
                screenVideoPath,
                entry.Width!.Value,
                entry.Height!.Value,
                Math.Max(1, entry.TargetFps!.Value));

            byte[] pixels = new byte[entry.Width.Value * entry.Height.Value * 4];
            if (!reader.ReadFrame(pixels))
                return null;

            using var bitmap = new SKBitmap(new SKImageInfo(entry.Width.Value, entry.Height.Value, SKColorType.Bgra8888, SKAlphaType.Premul));
            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);

            int targetHeight = Math.Max(1, (int)Math.Round(entry.Height.Value * (_targetWidth / (double)entry.Width.Value)));
            using var surface = SKSurface.Create(new SKImageInfo(_targetWidth, targetHeight));
            if (surface is null)
                return null;

            surface.Canvas.Clear(SKColors.Black);
            surface.Canvas.DrawBitmap(
                bitmap,
                new SKRect(0, 0, _targetWidth, targetHeight),
                new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = true });
            surface.Canvas.Flush();

            using SKImage image = surface.Snapshot();
            using SKData data = image.Encode(SKEncodedImageFormat.Jpeg, _jpegQuality);

            string tempPath = $"{thumbnailPath}.tmp";
            using (var output = File.Open(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                data.SaveTo(output);
            }

            File.Move(tempPath, thumbnailPath, overwrite: true);
            return thumbnailPath;
        }
        catch
        {
            return null;
        }
    }
}
