using System.Diagnostics;
using System.IO;
using System.Windows;
using AmericasLauncher.Services;

namespace AmericasLauncher;

public partial class MainWindow
{
    private bool _oceanBusy;
    private string? _oceanNote;
    private static string OceanDriveRoot => Path.Combine(Paths.Root, "oceandrive");
    private static string OceanDriveExe => Path.Combine(OceanDriveRoot, "OceanDrive.exe");

    private void UpdateOceanDriveState()
    {
        if (!_oceanBusy)
            OceanDriveStatusText.Text = _oceanNote ?? (File.Exists(OceanDriveExe)
                ? $"Installed in {OceanDriveRoot}" + (string.IsNullOrEmpty(_config.OceanDriveVersion) ? "" : $" (version {_config.OceanDriveVersion})")
                : "Not installed yet. Click Install / Update.");
        OceanDriveInstallButton.IsEnabled = !_oceanBusy;
        OceanDriveCheckButton.IsEnabled = !_oceanBusy && File.Exists(OceanDriveExe);
        OceanDriveOpenButton.IsEnabled = !_oceanBusy && File.Exists(OceanDriveExe);
    }

    private async void OceanDriveInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_oceanBusy) return;
        _oceanBusy = true;
        OceanDriveStatusText.Text = "Downloading and verifying OceanDrive...";
        UpdateOceanDriveState();
        try
        {
            // OceanDrive and its runtime must be closed before their package is replaced.
            foreach (var name in new[] { "OceanDrive", "victory" })
                foreach (var process in Process.GetProcessesByName(name))
                    using (process)
                    {
                        var path = process.MainModule?.FileName;
                        if (path != null && string.Equals(Path.GetDirectoryName(path), OceanDriveRoot, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("Close OceanDrive and its game before updating, then try again.");
                    }
            var release = await OceanDriveService.GetLatestAsync(NvidiaHttp);
            await OceanDriveService.InstallAsync(NvidiaHttp, release, OceanDriveRoot);
            _config.OceanDriveVersion = release.Version;
            _configService.Save(_config);
            _oceanNote = null;
        }
        catch (Exception ex) { _oceanNote = "Install failed: " + ex.Message; }
        finally { _oceanBusy = false; UpdateOceanDriveState(); }
    }

    private async void OceanDriveCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_oceanBusy) return;
        _oceanBusy = true;
        OceanDriveStatusText.Text = "Checking for updates...";
        UpdateOceanDriveState();
        try
        {
            var release = await OceanDriveService.GetLatestAsync(NvidiaHttp);
            _oceanNote = release.Version == _config.OceanDriveVersion ? $"Up to date (version {release.Version})."
                : $"Version {release.Version} is available. Click Install / Update to install it.";
        }
        catch (Exception ex) { _oceanNote = "Could not check for updates. Try again or use the website. " + ex.Message; }
        finally { _oceanBusy = false; UpdateOceanDriveState(); }
    }

    private void OceanDriveOpen_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(OceanDriveExe) { WorkingDirectory = OceanDriveRoot, UseShellExecute = true }); }
        catch (Exception ex) { _oceanNote = "Could not start OceanDrive: " + ex.Message; UpdateOceanDriveState(); }
    }

    private void OceanDriveWebsite_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(OceanDriveService.Website) { UseShellExecute = true });
}
