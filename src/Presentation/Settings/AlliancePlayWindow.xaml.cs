using System.Windows;

namespace LiKanhaiTools;

internal partial class AlliancePlayWindow : Window
{
    internal AlliancePlayWindow(AllianceOptions options)
    {
        InitializeComponent();
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 28);
        int cap = 13 * options.QuotaPercent / 100;
        int minimum = Math.Min(cap, AllianceOptions.LeaderCount(8, options.LeaderMinPermille));
        int maximum = Math.Min(cap, AllianceOptions.LeaderCount(8, options.LeaderMaxPermille));
        HomeExampleText.Text =
            $"假设末城失守前有 13 人在职，含原君主，战前有 8 名旧臣达到 {options.StarScore} 分。\n\n" +
            $"全部投奔名额　13 × {options.QuotaPercent}% 向下取整为 {cap} 人。按战前 8 名达标者计算，领队至多在 {minimum}～{maximum} 名的范围内抽取，战后合格领队不足时减少。\n\n" +
            $"旧部相随　每队另外抽 {options.DeputyMin}～{options.DeputyMax} 名达标副手、{options.OrdinaryMin}～{options.OrdinaryMax} 名普通旧部。普通新俘的突围基础率为 {options.OrdinaryEscapePercent}%，情义、野心和与原君主的相性按 {options.EscapeInfluencePercent}% 强度修正。\n\n" +
            $"近程 {options.MaxHops} 跳　每人独立抽取去向，尽量分散到不同城市和势力。更合适的远处君主可吸引在野武将额外走两跳，每多一跳等一旬。到达后才入仕和增兵。\n\n" +
            $"基础统率 85 时带来士兵 {options.Soldiers}、伤兵 {options.Wounded}。统率 95 时按 140% 折算，士兵 {options.Soldiers * 140 / 100}、伤兵 {options.Wounded * 140 / 100}，城市满额后不再增加。";
    }
}
