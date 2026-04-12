namespace ScreenStudio.Core.Editing;

public static class ManualZoomAuthoringMath
{
    public static ManualZoomFrameRect CreateCenteredRectForZoom(float zoomLevel)
    {
        float normalizedZoom = NormalizeZoom(zoomLevel);
        float frameSize = Math.Clamp(1f / normalizedZoom, 0f, 1f);
        float origin = (1f - frameSize) / 2f;

        return new ManualZoomFrameRect(origin, origin, frameSize, frameSize);
    }

    public static float DeriveZoomOverrideFromRect(float left, float top, float width, float height)
    {
        float normalizedWidth = Math.Clamp(width, 0.0001f, 1f);
        _ = Math.Clamp(left, 0f, 1f);
        _ = Math.Clamp(top, 0f, 1f);
        _ = Math.Clamp(height, 0.0001f, 1f);

        return NormalizeZoom(1f / normalizedWidth);
    }

    private static float NormalizeZoom(float zoomLevel)
    {
        if (float.IsNaN(zoomLevel) || float.IsInfinity(zoomLevel))
            return 1f;

        return Math.Max(1f, zoomLevel);
    }
}

public readonly record struct ManualZoomFrameRect(float Left, float Top, float Width, float Height);
