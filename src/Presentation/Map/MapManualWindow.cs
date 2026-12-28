using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace LiKanhaiTools;

internal sealed class MapManualWindow : Window
{
    internal static string PackagedPath => Path.Combine(AppContext.BaseDirectory, "使用说明",
        "栗子看海工具2.0.4-三维地图编辑图解手册.html");

    private readonly string _file;
    private readonly WebView2 _browser = new();
    private readonly TextBlock _status = new() { Margin = new Thickness(12), Text = "正在读取本地图解手册…", TextWrapping = TextWrapping.Wrap };
    private bool _closed;

    internal MapManualWindow(string file)
    {
        _file = file;
        Title = "栗子看海工具 · 三维地图编辑图解手册";
        Width = 1080;
        Height = 780;
        MinWidth = 420;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeBrush.ThemeWindow(this);

        var layout = new DockPanel();
        var actions = new DockPanel { LastChildFill = false, Margin = new Thickness(6, 3, 6, 3) };
        var openBrowser = new System.Windows.Controls.Button { Content = "在浏览器打开", Padding = new Thickness(7, 3, 7, 3) };
        ThemeBrush.ApplyStyle(openBrowser, "KanhaiSecondaryButton");
        AutomationProperties.SetAutomationId(openBrowser, "MapManualOpenBrowserButton");
        openBrowser.Click += OpenBrowser_Click;
        DockPanel.SetDock(openBrowser, Dock.Right);
        actions.Children.Add(openBrowser);
        DockPanel.SetDock(actions, Dock.Top);
        layout.Children.Add(actions);

        var content = new Grid();
        content.Children.Add(_status);
        _browser.Visibility = Visibility.Hidden;
        content.Children.Add(_browser);
        layout.Children.Add(content);
        Content = layout;
        Loaded += LoadManualAsync;
    }

    private async void LoadManualAsync(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadManualAsync;
        try
        {
            DesktopWebView.ConfigureLoader(Path.Combine(AppContext.BaseDirectory, "map-editor"));
            string profile = Path.Combine(AppContext.BaseDirectory, "地图手册缓存");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
            if (_closed) return;
            await _browser.EnsureCoreWebView2Async(environment);
            if (_closed) return;
            var core = _browser.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.NavigationStarting += (_, args) =>
            {
                args.Cancel = !Uri.TryCreate(args.Uri, UriKind.Absolute, out var resource)
                    || !resource.IsFile
                    || !string.Equals(resource.LocalPath, _file, StringComparison.OrdinalIgnoreCase);
            };
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.NavigationCompleted += (_, args) =>
            {
                if (args.IsSuccess)
                {
                    _status.Visibility = Visibility.Collapsed;
                    _browser.Visibility = Visibility.Visible;
                }
                else ShowError($"图解手册载入失败（{args.WebErrorStatus}）。可使用「在浏览器打开」。");
            };
            core.Navigate(new Uri(_file).AbsoluteUri);
        }
        catch (Exception error)
        {
            if (!_closed) ShowError($"图解手册无法在工具中显示。可使用「在浏览器打开」。{Environment.NewLine}{error.Message}");
        }
    }

    private void ShowError(string message)
    {
        _browser.Visibility = Visibility.Hidden;
        _status.Text = message;
        _status.Visibility = Visibility.Visible;
    }

    private void OpenBrowser_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!File.Exists(_file)) throw new FileNotFoundException("缺少本地地图编辑说明。");
            Process.Start(new ProcessStartInfo(_file) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            ShowError($"无法在浏览器打开图解手册。{Environment.NewLine}{error.Message}");
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        try { _browser.Dispose(); }
        finally { base.OnClosed(e); }
    }
}
