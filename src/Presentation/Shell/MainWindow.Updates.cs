using System.Windows;

namespace LiKanhaiTools;

public partial class MainWindow
{
    private bool _updateRequested;

    private async void CheckOnStartup(object sender, RoutedEventArgs e)
    {
        Loaded -= CheckOnStartup;
        await Task.Delay(1500);
        if (IsLoaded && !_updateRequested) await CheckUpdatesAsync(false);
    }

    private void BindUpdateControls()
    {
        CheckUpdateButton.IsEnabled = !_model.IsChecking && !_model.IsDownloading && !_closingPrograms;
        InstallUpdateButton.Visibility = _model.CanInstall || _model.IsDownloading
            ? Visibility.Visible : Visibility.Collapsed;
        InstallUpdateButton.IsEnabled = _model.CanInstall && !_closingPrograms;
        GamePage.IsEnabled = !_saving && !_model.IsDownloading;
        UpdateHint.ToolTip = _model.UpdateTip;
    }

    private async Task CheckUpdatesAsync(bool manual)
    {
        if (_closingPrograms) return;
        _updateRequested = true;
        var request = _model.CheckUpdatesAsync(manual, _check, _prompt);
        BindUpdateControls();
        bool install = await request;
        if (_closingPrograms) return;
        BindUpdateControls();
        if (install) await DownloadUpdateAsync();
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) => await CheckUpdatesAsync(true);

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e) => await DownloadUpdateAsync();

    private async Task DownloadUpdateAsync()
    {
        if (_closingPrograms) return;
        var download = _model.DownloadUpdateAsync(_saving, _gameRunning, _updateFailed);
        BindUpdateControls();
        bool ready = await download;
        BindUpdateControls();
        if (ready) Close();
    }
}
