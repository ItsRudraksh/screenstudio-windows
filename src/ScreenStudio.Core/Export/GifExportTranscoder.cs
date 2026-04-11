using System.Diagnostics;
using ScreenStudio.Core.Models;

namespace ScreenStudio.Core.Export;

internal static class GifExportTranscoder
{
    public static async Task TranscodeAsync(
        string ffmpegPath,
        string videoPath,
        string outputPath,
        GifExportSettings settings,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(videoPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(settings);

        string palettePath = Path.Combine(
            Path.GetDirectoryName(videoPath)!,
            "_palette_temp.png");

        string loopArg = settings.LoopForever ? "-loop 0 " : string.Empty;
        string fps = Math.Max(1, settings.Fps).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string width = Math.Max(16, settings.MaxWidth).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string dither = settings.DitherMode switch
        {
            GifDitherMode.None => "none",
            GifDitherMode.Sierra2_4A => "sierra2_4a",
            _ => "bayer",
        };

        string scaleFilter = $"fps={fps},scale={width}:-1:flags=lanczos";

        try
        {
            string pass1Args =
                $"-y -i \"{videoPath}\" " +
                $"-vf \"{scaleFilter},palettegen\" " +
                $"\"{palettePath}\"";
            await ExportPipeline.RunFfmpegAsync(ffmpegPath, pass1Args, ct);

            ct.ThrowIfCancellationRequested();

            string pass2Args =
                $"-y -i \"{videoPath}\" -i \"{palettePath}\" " +
                $"-filter_complex \"{scaleFilter}[x];[x][1:v]paletteuse=dither={dither}\" " +
                $"{loopArg}\"{outputPath}\"";
            await ExportPipeline.RunFfmpegAsync(ffmpegPath, pass2Args, ct);
        }
        finally
        {
            try { File.Delete(palettePath); } catch { }
        }
    }
}
