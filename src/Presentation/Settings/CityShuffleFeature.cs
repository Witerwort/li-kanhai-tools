using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ToggleSwitch = Wpf.Ui.Controls.ToggleSwitch;

namespace LiKanhaiTools;

internal sealed class CityShuffleFeature : System.Windows.Controls.ContentControl
{
    private readonly ToggleSwitch _toggle = new() { IsChecked = false, IsEnabled = false };
    private readonly Func<string> _configuredGameExe;
    private readonly Func<string, Action<string>, Action<string>, Task<IAsyncDisposable>> _start;
    private IAsyncDisposable? _bridge;
    private Task? _starting;
    private Task? _stopping;
    private string? _listenerPath;
    private int _epoch;
    private bool _closed;
    private bool _available;
    private bool _binding;

    internal event Action? DraftChanged;
    internal event Action<string>? Warning;

    internal CityShuffleFeature(Func<string> configuredGameExe,
        Func<string, Action<string>, Action<string>, Task<IAsyncDisposable>>? startCityShuffle = null)
    {
        HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch;
        VerticalContentAlignment = System.Windows.VerticalAlignment.Stretch;
        _configuredGameExe = configuredGameExe;
        _start = startCityShuffle ?? (async (exe, ended, report) =>
            await CityShuffleBridge.StartAsync(exe, ended, static _ => { }, report));

        _toggle.SetResourceReference(StyleProperty, "CompactFeatureSwitch");
        AutomationProperties.SetAutomationId(_toggle, "CityShuffleToggle");
        AutomationProperties.SetName(_toggle, "随机换城");
        _toggle.Checked += DraftToggled;
        _toggle.Unchecked += DraftToggled;

        var title = new TextBlock
        {
            Text = "随机换城", FontSize = 14, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };
        ThemeBrush.Bind(title, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_toggle, 1);
        header.Children.Add(title);
        header.Children.Add(_toggle);
        var description = new TextBlock { Text = "随机调整势力和武将所在的城市" };
        description.SetResourceReference(StyleProperty, "FeatureDescription");
        var card = new Border { Child = new StackPanel { Children = { header, description } } };
        card.SetResourceReference(StyleProperty, "FeatureCard");
        card.SetBinding(TagProperty, new System.Windows.Data.Binding(nameof(ToggleSwitch.IsChecked)) { Source = _toggle });
        Content = card;
    }

    internal bool IsChecked => _toggle.IsChecked == true;

    private void DraftToggled(object sender, RoutedEventArgs e)
    {
        if (!_binding)
            DraftChanged?.Invoke();
    }

    private void SetChecked(bool value)
    {
        _binding = true;
        try { _toggle.SetCurrentValue(ToggleSwitch.IsCheckedProperty, value); }
        finally { _binding = false; }
    }

    internal async Task BindAsync(string executable, bool available, bool enabled, bool needsUpgrade = false)
    {
        if (_closed)
            return;
        _available = available;
        _toggle.IsEnabled = available || enabled;
        SetChecked(enabled);
        if (!enabled || !available)
        {
            await StopAsync();
            return;
        }

        if (string.Equals(_listenerPath, executable, StringComparison.OrdinalIgnoreCase))
            return;

        int epoch = _epoch + 1;
        await StopAsync();
        if (_closed || epoch != _epoch || !string.Equals(executable, _configuredGameExe(), StringComparison.OrdinalIgnoreCase))
            return;
        _listenerPath = executable;
        _starting = StartAsync(executable, epoch);
        try { await _starting; }
        finally { if (epoch == _epoch) _starting = null; }
    }

    private async Task StartAsync(string executable, int epoch)
    {
        try
        {
            var bridge = await _start(executable, text => Report(epoch, text, ended: true),
                text => Report(epoch, text));
            if (epoch != _epoch)
                await bridge.DisposeAsync();
            else
                _bridge = bridge;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or ArgumentException or
                                      System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException)
        {
            if (epoch == _epoch)
            {
                _listenerPath = null;
                Warning?.Invoke(error.Message);
            }
        }
    }

    private void Report(int epoch, string text, bool ended = false)
    {
        _ = Dispatcher.BeginInvoke(new Action(async () =>
        {
            if (epoch != _epoch)
                return;
            if (ended)
            {
                await StopAsync();
                if (epoch + 1 != _epoch)
                    return;
            }
            Warning?.Invoke(text);
        }));
    }

    internal async Task InvalidateCityShuffleTargetAsync()
    {
        _available = false;
        _toggle.IsEnabled = false;
        SetChecked(false);
        await StopAsync();
    }

    internal Task CloseCityShuffleAsync()
    {
        _closed = true;
        _toggle.IsEnabled = false;
        return StopAsync();
    }

    internal void ResumeAfterCanceledClose()
    {
        if (!_closed)
            return;
        _closed = false;
        _toggle.IsEnabled = _available;
    }

    private async Task StopAsync()
    {
        int epoch = ++_epoch;
        _listenerPath = null;
        var starting = _starting;
        _starting = null;
        if (_bridge is { } bridge)
        {
            _bridge = null;
            _stopping = DisposeBridgeAsync(bridge);
        }
        if (starting is not null)
            _stopping = _stopping is { } disposing ? Task.WhenAll(disposing, starting) : starting;
        try
        {
            if (_stopping is { } stopping)
                await stopping;
        }
        finally
        {
            if (epoch == _epoch)
                _stopping = null;
        }
    }

    private static async Task DisposeBridgeAsync(IAsyncDisposable bridge) => await bridge.DisposeAsync();
}
