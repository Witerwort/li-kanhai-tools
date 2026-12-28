using LiKanhaiTools.Native.Commands;
using LiKanhaiTools.Native.Compatibility;
using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Interaction;

namespace LiKanhaiTools;

// The desktop composition root. A window owns a service set, each editor owns its state.
internal sealed record DesktopServices(IShellSettings Settings, ISettingsUseCase<SettingsInspection, ApplySettings> Game,
    IRegionStore Regions, IFormationStore Formations, ITacticStore Tactics, ILiveSession<LiKanhaiTools.Native.Game.NativeGameReader> Live, Func<IMapSession> Map, Func<RecordViewModel> Records, Func<IRecordActions> Actions,
    ModelConnectionService ModelConnections)
{
    internal static KarmaSession CreateKarma() => new();
    internal static BattlefieldRebirthSession CreateRebirth() => new(Path.Combine(AppContext.BaseDirectory, "data", "battlefield-rebirth"));
    internal static IFormationStore CreateFormations() => new FormationStore();
    internal static ITacticStore CreateTactics() => new TacticStore();
    internal static IRegionStore CreateRegions() => new RegionWorkspace();
    internal static ILiveSession<LiKanhaiTools.Native.Game.NativeGameReader> CreateLive() => new LiveSession();
    internal static ILiveSession<LiKanhaiTools.Native.Game.NativeGameReader> CreateHelperLive() => new LiveSession(allowWithoutBattle: true);


    internal static (RosterPage.Choice[] Personalities, RosterPage.Choice[] Tactics, RosterPage.Choice[] Policies,
        IReadOnlyDictionary<int, TStyle> Styles) ReadLiveChoices<TStyle>(string executable, Func<byte, TStyle> style, TStyle customStyle) =>
        LiveResources.Read<RosterPage.Choice, TStyle>(LiveRules.SharedPath(executable), (id, name) => new(id, name),
            RosterPage.PolicyChoices, style, customStyle);

    internal static IBiliCommands<RecordCommand, DanmakuAction, LegacySettingsReader.BiliSettings, CommandExecution>
        CreateBili(string directory, CityCooldown cooldown, Action<string> diagnostic)
    {
        var queries = new NativeRecordQueryService(Path.Combine(directory, "features", "bili"));
        queries.Diagnostic += diagnostic;
        return new BiliCommands(new NativeCommandExecutor(cooldown), queries);
    }

    internal static IPointStore CreatePoints(string directory) => new PointStore(Path.Combine(directory, "features", "bili"));

    internal static string PointCustomOfficerPath(RosterSource source) => RosterLoader.CustomOfficerPath(source);

    internal static IMapSession CreateMap() => new MapSession();

    internal static IEnumerable<BiliAction> BiliActions(string text, DanmakuFeatures features,
        Func<RecordCommand, Task<string>> query, Func<int, DanmakuAction, Task<CommandExecution>> execute)
    {
        foreach (var action in DanmakuDispatcher.Dispatch(text, features))
        {
            if (action.Kind == DanmakuActionKind.Record)
                yield return new BiliAction(true, action.Target, async _ =>
                    (await query(action.Record ?? throw new InvalidOperationException("战绩命令缺失")), false));
            else
                yield return new BiliAction(false, action.Target, async pid =>
                {
                    var outcome = await execute(pid ?? throw new InvalidOperationException("未选择游戏进程"), action);
                    return (outcome.Text, outcome.ResourceWritten);
                });
        }
    }

    internal Task<string> SaveCustomTraits28Async(SettingsDraft draft, PatchService.FeatureState expected,
        GateState previousGate, bool enabled) => Task.Run(() =>
    {
        if (expected.CustomTraits28.HasValue)
            return ApplySettings.ApplyCombination28(draft.Root, draft.Exe, expected, previousGate, enabled, draft.Gate, draft.Tooltip, observerSave: draft.ObserverSave, alliance: RequestedAlliance(expected, draft), allianceOptions: draft.AllianceOptions, legion: draft.Legion);
        if (expected.IsVersion28) throw new InvalidDataException(expected.CustomTraitsIssue);
        Settings.SaveCustomTraitsPreference(draft.Exe, enabled);
        return "开关已保存，当前版本沿用游戏原有功能。";
    });

    private static bool? RequestedAlliance(PatchService.FeatureState previous, SettingsDraft draft) =>
        previous.AllianceUpgrade && draft.Alliance && draft.AllianceOptions == previous.AllianceOptions
            ? null : draft.Alliance;

    internal static Task<string> SaveObserverAsync(SettingsDraft draft, PatchService.FeatureState previous) =>
        Task.Run(() =>
        {
            bool legionChanged = draft.Legion != previous.Legion;
            bool legionMigrationOnly = previous.LegionNeedsMigration && !legionChanged &&
                draft.ObserverSave == previous.ObserverSave && draft.Alliance == previous.Alliance &&
                (!draft.Alliance || draft.AllianceOptions == previous.AllianceOptions);
            if (legionChanged || legionMigrationOnly)
            {
                PatchService.SaveLegionOnly(draft.Exe, previous, draft.Legion);
                if (legionMigrationOnly)
                    return "已升级军团叛乱并保留当前设置，重启游戏生效。";
                if (draft.Legion.Observe != previous.Legion.Observe)
                    return draft.Legion.Observe ? "已启用军团叛乱现场观测，重启游戏生效。" :
                        "已关闭军团叛乱现场观测，重启游戏生效。";
                return draft.Legion.Enabled ? "军团叛乱与存档兼容已保存，重启游戏生效。" :
                    draft.Legion.KeepSaveHistory ? "仅保留军团叛乱存档兼容，重启游戏生效。" :
                    "军团叛乱与存档兼容均已关闭。重启并重新保存游戏后，叛乱历史可能丢失。";
            }
            bool? requested = draft.ObserverSave == previous.ObserverSave
                ? draft.Alliance : RequestedAlliance(previous, draft);
            PatchService.SaveChecked(draft.Exe, previous.Hook, previous.Yangping, previous.Heart, previous.Policy,
                previous.Gate, previous.Tooltip, previous.Effects, null, previous.Bindings, previous.Bindings,
                draft.ObserverSave, previous, requested, draft.AllianceOptions, draft.Legion);
            if (draft.Alliance != previous.Alliance)
                return draft.Alliance ? "已开启败军归途，重启游戏后生效。" : "已关闭败军归途，已有武将和兵力保留。";
            if (requested == true && previous.AllianceRelocation)
                return "已升级败军归途并保存五项设置，重启游戏后生效。";
            if (requested == true && previous.AllianceUpgrade)
                return "已升级为败军归途，五项设置已保存，重启游戏后生效。";
            if (draft.Alliance && draft.AllianceOptions != previous.AllianceOptions)
                return "败军归途高级设置已保存，重启游戏生效。";
            return draft.ObserverSave ? "已开启自动操控保存，重启游戏后生效。" : "已关闭自动操控保存。";
        });

    internal static Task<string> RepairGateAsync(string exe, PatchService.FeatureState expected) =>
        Task.Run(() => PatchService.RepairGate(exe, expected));


    internal static void LaunchGame(string root, string exe) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe)
        {
            WorkingDirectory = root,
            UseShellExecute = true
        });

    internal static (int[] Initial, int[] Maximum) ReadCapacity(string path)
    {
        var value = PolicyCapacity.Load(path);
        return (value.Initial, value.Maximum);
    }

    internal static (int[] Initial, int[] Maximum) BuiltInCapacity()
    {
        var value = new PolicyCapacity();
        return (value.Initial, value.Maximum);
    }

    internal static void WriteCapacity(string path, int[] initial, int[] maximum) =>
        PolicyCapacity.Save(path, new PolicyCapacity { Initial = initial, Maximum = maximum });

    internal static RecordViewModel CreateRecords()
    {
        var workspace = new RecordWorkspace();
        return new(new RecordSummaryReader(), workspace.TablesAsync, workspace.PageAsync, RecordWorkspace.Revision);
    }

    internal static IRecordActions CreateActions() => new RecordWorkspace();

    internal static SettingsAvailability DescribeSettings(SettingsInspection state) => new()
    {
        HasExe = state.HasExe,
        SupportsEffects = state.Executable.SupportsEffects,
        Detail = state.Executable.Detail,
        GateKnown = state.Gates != GateState.Unknown,
        GateData = state.Gates == GateState.Enabled,
        GateExe = state.Executable.Gate,
        GateDescription = GateService.Describe(state.Gates),
        TradeSupported = state.Trade.Supported,
        TradeMessage = state.Trade.Message,
        BattleIssue = state.BattleFeatureIssue,
        BattlefieldIssue = state.BattlefieldIssue,
        SavedBattlefield = state.IsBattlefieldEnabled,
        AdjacencyIssue = state.AdjacencyIssue,
        Installed = state.IsInstalled,
        HasSavedHearts = state.HasSavedHearts,
        Mufu = state.IsMufuEnabled,
        PreviousTooltip = state.Executable.Tooltip,
        Hook = state.IsMonitorEnabled,
        PreviousHook = state.Executable.Hook,
        Yangping = state.IsYangpingEnabled,
        PreviousYangping = state.Executable.Yangping,
        Heart = state.IsHeartEnabled,
        PreviousHeart = state.Executable.Heart,
        Policy = state.IsPolicyEnabled,
        PreviousPolicy = state.Executable.Policy,
        MufuStatus = state.MufuStatus
    };

    internal static Task<string> ApplyEffectsOnlyAsync(SettingsDraft input, PatchService.FeatureState previous,
        PersonalityEffectReferences? sources) => Task.Run(() => ApplySettings.ApplyEffectsOnly(input.Root,
            input.Exe, previous, input.Bindings, input.OfficerSelection, sources));

    internal Task<string> ApplyGameSettings(SettingsDraft input, CityAdjacencyLauncher.LinkState? adjacency,
        PatchService.FeatureState previous, GateState gate, PersonalityEffectReferences? sources = null,
        bool preferenceChanged = false, bool? cityShuffle = null)
    {
        var effects = SettingsMessages.Flags(input.Bindings, input.OfficerSelection);
        return Game.ApplyAsync(new ApplySettings
        {
            Root = input.Root, Exe = input.Exe, PreviousAdjacency = adjacency, PreviousExe = previous,
            RequestedBindings = input.Bindings, EffectSources = sources, PreviousGate = gate, Weights = input.Weights, Effects = effects, FakeNewsPoints = input.Curve,
            TradePriority = input.TradePriority, ManageTradePriority = input.ManageTradePriority,
            Adjacency = input.Adjacency, Hook = input.Hook, Yangping = input.Yangping,
            Heart = input.Heart, Policy = input.Policy, Gate = input.Gate, FakeNews = input.FakeNews,
            SpeedFour = input.SpeedFour, DamageRepair = input.DamageRepair,
            CustomSuccession = input.CustomSuccession, BattlefieldAI = input.BattlefieldAI,
            GateGarrison = input.GateGarrison, Mufu = input.Mufu, Tooltip = input.Tooltip, ObserverSave = input.ObserverSave, Alliance = input.Alliance,
            AllianceOptions = input.AllianceOptions, CustomTraits28 = input.CustomTraits28, Legion = input.Legion,
            CityShuffle = cityShuffle,
            SavePreference = preferenceChanged && !previous.IsVersion28
                ? () => Settings.SaveCustomTraitsPreference(input.Exe, input.CustomTraits28 == true) : null
        });
    }

    internal static async Task<ShellUpdate?> CheckForUpdateAsync()
    {
        var release = await UpdateService.CheckAsync();
        if (release is null) return null;
        return new ShellUpdate(release.Version, UpdatePreferences.Load().Ignores(release),
            () => UpdatePreferences.Ignore(release),
            (progress, token) => UpdateService.PrepareAsync(release, progress, token),
            job => UpdateService.MarkCompleted(AppContext.BaseDirectory, Path.GetDirectoryName(job)!));
    }

    internal static bool GameRunning()
    {
        var processes = System.Diagnostics.Process.GetProcesses();
        try
        {
            return ShellViewModel.GameRunning(processes.Select(process => process.ProcessName));
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    internal static void StartUpdateHelper(string job) => UpdateService.StartHelper(job);

    internal static ICommentaryAudioPlayer CreateAudioPlayer() => new MemoryAudioPlayer();

    internal static (CommentarySession Session, CommentaryViewModel ViewModel) CreateCommentary(
        string directory, ModelConnectionService models, ICommentarySubtitleSink? subtitleSink = null)
    {
        var store = new CommentarySettingsStore(directory);
        var viewModel = new CommentaryViewModel(store);
        var session = new CommentarySession(models, new MemoryAudioPlayer(), subtitleSink,
            liveFeed: new LiveCommentaryBridge());
        return (session, viewModel);
    }

    public static DesktopServices Create(string directory)
    {
        var settings = new ShellSettings(directory);
        return new(settings, new SettingsUseCase<SettingsInspection, ApplySettings>(settings,
            SettingsInspection.Read, request => request.Execute(), request => request.Exe), CreateRegions(),
            CreateFormations(), CreateTactics(), CreateLive(), CreateMap,
            CreateRecords, CreateActions,
            new ModelConnectionService(new ModelProfileStore(directory), new ModelKeyProtector(), new ModelCatalogClient(), new VoiceSynthesisClient()));
    }
}
