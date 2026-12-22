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
            $"最远 {options.MaxHops} 跳　{route}每名武将分别抽城，可投奔同一城。\n\n" +
            $"每人带来 {options.Soldiers} 名士兵、{options.Wounded} 名伤兵。若 {joins} 人都成功且城内有余量，共增加 {joins * options.Soldiers} 名士兵和 {joins * options.Wounded} 名伤兵。";
    }
}
