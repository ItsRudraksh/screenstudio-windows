using SkiaSharp;

namespace ScreenStudio.Core.Compositing;

internal static class BackgroundImageCache
{
    private sealed record CacheEntry(DateTime LastWriteUtc, SKImage Image);

    private static readonly object Gate = new();
    private static readonly Dictionary<string, CacheEntry> Entries = new(StringComparer.OrdinalIgnoreCase);

    public static SKImage? GetImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path.Trim());
        }
        catch
        {
            return null;
        }

        if (!File.Exists(fullPath))
            return null;

        DateTime lastWriteUtc;
        try
        {
            lastWriteUtc = File.GetLastWriteTimeUtc(fullPath);
        }
        catch
        {
            return null;
        }

        lock (Gate)
        {
            if (Entries.TryGetValue(fullPath, out CacheEntry? existing)
                && existing.LastWriteUtc == lastWriteUtc)
            {
                return existing.Image;
            }
        }

        SKImage? decodedImage = null;
        try
        {
            using var bitmap = SKBitmap.Decode(fullPath);
            if (bitmap is null)
                return null;

            decodedImage = SKImage.FromBitmap(bitmap);
            if (decodedImage is null)
                return null;

            lock (Gate)
            {
                if (Entries.TryGetValue(fullPath, out CacheEntry? existing))
                {
                    if (existing.LastWriteUtc == lastWriteUtc)
                    {
                        decodedImage.Dispose();
                        return existing.Image;
                    }
                }

                Entries[fullPath] = new CacheEntry(lastWriteUtc, decodedImage);
                return decodedImage;
            }
        }
        catch
        {
            decodedImage?.Dispose();
            return null;
        }
    }
}
