namespace ScreenStudio.Core.Capture;

/// <summary>
/// Lightweight DTO returned by WebcamCapture.GetAvailableCamerasAsync().
/// Passed to the UI for the camera selector ComboBox.
/// </summary>
public readonly record struct CameraDeviceInfo(string DeviceId, string FriendlyName)
{
    public override string ToString() => FriendlyName;
}
