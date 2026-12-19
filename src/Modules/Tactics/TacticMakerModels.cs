using System.Collections.Generic;

namespace LiKanhaiTools;

/// <summary>战法制作页的共享模型与枚举。数据写入在 TacticDataService，图片生成在 TacticTitleRenderer。</summary>
public sealed record TacticEffectOption(int Id, string Name);

public sealed record TacticCategoryOption(int Id, string Name);

public sealed record TacticAbilityOption(int Id, string Name);

public sealed record TacticRangeOption(int Id, string Name);

public sealed record TacticSlotInfo(int Id, string Name, bool IsPlaceholder);

public sealed record TacticRecordInfo(int Id, string Name, string Pinyin, int Category);

public sealed record TitlePalette(string Name, string Highlight, string Core, string Rim, string Shadow);

/// <summary>效果量说明弹窗的一行。</summary>
public sealed record EffectGuideEntry(
    int Id,
    string Name,
    string AmountMeaning,
    string TypicalAmount,
    string Duration,
    string Examples)
{
    public string RangeMeaning => "—：无额外半径；半径1/2/3HEX：游戏显示的覆盖半径。保留特殊范围码。";
}

public sealed class TacticFile
{
    public required string Path { get; init; }
    public required byte[] Bytes { get; init; }
    public required IReadOnlyList<TacticSlotInfo> Slots { get; init; }
    public required IReadOnlyList<TacticRecordInfo> BaseTactics { get; init; }
    public required IReadOnlyList<TacticRecordInfo> AllRecords { get; init; }
}

public sealed class TacticDraft
{
    public int SlotId { get; set; } = 184;
    public int BaseTacticId { get; set; } = 49;
    public string Name { get; set; } = "";
    public string Pinyin { get; set; } = "";
    public int Category { get; set; } = 5;
    public int Ability { get; set; } = 2;
    public bool CanTargetBase { get; set; }
    public int Effect1Id { get; set; } = 17;
    public int Effect2Id { get; set; }
    public int Effect1Value { get; set; } = 32;
    public int Effect2Value { get; set; } = 16;
    public int Effect1Duration { get; set; }
    public int Effect2Duration { get; set; }
    public int Effect1Range { get; set; } = 1;
    public int Effect2Range { get; set; } = 1;
}

public sealed record TacticSaveResult(string Path, string BackupPath, int SlotId, int ChangedBytes, string Sha256);

public static class TacticCatalog
{
    public static readonly IReadOnlyList<TacticEffectOption> Effects =
    [
        new(1, "损害"),
        new(2, "赋予「混乱」"),
        new(3, "赋予「止步」"),
        new(4, "赋予「挑衅」"),
        new(5, "提升我方机动"),
        new(6, "提升我方攻军"),
        new(7, "提升我方攻城"),
        new(8, "提升我方防御"),
        new(9, "提升我方破城"),
        new(10, "降低敌方机动"),
        new(11, "降低敌方攻军"),
        new(12, "降低敌方攻城"),
        new(13, "降低敌方防御"),
        new(14, "降低敌方破城"),
        new(15, "提升我方士气"),
        new(16, "降低敌方士气"),
        new(17, "著火"),
        new(18, "耐久损害"),
        new(19, "解除状态异常"),
        new(20, "恢复伤兵"),
        new(21, "提升我方全能力"),
        new(22, "降低敌方全能力"),
        new(23, "赋予全状态异常")
    ];

