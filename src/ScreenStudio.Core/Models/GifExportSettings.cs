namespace ScreenStudio.Core.Models;

public sealed class GifExportSettings
{
    public int Fps { get; set; } = 12;

    public int MaxWidth { get; set; } = 640;

    public GifDitherMode DitherMode { get; set; } = GifDitherMode.Bayer;

    public bool LoopForever { get; set; } = true;

    public GifExportSettings Clone() => new()
    {
        Fps = Fps,
        MaxWidth = MaxWidth,
        DitherMode = DitherMode,
        LoopForever = LoopForever,
    };
}

public enum GifDitherMode
{
    Bayer,
    Sierra2_4A,
    None,
}
