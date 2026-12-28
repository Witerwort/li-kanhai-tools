using CityAdjacencyLauncher;
using LinkState = CityAdjacencyLauncher.LinkState;

namespace LiKanhaiTools;

internal sealed class SettingsInspection
{
    public bool HasExe { get; private init; }
    public LinkState? Adjacency { get; private set; }
    public string? AdjacencyIssue { get; private set; }
    public string AdjacencyDetail { get; private set; } = "";
    public required PatchService.FeatureState Executable { get; init; }
    public required TradePriorityService.State Trade { get; init; }
    public GateState Gates { get; private init; }
    public required bool IsInstalled { get; init; }
    public required bool IsCustomSuccessionEnabled { get; init; }
    public required bool IsMufuEnabled { get; init; }
    public required string MufuStatus { get; init; }
    public required bool IsMonitorEnabled { get; init; }
    public required bool IsPolicyEnabled { get; init; }
    public required bool IsHeartEnabled { get; init; }
    public required bool IsYangpingEnabled { get; init; }
    public required bool IsFakeNewsEnabled { get; init; }
    public required int[] Curve { get; init; }
    public required Dictionary<int, int>? Weights { get; init; }
    public required bool HasSavedHearts { get; init; }
    public required bool IsSpeedFourEnabled { get; init; }
    public required bool IsDamageRepairEnabled { get; init; }
    public required string? BattleFeatureIssue { get; init; }
    public required string? BattlefieldIssue { get; init; }
    public required bool IsBattlefieldEnabled { get; init; }
    public required bool IsGateGarrisonEnabled { get; init; }
    public bool IsCityShuffleEnabled { get; init; }
    public bool CityShuffleNeedsUpgrade { get; init; }
    public bool SupportsCityShuffle { get; init; }

    public static SettingsInspection Read(string root, string exe, string dataPath)
    {
        var executable = InspectExecutable(exe);
        var gates = InspectGates(root);
        bool installed = VersionDllService.IsInstalled(root);
        bool hasExe = File.Exists(exe);
        bool supportsCityShuffle = VersionDllService.SupportsCityShuffle(exe);
        bool cityShuffle = hasExe && VersionDllService.IsCityShuffleEnabled(root);
        var result = new SettingsInspection
        {
            HasExe = hasExe,
            Executable = executable,
            Gates = gates,
            Trade = TradePriorityService.Inspect(root),
            IsInstalled = installed,
            IsCustomSuccessionEnabled = VersionDllService.IsCustomSuccessionEnabled(root),
            IsMufuEnabled = VersionDllService.IsMufuEnabled(root),
            MufuStatus = MufuDataService.Inspect(root),
            IsMonitorEnabled = VersionDllService.IsMonitorEnabled(root),
            IsPolicyEnabled = VersionDllService.IsPolicyEnabled(root),
            IsHeartEnabled = VersionDllService.IsHeartEnabled(root),
            IsYangpingEnabled = VersionDllService.IsYangpingEnabled(root),
            IsFakeNewsEnabled = VersionDllService.IsFakeNewsEnabled(root),
            Curve = VersionDllService.LoadFakeNewsPoints(root),
            Weights = hasExe ? VersionDllService.LoadWeights(root) : null,
            HasSavedHearts = VersionDllService.HasSavedHearts(root),
            IsSpeedFourEnabled = VersionDllService.IsSpeedFourEnabled(root),
            IsDamageRepairEnabled = VersionDllService.IsDamageRepairEnabled(root),
            BattleFeatureIssue = VersionDllService.GetBattleFeatureIssue(exe),
            BattlefieldIssue = CapabilityCheck.FromIssue(GameCapability.Settings, BattlefieldCompatibility.Issue(exe)).Issue,
            IsBattlefieldEnabled = hasExe && VersionDllService.IsBattlefieldEnabled(root),
            IsGateGarrisonEnabled = hasExe && VersionDllService.IsGateGarrisonEnabled(root),
            SupportsCityShuffle = supportsCityShuffle,
            IsCityShuffleEnabled = cityShuffle,
            CityShuffleNeedsUpgrade = cityShuffle && supportsCityShuffle && VersionDllService.CityShuffleNeedsUpgrade(root),
        };
        result.InspectAdjacency(dataPath);
        return result;
    }

    private static PatchService.FeatureState InspectExecutable(string exe)
    {
        try { return PatchService.InspectFeatures(exe); }
        catch (Exception error)
        {
            return new(false, false, false, false, false, "无法检测：" + error.Message);
        }
    }

    private static GateState InspectGates(string root)
    {
        try { return GateService.Inspect(root); }
        catch (Exception error)
        {
            System.Diagnostics.Trace.WriteLine(error.Message);
            return GateState.Unknown;
        }
    }

    private void InspectAdjacency(string dataPath)
    {
        try
        {
            var current = AdjacencyFile.Inspect(File.ReadAllBytes(dataPath));
            Adjacency = current.State;
            AdjacencyDetail = $"{(current.State == LinkState.Enabled ? "已启用" : "已禁用")} · {current.CityPairs} 组";
        }
        catch (Exception error)
        {
            Adjacency = null;
            AdjacencyIssue = "无法读取邻接数据，请检查游戏目录。";
            AdjacencyDetail = AdjacencyIssue + Environment.NewLine + error.Message;
        }
    }
}