    /// <summary>以游戏截图确认的字段语义为准；不将静态参数分布当作实际伤害公式。</summary>
    public static readonly IReadOnlyList<EffectGuideEntry> EffectGuides =
    [
        new(1, EffectName(1), "对敌方部队造成兵力损害；效果量参与伤害计算，不是直接扣除同数士兵。", "现有记录3–20；非推荐上限", "—（不填写）", "奋战·效果1：量8 / — / —；突击·效果1：量8 / — / —；急袭·效果1：量8 / — / —"),
        new(2, EffectName(2), "赋予敌方混乱状态；效果量显示—，填写基准持续天数，不是成功率。", "—（不填写）", "现有记录2–7天；可输入1–63天", "急袭·效果2：量— / 2天 / —；混乱·效果1：量— / 5天 / —；万箭齐发·效果2：量— / 5天 / 半径1HEX"),
        new(3, EffectName(3), "赋予敌方止步状态，限制移动；效果量显示—，填写基准持续天数。", "—（不填写）", "现有记录4–15天；可输入1–63天", "止步·效果1：量— / 4天 / —；十步一杀·效果2：量— / 9天 / —；巾帼烈女·效果2：量— / 8天 / —"),
        new(4, EffectName(4), "赋予敌方挑衅状态，影响其行动目标；效果量显示—，填写基准持续天数。", "—（不填写）", "现有记录3–9天；可输入1–63天", "挑衅·效果1：量— / 5天 / 半径1HEX；玄武临凡·效果2：量— / 7天 / 半径2HEX；六出谋国·效果2：量— / 6天 / 半径1HEX"),
        new(5, EffectName(5), "提升我方机动，影响移动；分别填写提升效果量和持续天数。", "现有记录4–10；非推荐上限", "现有记录3–10天；可输入1–63天", "速战合围·效果2：量10 / 3天 / 半径1HEX；三才鸳鸯·效果1：量7 / 5天 / 半径1HEX；飞将奔射·效果2：量8 / 7天 / —"),
        new(6, EffectName(6), "提升我方攻军，增强对部队作战能力；分别填写提升效果量和持续天数。", "现有记录4–10；非推荐上限", "现有记录2–10天；可输入1–63天", "激励·效果2：量4 / 2天 / —；百战强兵·效果1：量6 / 7天 / 半径1HEX；速战合围·效果1：量10 / 3天 / 半径1HEX"),
        new(7, EffectName(7), "提升我方攻城，增强攻城能力；分别填写提升效果量和持续天数。", "现有记录4–10；非推荐上限", "现有记录3–10天；可输入1–63天", "阵鼓·效果1：量4 / 3天 / —；兵神猛进·效果1：量8 / 7天 / 半径1HEX；弓骑·效果1：量4 / 10天 / 半径1HEX"),
        new(8, EffectName(8), "提升我方防御，增强防御能力；分别填写提升效果量和持续天数。", "现有记录4–10；非推荐上限", "现有记录4–18天；可输入1–63天", "铁壁·效果1：量4 / 6天 / —；天阵御守·效果1：量8 / 10天 / 半径1HEX；死志固守·效果1：量8 / 6天 / —"),
        new(9, EffectName(9), "提升我方破城，增强破城能力；分别填写提升效果量和持续天数。", "现有记录4–10；非推荐上限", "现有记录3–8天；可输入1–63天", "阵鼓·效果2：量4 / 3天 / —；城摧国崩·效果2：量8 / 6天 / —；渔阳勇烈·效果2：量8 / 7天 / —"),
        new(10, EffectName(10), "降低敌方机动，影响其移动；填写降低效果量和持续天数，使用正数。", "现有记录4–10；非推荐上限", "现有记录3–10天；可输入1–63天", "乱心·效果1：量4 / 3天 / —；龙德开皇·效果2：量6 / 5天 / 半径1HEX；帝势威压·效果2：量8 / 10天 / 半径1HEX"),
        new(11, EffectName(11), "降低敌方攻军，削弱对部队作战能力；填写降低效果量和持续天数。", "现有记录4–10；非推荐上限", "现有记录2–10天；可输入1–63天", "挑衅·效果2：量4 / 2天 / —；力竭·效果1：量4 / 3天 / —；驱逐·效果2：量4 / 3天 / —"),
        new(12, EffectName(12), "降低敌方攻城，削弱其攻城能力；填写降低效果量和持续天数。", "现有记录4–6；非推荐上限", "现有记录3–7天；可输入1–63天", "牵制·效果1：量4 / 3天 / —；清风国盛·效果2：量6 / 7天 / 半径2HEX"),
        new(13, EffectName(13), "降低敌方防御，削弱其防御能力；填写降低效果量和持续天数。", "现有记录4–10；非推荐上限", "现有记录2–8天；可输入1–63天", "恫吓·效果1：量4 / 3天 / —；混乱·效果2：量4 / 2天 / —；强攻·效果2：量4 / 3天 / —"),
        new(14, EffectName(14), "降低敌方破城，削弱其破城能力；填写降低效果量和持续天数。", "现有记录4–8；非推荐上限", "现有记录3–6天；可输入1–63天", "牵制·效果2：量4 / 3天 / —；力竭·效果2：量4 / 3天 / —；六出谋国·效果1：量8 / 6天 / 半径1HEX"),
        new(15, EffectName(15), "提升我方士气；效果量用于计算士气提升，不填写持续天数。", "现有记录10–30；非推荐上限", "—（不填写）", "激励·效果1：量10 / — / —；鼓舞·效果1：量15 / — / 半径1HEX；天阵御守·效果2：量15 / — / 半径1HEX"),
        new(16, EffectName(16), "降低敌方士气；效果量用于计算士气降低，不填写持续天数。", "现有记录8–24；非推荐上限", "—（不填写）", "突击·效果2：量8 / — / —；恫吓·效果2：量12 / — / —；喋血虏庭·效果1：量12 / — / 半径1HEX"),
        new(17, EffectName(17), "在效果范围内著火；效果量显示—，填写基准著火天数，不是火势或伤害系数。", "—（不填写）", "现有记录3–8天；可输入1–63天", "火矢·效果2：量— / 3天 / —；业火·效果1：量— / 3天 / 半径1HEX；朱雀焚天·效果1：量— / 8天 / 半径1HEX"),
        new(18, EffectName(18), "对据点造成耐久损害；效果量参与耐久伤害计算，不是普通兵力损害，不填写期间。", "现有记录160–250；非推荐上限", "—（不填写）", "井阑·效果2：量160 / — / —；冲车·效果1：量200 / — / —；投石·效果1：量180 / — / 半径1HEX"),
        new(19, EffectName(19), "解除我方状态异常；效果量、期间都显示—，无需填写，范围仍可设置。", "—（不填写）", "—（不填写）", "镇静·效果1：量— / — / 半径1HEX；盈月虎躯·效果2：量— / — / 半径2HEX；韬光养晦·效果1：量— / — / 半径2HEX"),
        new(20, EffectName(20), "恢复我方伤兵；效果量参与恢复计算，不等于直接恢复同数士兵，不填写期间。", "现有记录8–24；非推荐上限", "—（不填写）", "治疗·效果1：量14 / — / —；尊王攘夷·效果1：量15 / — / 半径1HEX；白虎降诞·效果1：量18 / — / 半径2HEX"),
        new(21, EffectName(21), "综合提升我方战斗能力；填写一个综合效果量和持续天数，不是修改统武智政魅五维。", "现有记录4–10；非推荐上限", "现有记录4–10天；可输入1–63天", "盈月虎躯·效果1：量5 / 4天 / 半径1HEX；礼乐衣冠·效果1：量5 / 5天 / 半径1HEX；王佐之才·效果2：量4 / 8天 / 半径1HEX"),
        new(22, EffectName(22), "综合降低敌方战斗能力；填写一个综合效果量和持续天数，用正数表示降低强度。", "现有记录6–10；非推荐上限", "现有记录4–7天；可输入1–63天", "河图洛书·效果2：量8 / 6天 / 半径1HEX；玄武临凡·效果1：量6 / 5天 / 半径1HEX；三才鸳鸯·效果2：量8 / 5天 / 半径1HEX"),
        new(23, EffectName(23), "赋予全状态异常（混乱、止步、挑衅）；效果量显示—，填写基准持续天数，不是成功率。", "—（不填写）", "现有记录3–8天；可输入1–63天", "长恨倾国·效果1：量— / 8天 / —；伪机转杀·效果2：量— / 5天 / 半径1HEX；朱雀焚天·效果2：量— / 4天 / 半径1HEX"),
    ];

