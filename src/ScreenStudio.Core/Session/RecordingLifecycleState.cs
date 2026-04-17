namespace ScreenStudio.Core.Session;

public enum RecordingLifecycleState
{
    Starting = 0,
    Recording = 1,
    Paused = 2,
    Resuming = 3,
    Finalizing = 4,
}
