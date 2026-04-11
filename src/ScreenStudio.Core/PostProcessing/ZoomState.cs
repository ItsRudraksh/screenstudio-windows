namespace ScreenStudio.Core.PostProcessing;

/// <summary>
/// The virtual camera state at a given timestamp.
/// FocusX/Y are in source-frame pixel coordinates.
/// Scale = 1.0 means no zoom, 1.5 means 50% closer.
/// </summary>
public readonly record struct ZoomState(float FocusX, float FocusY, float Scale);
