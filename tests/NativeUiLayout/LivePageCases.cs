using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using ToggleSwitch = Wpf.Ui.Controls.ToggleSwitch;

namespace NativeUiLayout;

internal sealed partial class LivePageCases(int scenario)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private FrameworkElement _page = null!;
    private Type _reader = null!;
    private int _reads, _writes;
    private string _source = "A";

    public static void Run(string evidence, int? selectedCase)
    {
        string[] names = ["sort", "reentry", "filter", "source", "retry", "cancel",
            "readonly", "no-selection", "snapshot", "stale-row", "reload", "empty-source", "aba", "hidden", "invalid", "late-save", "probe-retry", "probe-empty",
            "officer-random"];
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            Directory.CreateDirectory(evidence);
            foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
                new LivePageCases(i).Exercise(evidence, $"B-E2E-{i:00}-{names[i - 1]}");
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    public static void RunCityShuffleToggleContracts()
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        try
        {
            var type = Assembly.Load("🌰看海工具").GetType("LiKanhaiTools.CityShuffleFeature", true)!;
            var constructor = type.GetConstructors(Hidden).Single(item => item.GetParameters().Length == 2);
            string configured = "SYNTHETIC-CITY-SHUFFLE-A";
            var endpoints = new List<SyntheticCityShuffle>();
            var statuses = new List<Action<string>>();
            var ends = new List<Action<string>>();
            var paths = new List<string>();
            TaskCompletionSource<IAsyncDisposable>? pending = null;
            Task<IAsyncDisposable> Start(string path, Action<string> ended, Action<string> status)
            {
                Check(path == configured, "The applied listener always binds the exact selected executable.");
                paths.Add(path);
                statuses.Add(status);
                ends.Add(ended);
                var endpoint = new SyntheticCityShuffle();
                endpoints.Add(endpoint);
                return pending?.Task ?? Task.FromResult<IAsyncDisposable>(endpoint);
            }

            var feature = (FrameworkElement)constructor.Invoke([(Func<string>)(() => configured),
                (Func<string, Action<string>, Action<string>, Task<IAsyncDisposable>>)Start]);
            var toggle = CityShuffleControl<ToggleSwitch>(feature, "CityShuffleToggle");
            var warnings = new List<string>();
            (type.GetEvent("Warning", Hidden) ?? throw new MissingMemberException(type.Name, "Warning"))
                .GetAddMethod(nonPublic: true)!.Invoke(feature, [(Action<string>)warnings.Add]);
            Task Bind(bool enabled, bool available = true, bool upgrade = false) =>
                BindCityShuffle(feature, configured, available, enabled, upgrade);
            Task Invalidate() => (Task)type.GetMethod("InvalidateCityShuffleTargetAsync", Hidden)!.Invoke(feature, [])!;
            Task Close() => (Task)type.GetMethod("CloseCityShuffleAsync", Hidden)!.Invoke(feature, [])!;
            void Drain() => dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));

            Check(toggle.IsChecked == false && !toggle.IsEnabled && paths.Count == 0,
                "No real setting has been applied when no executable is selected.");
            WaitCityShuffle(Bind(enabled: false, available: false));
            Check(!toggle.IsEnabled && paths.Count == 0, "An unsupported target cannot start listening.");
            WaitCityShuffle(Bind(enabled: false));
            toggle.IsChecked = true;
            Drain();
            Check(toggle.IsEnabled && toggle.IsChecked == true && paths.Count == 0,
                "A check is a draft only until saved or read back as deployed.");
            WaitCityShuffle(Bind(enabled: true, upgrade: true));
            Check(toggle.IsChecked == true && paths.Count == 1,
                "Reading an already-deployed prior component reopens the applied switch and starts one monitor.");
            statuses[0]("合成回退失败");
            Drain();
            Check(endpoints[0].DisposeCount == 0 && paths.Count == 1 && warnings.SequenceEqual(["合成回退失败"]),
                "Safety warnings reach the shared notice without replacing the applied monitor.");
            WaitCityShuffle(Bind(enabled: true));
            Check(paths.Count == 1 && endpoints[0].DisposeCount == 0,
                "Re-reading an unchanged applied switch cannot duplicate its monitor.");
            toggle.IsChecked = false;
            Drain();
            Check(endpoints[0].DisposeCount == 0, "An unsaved uncheck cannot remove an applied monitor.");
            WaitCityShuffle(Bind(enabled: false));
            Check(toggle.IsChecked == false && endpoints[0].DisposeCount == 1 && paths.Count == 1,
                "A saved revoke releases the lease once and never starts a replacement.");
            ends[0]("过期结束");
            statuses[0]("过期状态");
            Drain();
            Check(toggle.IsChecked == false && paths.Count == 1 && warnings.Count == 1,
                "A removed switch cannot be revived by stale monitor callbacks.");

            pending = new TaskCompletionSource<IAsyncDisposable>(TaskCreationOptions.RunContinuationsAsynchronously);
            var starting = Bind(enabled: true);
            Check(endpoints.Count == 2 && !starting.IsCompleted, "The test can hold a listener start across retargeting.");
            configured = "SYNTHETIC-CITY-SHUFFLE-B";
            var invalidating = Invalidate();
            Check(!toggle.IsEnabled && toggle.IsChecked == false, "Changing targets clears the old draft right away.");
            pending.SetResult(endpoints[1]);
            WaitCityShuffle(invalidating);
            WaitCityShuffle(starting);
            Check(endpoints[1].DisposeCount == 1 && paths.Count == 2,
                "The previous target's late startup drains without applying to the new target.");
            pending = null;
            WaitCityShuffle(Bind(enabled: true));
            Check(paths.Count == 3 && paths[^1] == configured && endpoints[^1].DisposeCount == 0,
                "A new saved target gets only its own listener.");
            WaitCityShuffle(Close());
            WaitCityShuffle(Close());
            Check(endpoints.All(x => x.DisposeCount == 1) && !toggle.IsEnabled && !feature.IsLoaded,
                "A true close releases every owned listener once in the detached fixture.");
            Console.WriteLine("PASS city-shuffle applied settings, waiting, retargeting and late callbacks");

            RunCityShufflePlacementContracts(type);
            RunCityShuffleClosingContracts(type);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private static Task BindCityShuffle(FrameworkElement feature, string path, bool available, bool enabled, bool upgrade) =>
        (Task)feature.GetType().GetMethod("BindAsync", Hidden)!.Invoke(feature, [path, available, enabled, upgrade])!;

    private static void WaitCityShuffle(Task task)
    {
        Wait(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static IEnumerable<DependencyObject> LogicalElements(DependencyObject element)
    {
        yield return element;
        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
            foreach (var descendant in LogicalElements(child))
                yield return descendant;
    }

    private static T CityShuffleControl<T>(DependencyObject owner, string id) where T : DependencyObject =>
        LogicalElements(owner).OfType<T>().Single(child => AutomationProperties.GetAutomationId(child) == id);

    private static void RunCityShufflePlacementContracts(Type featureType)
    {
        var ownerType = typeof(LiKanhaiTools.MainWindow);
        var constructor = ownerType.GetConstructors(Hidden).Single(item => item.GetParameters().Length == 7);
        int saves = 0, refreshes = 0;
        bool denySave = true;
        var desired = new List<bool>();
        var owner = (Window)constructor.Invoke(["SYNTHETIC-EXE-FOLDER", (Func<string, bool>)(_ => true),
            (Func<object, Task<string>>)(draft =>
            {
                saves++;
                desired.Add((bool)draft.GetType().GetProperty("CityShuffle")!.GetValue(draft)!);
                return denySave ? Task.FromException<string>(new IOException("合成设置保存失败"))
                    : Task.FromResult("合成设置已保存");
            }),
            (Func<bool>)(() => false), (Func<bool>)(() => false), (Action)(() => { }),
            (Action)(() => refreshes++)]);
        FrameworkElement? feature = null;
        try
        {
            var game = (FrameworkElement)owner.FindName("GamePage");
            var grid = (UniformGrid)owner.FindName("FeatureGridMap");
            var slot = (ContentControl)owner.FindName("CityShuffleHost");
            var entertainment = (ContentControl)owner.FindName("EntertainmentHost");
            var realFeature = (FrameworkElement)slot.Content;
            var actualToggle = CityShuffleControl<ToggleSwitch>(game, "CityShuffleToggle");
            Check(featureType.IsInstanceOfType(realFeature) && grid.Children.Contains(slot) &&
                ReferenceEquals(actualToggle, CityShuffleControl<ToggleSwitch>(realFeature, "CityShuffleToggle")) &&
                actualToggle.IsChecked == false && game.Visibility == Visibility.Visible && entertainment.Content is null,
                "The actual shell locates the only initial-off toggle in the game-page map group.");
            bool NoSeparateActions(DependencyObject host) => !LogicalElements(host).Any(item =>
                AutomationProperties.GetAutomationId(item) is "CityShuffleInstall" or "CityShuffleRemove");
            Check(NoSeparateActions(game), "The actual game-page card contains no separate deploy or revoke buttons.");

            var labels = LogicalElements(realFeature).OfType<TextBlock>().ToArray();
            Check(labels.Select(label => label.Text).SequenceEqual(
                ["随机换城", "随机调整势力和武将所在的城市"]) &&
                !LogicalElements(realFeature).Any(item => AutomationProperties.GetAutomationId(item) == "CityShuffleStatus"),
                "The card has one static description and no live status or operation hint.");
            foreach (var (columns, width) in new[] { (3, 780d), (2, 460d) })
            {
                grid.Columns = columns;
                grid.Measure(new Size(width, double.PositiveInfinity));
                grid.Arrange(new Rect(0, 0, width, grid.DesiredSize.Height));
                Check(realFeature.ActualHeight is > 0 and <= 80, "The card keeps a compact height at both widths.");
                foreach (var child in new FrameworkElement[] { actualToggle, labels[0], labels[1] })
                {
                    var point = child.TranslatePoint(new Point(), realFeature);
                    Check(child.ActualWidth > 0 && child.ActualHeight > 0 && point.X >= -1 && point.Y >= -1 &&
                        point.X + child.ActualWidth <= realFeature.ActualWidth + 1 &&
                        point.Y + child.ActualHeight <= realFeature.ActualHeight + 1,
                        "The single-toggle card fits the narrow and default map groups.");
                }
                Console.WriteLine($"F10 save-switch map card columns={columns} card={realFeature.ActualWidth:F0}x{realFeature.ActualHeight:F0}");
            }

            var exe = ownerType.GetField("_exe", Hidden)!;
            string CurrentPath() => (string)exe.GetValue(owner)!;
            var source = ownerType.GetField("_source", Hidden)!.GetValue(owner)!;
            var snapshot = ownerType.GetMethod("SnapshotSettings", Hidden)!;
            var saved = ownerType.GetField("_cityShuffleSaved", Hidden)!;
            var upgrade = ownerType.GetField("_cityShuffleNeedsUpgrade", Hidden)!;
            var bind = ownerType.GetMethod("BindCityShuffleState", Hidden)!;
            var save = LogicalElements(game).OfType<Button>().Single(item => Equals(item.Content, "保存并应用"));
            var notice = (TextBlock)owner.FindName("Notice");
            var leases = new List<SyntheticCityShuffle>();
            feature = (FrameworkElement)featureType.GetConstructors(Hidden).Single().Invoke([
                (Func<string>)CurrentPath,
                (Func<string, Action<string>, Action<string>, Task<IAsyncDisposable>>)((path, _, _) =>
                {
                    Check(path == CurrentPath(), "Save and apply starts only the selected executable.");
                    var lease = new SyntheticCityShuffle();
                    leases.Add(lease);
                    return Task.FromResult<IAsyncDisposable>(lease);
                })]);
            ownerType.GetField("_cityShuffleFeature", Hidden)!.SetValue(owner, feature);
            slot.Content = feature;
            var toggle = CityShuffleControl<ToggleSwitch>(game, "CityShuffleToggle");
            bind.Invoke(owner, [true, false, false]);
            source.GetType().GetMethod("Remember")!.Invoke(source, [snapshot.Invoke(owner, [])!]);
            bool Dirty() => (bool)source.GetType().GetMethod("HasChanges")!.Invoke(source, [snapshot.Invoke(owner, [])!])!;
            void SaveAndWait(int count) { Click(save); Wait(() => saves == count && save.IsEnabled); }

            toggle.IsChecked = true;
            Check(Dirty() && saves == 0 && leases.Count == 0, "Checking modifies only the settings draft.");
            SaveAndWait(1);
            Check(notice.Text.Contains("合成设置保存失败") && Dirty() && leases.Count == 0 &&
                !(bool)saved.GetValue(owner)! && desired.SequenceEqual([true]),
                "A failed first save retains the requested draft without starting an unapplied lease.");
            denySave = false;
            SaveAndWait(2);
            Wait(() => leases.Count == 1);
            Check((bool)saved.GetValue(owner)! && !Dirty() && refreshes == 1,
                "Saving an enabled draft commits and refreshes exactly one monitor.");

            bind.Invoke(owner, [true, true, true]);
            Check(toggle.IsChecked == true && !Dirty() && (bool)upgrade.GetValue(owner)! && leases.Count == 1,
                "An already-enabled older component is shown unchanged and reports an available upgrade.");
            SaveAndWait(3);
            Check(desired[^1] && !(bool)upgrade.GetValue(owner)! && leases.Count == 1 && refreshes == 2,
                "An unchanged checked switch applies a known old-component upgrade without turning off first.");
            for (int visit = 0; visit < 2; visit++)
            {
                Click((Button)owner.FindName("EntertainmentNav"));
                Check(entertainment.Visibility == Visibility.Visible && NoSeparateActions(entertainment) &&
                    !LogicalElements(entertainment).Any(item => AutomationProperties.GetAutomationId(item) == "CityShuffleToggle"),
                    "The actual entertainment route has no duplicate shuffle controls.");
                Click((Button)owner.FindName("GameNav"));
                Check(ReferenceEquals(slot.Content, feature) && toggle.IsChecked == true && leases.Count == 1 &&
                    leases[0].DisposeCount == 0 && saves == 3,
                    "Repeated navigation retains the applied setting without another deployment.");
            }

            toggle.IsChecked = false;
            Check(Dirty() && leases[0].DisposeCount == 0 && saves == 3,
                "An unchecked draft neither revokes nor releases the monitor before saving.");
            denySave = true;
            SaveAndWait(4);
            Check(!desired[^1] && Dirty() && (bool)saved.GetValue(owner)! && leases[0].DisposeCount == 0,
                "A failed revoke retains the old applied monitor and keeps the draft pending.");
            denySave = false;
            SaveAndWait(5);
            Wait(() => leases[0].DisposeCount == 1);
            Check(!(bool)saved.GetValue(owner)! && !Dirty() && leases.Count == 1 && refreshes == 3,
                "A successful revoke stops only the saved shuffle monitor and cannot resurrect it.");
            Console.WriteLine("PASS city-shuffle game-page placement, draft, save, upgrade, rollback and navigation");
        }
        finally
        {
            if (feature is not null)
                WaitCityShuffle((Task)featureType.GetMethod("CloseCityShuffleAsync", Hidden)!.Invoke(feature, [])!);
            ownerType.GetField("_allowClose", Hidden)!.SetValue(owner, true);
            owner.Close();
        }
    }

    private static void RunCityShuffleClosingContracts(Type featureType)
    {
        var ownerType = typeof(LiKanhaiTools.MainWindow);
        var ownerConstructor = ownerType.GetConstructors(Hidden).Single(item => item.GetParameters().Length == 8);
        int handoffAttempts = 0;
        var owner = (Window)ownerConstructor.Invoke(["SYNTHETIC-CLOSE-ROOT",
            (Func<Task<(string?, bool)>>)(() => Task.FromResult<(string?, bool)>((null, false))),
            (Func<string, int>)(_ => 0), (Action<string>)(_ => { }), (Func<bool>)(() => false),
            (Func<string, IProgress<int>, CancellationToken, Task<string>>)((_, _, _) =>
                Task.FromException<string>(new InvalidOperationException("Unexpected download."))),
            (Action<string>)(job =>
            {
                Check(job == "SYNTHETIC-PENDING-UPDATE", "The real closing flow reached update handoff.");
                handoffAttempts++;
                throw new IOException("合成交接被拒绝");
            }), (Action<string>)(_ => { })]);
        var leases = new List<SyntheticCityShuffle>();
        var ended = new List<Action<string>>();
        var reported = new List<Action<string>>();
        var feature = (FrameworkElement)featureType.GetConstructors(Hidden).Single().Invoke([
            (Func<string>)(() => "SYNTHETIC-CLOSE-EXE"),
            (Func<string, Action<string>, Action<string>, Task<IAsyncDisposable>>)((_, onEnded, report) =>
            {
                var lease = new SyntheticCityShuffle();
                leases.Add(lease);
                ended.Add(onEnded);
                reported.Add(report);
                return Task.FromResult<IAsyncDisposable>(lease);
            })]);
        ownerType.GetField("_cityShuffleFeature", Hidden)!.SetValue(owner, feature);
        ((ContentControl)owner.FindName("CityShuffleHost")).Content = feature;
        var toggle = CityShuffleControl<ToggleSwitch>(feature, "CityShuffleToggle");
        var allowClose = ownerType.GetField("_allowClose", Hidden)!;
        var closingPrograms = ownerType.GetField("_closingPrograms", Hidden)!;
        var model = ownerType.GetField("_model", Hidden)!.GetValue(owner)!;
        var pending = model.GetType().GetField("_pending", Hidden)!;
        var onClosing = ownerType.GetMethod("OnClosing", Hidden | BindingFlags.DeclaredOnly)!;
        void Drain() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        void AttemptClose()
        {
            var args = new System.ComponentModel.CancelEventArgs();
            onClosing.Invoke(owner, [owner, args]);
            Check(args.Cancel, "The real shell defers the initial close event while its transaction settles.");
        }

        try
        {
            WaitCityShuffle(BindCityShuffle(feature, "SYNTHETIC-CLOSE-EXE", true, true, false));
            Wait(() => toggle.IsChecked == true && toggle.IsEnabled && leases.Count == 1);
            var saving = ownerType.GetField("_saving", Hidden)!;
            saving.SetValue(owner, true);
            try { AttemptClose(); }
            finally { saving.SetValue(owner, false); }
            Drain();
            Check(!(bool)allowClose.GetValue(owner)! && handoffAttempts == 0 &&
                leases[0].DisposeCount == 0 && toggle.IsChecked == true && toggle.IsEnabled,
                "An early close refusal during another save leaves the original lease and page state intact.");

            pending.SetValue(model, "SYNTHETIC-PENDING-UPDATE");
            AttemptClose();
            Wait(() => handoffAttempts == 1 && !(bool)closingPrograms.GetValue(owner)!);
            Check(!(bool)allowClose.GetValue(owner)! && leases[0].DisposeCount == 1 &&
                toggle.IsChecked == true && toggle.IsEnabled,
                "A late handoff failure leaves the real game-page applied checkbox available after cleanup.");

            reported[0]("过期挂载状态");
            ended[0]("过期关闭状态");
            Drain();
            Check(leases.Count == 1 && toggle.IsChecked == true,
                "Returning to the main window does not revive the retired lease or its callbacks.");
            WaitCityShuffle(BindCityShuffle(feature, "SYNTHETIC-CLOSE-EXE", true, true, false));
            Wait(() => toggle.IsChecked == true && toggle.IsEnabled && leases.Count == 2);
            reported[0]("迟到的旧会话");
            Drain();
            Check(leases[1].DisposeCount == 0,
                "Fresh applied-state read creates exactly one new lease and ignores old callbacks.");

            leases[1].FailDisposal = true;
            AttemptClose();
            Wait(() => !(bool)closingPrograms.GetValue(owner)! && leases[1].DisposeCount == 1);
            Check(!(bool)allowClose.GetValue(owner)! && toggle.IsChecked == true &&
                toggle.IsEnabled,
                "A lease cleanup error stays reported but does not strand the game-page feature.");
            WaitCityShuffle(BindCityShuffle(feature, "SYNTHETIC-CLOSE-EXE", true, true, false));
            Wait(() => toggle.IsChecked == true && toggle.IsEnabled && leases.Count == 3);

            AttemptClose();
            Wait(() => (bool)allowClose.GetValue(owner)! && leases[2].DisposeCount == 1);
            Drain();
            Check(toggle.IsChecked == true && !toggle.IsEnabled && leases.All(lease => lease.DisposeCount == 1),
                "A committed close releases the new lease once and retires the controls.");
            Console.WriteLine("PASS city-shuffle actual shell closing abort and committed cleanup");
        }
        finally
        {
            if (!(bool)allowClose.GetValue(owner)!)
            {
                allowClose.SetValue(owner, true);
                owner.Close();
            }
        }
    }

    private sealed class SyntheticCityShuffle : IAsyncDisposable
    {
        public int DisposeCount { get; private set; }
        public bool FailDisposal { get; set; }

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            return FailDisposal ? ValueTask.FromException(new IOException("合成释放失败")) : ValueTask.CompletedTask;
        }
    }

    private T Field<T>(string name) => (T)_page.GetType().GetField(name, Hidden)!.GetValue(_page)!;
    private Button Button(string name) => Program.Descendants<Button>(_page).Single(b => Equals(b.Content, name));
    private static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    private static void Wait(Func<bool> done)
    {
        var time = Stopwatch.StartNew();
        while (!done())
        {
            if (time.Elapsed.TotalSeconds > 8) throw new TimeoutException("live page still pending");
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        }
    }

    private Type Nested(string name) => _reader.GetNestedType(name, BindingFlags.NonPublic | BindingFlags.Public)!;
    private object New(string name, params object[] values) => Activator.CreateInstance(Nested(name), values)!;
    private Array List(string name, params object[] items)
    {
        var result = Array.CreateInstance(Nested(name), items.Length);
        for (int i = 0; i < items.Length; i++) result.SetValue(items[i], i);
        return result;
    }

    private object Record(string name)
    {
        var field = New("LiveRecordField", "资金", "25", scenario == 7 ? 0L : 1L, 1, 0U, 100U, false);
        return New("LiveRecordRow", Enum.Parse(Nested("LiveCategory"), "Global"), 1, name, 0L, (ushort)0,
            List("LiveRecordField", field));
    }

    private async Task<object> Reply(Type type, bool write)
    {
        int count = write ? ++_writes : ++_reads;
        if (scenario is 2 or 3 or 4 or 13 or 14 || scenario is 9 or 16 && write || scenario == 11 && count == 1)
            await _gate.Task;
        if ((scenario == 5 && count == 1) || scenario == 13) throw new IOException("合成错误");
        if (scenario == 6) throw new OperationCanceledException("取消不作错误");
        if (scenario == 19)
        {
            if (!write && type == Nested("LiveOfficerCatalog")) return ScopeCatalog(count <= 3 ? 200 : 201);
            throw new IOException("合成读取失败");
        }
        if (scenario <= 6 || scenario == 14)
        {
            var rows = List("RelationshipReportRow",
                New("RelationshipReportRow", 1, "甲", "甲城", "合成", 1, "一", 0, ""),
                New("RelationshipReportRow", 2, "乙", "乙城", "合成", 3, "二三四", 0, ""));
            return Activator.CreateInstance(type, "合成完成", rows)!;
        }
        if (scenario is 12 or 13 or 17 or 18) throw new IOException("意外读取");
        return write ? Record("回读") : List("LiveRecordRow", Record("样例"));
    }

    private int probes;
    private (int,string)[] Probe()
    {
        probes++;
        if ((scenario == 17 && probes == 1) || (scenario == 18 && probes == 2))
            throw new IOException("合成探测失败");
        return scenario == 18 && probes >= 3 ? [] : [(101, "甲"), (102, "乙")];
    }

    private FrameworkElement Create()
    {
        string name = scenario switch
        {
            <= 6 or 14 or 19 => "EntertainmentPage",
            <= 11 or 15 or 16 => "LiveRecordsPage",
            _ => "LiveOfficerPage"
        };
        var type = Assembly.Load("🌰看海工具").GetType("LiKanhaiTools." + name, true)!;
        var constructor = type.GetConstructors(Hidden).Single(c =>
            c.GetParameters().Length == (name == "EntertainmentPage" ? 3 : name == "LiveRecordsPage" ? 3 : 2));
        var contract = constructor.GetParameters().Single(p => p.ParameterType.Name.StartsWith("ILiveSession")).ParameterType;
        _reader = contract.GenericTypeArguments.Single();
        var fake = SyntheticLiveSession.Create(Reply);
        Check(contract.IsInstanceOfType(fake), "wrong synthetic session");
        object?[] args = name switch
        {
            "EntertainmentPage" => [(Func<string>)(() => _source), fake, null],
            "LiveOfficerPage" => [fake, (Func<(int,string)[]>)Probe],
            _ => [New("LiveBattle", 101, 0L, 0L, 0L, 0L, 0L, (ushort)200),
                (Func<ushort,Task>)(_ => throw new Exception("unexpected navigation")), fake]
        };
        return (FrameworkElement)constructor.Invoke(args);
    }

    private void WaitForCard(FrameworkElement content, bool visible)
    {
        Wait(() => content.IsVisible == visible);
        _page.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(_page.UpdateLayout));
    }

    private object ScopeCatalog(int year)
    {
        object Row(ushort id, string name, byte state = 4) =>
            New("LiveOfficerRow", id, name, state, 1, "甲城");
        return New("LiveOfficerCatalog", New("LiveBattle", 101, 1L, 2L, 3L, 4L, 5L, (ushort)year),
            List("LiveOfficerRow", Row(3150, "同名", 7), Row(1,"同名"), Row(1000,"合成乙"),
                Row(3001,"合成丙"), Row(2,"同名"), Row(9,"死亡",9), Row(2001,"特殊")),
            List("LiveCity"));
    }

    private void RandomScope(Action<string> capture, CheckBox history, CheckBox custom, Action<CheckBox> toggle)
    {
        var list = Field<ListBox>("_excludeList");
        var search = Field<TextBox>("_excludeSearch");
        var count = Field<TextBlock>("_scopeCount");
        var ids = Field<HashSet<ushort>>("_excludedIds");
        var paint = _page.GetType().GetMethod("PaintExclusions", Hidden)!;
        var open = Button("排除武将");
        void Verify(int total, int excluded, int visible, params ushort[] expected)
        {
            _page.UpdateLayout();
            foreach (object row in list.Items)
            {
                ushort id = (ushort)row.GetType().GetProperty("Id")!.GetValue(row)!;
                Check(list.SelectedItems.Contains(row) == expected.Contains(id), "F10 lost selection " + id);
            }
            Check(ids.SetEquals(expected) && list.Items.Count == visible &&
                count.Text.Contains($"参与 {total} 人") && count.Text.Contains($"排除 {excluded} 人"),
                $"F10 scope expected {total}/{excluded}/{visible}, got {count.Text}, rows {list.Items.Count}, IDs {string.Join(",", ids)}");
        }
        void Brush(int first, int last, bool exclude)
        {
            paint.Invoke(_page, [first,last,exclude]);
            _page.UpdateLayout();
        }
        Click(open);
        Wait(() => open.IsEnabled && list.IsVisible);
        Check(_reads == 2 && _writes == 0 && search.IsVisible && count.IsVisible, "F10 current battle roster");
        Verify(5,0,5);
        list.SelectedItems.Add(list.Items[0]);
        Verify(4,1,5,1);
        var drag = _page.GetType().GetField("_paintIndex", Hidden)!;
        drag.SetValue(_page, 0);
        list.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0)
            { RoutedEvent = System.Windows.Input.Mouse.LostMouseCaptureEvent });
        Check(Field<int>("_paintIndex") == -1, "F10 drag reset on lost capture");
        drag.SetValue(_page, 1);
        search.Text = "同名";
        Check(Field<int>("_paintIndex") == -1, "F10 drag reset on search");
        Verify(4,1,3,1);
        Brush(2,0,true);
        Verify(2,3,3,1,2,3150);
        Brush(0,2,true);
        Verify(2,3,3,1,2,3150);
        capture("-scope");
        Brush(0,1,false);
        Verify(4,1,3,3150);
        search.Text = "1000";
        Verify(4,1,1,3150);
        Brush(0,0,true);
        search.Text = "不匹配";
        Verify(3,2,0,1000,3150);
        search.Text = "";
        toggle(custom);
        Verify(2,1,3,1000,3150);
        toggle(custom);
        toggle(history);
        Verify(1,1,2,1000,3150);
        toggle(history);
        Verify(3,2,5,1000,3150);
        Click(open);
        Wait(() => !list.IsVisible);
        Click(open);
        Wait(() => list.IsVisible && open.IsEnabled && _reads == 3);
        Verify(3,2,5,1000,3150);
        var snapshot = _page.GetType().GetMethod("Scope", Hidden)!.Invoke(_page, null)!;
        var omitted = (ushort[])snapshot.GetType().GetProperty("ExcludedIds")!.GetValue(snapshot)!;
        Click(Button("清空排除"));
        Verify(5,0,5);
        Check(omitted.SequenceEqual(new ushort[] {1000,3150}), "F10 preview exclusion snapshot detached from edits");
        Brush(1,4,true);
        Verify(1,4,5,2,1000,3001,3150);
        var window = Window.GetWindow(_page);
        window.Width = 850;
        window.Height = 650;
        _page.UpdateLayout();
        foreach (var item in new FrameworkElement[] { history, custom, search, list, count, open, Button("开始随机") })
        {
            var end = item.TranslatePoint(new Point(item.ActualWidth, 0), _page);
            Check(item.IsVisible && item.ActualWidth > 0 && end.X <= _page.ActualWidth + 1,
                "F10 narrow scope control outside page " + item.GetType().Name);
        }
        capture("-narrow");
        window.Width = 1080;
        window.Height = 780;
        _page.UpdateLayout();
        Click(Button("重新读取"));
        Wait(() => open.IsEnabled && _reads == 4);
        Verify(5,0,5);
        Check(_writes == 0 && Field<TextBlock>("_feedback").Text.Contains("变化"), "F10 changed battle clears scope without committing");
    }

    private void CheckGridLayout(DataGrid table, string scene, string[] titles, bool narrow)
    {
        void Settle() => _page.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(_page.UpdateLayout));
        Settle();
        Check(table.IsVisible && table.IsReadOnly && table.Columns.Count == titles.Length &&
            table.Columns.Select(c => c.Header).SequenceEqual(titles), "F10 column labels " + scene);
        var scroll = table.Items.Count == 0 && table.Parent is ScrollViewer outer ?
            outer : Program.Descendants<ScrollViewer>(table).First();
        scroll.ScrollToLeftEnd();
        Settle();
        Console.WriteLine($"GRID {scene} page={_page.ActualWidth:F0} width={table.ActualWidth:F0} " +
            $"columns={string.Join(",", table.Columns.Select(c => c.ActualWidth.ToString("F0")))} scroll={scroll.ScrollableWidth:F0}");
        foreach (var column in table.Columns)
        {
            var text = new TextBlock { Text = (string)column.Header, FontSize = table.FontSize, FontFamily = table.FontFamily };
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Check(column.ActualWidth >= text.DesiredSize.Width + 8,
                $"F10 {scene} header {text.Text} clipped at {column.ActualWidth:F0}, text needs {text.DesiredSize.Width:F0}");
        }
        var first = Program.Descendants<DataGridColumnHeader>(table).Single(c => c.Column == table.Columns[0]);
        var start = first.TranslatePoint(new Point(), scroll).X;
        Check(first.IsVisible && first.ActualWidth >= 30 && first.ActualHeight >= 12 &&
            start >= -1 && start + first.ActualWidth <= scroll.ActualWidth + 2 &&
            first.TranslatePoint(new Point(), _page).X >= -1, "F10 first header off screen " + scene);
        if (narrow && scroll.ScrollableWidth > 1)
        {
            Check(scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible, "F10 missing scroll bar " + scene);
            scroll.ScrollToRightEnd();
            Settle();
            Check(scroll.HorizontalOffset > 0 && scroll.HorizontalOffset >= scroll.ScrollableWidth - 1,
                "F10 cannot scroll right " + scene);
        }
        else Check(scroll.ScrollableWidth < 2, "F10 full size clipped " + scene);
        var last = Program.Descendants<DataGridColumnHeader>(table).Single(c => c.Column == table.Columns[^1]);
        var end = last.TranslatePoint(new Point(last.ActualWidth, 0), scroll).X;
        Console.WriteLine($"GRID END {scene} first={start:F0} offset={scroll.HorizontalOffset:F0} last={end:F0}/{scroll.ActualWidth:F0}");
        Check(last.IsVisible && last.ActualWidth >= 30 && last.ActualHeight >= 12 &&
            end <= scroll.ActualWidth + 2 && end - last.ActualWidth >= -1 &&
            last.TranslatePoint(new Point(last.ActualWidth, 0), _page).X <= _page.ActualWidth + 2,
            "F10 last header off screen " + scene);
    }

    private void GridCases(Expander random, Expander relations, Expander karma, Func<string, Button> action, Action<string> capture)
    {
        var session = Field<object>("_karma");
        var state = session.GetType().GetField("_state", Hidden)!;
        var original = state.GetValue(session);
        var engineType = state.FieldType.GetProperty("View")!.PropertyType;
        var engine = Activator.CreateInstance(engineType)!;
        engineType.GetProperty("Month")!.SetValue(engine, 2400);
        var people = (System.Collections.IDictionary)engineType.GetProperty("People")!.GetValue(engine)!;
        var officer = engineType.Assembly.GetType("LiKanhaiTools.KarmaOfficer", true)!;
        var battle = engineType.Assembly.GetType("LiKanhaiTools.KarmaBattle", true)!;
        for (int id = 1; id <= 4; id++)
        {
            string officerName = id <= 2 ? "合成长姓名武将甲乙丙丁" : id == 3 ? "合成武将乙" : "合成武将丙";
            var p = Activator.CreateInstance(officer, id, officerName, id == 3 ? 2 : 1)!;
            officer.GetProperty("ForceName")!.SetValue(p, id == 3 ? "魏" : "蜀");
            if (id == 4) ((int[])officer.GetProperty("Likes")!.GetValue(p)!)[0] = 1;
            people.Add(id, p);
        }
        for (int i = 0; i < 8; i++)
        {
            var hit = Activator.CreateInstance(battle, "合成战绩编号12345678901234567890/" + i, 1, i == 6 ? 3 : 1,
                i == 6 ? 1 : 3, i == 6 ? Array.Empty<int>() : new[] { 2 }, true, null, null, null, 0)!;
            Check((bool)engineType.GetMethod("Apply")!.Invoke(engine, [hit])!, "F10 synthetic battle");
        }
        var sample = Activator.CreateInstance(state.FieldType, "合成", engine, false);
        var display = _page.GetType().GetMethod("Display", Hidden)!;
        try
        {
            // 同步更新后立即恢复，不泵消息或触发心跳读取。
            state.SetValue(session, Activator.CreateInstance(state.FieldType, "合成运行", engine, true));
            display.Invoke(_page, null);
            Check(!action("另立起点").IsEnabled, "031 已运行时常用另立起点禁用");
        }
        finally
        {
            state.SetValue(session, original);
            display.Invoke(_page, null);
        }
        var window = Window.GetWindow(_page);
        var saved = (_page.Width, window.Width, window.Height);
        var report = Field<DataGrid>("report");
        string[] relationTitles = ["编号", "武将", "所在位置", "状态", "被亲爱人数", "被谁亲爱（完整名单）",
            "被厌恶人数", "被谁厌恶（完整名单）"];
        try
        {
            random.IsExpanded = false;
            WaitForCard((FrameworkElement)random.Content, false);
            foreach (bool narrow in new[] { false, true })
            {
                window.Width = narrow ? 850 : 1280;
                window.Height = narrow ? 650 : 850;
                _page.Width = window.Width - 260; // 主窗侧栏及左右留白
                _page.UpdateLayout();
                karma.IsExpanded = true;
                WaitForCard((FrameworkElement)karma.Content, true);
                var fresh = action("另立起点");
                var anchor = action("暂停");
                foreach (bool advanced in new[] { false, true, false })
                {
                    if (advanced != action("还原").IsVisible) Click(action("高级"));
                    _page.UpdateLayout();
                    var location = fresh.TranslatePoint(new Point(), _page);
                    Check(fresh.IsVisible && fresh.IsEnabled && ReferenceEquals(fresh.Parent, anchor.Parent) &&
                        fresh.ActualWidth > 45 && location.X >= 0 && location.X + fresh.ActualWidth <= _page.ActualWidth &&
                        Field<ComboBox>("_preset").IsVisible == advanced, "031 另立起点宽窄窗口 " + window.Width);
                }
                foreach (bool populated in new[] { false, true })
                {
                    state.SetValue(session, populated ? sample : original);
                    foreach (string query in new[] { "关系动态", "人物恩怨", "搭档榜", "宿敌榜" })
                    {
                        Click(action(query));
                        _page.UpdateLayout();
                        var grid = Program.Descendants<DataGrid>(karma).Single();
                        string[] titles = ["主将", "主将势力", "对方", "对方势力", "详情", "状态", "时间"];
                        string scene = $"{query} {window.Width} {(populated ? "有数据" : "空表")}";
                        Check((grid.Items.Count > 0) == populated, "F10 rows " + scene);
                        var active = action(query);
                        var other = action(query == "人物恩怨" ? "宿敌榜" : "人物恩怨");
                        Check(active.FontSize <= 12.5 && active.ActualHeight is > 0 and <= 32 &&
                            (active.Background?.ToString() != other.Background?.ToString() ||
                             active.Foreground?.ToString() != other.Foreground?.ToString()),
                            "F10 compact query contrast " + scene);
                        CheckGridLayout(grid, scene, titles, narrow);
                        if (populated)
                        {
                            grid.SelectedIndex = 0;
                            _page.UpdateLayout();
                            object row = grid.Items[0];
                            var detail = Program.Descendants<TextBlock>(karma).FirstOrDefault(t =>
                                t.IsVisible && t.TextWrapping == TextWrapping.Wrap &&
                                titles.All(k =>
                                    t.Text.Contains((string)row.GetType().GetProperty(k)!.GetValue(row)!)));
                            Check(detail != null && detail.Text.Contains("合成长姓名武将甲乙丙丁") &&
                                !detail.Text.Contains("合成战绩编号") && detail.Text.Contains("200年1月"),
                                "F10 complete details " + scene);
                            foreach (string prop in new[] { "A", "B" })
                            {
                                var id = (int)row.GetType().GetProperty(prop)!.GetValue(row)!;
                                Check(detail!.Text.Contains($"({id:D4})") == (id is 1 or 2),
                                    "F10 distinguish same names only in selected details " + scene);
                            }
                            if (query == "搭档榜")
                                Check(action("锁定 / 解锁").IsVisible, "F10 active pair can lock " + scene);
                            if (query == "关系动态")
                            {
                                Check(!action("锁定 / 解锁").IsVisible, "F10 no lock in history");
                                if (!narrow)
                                {
                                    var cells = Program.Descendants<TextBlock>(grid).Where(t => t.IsVisible).ToArray();
                                    var dislike = cells.First(t => t.Text.StartsWith("仇恨值"));
                                    var like = cells.First(t => t.Text.StartsWith("亲爱值"));
                                    Check(dislike.Foreground.ToString() != like.Foreground.ToString() &&
                                        cells.Any(t => t.Text.Contains("−")) && cells.Any(t => t.Text.Contains("+")),
                                        "F10 contrasting signed changes");
                                }
                                var pageScroll = (ScrollViewer)((UserControl)_page).Content;
                                pageScroll.ScrollToBottom();
                                _page.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(_page.UpdateLayout));
                                capture(narrow ? "-grid-narrow" : "-grid-long");
                                pageScroll.ScrollToTop();
                                _page.UpdateLayout();
                            }
                            var search = Program.Descendants<TextBox>(karma).Single(t => t.IsVisible);
                            if (query == "人物恩怨")
                            {
                                bool Protected() => grid.Items.Cast<object>().Any(x =>
                                    (bool)x.GetType().GetProperty("Original")!.GetValue(x)!);
                                Check(!Protected(), "F10 default hides original " + scene);
                                search.Text = "0004";
                                _page.UpdateLayout();
                                Check(Protected(), "F10 search original by id " + scene);
                                search.Clear();
                                _page.UpdateLayout();
                                var originalToggle = Program.Descendants<CheckBox>(karma)
                                    .Single(c => c.IsVisible && Equals(c.Content, "原有关系"));
                                foreach (bool on in new[] { true, false })
                                {
                                    originalToggle.IsChecked = on;
                                    originalToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, originalToggle));
                                    _page.UpdateLayout();
                                    Check(Protected() == on, "F10 original filter " + scene);
                                }
                            }
                            search.Text = "不存在的名字";
                            _page.UpdateLayout();
                            Check(grid.Items.Count == 0, "F10 filtered empty " + scene);
                            CheckGridLayout(grid, scene + " 筛空", titles, narrow);
                            search.Clear();
                            _page.UpdateLayout();
                            Check(grid.Items.Count > 0, "F10 filter reset " + scene);
                        }
                        else if (!narrow && query == "关系动态") capture("-grid-empty");
                    }
                }
                Click(action("收起查询"));
                karma.IsExpanded = false;
                relations.IsExpanded = true;
                WaitForCard(report, true);
                CheckGridLayout(report, $"人物关系 {window.Width} 空表", relationTitles, narrow);
                string list = string.Join("、", Enumerable.Range(1, 14).Select(i => $"甲乙丙{i:00}"));
                report.ItemsSource = List("RelationshipReportRow", New("RelationshipReportRow", 1, "甲", "甲城", "合成", 14, list, 14, list));
                CheckGridLayout(report, $"人物关系 {window.Width} 有数据", relationTitles, narrow);
                Check(Program.Descendants<TextBlock>(report).Any(t => t.IsVisible && t.Text == list &&
                    t.TextWrapping == TextWrapping.Wrap && t.ActualHeight > 25), "F10 full relations list wrapping");
                if (!narrow) capture("-grid-relations");
                report.ItemsSource = null;
                relations.IsExpanded = false;
                WaitForCard(report, false);
            }
        }
        finally
        {
            state.SetValue(session, original);
            (_page.Width, window.Width, window.Height) = saved;
            random.IsExpanded = true;
            karma.IsExpanded = true;
            WaitForCard((FrameworkElement)random.Content, true);
            WaitForCard((FrameworkElement)karma.Content, true);
        }
    }

    private void RandomOfficers(Action<string> capture)
    {
        void Toggle(CheckBox choice)
        {
            choice.IsChecked = choice.IsChecked != true;
            choice.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, choice));
            _page.UpdateLayout();
        }
        _page.UpdateLayout();
        var cards = Program.Descendants<Expander>(_page).ToArray();
        var random = cards.Single(e => Equals(e.Header, "人物全随机"));
        var relations = cards.Single(e => Equals(e.Header, "人物关系"));
        var karma = cards.Single(e => Equals(e.Header, "因果与复仇"));
        Check(!karma.IsExpanded, "F10 karma starts folded");
        karma.IsExpanded = true;
        WaitForCard((FrameworkElement)karma.Content, true);
        CheckBox Choice(string name) => Program.Descendants<CheckBox>(karma).Single(b => Equals(b.Content, name));
        var enable = Choice("启用因果与复仇");
        Check(enable.IsVisible && enable.IsChecked == false && Program.Descendants<DataGrid>(karma).Single().IsVisible,
            "F10 explicit opt-in and first query open");
        foreach (string label in new[] { "人物恩怨", "搭档榜", "宿敌榜", "关系动态", "高级", "暂停" })
            Check(Program.Descendants<Button>(karma).Single(b => Equals(b.Content, label)).IsVisible, "F10 " + label);
        void Advanced(bool open)
        {
            var start = Program.Descendants<Button>(karma).Single(b => Equals(b.Content, "另立起点"));
            Check(start.IsVisible && start.IsEnabled && start.Parent == Program.Descendants<Button>(karma)
                .Single(b => Equals(b.Content, "暂停")).Parent && Field<ComboBox>("_preset").IsVisible == open,
                "031 常用操作唯一入口，折叠不隐藏");
            foreach (string label in new[] { "还原", "应用设置", "恢复推荐值" })
                Check(Program.Descendants<Button>(karma).Any(b => b.IsVisible && Equals(b.Content, label)) == open,
                    "F10 advanced visibility " + label);
            foreach (string label in new[] { "并肩作战", "击破结仇", "助攻结怨", "为友复仇", "关系反转", "动态替换", "自然消退", "仇敌交战微调" })
                Check(Program.Descendants<CheckBox>(karma).Any(c => c.IsVisible && Equals(c.Content, label)) == open,
                    "F10 advanced switches " + label);
        }
        Advanced(false);
        Check(random.IsExpanded && !relations.IsExpanded && _reads == 0 && _writes == 0,
            "F10 opening a card preserves neighbors without connecting");
        var status = Field<TextBlock>("_karmaStatus");
        Toggle(enable);
        Wait(() => enable.IsEnabled && enable.IsChecked == false);
        Check(status.Text.Contains("战绩监控") && status.Text.Contains("未启用") &&
            !status.Text.StartsWith("运行中", StringComparison.Ordinal) && _reads == 0 && _writes == 0,
            "F10 missing monitor must reject activation");
        Button ActionButton(string label) => Program.Descendants<Button>(karma).Single(b => Equals(b.Content, label));
        Click(ActionButton("另立起点"));
        Wait(() => enable.IsEnabled && enable.IsChecked == false);
        Check(status.Text.Contains("战绩监控") && _reads == 0 && _writes == 0, "031 未连接禁止另立起点");
        Click(ActionButton("高级"));
        var inputs = Field<Dictionary<string, TextBox>>("_numbers");
        Wait(() => inputs["HateAt"].IsVisible);
        Advanced(true);
        var preset = Field<ComboBox>("_preset");
        Check(inputs["Homecoming"].ToolTip is string homeTip && homeTip.Contains("收留之恩") && homeTip.Contains("旧部重聚") &&
            homeTip.Contains("设 0") && Field<CheckBox>("_defeat").ToolTip?.ToString()?.Contains("能力奖励")==true,
            "034 归途记仇与击破结仇提示含情义和奖励条件");
        Check(Field<CheckBox>("_defeat").ToolTip is string awardHint &&
            new[]{"主将全额","助攻","四舍五入","同势力","三事俱成","120"}.All(t=>awardHint.Contains(t)),
            "037 击破结仇提示显示分档、集齐与上限");
        Check(preset.Items.Cast<string>().SequenceEqual(new[] { "轻易", "中等", "困难", "自定义" }) &&
            preset.SelectedIndex == 1 && inputs["Homecoming"].Text == "20", "030 初始中等");
        inputs["LikeAt"].Text = "56";
        inputs["UnlikeAt"].Text = "18";
        inputs["HateLimit"].Text = "3";
        inputs["Late"].Text = "5";
        Toggle(Choice("自然消退"));
        Check(preset.SelectedIndex == 1, "030 非事件编辑不改变预设");
        inputs["Homecoming"].Text = "29";
        inputs["Loss"].Text = "24";
        Check(preset.SelectedIndex == 3, "030 事件编辑转为自定义");
        for (int i = 0; i < 2; ++i)
        {
            preset.SelectedIndex = 0;
            Check(inputs["Homecoming"].Text == "26" && inputs["Loss"].Text == "18" && inputs["BreakAid"].Text == "2" &&
                inputs["Destroyed"].Text == "50" && inputs["DestroyMerit"].Text == "15", "030 轻易及上限");
            preset.SelectedIndex = 2;
            Check(inputs["Homecoming"].Text == "14" && inputs["Loss"].Text == "10" && inputs["KillRelief"].Text == "26" &&
                inputs["Destroyed"].Text == "35", "030 困难");
            preset.SelectedIndex = 1;
            Check(inputs["Loss"].Text == "14" && inputs["Homecoming"].Text == "20", "030 中等无漂移");
            preset.SelectedIndex = 3;
            Check(inputs["Homecoming"].Text == "29" && inputs["Loss"].Text == "24" &&
                inputs["LikeAt"].Text == "56" && inputs["UnlikeAt"].Text == "18" &&
                inputs["HateLimit"].Text == "3" && inputs["Late"].Text == "5" && Choice("自然消退").IsChecked == false,
                "030 取回草稿，其他参数不动");
        }
        inputs["Homecoming"].Text = "";
        preset.SelectedIndex = 0;
        preset.SelectedIndex = 3;
        Check(inputs["Homecoming"].Text == "" && _writes == 0 && _reads == 0, "030 半输入不丢失、不提交");
        inputs["LikeAt"].Text = "63";
        Check(inputs["UnlikeAt"].Text == "18", "030 保留手动解除线");
        Click(ActionButton("恢复推荐值"));
        Check(preset.SelectedIndex == 1 && Choice("自然消退").IsChecked == true &&
            inputs["HateLimit"].Text == "8" && inputs["Homecoming"].Text == "20", "030 恢复推荐值为中等");
        var fill = _page.GetType().GetMethod("Fill", Hidden)!;
        var optionsType = fill.GetParameters().Single().ParameterType;
        var loaded = Activator.CreateInstance(optionsType)!;
        optionsType.GetProperty("Homecoming")!.SetValue(loaded, 37);
        fill.Invoke(_page, [loaded]);
        Check(preset.SelectedIndex == 3 && inputs["Homecoming"].Text == "37", "030 手调档案加载为自定义");
        preset.SelectedIndex = 2;
        var hard = _page.GetType().GetMethod("ReadOptions", Hidden)!.Invoke(_page, null)!;
        fill.Invoke(_page, [hard]);
        Check(preset.SelectedIndex == 2 && inputs["Homecoming"].Text == "14", "030 重新加载困难");
        preset.SelectedIndex = 3;
        Check(inputs["Homecoming"].Text == "37", "030 同档应用其他预设后仍可取回自定义");
        Click(ActionButton("恢复推荐值"));
        Console.WriteLine("030/031 分值预设四项、两次来回、已加载自定义和未完成编辑、常用另立起点无监控拒绝");
        var combat = Choice("仇敌交战微调");
        Check(combat.IsChecked == false && !combat.IsEnabled, "F10 no unverified combat");
        Check(inputs["HateAt"].Text == "45" && inputs["UnhateAt"].Text == "44" &&
            inputs["Loss"].Text == "14" && inputs["Direct"].Text == "9" &&
            inputs["Assisted"].Text == "5" && inputs["Shared"].Text == "4" && inputs["Mutual"].Text == "10" &&
            inputs["PartnerHate"].Text == "3" && inputs["AvengeBond"].Text == "5" &&
            inputs["LikeAt"].Text == "40" && inputs["UnlikeAt"].Text == "39", "F10 defaults");
        var tabs = Program.Descendants<TabControl>(karma).Single(t => t.IsVisible);
        var hostility = new Dictionary<string, string>
        {
            ["DuelLoss"] = "10", ["Captured"] = "12", ["DuelRepeat"] = "6", ["CaptureRepeat"] = "10",
            ["AssistRepeat"] = "4", ["Surrounded"] = "5", ["MutualLoss"] = "5", ["FailedRevenge"] = "8",
            ["Betrayal"] = "10", ["FriendDuel"] = "3", ["FriendCapture"] = "6", ["FriendKilled"] = "30",
            ["PartnerKilled"] = "16", ["CityLost"] = "18", ["Destroyed"] = "50", ["Independence"] = "30",
            ["Emperor"] = "15", ["Homecoming"] = "20", ["Early"] = "0", ["Middle"] = "1", ["Late"] = "2"
        };
        var visited = new HashSet<string>();
        foreach (string channelGroup in new[] { "交锋", "牵连", "消退" })
        {
            tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => Equals(t.Header, channelGroup));
            _page.UpdateLayout();
            foreach (var (key, value) in hostility.Where(p => inputs[p.Key].IsVisible))
            {
                Check(visited.Add(key) && inputs[key].Text == value && inputs[key].IsEnabled &&
                    !inputs[key].IsReadOnly && inputs[key].ActualWidth >= 40, "F10 017-020 " + key);
                inputs[key].Text = "0";
            }
        }
        Check(visited.Count == hostility.Count, "F10 all channels visible");
        var comrades = new Dictionary<string, string>
        {
            ["Consecutive"] = "2", ["Reunion"] = "3", ["HelpRevenge"] = "4",
            ["SharedDefeat"] = "3", ["DuelAvenge"] = "4", ["CaptureAvenge"] = "6"
        };
        tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => Equals(t.Header, "同袍"));
        _page.UpdateLayout();
        Wait(() => inputs["Consecutive"].IsVisible);
        foreach (var (key, value) in comrades)
        {
            var box = inputs[key];
            Check(box.IsVisible && box.Text == value && box.IsEnabled && !box.IsReadOnly &&
                box.ActualWidth >= 40 && box.ActualHeight >= 16, "F10 同袍 " + key);
            box.Text = "0";
            Check(box.Text == "0", "F10 同袍关闭 " + key);
        }
        foreach (var group in new[] {
            ("协力", new[] { ("RepeatDirect","4"), ("FifthDirect","5"), ("DefeatRuler","6"),
                ("CommonFoe","6"), ("FormerRival","5") }),
            ("君臣", new[] { ("CityMerit","6"), ("DestroyMerit","12"), ("Recruit","6"), ("Promote","5") })
        })
        {
            tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => Equals(t.Header, group.Item1));
            _page.UpdateLayout();
            foreach (var (key, value) in group.Item2)
            {
                var box = inputs[key];
                Check(box.IsVisible && box.Text == value && box.IsEnabled && !box.IsReadOnly &&
                    box.ActualWidth >= 40 && box.ActualHeight >= 16, "F10 " + group.Item1 + " " + key);
                box.Text = "0";
                comrades.Add(key, value);
            }
        }
        var milder = new[]
        {
            ("复仇", "KillRelief", "20"), ("复仇", "AidRelief", "7"), ("复仇", "FriendRelief", "3"),
            ("反转", "DirectPeace", "7"), ("反转", "SharedPeace", "2"),
            ("反转", "Break", "10"), ("反转", "BreakAid", "3")
        };
        foreach (var (tab, key, expected) in milder)
        {
            tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => Equals(t.Header, tab));
            Wait(() => inputs[key].IsVisible);
            Check(inputs[key].Text == expected && inputs[key].IsEnabled && !inputs[key].IsReadOnly, "F10 029 " + key);
            inputs[key].Text = "0";
        }
        foreach ((string tab, string key) in new[] { ("复仇", "PartnerHate"), ("情义", "AvengeBond") })
        {
            tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => Equals(t.Header, tab));
            Wait(() => inputs[key].IsVisible);
            Check(inputs[key].IsEnabled && !inputs[key].IsReadOnly, "F10 editable channel " + key);
            inputs[key].Text = "0";
        }
        inputs["LikeAt"].Text = "54";
        tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => Equals(t.Header, "恩怨"));
        Wait(() => inputs["HateAt"].IsVisible);
        inputs["HateAt"].Text = "68";
        Check(inputs["UnlikeAt"].Text == "53" && inputs["UnhateAt"].Text == "67", "F10 follow thresholds");
        inputs["UnlikeAt"].Text = "21";
        inputs["UnhateAt"].Text = "14";
        inputs["LikeAt"].Text = "60";
        inputs["HateAt"].Text = "24";
        Check(inputs["UnlikeAt"].Text == "21" && inputs["UnhateAt"].Text == "14", "F10 custom thresholds");
        inputs["UnhateAt"].Text = "24";
        Click(ActionButton("应用设置"));
        Wait(() => status.Text.Contains("解除值"));
        Check(enable.IsChecked == false && _writes == 0, "F10 invalid thresholds rejected locally");
        Click(ActionButton("恢复推荐值"));
        Check(milder.All(p => inputs[p.Item2].Text == p.Item3), "F10 029 restore all relief defaults");
        Console.WriteLine("029 复仇/反转 20、7、3、7、2、10、3 七项可改，恢复值一致");
        Check(hostility.All(p => inputs[p.Key].Text == p.Value), "F10 restore new channel defaults");
        Check(comrades.All(p => inputs[p.Key].Text == p.Value) && inputs["CityMerit"].Text == "6" &&
            inputs["DestroyMerit"].Text == "12" && inputs["Loss"].Text == "14" && inputs["Assisted"].Text == "5" &&
            inputs["Direct"].Text == "9" && inputs["Shared"].Text == "4" && inputs["Mutual"].Text == "10",
            "F10 restore comrades and siege defaults");
        Console.WriteLine("021–026 同袍、协力、君臣三页签 15 项可设0并恢复");
        Console.WriteLine("017–020 交锋、牵连、消退三页签20项可改且恢复，厌恶45/44不变");
        Check(inputs["HateAt"].Text == "45" && inputs["UnhateAt"].Text == "44" &&
            inputs["PartnerHate"].Text == "3" && inputs["AvengeBond"].Text == "5" &&
            inputs["LikeAt"].Text == "40" && inputs["UnlikeAt"].Text == "39", "F10 reset draft");
        Console.WriteLine("014/015/016 推荐值、复仇与情义页签各自可设0，解除跟随/自定义/校验及重置");
        Click(ActionButton("高级"));
        _page.UpdateLayout();
        Advanced(false);
        foreach (string query in new[] { "人物恩怨", "搭档榜", "宿敌榜", "关系动态" })
        {
            Click(ActionButton(query));
            _page.UpdateLayout();
            var grid = Program.Descendants<DataGrid>(karma).Single();
            Check(grid.IsReadOnly && grid.IsVisible && grid.Items.Count == 0 &&
                Program.Descendants<TextBlock>(karma).Any(t => t.IsVisible && t.Text.Contains("资料不足")),
                "F10 no fabricated history " + query);
        }
        Click(ActionButton("收起查询"));
        capture("-karma");
        GridCases(random, relations, karma, ActionButton, capture);
        karma.IsExpanded = false;
        WaitForCard((FrameworkElement)karma.Content, false);
        Check(random.IsExpanded && !relations.IsExpanded && !Field<DataGrid>("report").IsVisible, "F10 default cards");
        var start = Button("开始随机");
        string[] labels = ["能力", "政策与主义", "个性", "战法", "阵型", "内心"];
        var initial = Program.Descendants<CheckBox>(random).Where(b => b.IsVisible).ToArray();
        var history = initial.Single(b => Equals(b.Content, "历史武将"));
        var custom = initial.Single(b => Equals(b.Content, "自建武将"));
        var options = initial.Where(b => b != history && b != custom).ToArray();
        Check(history.IsChecked == true && custom.IsChecked == true && history.IsEnabled && custom.IsEnabled,
            "F10 initial scope includes both categories");
        Check(options.Length == 6 && options.All(b => b.IsChecked == true && b.IsEnabled) &&
            labels.All(label => options.Count(b => Equals(b.Content, label)) == 1), "F10 six independent choices");
        var advanced = Program.Descendants<Button>(random).Where(b => Equals(b.Content, "高级")).ToArray();
        Check(advanced.Length == 6 && advanced.Append(start).All(b => b.IsVisible && b.ActualHeight is > 0 and <= 36 &&
            b.TranslatePoint(new Point(b.ActualWidth, b.ActualHeight), _page).X <= _page.ActualWidth + 1),
            "F10 compact buttons within page");
        capture("-default");
        Toggle(history);
        Check(custom.IsChecked == true, "F10 independent categories");
        Toggle(custom);
        Click(start);
        Check(_reads == 0 && _writes == 0 && Field<TextBlock>("_feedback").Text.Contains("选择"),
            "F10 require at least one category");
        Toggle(history);
        Toggle(custom);
        Toggle(options[0]);
        Check(options.Skip(1).All(b => b.IsChecked == true), "F10 independent toggle");
        relations.IsExpanded = true;
        WaitForCard(Field<DataGrid>("report"), true);
        Check(random.IsExpanded && start.IsVisible && Field<DataGrid>("report").IsVisible, "F10 independent cards");
        Check(!Program.Descendants<TextBlock>(_page).Any(t => t.IsVisible &&
            (t.Text.Contains("战局地图") || t.Text.Contains("同城为") || t.Text.Contains("未登场武将照常分配"))),
            "F10 persistent warning or guidance");
        var tips = Program.Descendants<FrameworkElement>(_page).Where(c => c.IsVisible && c.ToolTip != null &&
            ToolTipService.GetInitialShowDelay(c) >= 700 && ToolTipService.GetShowDuration(c) >= 15000).Select(c => c.ToolTip.ToString() ?? "").ToArray();
        Check(tips.Any(text => text.Contains("存档") && text.Contains("战局地图")) &&
            tips.Any(text => text.Contains("亲爱") && text.Contains("厌恶")), "F10 long help for live actions");
        random.IsExpanded = false;
        WaitForCard(start, false);
        Check(!start.IsVisible && relations.IsExpanded && Button("读取当前关系表").IsVisible, "F10 collapse independently");
        random.IsExpanded = true;
        relations.IsExpanded = false;
        WaitForCard(start, true);
        WaitForCard(Field<DataGrid>("report"), false);
        Check(options[0].IsChecked == false && !Field<DataGrid>("report").IsVisible, "F10 preserve checkbox across folds");
        foreach (var option in options.Where(b => b.IsChecked == true)) Toggle(option);
        Click(start);
        var feedback = Field<TextBlock>("_feedback");
        Check(_reads == 0 && _writes == 0 && feedback.Text.Contains("选择"), "F10 empty selection blocked locally");
        foreach (var option in options) Toggle(option);
        TextBox[] VisibleBoxes() => Program.Descendants<TextBox>(random).Where(t => t.IsVisible && t.IsEnabled).ToArray();
        void CheckLimits(string name, string[] defaults, string[] absolute, string outside, string lower, string upper)
        {
            var selector = Program.Descendants<ComboBox>(random).Single(c => c.IsVisible);
            var inputs = VisibleBoxes();
            Check(selector.SelectedIndex == 0 && inputs.Select(t => t.Text).SequenceEqual(defaults) &&
                inputs.Select(t => System.Windows.Automation.AutomationProperties.GetName(t))
                    .SequenceEqual(new[] { name + "浮动幅度", name + "浮动下限", name + "浮动上限" }),
                name + " relative bounds and radius");
            Check(inputs.All(t => t.TranslatePoint(new Point(t.ActualWidth, 0), _page).X <= _page.ActualWidth) &&
                inputs.Select(t => t.TranslatePoint(new Point(), _page).Y).Distinct().Count() == 1,
                name + " compact advanced controls");
            foreach (var bad in new[] { outside, "1.5", "" })
            {
                inputs[2].Text = bad;
                feedback.Text = "";
                Click(start);
                Check(_reads == 0 && _writes == 0 && feedback.Text.Contains(name), name + " invalid bound " + bad);
            }
            inputs[1].Text = lower;
            inputs[2].Text = upper;
            selector.SelectedIndex = 1;
            _page.UpdateLayout();
            var interval = VisibleBoxes();
            Check(interval.Select(t => t.Text).SequenceEqual(absolute), name + " separate full random values");
            interval[1].Text = outside;
            feedback.Text = "";
            Click(start);
            Check(_reads == 0 && _writes == 0 && feedback.Text.Contains(name), name + " absolute limit");
            interval[1].Text = absolute[1];
            selector.SelectedIndex = 0;
            _page.UpdateLayout();
            Check(VisibleBoxes().Select(t => t.Text).SequenceEqual(new[] { defaults[0], lower, upper }),
                name + " retain relative limits after switching");
        }
        foreach (var button in advanced)
        {
            Click(button);
            _page.UpdateLayout();
            Check(Program.Descendants<ComboBox>(random).Any(c => c.IsVisible) ||
                Program.Descendants<CheckBox>(random).Count(c => c.IsVisible) > initial.Length, "F10 advanced choices hidden");
            if (button == advanced[2])
                Check(button.ToolTip?.ToString()?.Contains("金、自建、蓝、红") == true, "F10 trait order help");
            if (button == advanced[1])
            {
                var policy = Program.Descendants<CheckBox>(random).Where(b => b.IsVisible && !initial.Contains(b)).ToArray();
                Check(policy.Select(b => b.Content).SequenceEqual(new[] { "政策", "主义", "施政等级" }) &&
                    policy.All(b => b.IsChecked == (b != policy[2])), "F10 policy options");
                int BoundCount() => Program.Descendants<TextBox>(random).Count(c => c.IsVisible);
                var main = options.Single(b => Equals(b.Content, "政策与主义"));
                Check(BoundCount() == 0, "F10 policy level initially off");
                Toggle(main);
                Toggle(main);
                Check(policy[2].IsChecked == false && BoundCount() == 0, "F10 level remains off across main toggle");
                Toggle(policy[2]);
                Check(BoundCount() == 2, "F10 policy level range");
                Toggle(policy[2]);
                Check(BoundCount() == 0, "F10 policy level hidden again");
            }
            if (button == advanced[5])
            {
                CheckLimits("内心", ["1", "1", "5"], ["1", "5"], "6", "2", "4");
                Check(Program.Descendants<CheckBox>(random).Any(b => b.IsVisible && Equals(b.Content, "物资偏好")),
                    "F10 optional supply preference");
            }
            Click(button);
            _page.UpdateLayout();
            Check(!Program.Descendants<ComboBox>(random).Any(c => c.IsVisible) &&
                Program.Descendants<CheckBox>(random).Count(c => c.IsVisible) == initial.Length, "F10 close advanced panel");
        }
        Click(advanced[0]);
        _page.UpdateLayout();
        var mode = Program.Descendants<ComboBox>(random).Single(c => c.IsVisible);
        Check(mode.Items.Count == 2 && mode.SelectedIndex == 0, "F10 ability modes and default");
        string[] abilityLabels = ["统率", "武力", "智力", "政治", "魅力"];
        var abilityChoices = abilityLabels.Select(name => Program.Descendants<CheckBox>(random)
            .Single(c => c.IsVisible && (Equals(c.Content, name) || System.Windows.Automation.AutomationProperties.GetName(c) == name)))
            .ToArray();
        TextBox AbilityBox(string name) => Program.Descendants<TextBox>(random).Single(t => t.IsVisible &&
            System.Windows.Automation.AutomationProperties.GetName(t) == name);
        Check(abilityChoices.All(c => c.IsChecked == true && c.IsEnabled) && abilityLabels.All(name =>
            AbilityBox(name + "浮动幅度").Text == "10" && AbilityBox(name + "浮动下限").Text == "0" &&
            AbilityBox(name + "浮动上限").Text == "120"), "F10 default five checked with relative bounds");
        AbilityBox("统率浮动下限").Text = "17";
        AbilityBox("智力浮动上限").Text = "89";
        AbilityBox("智力浮动幅度").Text = "6";
        mode.SelectedIndex = 1;
        _page.UpdateLayout();
        Check(abilityLabels.All(name => AbilityBox(name + "下限").Text == "1" && AbilityBox(name + "上限").Text == "100"),
            "F10 separate default absolute interval per ability");
        var lower = AbilityBox("统率下限");
        lower.Text = "110";
        feedback.Text = "";
        Click(start);
        Check(_reads == 0 && _writes == 0 && (feedback.Text.Contains("统率") || feedback.Text.Contains("能力")),
            "F10 reversed range blocked locally");
        lower.Text = "80";
        AbilityBox("智力下限").Text = "45";
        AbilityBox("智力上限").Text = "52";
        AbilityBox("武力下限").Text = "121";
        Toggle(abilityChoices[1]);
        Toggle(abilityChoices[3]);
        Check(abilityChoices.Where(c => c.IsChecked == true).SequenceEqual(new[] { abilityChoices[0], abilityChoices[2], abilityChoices[4] }),
            "F10 uncheck two independent abilities");
        Check(!AbilityBox("武力下限").IsEnabled && !AbilityBox("政治上限").IsEnabled && AbilityBox("智力下限").IsEnabled,
            "F10 unchecked ability bounds are inactive");
        mode.SelectedIndex = 0;
        _page.UpdateLayout();
        Check(AbilityBox("统率浮动下限").Text == "17" && AbilityBox("智力浮动上限").Text == "89" &&
            AbilityBox("智力浮动幅度").Text == "6" && AbilityBox("魅力浮动下限").Text == "0",
            "F10 retain relative settings independently when switching modes");
        mode.SelectedIndex = 1;
        _page.UpdateLayout();
        var window = Window.GetWindow(_page);
        (double originalWidth, double originalHeight) = (window.Width, window.Height);
        window.Width = 850;
        window.Height = 650;
        window.UpdateLayout();
        var visibleInputs = VisibleBoxes();
        Check(visibleInputs.Length >= 6 && abilityChoices.All(c => c.ActualWidth > 0 &&
            c.TranslatePoint(new Point(c.ActualWidth, 0), _page).X <= _page.ActualWidth + 1) && visibleInputs.All(t =>
            t.ActualWidth > 0 && t.TranslatePoint(new Point(t.ActualWidth, 0), _page).X <= _page.ActualWidth + 1),
            "F10 ability choices and inputs fit narrow window");
        capture("-ability-narrow");
        window.Width = originalWidth;
        window.Height = originalHeight;
        window.UpdateLayout();
        Click(advanced[2]);
        _page.UpdateLayout();
        Check(!mode.IsVisible && Program.Descendants<ComboBox>(random).Single(c => c.IsVisible).Items.Count == 3,
            "F10 three trait modes, one advanced panel");
        Click(advanced[0]);
        _page.UpdateLayout();
        Check(mode.IsVisible && mode.SelectedIndex == 1 && AbilityBox("统率下限").Text == "80" &&
            AbilityBox("智力下限").Text == "45" && AbilityBox("智力上限").Text == "52" &&
            abilityChoices[1].IsChecked == false && abilityChoices[3].IsChecked == false, "F10 retain advanced values and selections");
        var selectedAbilities = abilityChoices.Where(c => c.IsChecked == true).ToArray();
        var otherOptions = options.Where(c => !Equals(c.Content, "能力") && c.IsChecked == true).ToArray();
        foreach (var choice in selectedAbilities.Concat(otherOptions)) Toggle(choice);
        feedback.Text = "";
        Click(start);
        Check(options.Single(c => Equals(c.Content, "能力")).IsChecked == true && _reads == 0 && _writes == 0 &&
            feedback.Text.Contains("选择"), "F10 checked ability card with no selected subitems blocks empty randomization");
        foreach (var choice in selectedAbilities.Concat(otherOptions)) Toggle(choice);
        Click(start);
        Wait(() => start.IsEnabled);
        Check(_reads == 1 && _writes == 0 && feedback.Text.Contains("合成读取失败"), "F10 prepare failure, no submission");
        Click(advanced[0]);
        _page.UpdateLayout();
        RandomScope(capture, history, custom, Toggle);
    }

    private void Relationships()
    {
        Program.Descendants<Expander>(_page).Single(e => Equals(e.Header, "人物关系")).IsExpanded = true;
        WaitForCard(Field<DataGrid>("report"), true);
        var read = Button("读取当前关系表");
        var write = Button("随机补满亲爱和厌恶");
        var report = Field<DataGrid>("report");
        var slider = Field<Slider>("distance");
        var result = Field<TextBlock>("result");
        var search = Field<TextBox>("search");
        slider.Value = 50;
        Check(Field<TextBlock>("distanceLabel").Text.Contains("50"), "distance 50");
        slider.Value = 51;
        Check(Field<TextBlock>("distanceLabel").Text == "无限制", "distance 51");
        Click(read);
        if (scenario is 2 or 3 or 4 or 14)
        {
            Check(!read.IsEnabled && !write.IsEnabled && !slider.IsEnabled && !Button("开始随机").IsEnabled, "pending controls");
            if (scenario == 2) { Click(read); Click(write); }
            if (scenario == 3) search.Text = "甲";
            if (scenario == 4) _source = "B";
            if (scenario == 14) { _page.Visibility = Visibility.Hidden; _page.Visibility = Visibility.Visible; }
            _gate.SetResult();
        }
        Wait(() => read.IsEnabled);
        Check(_reads == 1 && _writes == 0 && write.IsEnabled && slider.IsEnabled, "duplicate or stuck");
        if (scenario is 3 or 4 or 6 or 14)
        {
            Check(report.Items.Count == 0 && string.IsNullOrEmpty(result.Text), "stale or canceled result");
            return;
        }
        if (scenario == 5)
        {
            Check(result.Text.Contains("合成错误"), "failure missing");
            Click(read);
            Wait(() => read.IsEnabled);
            Check(_reads == 2, "retry");
        }
        Check(result.Text == "合成完成" && report.Items.Count == 2 &&
            (string)Nested("RelationshipReportRow").GetProperty("Name")!.GetValue(report.Items[0])! == "乙",
            "report sorting");
        if (scenario == 2)
        {
            search.Text = " 甲 ";
            Check(report.Items.Count == 1 && Field<TextBlock>("count").Text == "共 1 人", "relationship filter");
        }
    }

    private void Records()
    {
        var list = Field<ListBox>("records");
        var search = Field<TextBox>("search");
        var save = Field<Button>("save");
        var refresh = Button("重新读取");
        var status = Field<TextBlock>("status");
        Wait(() => _reads > 0);
        if (scenario == 11)
        {
            search.Text = "样例";
            _gate.SetResult();
            Wait(() => refresh.IsEnabled);
            Check(list.Items.Count == 0 && !save.IsEnabled, "stale records");
            Click(refresh);
            Wait(() => refresh.IsEnabled);
            Check(_reads == 2 && list.Items.Count == 1 && save.IsEnabled, "reload filtered");
            return;
        }
        Wait(() => refresh.IsEnabled);
        Check(list.Items.Count == 1 && list.SelectedIndex == 0, "missing record");
        if (scenario == 7)
            Check(!save.IsEnabled && status.Text.Contains("查看"), "readonly");
        else
            Check(save.IsEnabled, "expected editable");
        if (scenario == 8) { search.Text = "无匹配"; Check(list.SelectedIndex == -1 && !save.IsEnabled, "selection"); }
        if (scenario == 10)
        {
            list.ItemsSource = List("LiveRecordRow", Record("替换"));
            list.SelectedIndex = 0;
        }
        if (scenario is 9 or 15 or 16)
        {
            var input = Program.Descendants<TextBox>(Field<StackPanel>("fields")).Single();
            input.Text = scenario == 15 ? "101" : "26";
            Click(save);
            if (scenario == 15)
            {
                Check(_writes == 0 && status.Text.Contains("100") && input.Text == "101", "invalid value");
                return;
            }
            Check(!save.IsEnabled && _writes == 1, "commit not gated");
            Click(save);
            if (scenario == 16) search.Text = "无匹配";
            _gate.SetResult();
            Wait(() => refresh.IsEnabled);
            if (scenario == 16)
            {
                Check(_writes == 1 && !status.Text.Contains("回读") && list.Items.Count == 0, "stale commit");
                return;
            }
            Check(_writes == 1 && status.Text.Contains("回读") &&
                (string)Nested("LiveRecordRow").GetProperty("Name")!.GetValue(list.SelectedItem)! == "回读",
                "wrong commit or returned row");
            return;
        }
        Click(save);
        Check(_writes == 0 && _reads == 1, "invalid record submitted");
    }

    private void Officers()
    {
        var choices = Field<ComboBox>("processes");
        var load = Button("读取战局");
        var status = Field<TextBlock>("status");
        if (scenario is 17 or 18)
        {
            var refresh = Button("刷新进程");
            if (scenario == 18)
            {
                Check(choices.Items.Count == 2, "missing initial sources");
                choices.SelectedIndex = 0;
                Click(refresh);
            }
            Check(choices.Items.Count == 0 && choices.SelectedIndex == -1 &&
                status.Text.Contains("合成探测失败"), "probe failure retains selection or hides error");
            Click(load);
            Check(_reads == 0, "invalid source submitted");
            Click(refresh);
            Check(choices.Items.Count == (scenario == 17 ? 2 : 0) && choices.SelectedIndex == -1 &&
                !status.Text.Contains("合成探测失败"), "retry did not reset source");
            Click(load);
            Check(_reads == 0 && status.Text.Contains("选择"), "empty source submitted after retry");
            return;
        }
        Check(choices.Items.Count == 2 && choices.SelectedIndex == -1, "unexpected source");
        if (scenario == 12)
        {
            Click(load);
            Check(_reads == 0 && status.Text.Contains("选择"), "empty source");
            return;
        }
        choices.SelectedIndex = 0;
        Click(load);
        Click(load);
        choices.SelectedIndex = 1;
        choices.SelectedIndex = 0;
        _gate.SetResult();
        Wait(() => load.IsEnabled);
        Check(_reads == 1 && !status.Text.Contains("合成错误") && Field<ListBox>("people").Items.Count == 0,
            "stale source error or duplicate load");
    }

    private void Exercise(string evidence, string id)
    {
        _page = Create();
        var title = new TextBlock { Margin = new Thickness(8), Text = id };
        DockPanel.SetDock(title, Dock.Top);
        var panel = new DockPanel { Background = System.Windows.Media.Brushes.White };
        panel.Children.Add(title);
        panel.Children.Add(_page);
        var window = new Window { Content = panel, Width = 1080, Height = 780, ShowActivated = false };
        void Capture(string suffix)
        {
            title.Text = $"{id} · 合成会话 · 读取 {_reads} · 提交 {_writes}";
            if (scenario == 19)
            {
                var settled = Stopwatch.StartNew();
                Wait(() => settled.ElapsedMilliseconds >= 350);
                panel.UpdateLayout();
            }
            EffectCases.Capture(panel, Path.Combine(evidence, id + suffix + ".png"));
        }
        try
        {
            window.Show();
            Wait(() => _page.IsLoaded && _page.IsVisible);
            if (scenario == 19) RandomOfficers(Capture);
            else if (scenario <= 6 || scenario == 14) Relationships();
            else if (scenario is <= 11 or 15 or 16) Records();
            else Officers();
            Capture("");
            Console.WriteLine("PASS " + title.Text);
        }
        catch
        {
            try { Capture("-FAIL"); } catch (Exception e) { Console.Error.WriteLine(e.Message); }
            throw;
        }
        finally { _gate.TrySetResult(); window.Close(); }
    }
}
