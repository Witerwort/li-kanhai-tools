using LiKanhaiTools;
using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Interaction;

int count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    count++;
}

if (args.Any(arg => arg.StartsWith("--danmaku-points", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--danmaku-points", var output]) { Environment.ExitCode = 2; return; }
    await DanmakuPointsContracts.RunAsync(output, Check);
    await BiliDecisionContracts.Run(Check);
    await BiliPageContracts.Run(Check);
    Console.WriteLine($"PASS danmaku-points and Bili regression {count} checks");
    return;
}
if (args is ["--battlefield-rebirth"])
{
    BattlefieldRebirthContracts.Run(Check);
    Console.WriteLine($"PASS battlefield-rebirth {count} checks");
    return;
}
if (args is ["--battlefield-rebirth-store"])
{
    await BattlefieldRebirthContracts.RunStoreAsync(Check);
    Console.WriteLine($"PASS battlefield-rebirth-store {count} checks");
    return;
}
if (args is ["--helper-106"])
{
    Helper106Contracts.Run(Check);
    Console.WriteLine($"PASS helper-106 {count} checks");
    return;
}
if (args is ["--helper-106-native"])
{
    Helper106Contracts.RunNative(Check);
    Console.WriteLine($"PASS helper-106 native {count} checks");
    return;
}
if (args is ["--city-shuffle-rollback"])
{
    ExtraFlowContracts.RunCityShuffleRollback(Check);
    Console.WriteLine($"PASS city-shuffle rollback {count} checks");
    return;
}
if (args is ["--city-shuffle-lock-wire", var lockWireMode])
{
    ExtraFlowContracts.CaptureCityShuffleLockWire(lockWireMode, Console.OpenStandardOutput(), Check);
    return;
}

if (args is ["--city-shuffle-protocol"])
{
    ExtraFlowContracts.RunCityShuffleProtocol(Check);
    Console.WriteLine($"PASS city-shuffle protocol {count} checks");
    return;
}
if (args is ["--city-shuffle-live-preview"])
{
    CityShuffleLivePreviewContracts.Run(Check);
    Console.WriteLine($"PASS city-shuffle live-preview {count} checks");
    return;
}
if (args is ["--city-shuffle-reconnect"])
{
    ExtraFlowContracts.RunCityShuffleReconnect(Check);
    Console.WriteLine($"PASS city-shuffle reconnect {count} checks");
    return;
}
if (args is ["--city-shuffle-components", var assetDirectory, var previousCore])
{
    ExtraFlowContracts.RunCityShuffleComponents(assetDirectory, previousCore, Check);
    Console.WriteLine($"PASS city-shuffle components {count} checks");
    return;
}
if (args is ["--battle-traits"])
{
    SettingsMessageContracts.Run(Check);
    EffectBindingContracts.Run(Check);
    Console.WriteLine($"PASS battle-traits editor {count} checks");
    return;
}
if (args is ["--battle-trait-image" or "--battle-trait-pair"] && Console.IsInputRedirected)
{
    BattleTraitContracts.VerifyImage(Check, Console.OpenStandardInput(), args[0] == "--battle-trait-pair");
    Console.WriteLine($"PASS battle-trait image {count} checks");
    return;
}
if (args is ["--local-patch-recovery", var recovery27, var recovery28, var recoveryChecks])
{
    LocalPatchRecoveryContracts.Run(recovery27, recovery28, recoveryChecks, Check);
    Console.WriteLine($"PASS local-patch-recovery {count} checks");
    return;
}

if (args is ["--legion-rebellion", var legion27, var legion28])
{
    LegionContracts.Run(legion27, legion28, Check);
    Console.WriteLine($"PASS legion-rebellion {count} checks");
    return;
}

if (args is ["--legion-history", var history27, var history28])
{
    LegionContracts.RunHistory(history27, history28, Check);
    Console.WriteLine($"PASS legion-history {count} checks");
    return;
}

if (args is ["--legion-observation", var observation27, var observation28])
{
    LegionContracts.RunObservation(observation27, observation28, Check);
    Console.WriteLine($"PASS legion-observation {count} checks");
    return;
}

if (args is ["--legion-relations"])
{
    LegionContracts.RunRelations(Check);
    Console.WriteLine($"PASS legion-relations {count} checks");
    return;
}

if (args is ["--legion-migration", var migration27])
{
    LegionContracts.RunGameplayMigration(migration27, Check);
    Console.WriteLine($"PASS legion-migration {count} checks");
    return;
}

if (args is ["--legion-sparse-migration", var sparseMigration27])
{
    LegionContracts.RunSparseMigration(sparseMigration27, Check);
    Console.WriteLine($"PASS legion-sparse-migration {count} checks");
    return;
}

if (args is ["--legion-reload-migration", var reloadMigration27, var reloadMigration28])
{
    LegionContracts.RunReloadMigration(reloadMigration27, reloadMigration28, Check);
    Console.WriteLine($"PASS legion-reload-migration {count} checks");
    return;
}

if (args is ["--legion-trial-migration", var trialMigration27, var trialMigration28])
{
    LegionContracts.RunTrialMigration(trialMigration27, trialMigration28, Check);
    Console.WriteLine($"PASS legion-trial-migration {count} checks");
    return;
}

if (args is ["--legion-trial-live-migration", var trialLive27, var trialLive28])
{
    LegionContracts.RunTrialLiveMigration(trialLive27, trialLive28, Check);
    Console.WriteLine($"PASS legion-trial-live-migration {count} checks");
    return;
}

if (args is ["--legion-unit73-migration", var unit27, var unit28])
{
    LegionContracts.RunUnit73Migration(unit27, unit28, Check);
    Console.WriteLine($"PASS legion-unit73-migration {count} checks");
    return;
}

if (args is ["--legion-territory-color-migration", var territory27, var territory28])
{
    LegionContracts.RunTerritoryColorMigration(territory27, territory28, Check);
    Console.WriteLine($"PASS legion-territory-color-migration {count} checks");
    return;
}

if (args is ["--legion-load-sync-migration", var sync27, var sync28])
{
    LegionContracts.RunLoadSyncMigration(sync27, sync28, Check);
    Console.WriteLine($"PASS legion-load-sync-migration {count} checks");
    return;
}

if (args is ["--legion-founding-log-migration", var log27, var log28])
{
    LegionContracts.RunFoundingLogMigration(log27, log28, Check);
    Console.WriteLine($"PASS legion-founding-log-migration {count} checks");
    return;
}

if (args is ["--legion-founding-notice-migration", var notice27, var notice28])
{
    LegionContracts.RunFoundingNoticeMigration(notice27, notice28, Check);
    Console.WriteLine($"PASS legion-founding-notice-migration {count} checks");
    return;
}

if (args is ["--legion-native-foundation-migration", var founding27, var founding28])
{
    LegionContracts.RunNativeFoundationMigration(founding27, founding28, Check);
    Console.WriteLine($"PASS legion-native-foundation-migration {count} checks");
    return;
}

if (args is ["--legion-regions-migration", var regions27, var regions28])
{
    LegionContracts.RunRegionsMigration(regions27, regions28, Check);
    Console.WriteLine($"PASS legion-regions-migration {count} checks");
    return;
}

if (args is ["--legion-orders-migration", var orders27, var orders28])
{
    LegionContracts.RunOrdersMigration(orders27, orders28, Check);
    Console.WriteLine($"PASS legion-orders-migration {count} checks");
    return;
}

if (args is ["--alliance-home-session"])
{
    AllianceNativeContracts.ChangeSession(Check);
    Console.WriteLine($"PASS alliance-home-session {count} checks");
    return;
}
if (args.Any(arg => arg.StartsWith("--alliance-diagnostics", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--alliance-diagnostics"] || !Console.IsInputRedirected) { Environment.ExitCode = 2; return; }
    AllianceNativeContracts.Diagnostics(Check, Console.OpenStandardInput());
    Console.WriteLine($"PASS alliance-diagnostics {count} checks");
    return;
}
if (args is ["--alliance-compat", var path27, var path28] && Console.IsInputRedirected)
{
    AllianceNativeContracts.VerifyCompatibility(Check, Console.OpenStandardInput(), path27, path28);
    Console.WriteLine($"PASS alliance-compat {count} checks");
    return;
}

if (args.Any(arg => arg.StartsWith("--alliance-native", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--alliance-native"] || !Console.IsInputRedirected) { Environment.ExitCode = 2; return; }
    AllianceNativeContracts.Run(Check);
    AllianceNativeContracts.VerifyImages(Check, Console.OpenStandardInput());
    Console.WriteLine($"PASS alliance-native {count} checks");
    return;
}
if (args.Any(arg => arg.StartsWith("--defeated-alliance", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--defeated-alliance"]) { Environment.ExitCode = 2; return; }
    DefeatedAllianceContracts.Run(Check);
    Console.WriteLine($"PASS defeated-alliance {count} desktop contracts");
    return;
}
if (args is ["--karma"])
{
    KarmaContracts.Run(Check);
    await KarmaContracts.CaptureAsync(Check);
    Console.WriteLine($"PASS karma {count} desktop contracts");
    return;
}
if (args.Any(arg => arg.StartsWith("--record-lean", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--record-lean"]) { Environment.ExitCode = 2; return; }
    await RecordCommandContracts.Run(Check);
    RecordViewContracts.Run(Check);
    await RecordMutationContracts.Run(Check);
    await RecordReadContracts.Run(Check);
    Console.WriteLine($"PASS record-lean {count} desktop contracts");
    return;
}
if (args is ["--observer-save"])
{
    ObserverSaveContracts.Run(Check);
    Console.WriteLine($"PASS observer-save {count}");
    return;
}
if (args is ["--officer-random"])
{
    await LivePageContracts.RandomOfficersAsync(Check);
    Console.WriteLine($"PASS officer-random {count}");
    return;
}
if (args is ["--custom-traits-28"] or ["--custom-traits-28", _])
{
    SettingsContracts.CustomTraits28(Check, args.Length == 2 ? args[1] : null);
    Console.WriteLine($"PASS custom-traits-28 {count}");
    return;
}
if (args is ["--gate-launch"])
{
    SettingsContracts.GateLaunch(Check);
    Console.WriteLine($"PASS gate-launch {count}");
    return;
}
if (args is ["--officer-delete"])
{
    OfficerDeleteContracts.Run(Check);
    Console.WriteLine($"PASS officer-delete {count}");
    return;
}
if (args is ["--trait-load-27"])
{
    TraitDeleteContracts.Load27(Check);
    Console.WriteLine($"PASS trait-load-27 {count}");
    return;
}
if (args is ["--trait-delete"])
{
    TraitDeleteContracts.Run(Check);
    Console.WriteLine($"PASS trait-delete {count}");
    return;
}
if (args is ["--effects-all"])
{
    EffectLayoutContracts.AllVersions(Check);
    Console.WriteLine($"PASS effects-all {count}");
    return;
}
if (args is ["--effect-layout"])
{
    EffectLayoutContracts.Run(Check);
    Console.WriteLine($"PASS effect-layout {count}");
    return;
}
if (args.Any(arg => arg.StartsWith("--user-flows-extra", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--user-flows-extra", var output])
    {
        Environment.ExitCode = 2;
        return;
    }
    try
    {
        ExtraFlowContracts.Run(output, Check);
        Console.WriteLine($"PASS user-flows-extra {count}");
    }
    catch (Exception error)
    {
        Console.Error.WriteLine(error.Message);
        Environment.ExitCode = 1;
    }
    return;
}
if (args is ["--roster-grid"])
{
    RosterGridContracts.Run(Check, true);
    return;
}
RosterGridContracts.Run(Check, false);

// F05 standalone commands. Keep expected values independent of TacticCatalog.
foreach (var (effectId, expectedState) in new (int? Id, TacticEffectState State)[]
{
    (null, new(false, false, true, false, false)),
    (0, new(false, false, false, false, false)),
    (1, new(true, false, true, true, false)),
    (5, new(true, true, true, true, true)),
    (17, new(false, true, true, false, true)),
    (19, new(true, false, true, false, false)),
    (23, new(false, true, true, false, true))
})
    Check(TacticViewModel.EffectState(effectId) == expectedState, $"F05 effect state {effectId}");
Check(TacticViewModel.DurationAfterSelection(null, 12) is null, "F05 no selection");
Check(TacticViewModel.DurationAfterSelection(0, 5) == 0, "F05 none");
Check(TacticViewModel.DurationAfterSelection(5, 0) == 6, "F05 default");
Check(TacticViewModel.DurationAfterSelection(2, 63) == 63, "F05 retain maximum");
Check(TacticViewModel.DurationAfterSelection(1, 11) == 0, "F05 clear");

await TitleContracts.Run(Check);
await OutputContracts.Run(Check);
await RecordCommandContracts.Run(Check);
RecordViewContracts.Run(Check);
await TacticSaveContracts.Run(Check);
await RecordMutationContracts.Run(Check);
await RecordReadContracts.Run(Check);
await TacticDraftContracts.Run(Check);
await ShellUpdateContracts.Run(Check);
CityLabelContracts.Run(Check);
SettingsMessageContracts.Run(Check);
EffectBindingContracts.Run(Check);
await SettingsContracts.Run(Check);
await SettingsCommandContracts.Run(Check);
await RosterSourceContracts.Run(Check);
await RosterPolicyContracts.Run(Check);
await PolicyEditorContracts.Run(Check);
await RegionMapContracts.Run(Check);
await DataServiceContracts.Run(Check);
MufuRecoveryContracts.Run(Check);
SharedDataContracts.Run(Check);
await TargetContracts.Run(Check);
ModuleBehaviorContracts.Run(Check);
await OfflineGateContracts.Run(Check);
CandidateAccessContracts.Run(Check);
await LivePageContracts.Run(Check);
await BiliPageContracts.Run(Check);
await LiveDecisionContracts.Run(Check);
GovernanceContracts.Run(Check);
OfficerRuleContracts.Run(Check);
await SessionAccessContracts.Run(Check);
await BiliDecisionContracts.Run(Check);
OfficerRelationsContracts.Run(Check);

Check(typeof(PageCatalog).Assembly.GetName().Name == "Kanhai.Domain", "C01 domain");
Check(typeof(ShellViewModel).Assembly.GetName().Name == "Kanhai.Application", "C01 application");
Check(typeof(MapEditorBundle).Assembly.GetName().Name == "Kanhai.Infrastructure", "C01 infrastructure");
Check(typeof(TacticTitleRenderer).Assembly.GetManifestResourceNames().Any(x => x.StartsWith("LiKanhaiTools.effects.")), "C01 images");
if (args.Length == 1)
{
    using var embedded = typeof(MapEditorBundle).Assembly.GetManifestResourceStream("LiKanhaiTools.MapEditor.zip")
        ?? throw new Exception("未嵌入地图包");
    using var original = File.OpenRead(args[0]);
    Check(System.Security.Cryptography.SHA256.HashData(embedded).SequenceEqual(
        System.Security.Cryptography.SHA256.HashData(original)), "C01 map bundle");
    Console.WriteLine("PASS C01 embedded map SHA-256");
}
Check(typeof(RecordWorkspace).Assembly == typeof(MapEditorBundle).Assembly, "F03 workspace must be infrastructure");
Check(typeof(MapSession).Assembly == typeof(MapEditorBundle).Assembly, "F07 session must be infrastructure");
Check(typeof(LiKanhaiTools.Native.Records.Interaction.RecordTable).Assembly == typeof(RecordSummary).Assembly,
    "F03 table must be shared contract");
Check(typeof(IShellSettings).Assembly == typeof(RecordSummary).Assembly, "settings contract");
Check(typeof(ShellSettings).Assembly == typeof(MapEditorBundle).Assembly, "settings adapter");
Check(typeof(IRegionStore).Assembly == typeof(RecordSummary).Assembly, "region contract");
Check(typeof(ITacticStore).Assembly == typeof(RecordSummary).Assembly, "tactic contract");
Check(typeof(IFormationStore).Assembly == typeof(RecordSummary).Assembly, "formation contract");
Check(!typeof(ShellViewModel).Assembly.GetReferencedAssemblies().Any(a => a.Name == "Kanhai.Infrastructure"),
    "TC-004-03 application must be independent");
var preferences = new FakePreferences();
var settingsCase = new SettingsUseCase<string, string>(preferences, (root, exe, data) => exe,
    exe => exe == "bad" ? throw new IOException("fixture") : "ok", exe => exe);
try { await settingsCase.ApplyAsync("bad"); throw new Exception("save failure ignored"); }
catch (IOException) { }
Check(preferences.Last is null, "failed settings must not sync legacy");
Check((await settingsCase.ApplyAsync("game")).Contains("warning") && preferences.Last == "game",
    "settings sync warning preserved");
Check(typeof(BiliCommands).GetInterfaces().Any(i => i.Assembly == typeof(RecordSummary).Assembly),
    "F02 commands require an injected contract");
var roster = new RosterListViewModel<SampleOfficer>(row => row.Id, row => row.Label);
SampleOfficer[] names = [new(9, "0009  栗子"), new(2, "0002  栗子"), new(5, "0005  ABC")];
roster.Officers(names, " 栗子 ", 2);
Check(roster.Selected == names[1] && roster.Rows.SequenceEqual(names.Take(2)), "F09 same names, input order");
roster.Officers(names, "0009", 2);
Check(roster.Rows.Count == 1 && roster.Selected is null, "F09 hidden selection");
roster.Officers(names, null, null);
Check(roster.Selected == names[0] && roster.Rows.Count == 3, "F09 null");
roster.Officers(names, "abc", null);
Check(roster.Selected == names[2], "F09 case");
roster.Traits(names, "missing", 2, 9, null);
Check(roster.Rows.Count == 1 && roster.Selected == names[0], "F08 draft remains visible");
roster.Traits(names, "missing", 2, null, null);
Check(roster.Selected is null && roster.Rows.Count == 0, "F08 empty");
var draftSession = new EditorSession<int>();
draftSession.Load(1);
draftSession.Change(2);
var held = new TaskCompletionSource<int>();
var save = draftSession.SaveAsync(_ => held.Task);
bool rejected = false;
try { await draftSession.SaveAsync(x => Task.FromResult(x)); }
catch (InvalidOperationException) { rejected = true; }
Check(rejected && draftSession.IsBusy, "TC-005-02 repeated save blocked");
held.SetCanceled();
try { await save; } catch (OperationCanceledException) { }
Check(!draftSession.IsBusy && draftSession.IsDirty && draftSession.CanUndo && draftSession.Current == 2,
    "TC-005-02 cancellation preserves history");
var grid = new RecordTableViewModel(true);
var cells = Enumerable.Range(0, 51).Select(i => new RecordRow { Texts = [$"R{i:D2}"] }).ToArray();
var pageData = new RecordTable(["Name"], [new RecordFilterSpec(0, RecordFilterKind.Text, "Name")], cells);
Check(!grid.Load(pageData, true) && grid.Active.SequenceEqual([0]), "F03 first load");
grid.Pages.PageSize = 50;
grid.Sort(0);
grid.Sort(0);
Check(grid.Rows().First() == cells[50] && grid.ShowPager, "F03 sort before page");
grid.Pages.Move(1);
Check(grid.Rows(false).Single() == cells[0], "F03 last page");
grid.Filters.SetText(0, "R21");
Check(grid.Rows().Single() == cells[21] && grid.Pages.Page == 0, "F03 reset after filter");
Check(grid.Load(pageData, true) && grid.Rows(false).Single() == cells[21], "F03 preserve");
grid.RemoveFilter(0);
Check(grid.Active.Count == 0 && grid.Rows().Count == 50, "F03 removed filter no longer active");
grid.Clear();
Check(grid.Rows().Count == 0 && grid.Pages.Total == 0, "F03 clear");
var choices = new RelationSelection([0, 2, 2], 2, false);
Check(choices.Snapshot().SequenceEqual([2]) && !choices.Matches(0, "无", ""), "F09 dedup and zero");
Check(choices.Matches(9, "栗子", "0009") && choices.TrySet(9, true) && !choices.TrySet(8, true),
    "F09 capacity and number search");
Check(choices.TrySet(2, false) && choices.TrySet(8, true) && choices.Snapshot().SequenceEqual([9, 8]),
    "F09 remove then add");
Check(new RelationSelection([], 1, true).TrySet(0, true), "F09 allow zero");
var live = new LiveListViewModel<SampleOfficer>(row => row.Id);
live.Officers(names, " 洛阳 ", 2, 9, row => (row.Id == 2 ? 7 : 8, row.Label, "洛阳"));
Check(live.Rows.SequenceEqual([names[1]]) && live.Selected is null, "F11 city and status");
live.Records(names, "栗子", 5, row => row.Label);
Check(live.Selected == names[0], "F11 fallback for records");
Check(RelationshipReport.Matches("ABC", " abc ") && RelationshipReport.Distance(50) == 50 &&
    RelationshipReport.Distance(51) is null, "F10 distance threshold and filter");
var queue = new CommandQueue(1);
var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var running = queue.RunAsync(() => true, () => release.Task);
bool sameProcess = true;
var waiting = queue.RunAsync(() => sameProcess, () => throw new Exception("stale command"));
Check(await queue.RunAsync(() => true, () => Task.CompletedTask) == CommandQueue.Outcome.Full, "F02 full");
sameProcess = false;
release.SetResult();
Check(await running == CommandQueue.Outcome.Completed && await waiting == CommandQueue.Outcome.Stale, "F02 stale");
var heldCommand = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var active = queue.RunAsync(() => true, () => heldCommand.Task);
var skipped = queue.RunAsync(() => true, () => throw new Exception("executed after close"));
var drained = queue.StopAsync();
Check(!drained.IsCompleted, "F02 wait for active command");
heldCommand.SetResult();
await drained;
Check(await active == CommandQueue.Outcome.Completed && await skipped == CommandQueue.Outcome.Closed,
    "F02 pending command skipped after shutdown");
Check(await queue.RunAsync(() => true, () => Task.CompletedTask) == CommandQueue.Outcome.Closed, "F02 closed");
var mapSession = new FakeMapSession();
var map = new MapViewModel(mapSession);
MapChannel? activeChannel = null;
string status = "";
Task OpenMap() => map.OpenAsync("test", value => status = value, action => action(), (_, _, channel) =>
{
    activeChannel = channel;
    return Task.CompletedTask;
});
await OpenMap();
var oldExit = mapSession.Exit!;
var oldChannel = activeChannel!;
map.Stop();
await OpenMap();
oldExit();
Check(!oldChannel.Accepts("http://127.0.0.1:9999/") && activeChannel!.Accepts("http://127.0.0.1:9999/"),
    "F07 stale exit isolated");
activeChannel!.Receive("MAP_SAVE_BEGIN");
await OpenMap();
Check(!map.CanReload && mapSession.Starts == 2, "F07 reload blocked during save");
mapSession.Exit!();
Check(map.CanReload && status.Contains("保存进程异常退出"), "F07 preserve failure notice");
Check(SettingsGuard.RefreshTraits(true, true, false) && SettingsGuard.RefreshTraits(true, false, true) &&
    !SettingsGuard.RefreshTraits(false, true, true), "F01 switch round trip");
Check(!SettingsGuard.HasConflict(false, () => throw new Exception(), () => true) &&
    SettingsGuard.HasConflict(true, () => true, () => true), "F01 protect pending edits");
Check(SettingsGuard.ManageTrade(false, true) && !SettingsGuard.ManageTrade(false, false), "F01 unsupported trade");
var capacity = new CapacityViewModel();
for (int i = 0; i < 30; i++)
{
    capacity.Update(0, i, "3");
    capacity.Update(1, i, "7");
}
Check(capacity.Update(0, 1, int.MaxValue.ToString()) == "—", "F01 reject before sum");
try { capacity.Snapshot(); throw new Exception("invalid snapshot"); } catch (ArgumentException) { }
Check(capacity.Update(0, 1, "4") == "16" && capacity.Snapshot().Initial[1] == 4, "F01 valid after correction");
capacity.Update(1, 1, "2");
try { capacity.Snapshot(); throw new Exception("inverted limits"); } catch (ArgumentException) { }
var shell = new ShellViewModel();
foreach (var busy in new[] { new CloseState(Saving: true), new CloseState(EditorBusy: true),
    new CloseState(Closing: true), new CloseState(MapBusy: true), new CloseState(RegionBusy: true) })
    Check(!shell.CanStartClose(busy, () => throw new Exception("unexpected prompt")), "busy before prompts");
Check(!shell.CanStartClose(default, () => false, () => throw new Exception("second prompt")) &&
    draftSession.Current == 2 && draftSession.CanUndo && draftSession.IsDirty, "TC-005-02 close canceled");
Check(shell.CanStartClose(default, () => !shell.CanStartClose(default)), "nested close blocked");
Check(shell.CanStartClose(default, () => true), "close retry");

var changes = new HashSet<string?>();
shell.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
shell.Navigate(2);
Check(shell.Title == "战绩监控" && changes.Contains("Title"), "C02 navigation");
var session = new EditorSession<int>();
session.Load(10);
session.Change(12);
Check(session.IsDirty && session.CanUndo, "C03 modified");
session.Undo();
Check(session.Current == 10 && !session.IsDirty, "C03 undo");
session.Change(13);
try { await session.SaveAsync(_ => Task.FromException<int>(new IOException())); }
catch (IOException) { }
Check(!session.IsBusy && session.Current == 13 && session.IsDirty, "C03 save failure");
await session.SaveAsync(x => Task.FromResult(x + 1));
Check(!session.IsDirty && session.Current == 14 && !session.CanUndo, "C03 committed");
var query = new ListQuery<int> { PageSize = 2 };
var rows = query.Apply([4, 1, 2, 3], i => i > 1, x => x.OrderBy(i => i));
Check(rows.SequenceEqual([2, 3]) && query.Pages == 2, "C04 ordering");
query.Move(1);
Check(query.Apply([2,3,4]).SequenceEqual([4]), "C04 next");
Check(query.Apply([]).Count == 0 && query.Page == 0, "C04 empty");
var feed = new BiliViewModel();
feed.Filter("abc");
for (int i = 0; i <= 5000; i++) feed.Add(new DisplayMessage("", "", i == 0 ? "ABC" : "x"));
Check(feed.Visible.Count == 0 && feed.All.Count == 5000, "C02 弹幕淘汰");
feed.Filter("");
Check(feed.Visible.Count == 5000, "C02 空过滤");
var store = new FakeRegions();
var vm = new RegionViewModel(store);
var sample = await vm.LoadAsync("fixture", null);
vm.Remember();
sample.Regions[0].Gold++;
try { await vm.SaveAsync("fixture"); } catch (IOException) { }
Check(vm.CanUndo && !vm.IsBusy && vm.Dirty && vm.Undo() && !vm.Dirty, "C03 失败可恢复");
Check(vm.ApplyBatch(sample.Regions, ["", "", ""], false).Count == 0 && !vm.CanUndo, "F06 blanks");
Check(vm.ApplyBatch(sample.Regions, ["2", "65536", ""], false).Count == 0 && !vm.Dirty, "F06 reject entire batch");
Check(vm.Change(sample.Regions[0], 40000, 3, 1), "F06 single change");
Check(vm.ApplyBatch(sample.Regions, ["200", "", ""], true).Count == 0 && vm.Undo() && !vm.CanUndo,
    "F06 overflow leaves history intact");
Check(vm.ApplyBatch(sample.Regions, ["2", "", "5"], false).Count == 1 &&
    sample.Regions[0].Troops == 5 && vm.Undo() && !vm.Dirty, "F06 batch undo");
await vm.LoadAsync("next", null);
Check(vm.ApplyBatch(sample.Regions, ["2", "", ""], false).Count == 0 && !vm.CanUndo, "F06 stale document");

var gate = new TaskCompletionSource<int>();
var pending = session.SaveAsync(_ => gate.Task);
try { session.Change(22); throw new Exception("并发编辑未拦截"); } catch (InvalidOperationException) { }
gate.SetResult(25);
await pending;
Check(session.Current == 25 && !session.IsBusy, "C03 提交锁");
var refresh = new RecordRefresh();
var old = refresh.Begin("A");
var late = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
async Task DeliverOldAsync()
{
    refresh.Complete(old, await late.Task);
}
var delivery = DeliverOldAsync();
refresh.Invalidate();
var current = refresh.Begin("B");
Check(!refresh.CanModify("B", "same"), "pending B cannot delete");
refresh.Complete(current, "same");
late.SetResult("same");
await delivery;
Check(!refresh.Current(old) && !refresh.CanModify("A", "same") &&
    refresh.CanModify("B", "same"), "TC-004-01 late A cannot authorize delete");
foreach (var fail in new[] { false, true })
{
    var fake = new FakeSummary();
    var model = new RecordViewModel(fake, (_, _) => throw new InvalidOperationException());
    var a = model.Requests.Begin("A");
    var first = model.LoadSummaryAsync(a, null, true);
    model.Requests.Invalidate();
    var b = model.Requests.Begin("B");
    var second = await model.LoadSummaryAsync(b, "same", false);
    model.Requests.Complete(b, "same");
    Check(second?.Summary.Duels == 22 && model.Summary.Contains("单挑 22"), "B rendered");
    if (fail) fake.Late.SetException(new IOException("obsolete"));
    else fake.Late.SetResult(FakeSummary.Data(11));
    Check(await first is null && model.Summary.Contains("单挑 22") &&
        model.Requests.CanModify("B", "same"), "TC-004-01 stale result ignored");
    using var stop = new CancellationTokenSource();
    stop.Cancel();
    var canceled = model.Requests.Begin("B");
    try { await model.LoadSummaryAsync(canceled, null, false, stop.Token); throw new Exception("cancel lost"); }
    catch (OperationCanceledException) { model.Requests.Complete(canceled, null); }
    Check(!model.Requests.CanModify("B", "same"), "TC-004-02 cancel");
    var bad = model.Requests.Begin("error");
    try { await model.LoadSummaryAsync(bad, null, false); throw new Exception("error lost"); }
    catch (IOException) { model.Requests.Complete(bad, null); }
    Check(!model.Requests.CanModify("error", "same") && model.Requests.ShouldPoll(true, true), "TC-004-02 error");
}
await FormationReloadContracts.Run(Check);
await PageGuardContracts.Run(Check);
await PageSelectionContracts.Run(Check);
await CopyContracts.Run(Check);
var formations = new FakeFormations();
var editor = new FormationViewModel(formations);
await editor.LoadAsync("one");
editor.Rows[0].IsRanged = true;
editor.Capture();
var saving = editor.SaveAsync();
await formations.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
try
{
    Check(!editor.CanSave && !editor.CanReload, "F04 saving");
    try { await editor.LoadAsync("two"); throw new Exception("F04 load during save"); }
    catch (InvalidOperationException) { Check(editor.Path == "one", "F04 preserve document"); }
    try { await editor.SaveAsync(); throw new Exception("F04 duplicate save"); }
    catch (InvalidOperationException) { Check(formations.Writes == 1, "F04 single write"); }
}
finally { formations.Release.SetResult(); }
try { await saving; throw new Exception("F04 lost failure"); }
catch (IOException) { Check(editor.History.CanUndo && editor.Rows[0].IsRanged, "F04 keep draft"); }
Check(editor.CanSave && editor.CanReload && editor.RequestedPath == "one", "F04 reentry does not lock");
editor.Undo();
Check(!editor.Rows[0].IsRanged, "F04 undo after failure");
await editor.LoadAsync("two");
Check(editor.Path == "two", "F04 retry load");

var copyFixture = Directory.CreateTempSubdirectory("formation-copy-");
try
{
    var sourcePath = Path.Combine(copyFixture.FullName, "source.bin");
    var copyPath = Path.Combine(copyFixture.FullName, "copy.bin");
    var auditPath = copyPath + ".report.json";
    File.WriteAllText(sourcePath, "source");
    try { FormationCopy.WriteCopy(sourcePath, sourcePath, [1], _ => "{}"); throw new Exception("source overwritten"); }
    catch (InvalidOperationException) { Check(File.ReadAllText(sourcePath) == "source", "F04 source preserved"); }
    try { FormationCopy.WriteCopy(sourcePath, copyPath, [1], _ => throw new IOException("fixture")); throw new Exception("missing report"); }
    catch (IOException) { Check(!File.Exists(copyPath) && !File.Exists(auditPath), "F04 report generation failed"); }
    try
    {
        FormationCopy.WriteCopy(sourcePath, copyPath, [1], path =>
        {
            File.WriteAllText(path + ".report.json", "other");
            return "{}";
        });
        throw new Exception("report race");
    }
    catch (IOException) { Check(!File.Exists(copyPath) && File.ReadAllText(auditPath) == "other", "F04 rollback only own copy"); }
    File.Delete(auditPath);
    FormationCopy.WriteCopy(sourcePath, copyPath, [1], _ => "{}");
    Check(File.ReadAllBytes(copyPath).SequenceEqual(new byte[] {1}) && File.ReadAllText(auditPath) == "{}",
        "F04 retry creates pair");
}
finally { copyFixture.Delete(true); }

Console.WriteLine($"PASS {count} desktop contracts");

internal sealed record SampleOfficer(int Id, string Label);

internal sealed class FakeMapSession : IMapSession
{
    public bool Running { get; private set; }
    public int Starts { get; private set; }
    public Action? Exit { get; private set; }
    public void Stop() => Running = false;
    public Task<(string EditorRoot, Uri Url)> StartAsync(string root, Action<string> report,
        Action<Action> dispatch, Action exited)
    {
        Running = true;
        Starts++;
        Exit = exited;
        return Task.FromResult((root, new Uri("http://127.0.0.1:9999/")));
    }
}

internal sealed class FakePreferences : IShellSettings
{
    public bool ReadCustomTraitsPreference(string exe) => false;
    public void SaveCustomTraitsPreference(string exe, bool enabled) => throw new NotSupportedException();
    public string? Last { get; private set; }
    public string ReadExe() => "";
    public void Save(string root, string exe) => throw new NotSupportedException();
    public string? SyncLegacy(string exe) { Last = exe; return "warning"; }
}

internal sealed class FakeSummary : IRecordSummaryReader
{
    public TaskCompletionSource<SummarySnapshot> Late { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public static SummarySnapshot Data(long duels) =>
        new(null, new RecordSummary(new RecordCampaign(1, "same", null), duels, 0, 0, 0, 0, 0, 0, 0));

    public Task<SummarySnapshot> ReadAsync(string database, string? selected, bool reload,
        CancellationToken cancellation) => database switch
    {
        "A" => Late.Task,
        "B" when selected == "same" && !reload => Task.FromResult(Data(22)),
        _ => Task.FromException<SummarySnapshot>(new IOException("fixture"))
    };
}

internal sealed class FakeRegions : IRegionStore
{
    public Task<RegionIncomeDocument> LoadAsync(string path, string? mapOverride) => Task.FromResult(
        new RegionIncomeDocument
        {
            Path = path, Terrain = [], TileRegions = [],
            Regions = [new RegionIncome { Id = 1, CityId = 1, Name = "测试", Center = 1,
                OriginalGold = 0, OriginalFood = 0, OriginalTroops = 0 }]
        });
    public Task<RegionIncomeDocument> SaveAsync(RegionIncomeDocument document, string path) =>
        Task.FromException<RegionIncomeDocument>(new IOException("模拟保存失败"));
}


internal sealed class FakeFormations : IFormationStore
{
    private sealed record Document(string InputPath) : IFormationDocument
    {
        public int ByteCount => 1;
        public IReadOnlyList<FormationData> Formations => [new(1, "A", "", 1, "",
            new Dictionary<string, int> { ["ranged"] = 0 })];
    }
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Writes;
    public IFormationDocument Load(string path) => new Document(path);
    public int Save(IFormationDocument source, Dictionary<int, IReadOnlyDictionary<string, int>> changes)
    {
        Interlocked.Increment(ref Writes);
        Entered.TrySetResult();
        Release.Task.Wait(TimeSpan.FromSeconds(10));
        throw new IOException("fixture");
    }
    public string Label(string field) => field;
    public bool Valid(string field, int value) => true;
}
