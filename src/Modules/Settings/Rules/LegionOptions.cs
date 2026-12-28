namespace LiKanhaiTools;

internal sealed record LegionOptions(
    int ProbabilityPercent = 100,
    int FollowAdjustment = 0,
    int MinimumCities = 2,
    int SupportPercent = 35,
    int SourceCooldownYears = 3,
    int Limit = 5,
    bool AllowPlayer = true,
    bool Relations = true)
{
    internal static readonly (string Label, int Min, int Max, string Unit, string Explanation)[] Fields =
    [
        ("叛乱概率倍率", 0, 300, "%", "乘入军团长起意率，最后封顶 50%。"),
        ("部下跟随修正", -20, 20, "百分点", "修改普通表态率。必定跟随或拒绝的武将不受影响。"),
        ("最低军团城市数", 2, 5, "城", "仅计算正式城市。"),
        ("最低支持率", 25, 60, "%", "按军团人数向上取整，同时至少需要 6 人支持。"),
        ("原势力冷却", 1, 5, "年", "自分裂当旬起算，每年 36 旬。已生效的期限按发生时的设置。"),
        ("每局叛乱上限", 1, 5, "次", "用尽后永久停发。")
    ];

    internal int[] Numbers() => [ProbabilityPercent, FollowAdjustment, MinimumCities,
        SupportPercent, SourceCooldownYears, Limit];

    internal void Validate()
    {
        var values = Numbers();
        for (int i = 0; i < Fields.Length; i++)
        {
            var field = Fields[i];
            if (values[i] < field.Min || values[i] > field.Max)
                throw new ArgumentOutOfRangeException(field.Label, $"{field.Label}需为 {field.Min} 至 {field.Max} 的整数。");
        }
    }
}

internal sealed record LegionSettings(bool Enabled = false, bool KeepSaveHistory = false, LegionOptions? Rules = null, bool Observe = false)
{
    internal LegionOptions Options => Rules ?? new();

    internal LegionSettings Canonical() =>
        this with { Rules = !KeepSaveHistory || Options == new LegionOptions() ? null : Rules };

    internal LegionSettings Toggle(bool enabled) =>
        this with { Enabled = enabled, KeepSaveHistory = enabled || KeepSaveHistory };

    internal void Validate()
    {
        if (Enabled && !KeepSaveHistory)
            throw new InvalidOperationException("开启军团叛乱需要同时开启军团叛乱存档兼容。");
        Options.Validate();
    }
}