    public static readonly IReadOnlyList<TacticCategoryOption> Categories =
    [
        new(0, "空槽"), new(1, "攻击"), new(2, "远程"), new(3, "防御"), new(4, "压制"),
        new(5, "计略"), new(6, "支援"), new(7, "兵器"), new(8, "船"), new(9, "固有")
    ];

    // 游戏内部枚举：1=武力、2=智力、3=统率、4=政治、5=魅力；0=无。
    // 旧版 UI 把 3/4/5 原样显示成数字，这里改成实际五维名称。
    public static readonly IReadOnlyList<TacticAbilityOption> Abilities =
    [
        new(0, "—"), new(1, "武力"), new(2, "智力"),
        new(3, "统率"), new(4, "政治"), new(5, "魅力")
    ];

    public static readonly IReadOnlyList<TacticRangeOption> Ranges =
    [
        new(0, "—"), new(1, "半径1HEX"), new(2, "半径2HEX"), new(3, "半径3HEX"), new(5, "原数据范围码5")
    ];

    public static readonly IReadOnlyList<TitlePalette> Palettes =
    [
        new("赤红", "#FFB6A6", "#F1493F", "#FF644A", "#650B13"),
        new("橙红", "#FFF0B6", "#FFA23C", "#FF661A", "#752117"),
        new("金黄", "#FFF9D6", "#FFD34F", "#FFA51B", "#77401B"),
        new("翠绿", "#EDFFBD", "#99EA51", "#4FD832", "#164F2D"),
        new("青碧", "#DCFFF4", "#55E9C4", "#12CEB2", "#0C5357"),
        new("冰蓝", "#EDF9FF", "#81DAFF", "#409DFF", "#1B427A"),
        new("绛紫", "#FFD9FF", "#F47DE7", "#DA49EF", "#65256F"),
        new("银白", "#FFFFFF", "#EDF3FF", "#AEDBFF", "#47556F"),
        new("墨黑", "#D5DDF2", "#858DAB", "#647899", "#18243F"),
        new("暗金", "#FFF2C8", "#D8A43C", "#9A6A18", "#3D240B"),
        new("青铜", "#E8FFF2", "#6FC6A8", "#2E7F72", "#173F3B"),
        new("夜蓝", "#DCEBFF", "#4C86E8", "#2354C4", "#101F55"),
        new("紫金", "#FFF1D0", "#C79AFF", "#8A4FE0", "#3A185E"),
        new("玫瑰", "#FFE3EF", "#FF7EB6", "#E33B83", "#651333"),
        new("霜白", "#FFFFFF", "#DDEBFF", "#8DB8E8", "#3A4C6B"),
        new("琥珀", "#FFF3C4", "#F2B44B", "#C97A13", "#51300B"),
        new("血橙", "#FFD8C4", "#F26B3A", "#C33A18", "#56150A"),
        new("松绿", "#E9FFD6", "#69C94E", "#2E8B34", "#0E3B22"),
        new("天青", "#E6FFFF", "#6FE6F2", "#20A9C7", "#0B4A5A"),
        new("暗紫", "#F0D9FF", "#B56BE8", "#7431B8", "#2E114D"),
        new("赤铜", "#FFE0C4", "#D77A45", "#A34723", "#4D1B0C")
    ];

    public static string EffectName(int id) => id == 0 ? "无" : Effects.FirstOrDefault(x => x.Id == id)?.Name ?? "?";
    public static bool IsAttributeEffect(int effectId) => effectId is (>= 5 and <= 14) or 21 or 22;
    public static bool IsStatusEffect(int effectId) => effectId is (>= 2 and <= 4) or 17 or 23;
    public static bool RequiresDuration(int effectId) => IsAttributeEffect(effectId) || IsStatusEffect(effectId);

    public static bool HasEffectAmount(int id) => id != 0 && id != 19 && !IsStatusEffect(id);
    public static string EffectSummary(int id,int amount,int days,int range) =>
        $"{EffectName(id)}：效果量{(HasEffectAmount(id) ? amount.ToString() : "—")} / 基准效果期间{(RequiresDuration(id) ? days+"天" : "—")} / 效果范围{RangeName(range)}";
    public static string CategoryName(int id) => Categories.FirstOrDefault(x => x.Id == id)?.Name ?? "?";
    public static string AbilityName(int id) => Abilities.FirstOrDefault(x => x.Id == id)?.Name ?? "?";
    public static string RangeName(int id) => Ranges.FirstOrDefault(x => x.Id == id)?.Name ?? "?";
}
