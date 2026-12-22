using System.Windows;

namespace LiKanhaiTools;

internal partial class AlliancePlayWindow : Window
{
    internal AlliancePlayWindow(AllianceOptions options)
    {
        InitializeComponent();
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 28);
        int cap = 13 * options.QuotaPercent / 100;
        int joins = Math.Min(8, cap);
        string route = options.MaxHops == 1
            ? "甲城与末城相邻，可以接收。乙城还要再走一跳，超出范围。"
            : "甲城与末城相邻，算 1 跳。经甲城到乙城算 2 跳，两城都有机会被选中。";
        HomeExampleText.Text =
            $"假设末城失守前有 13 人在职，含原君主。共有 8 名旧臣达到 {options.StarScore} 分且已通过身份和投奔条件。\n\n" +
            $"人数上限　13 × {options.QuotaPercent}% 向下取整为 {cap} 人。本例最多投奔 {joins} 人。\n\n" +
            $"最远 {options.MaxHops} 跳　{route}城内有亲爱对象时权重为普通城的 2 倍，有亲属时为 4 倍，取最高项。\n\n" +
            "旧部相随　若夫妻先后入选，一方已入仕，另一方有 90% 机会同行。未命中仍可正常抽城。\n\n" +
            $"基础统率 85 时带来士兵 {options.Soldiers}、伤兵 {options.Wounded}。统率 95 时按 140% 折算，士兵 {options.Soldiers * 140 / 100}、伤兵 {options.Wounded * 140 / 100}，城市满额后不再增加。";
    }
}
