using Microsoft.UI.Xaml;

namespace ScreenStudio.App;

/// <summary>
/// Application entry point. Creates and activates MainWindow on launch.
/// </summary>
public partial class App : Application
{
    private Window? _window;

    internal static MainWindow? MainWindowInstance
        => Current is App app ? app._window as MainWindow : null;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
