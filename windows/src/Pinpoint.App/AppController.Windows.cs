using System.Windows;

namespace Pinpoint.App;

internal sealed partial class AppController
{
    private MainWindow? _main;
    private SettingsWindow? _settings;

    public void ShowMain(Workspace.Mode? mode = null)
    {
        if (_main is null)
        {
            _main = new MainWindow(Workspace);
            _main.Closed += (_, _) => _main = null;
        }
        if (mode is { } m) Workspace.CurrentMode = m;
        Workspace.Library.Reload();
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    public void ShowLibrary() => ShowMain(Workspace.Mode.Library);

    public void ShowSettings()
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow();
            _settings.Closed += (_, _) => _settings = null;
        }
        _settings.Show();
        if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
        _settings.Activate();
    }
}
