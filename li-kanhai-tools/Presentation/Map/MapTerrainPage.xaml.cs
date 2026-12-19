using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace LiKanhaiTools;

public partial class MapTerrainPage : System.Windows.Controls.UserControl
{
    private static bool _embeddedLoaderConfigured;
    private readonly Func<string?> _gameRoot;
    private readonly MapViewModel _model;
    private WebView2? _editorView;
    internal bool IsBusy => _model.IsBusy;
    internal bool IsSaving => _model.IsSaving;
    internal void BlockNewSaves(bool block) => _model.BlockNewSaves(block);

    public MapTerrainPage() : this(() => null) { }

    internal MapTerrainPage(Func<string?> gameRoot) : this(gameRoot, DesktopServices.CreateMap()) { }

    internal MapTerrainPage(Func<string?> gameRoot, IMapSession session)
    {
        _model = new MapViewModel(session);
        _gameRoot = gameRoot;
        InitializeComponent();
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!_model.CanReload) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择包含 0000、0002 和 0010_SC 的游戏目录" };
        if (dialog.ShowDialog() != true) return;
        await OpenMapAsync(dialog.FolderName);
    }

    private async void Open3D_Click(object sender, RoutedEventArgs e)
    {
        if (!_model.CanReload || _model.Running) return;
        string? root = _gameRoot();
        if (string.IsNullOrWhiteSpace(root))
        {
            Open_Click(sender, e);
            return;
        }
        await OpenMapAsync(root);
    }

    private async Task OpenMapAsync(string root)
    {
        if (!_model.CanReload) return;
        try
        {
            IsEnabled = false;
            await _model.ReloadAsync(root, PendingAsync, ConfirmReload, message => Status.Text = message,
                action => Dispatcher.BeginInvoke(action), (url, editorRoot, channel) =>
                {
                    PathLabel.Text = root;
                    return OpenEmbeddedAsync(url, editorRoot, channel);
                }, ReleaseView);
        }
        catch (Exception ex)
        {
            Status.Text = $"三维编辑器打开失败：{ex.Message}";
        }
        finally { IsEnabled = true; }
    }

    private async Task<string> PendingAsync()
    {
        var core = _editorView?.CoreWebView2;
        if (core is null) return "unknown";
        // 原始对象可能自带 toJSON。只序列化有限数字，其他值保留为未知。
        const string script = "typeof state === 'undefined' ? null : [state?.edits?.size, state?.heightStrokes?.length, state?.siteChanges].map(value => Number.isFinite(value) ? value : null)";
        string counts = await core.ExecuteScriptAsync(script);
        return MapViewModel.RequiresConfirmation(counts) ? "true" : "false";
    }

    private static bool ConfirmReload() =>
        System.Windows.MessageBox.Show("有未提交编辑或无法确认编辑状态。重新载入会清除当前编辑，是否继续？", "地图修改",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private async Task OpenEmbeddedAsync(Uri url, string editorRoot, MapChannel channel)
    {
        var view = CreateEmbeddedView(editorRoot);
        // An app-specific profile keeps the editor independent of desktop Edge.
        string profile = Path.Combine(AppContext.BaseDirectory, "地图编辑器缓存");
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
        if (!channel.Accepts(url.AbsoluteUri)) return;
        await view.EnsureCoreWebView2Async(environment);
        var core = view.CoreWebView2;
        if (!channel.Accepts(url.AbsoluteUri)) return;
        core.NavigationStarting += (_, e) => e.Cancel = !channel.Accepts(e.Uri);
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (channel.Accepts(e.Uri)) core.Navigate(e.Uri);
        };
        core.NavigationCompleted += (_, e) =>
        {
            if (channel.Accepts(url.AbsoluteUri) && !e.IsSuccess) Status.Text = $"三维页面载入失败：{e.WebErrorStatus}";
        };
        core.ProcessFailed += (_, e) =>
        {
            if (!channel.Accepts(url.AbsoluteUri)) return;
            var kind = e.ProcessFailedKind;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!channel.Accepts(url.AbsoluteUri)) return;
                Status.Text = $"内嵌三维视图已中断：{kind}。可重新选择游戏目录。";
                StopEditor();
            }));
        };
        core.WebMessageReceived += (_, e) =>
        {
            if (!channel.Accepts(e.Source)) return;
            if (e.TryGetWebMessageAsString() is not { } message) return;
            try
            {
                if (!channel.Receive(message, () =>
                {
                    Status.Text = "正在覆盖游戏地图，请稍候…";
                    core.PostWebMessageAsString("MAP_SAVE_READY");
                }) && message != "MAP_SAVE_BEGIN") Status.Text = message;
            }
            catch (Exception error)
            {
                Status.Text = "地图保存确认发送失败：" + error.Message;
            }
        };
        Status.Text = "正在载入三维地表…";
        core.Navigate(url.AbsoluteUri);
    }

    private WebView2 CreateEmbeddedView(string editorRoot)
    {
        string loaderFolder = Path.Combine(editorRoot, "native");
        if (!_embeddedLoaderConfigured && File.Exists(Path.Combine(loaderFolder, "WebView2Loader.dll")))
        {
            CoreWebView2Environment.SetLoaderDllFolderPath(loaderFolder);
            _embeddedLoaderConfigured = true;
        }
        var view = new WebView2();
        _editorView = view;
        EditorHost.Content = view;
        EditorHost.Visibility = Visibility.Visible;
        Status.Text = "正在初始化内嵌三维视图…";
        return view;
    }

    private void ReleaseView() => MapViewModel.ReleaseView(ref _editorView, () =>
    {
        EditorHost.Content = null;
        EditorHost.Visibility = Visibility.Collapsed;
    });

    internal async Task<bool> ConfirmCloseAsync()
    {
        if (_editorView is null) return true;
        string pending;
        try { pending = await PendingAsync(); }
        catch (Exception) { pending = "unknown"; }
        return pending == "false" || System.Windows.MessageBox.Show(
            "地图有未提交编辑或无法确认编辑状态。要放弃并关闭吗？", "地图修改",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    internal void StopForClose() => _model.Stop();

    internal void StopEditor()
    {
        try { _model.Stop(); }
        catch (Exception error) { Status.Text = "地图服务停止失败：" + error.Message; }
    }
}
