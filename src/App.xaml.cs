using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Capture.Probes;
using LiKanhaiTools.Native.Records.Interaction;

namespace LiKanhaiTools;

public partial class App : System.Windows.Application
{
    /// <summary>桌面合成不可用时，窗口退回不使用 Mica/亚克力背景的兼容模式。</summary>
    internal static bool SafeGraphics { get; private set; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmIsCompositionEnabled(out bool enabled);

    private readonly bool _startShell;
    private static volatile bool _mainShown;
    private static string ErrorTitle => _mainShown ? "🌰看海工具运行异常" : "🌰看海工具启动失败";

    public App() : this(true)
    {
    }

    // 窗口测试可加载同一程序集的真实资源，并自行创建受测窗口。
    internal App(bool startShell)
    {
        _startShell = startShell;
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ComboBox), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(PrepareDropdown));
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            WriteFailure(e.ExceptionObject as Exception ?? new Exception("未知异常"));
        DispatcherUnhandledException += (_, e) =>
        {
            WriteFailure(e.Exception);
            e.Handled = true;
            if (Dispatcher.HasShutdownStarted || Windows.Count == 0)
            {
                return; // 退出阶段不再弹窗
            }
            string message = e.Exception.Message;
            if ((uint)e.Exception.HResult == 0x80263001 || message.Contains("桌面合成", StringComparison.Ordinal))
            {
                message += Environment.NewLine + Environment.NewLine
                    + "这是系统关闭了「桌面合成 / Desktop Window Manager」导致的。" + Environment.NewLine
                    + "可尝试：系统属性 → 高级 → 性能设置 → 勾选「启用桌面组合」，" + Environment.NewLine
                    + "或在服务里启动 Desktop Window Manager Session Manager，然后重新打开工具。";
            }
            System.Windows.MessageBox.Show(message, ErrorTitle);
            Shutdown(1);
        };
    }

    private static void PrepareDropdown(object sender, RoutedEventArgs args)
    {
        if (sender is not System.Windows.Controls.ComboBox picker || args.OriginalSource != picker) return;
        picker.DropDownOpened -= ShowDropdownScrollbar;
        picker.DropDownOpened += ShowDropdownScrollbar;
    }

    private static void ShowDropdownScrollbar(object? sender, EventArgs args)
    {
        if (sender is not System.Windows.Controls.ComboBox picker || FindDropdownPart<Popup>(picker)?.Child is not { } popup) return;
        var viewer = FindDropdownPart<ScrollViewer>(popup);
        if (viewer is null) return;
        viewer.SetCurrentValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Visible);
        viewer.ApplyTemplate();
        if (FindDropdownPart<System.Windows.Controls.Primitives.ScrollBar>(viewer, candidate => candidate.Orientation == System.Windows.Controls.Orientation.Vertical) is { } bar &&
            picker.TryFindResource("PickerVerticalBar") is Style style)
            bar.SetCurrentValue(FrameworkElement.StyleProperty, style);
    }

    private static T? FindDropdownPart<T>(DependencyObject parent, Predicate<T>? match = null) where T : DependencyObject
    {
        if (parent is T element && (match is null || match(element))) return element;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindDropdownPart(VisualTreeHelper.GetChild(parent, i), match) is { } child) return child;
        return null;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (!_startShell)
        {
            base.OnStartup(e);
            return;
        }

        try
        {
            if (e.Args.FirstOrDefault() == "--alliance-inspect")
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var report = e.Args.Length == 2
                    ? AllianceSaveReader.InspectFile(e.Args[1])
                    : new AllianceSaveReport("请提供单个 .s14 文件路径。");
                try
                {
                    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(report));
                    Shutdown(report.Valid ? 0 : 1);
                }
                catch (IOException)
                {
                    Shutdown(2);
                }
                return;
            }
            if (e.Args.FirstOrDefault() == "--officer-api")
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(e.Args.Length == 3 ? OfficerApi.Run(e.Args[1], e.Args[2]) : 1);
                return;
            }
            if (e.Args is ["--map-scenario-codec", var mode, var source, var destination])
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                RunScenarioCodec(mode, source, destination);
                return;
            }
            if (ProbeCommandLine.TryRun(e.Args, out int probeExitCode))
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(probeExitCode);
                return;
            }
            TraceStartup("OnStartup");
            if (e.Args.Length == 2 && e.Args[0] == "--apply-update")
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                RunUpdate(e.Args[1]);
                return;
            }
            // 1.2 起启动不要求安装目录含 features\bili、features\records 或旧 Python 运行时：
            // 主窗口与原生页面只依赖本 EXE 和 gate-assets/version-dll-assets（存在时才用）。
            // 显式注册原生采集宿主工厂，避免依赖反射发现内部实现。
            RecordCaptureHosts.Register(new RecordCaptureHostFactory());
            _ = Task.Run(() => UpdateService.CleanupCompletedDownloads());
            SafeGraphics = !CompositionEnabled();
            TraceStartup("Before base.OnStartup");
            base.OnStartup(e);
            ThemeManager.Initialize(new ShellSettings(AppContext.BaseDirectory).ReadThemeMode());
            ShowShellWithFallback();
        }
        catch (Exception error)
        {
            WriteFailure(error);
            try { System.Windows.MessageBox.Show(error.Message, ErrorTitle); }
            catch (Exception) { }
            Shutdown(1);
        }
    }

    private void RunScenarioCodec(string mode, string source, string destination)
    {
        try
        {
            byte[] input = File.ReadAllBytes(source);
            byte[] result = mode switch
            {
                "unpack" => RulerSwitch.LwcCodec.Decompress(input),
                "pack" => RulerSwitch.LwcCodec.Compress(input),
                _ => throw new ArgumentException("未知剧本编解码操作")
            };
            if (mode == "pack" && !RulerSwitch.LwcCodec.Decompress(result).AsSpan().SequenceEqual(input))
                throw new InvalidDataException("剧本压缩回读不一致");
            File.WriteAllBytes(destination, result);
            Shutdown(0);
        }
        catch
        {
            Shutdown(1);
        }
    }

    private static void ShowShellWithFallback()
    {
        try
        {
            TraceStartup("Before MainWindow");
            ShowMainWindow();
            TraceStartup("MainWindow shown");
        }
        catch (COMException ex) when ((uint)ex.HResult == 0x80263001)
        {
            SafeGraphics = true;
            TraceStartup("Retry MainWindow without composition");
            ShowMainWindow();
            TraceStartup("MainWindow shown in compatible mode");
        }
    }

    /// <summary>启动跟踪只在 Debug 构建或 *_preview 信息版本下写入，正式版不落 trace 文件。</summary>
    private static bool TraceEnabled()
    {
#if DEBUG
        return true;
#else
        return ThisIsPreview();
#endif
    }

    private static void TraceStartup(string step)
    {
        if (!TraceEnabled()) return;
        try
        {
            File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "startup-trace.log"),
                $"{DateTimeOffset.Now:O} {step}{Environment.NewLine}");
        }
        catch (Exception) { }
    }

    private static void WriteFailure(Exception error)
    {
        foreach (string directory in new[] { AppContext.BaseDirectory, Path.GetTempPath() })
            try
            {
                File.WriteAllText(Path.Combine(directory, _mainShown ? "kanhai-runtime-error.log" : "kanhai-startup-error.log"), error.ToString());
                return;
            }
            catch (Exception) { }
    }

    private static bool ThisIsPreview() =>
        (typeof(App).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .FirstOrDefault() as System.Reflection.AssemblyInformationalVersionAttribute)?
            .InformationalVersion.Contains("preview", StringComparison.OrdinalIgnoreCase) == true;

    private async void RunUpdate(string job)
    {
        await UpdateService.RunHelperAsync(job, message => System.Windows.MessageBox.Show(message, "看海工具更新"));
        Shutdown();
    }

    private static void ShowMainWindow()
    {
        var window = new MainWindow();
        Current.MainWindow = window;
        window.Show();
        _mainShown = true;
    }

    private static bool CompositionEnabled()
    {
        try
        {
            return DwmIsCompositionEnabled(out bool enabled) == 0 && enabled;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }
}
