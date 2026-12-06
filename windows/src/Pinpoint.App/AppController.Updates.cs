using System.Diagnostics;
using System.Windows;
using Pinpoint.Core;
using Forms = System.Windows.Forms;

namespace Pinpoint.App;

internal sealed partial class AppController
{
    private Forms.ToolStripMenuItem? _updateItem;
    private System.Windows.Threading.DispatcherTimer? _updateTimer;
    private ReleaseInfo? _availableUpdate;
    private bool _checkingUpdates;

    /// <summary>First check shortly after launch, then every 6 hours; each one only asks GitHub if a day has passed.</summary>
    private void StartUpdateChecks()
    {
        _updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _updateTimer.Tick += (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(6);
            _ = CheckForUpdates(userAsked: false);
        };
        _updateTimer.Start();
    }

    private async Task CheckForUpdates(bool userAsked)
    {
        var s = AppSettings.Shared;
        if (_checkingUpdates) return;
        if (!userAsked && (!s.CheckForUpdates || !UpdateCheck.IsDue(s.LastUpdateCheck, DateTimeOffset.UtcNow))) return;
        _checkingUpdates = true;
        try
        {
            var latest = await UpdateCheck.FetchLatestAsync();
            s.LastUpdateCheck = DateTimeOffset.UtcNow;
            var current = UpdateCheck.CurrentVersion;
            bool newer = latest is not null && UpdateCheck.IsNewer(latest.Version, current);
            _availableUpdate = newer ? latest : null;
            if (_updateItem is not null)
            {
                _updateItem.Visible = newer;
                if (newer) _updateItem.Text = $"Update Available: {latest!.Version}…";
            }
            PinpointLog.App.Info($"update check: latest {latest?.Version ?? "unknown"}, running {current}");
            if (newer && userAsked)
            {
                var answer = MessageBox.Show($"Pinpoint {latest!.Version} is available (you have {current}). Open the download page?",
                                             "Update available", MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (answer == MessageBoxResult.Yes) OpenReleasePage(latest.Page);
            }
            else if (newer && s.NotifiedUpdateVersion != latest!.Version)
            {
                s.NotifiedUpdateVersion = latest.Version;
                var page = latest.Page;
                Notify("Update available", $"Pinpoint {latest.Version} is available. Click to open the download page.", () => OpenReleasePage(page));
            }
            else if (userAsked)
            {
                string message = latest is null ? "Couldn't read the latest release from GitHub. Try again later."
                    : UpdateCheck.ParseVersion(current) == (0, 0, 0) ? $"This is a development build. The latest release is {latest.Version}."
                    : $"You're up to date. Pinpoint {current} is the latest version.";
                MessageBox.Show(message, "Check for Updates", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (LLMException e)
        {
            PinpointLog.App.Error($"update check failed: {e.Message}");
            if (userAsked) ShowError("Couldn't check for updates", e.Message);
        }
        finally { _checkingUpdates = false; }
    }

    private static void OpenReleasePage(Uri page)
    {
        var url = UpdateCheck.IsAllowedPage(page) ? page : UpdateCheck.ReleasesPage;
        try { Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowError("Couldn't open the download page", e.Message);
        }
    }
}
