namespace ScreenStudio.App.Shell;

internal enum SystemTrayPrimaryAction
{
    StartRecording,
    PauseRecording,
    ResumeRecording,
    StopRecording,
}

internal sealed record SystemTrayState(
    string ToolTipText,
    string PrimaryActionLabel,
    SystemTrayPrimaryAction PrimaryAction,
    bool IsPrimaryActionEnabled,
    bool CanExit);
