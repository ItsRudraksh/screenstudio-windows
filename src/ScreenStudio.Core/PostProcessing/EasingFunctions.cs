namespace ScreenStudio.Core.PostProcessing;

public static class EasingFunctions
{
    /// <summary>
    /// Cubic ease-in-out: smooth acceleration then deceleration.
    /// t ∈ [0, 1] → result ∈ [0, 1]
    /// </summary>
    public static float CubicEaseInOut(float t)
    {
        if (t < 0.5f)
            return 4f * t * t * t;
        float f = (2f * t) - 2f;
        return 0.5f * f * f * f + 1f;
    }

    /// <summary>Linear interpolation (no easing).</summary>
    public static float Linear(float t) => t;
}
