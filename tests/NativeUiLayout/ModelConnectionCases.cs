using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace NativeUiLayout;

internal static class ModelConnectionCases
{
    private const string FixtureKey = "model-connections-ui-fixture-key";
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static void Run(string root)
    {
        root = Path.GetFullPath(root);
        var checks = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Parent?.Parent;
        if (checks?.Name != "checks" || checks.Parent?.Parent?.Name != "栗子看海工具" ||
            !root.StartsWith(Path.Combine(checks.FullName, "fixtures") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Use a model UI fixture under the fixed version checks output.");
        for (var parent = new DirectoryInfo(root); parent is not null; parent = parent.Parent)
            if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Fixture ancestors must not be junctions or links.");
        string directory = Path.Combine(root, "store");
        if (File.Exists(directory) || Directory.Exists(directory)) throw new IOException("Expected a fresh model UI fixture.");
        string settings = Path.Combine(directory, "features", "model-connections", "profiles.json");
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        using var handler = new ModelEndpoint();
        var page = MakePage(directory, handler);
        var window = new Window
        {
            Content = page,
            Width = 630,
            Height = 575,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        try
        {
            window.Show();
            Activate(page);
            var list = Control<ListBox>(page, "ProfileList");
            var name = Control<TextBox>(page, "NameBox");
            var provider = Control<ComboBox>(page, "ProviderBox");
            var endpoint = Control<TextBox>(page, "BaseUrlBox");
            var key = Control<PasswordBox>(page, "KeyBox");
            var model = Control<ComboBox>(page, "ModelBox");
            var test = Control<Button>(page, "TestButton");
            var cancel = Control<Button>(page, "CancelTestButton");
            var save = Control<Button>(page, "SaveButton");
            Check(window.IsVisible && page.IsLoaded && list.Items.Count == 0 && handler.Requests == 0 && !File.Exists(settings),
                "首次打开显示空配置，且不会访问网络或写盘");

            Click(Control<Button>(page, "NewButton"));
            SelectProvider(provider, "OpenAI");
            Check(endpoint.IsReadOnly && endpoint.Text.TrimEnd('/') == "https://api.openai.com/v1", "官网地址由预设提供");
            var status = Control<TextBlock>(page, "StatusText");
            key.Password = FixtureKey;
            SelectProvider(provider, "Custom");
            Check(!endpoint.IsReadOnly && key.IsVisible && model.IsEditable, "自定义地址可编辑且可手填模型 ID");
            Check(key.Password.Length == 0 && status.Text.Contains("重新输入密钥", StringComparison.Ordinal),
                "变更服务商后清除原接入地址的未保存密钥");
            name.Text = "窗口合成配置";
            endpoint.Text = "https://before-edit.invalid/v1";
            key.Password = FixtureKey;
            endpoint.Text = "https://fixture.invalid/v1";
            Check(key.Password.Length == 0 && status.Text.Contains("重新输入密钥", StringComparison.Ordinal),
                "编辑自定义地址后清除属于原地址的未保存密钥");
            key.Password = FixtureKey;
            model.Text = "manual-model";

            Click(test);
            Until(() => handler.Requests == 1 && cancel.IsEnabled, "人工测试进入在途状态");
            Check(!File.Exists(settings), "测试草稿没有隐式保存");
            Click(cancel);
            Until(() => handler.Cancelled && test.IsEnabled, "取消实际终止在途请求并允许重试");
            Check(model.Items.Count == 0 && status.Text.Contains("已取消", StringComparison.Ordinal),
                "已取消的旧请求即使返回也不能填入模型选择器");
            Click(test);
            Until(() => handler.Requests == 2 && test.IsEnabled && model.Items.Count > 0, "测试结果填入模型选择器");
            Check(model.Text == "manual-model" && model.Items.OfType<string>().Contains("fixture-model"),
                "模型列表保留手填值并提供返回模型");
            Check(handler.LastUri == "https://fixture.invalid/v1/models" && handler.LastAuthorized,
                "只向当前自定义端点发起带认证的模型列表请求");

            Click(save);
            Until(() => list.Items.Count == 1 && key.Password.Length == 0 && File.Exists(settings), "保存后显示记录并清除明文输入");
            Check(!File.ReadAllText(settings).Contains(FixtureKey, StringComparison.Ordinal), "UI 保存写入受保护凭据");
            var useDefault = Control<Button>(page, "DefaultButton");
            Click(useDefault);
            Until(() => Equals(useDefault.Content, "取消默认") && useDefault.IsEnabled, "设为默认后按钮可取消该状态");
            Deactivate(page);
            Activate(page);
            Check(list.Items.Count == 1 && key.Password.Length == 0 && handler.Requests == 2,
                "离开并返回后保留配置，既不回填原密钥，也不隐式发起请求");

            save.BringIntoView();
            window.UpdateLayout();
            Check(save.ActualWidth > 0 && save.ActualHeight > 0 && save.IsVisible && model.ActualWidth > 0,
                "窄窗下保存和模型输入正常布局");
            Directory.CreateDirectory(root);
            EffectCases.Capture(page, Path.Combine(root, "B-E2E-01-model-connections.png"));
            var clear = Control<CheckBox>(page, "ClearKeyBox");
            Check(clear.IsVisible, "已保存密钥时可明确选择清除");
            clear.IsChecked = true;
            Check(!key.IsEnabled, "清除密钥选中时不允许同时输入新值");
            Click(save);
            Until(() => !clear.IsVisible && key.IsEnabled, "清除密钥操作保存后回到可输入状态");
            Console.WriteLine("PASS B-E2E-01-model-connections 空态、预设、自定义、取消、保存、默认、回页、窄窗、清除密钥");
        }
        finally
        {
            Deactivate(page);
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previous);
            if (File.Exists(settings)) File.Delete(settings);
            foreach (string relative in new[] { "features/model-connections", "features", "." })
            {
                string folder = Path.Combine(directory, relative);
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            }
        }
    }

    private static FrameworkElement MakePage(string directory, HttpMessageHandler handler)
    {
        var infrastructure = Assembly.Load("Kanhai.Infrastructure");
        var application = Assembly.Load("Kanhai.Application");
        var shell = typeof(LiKanhaiTools.MainWindow).Assembly;
        object store = Make(infrastructure, "ModelProfileStore", directory);
        object protector = Make(infrastructure, "ModelKeyProtector");
        object client = Make(infrastructure, "ModelCatalogClient", handler);
        object service = Make(application, "ModelConnectionService", store, protector, client);
        return (FrameworkElement)Make(shell, "ModelConnectionsPage", service);
    }

    private static object Make(Assembly assembly, string type, params object[] args) =>
        Activator.CreateInstance(assembly.GetType("LiKanhaiTools." + type, throwOnError: true)!, Members, null, args, null)!;

    private static void Activate(FrameworkElement page)
    {
        var task = (Task)page.GetType().GetMethod("ActivateAsync", Members)!.Invoke(page, null)!;
        Until(() => task.IsCompleted, "打开模型接入");
        task.GetAwaiter().GetResult();
    }

    private static void Deactivate(FrameworkElement page) => page.GetType().GetMethod("Deactivate", Members)!.Invoke(page, null);

    private static T Control<T>(FrameworkElement page, string name) where T : FrameworkElement =>
        page.FindName(name) as T ?? throw new InvalidOperationException("缺少控件 " + name);

    private static void SelectProvider(ComboBox provider, string value)
    {
        var match = provider.Items.Cast<object>().Single(item =>
            item.GetType().GetProperty("Id", Members)!.GetValue(item)!.ToString() == value);
        provider.SelectedItem = match;
    }

    private static void Click(Button button)
    {
        Check(button.IsEnabled, "按钮可用 " + button.Name);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static void Until(Func<bool> done, string description)
    {
        var elapsed = Stopwatch.StartNew();
        while (!done())
        {
            if (elapsed.Elapsed > TimeSpan.FromSeconds(7)) throw new TimeoutException(description);
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }

    private static void Check(bool value, string description)
    {
        if (!value) throw new InvalidOperationException(description);
    }

    private sealed class ModelEndpoint : HttpMessageHandler
    {
        private int _requests;
        private int _cancelled;
        public int Requests => Volatile.Read(ref _requests);
        public bool Cancelled => Volatile.Read(ref _cancelled) != 0;
        public string? LastUri { get; private set; }
        public bool LastAuthorized { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            LastUri = request.RequestUri?.AbsoluteUri;
            LastAuthorized = request.Headers.Authorization?.ToString() == $"Bearer {FixtureKey}";
            if (Interlocked.Increment(ref _requests) == 1)
            {
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                catch (OperationCanceledException)
                {
                    Volatile.Write(ref _cancelled, 1);
                }
            }
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"data\":[{\"id\":\"fixture-model\"}]}", Encoding.UTF8, "application/json")
            };
        }
    }
}
