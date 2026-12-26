using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using TabItem = System.Windows.Controls.TabItem;
using TextBox = System.Windows.Controls.TextBox;

namespace LiKanhaiTools;

internal partial class AllianceAdvancedWindow : Window
{
    private readonly TextBox[] _homeInputs;
    private readonly TextBox[] _tuningInputs;
    internal AllianceOptions? Result { get; private set; }

    internal AllianceAdvancedWindow(AllianceOptions draft, bool enabled, bool upgrade = false, bool relocation = false,
        bool frontierUpgrade = false)
    {
        InitializeComponent();
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 28);
        _homeInputs = [StarScoreBox, MaxHopsBox, QuotaPercentBox, SoldiersBox, WoundedBox];
        _tuningInputs =
        [
            EscapeUnder85Box, EscapeUnder90Box, EscapeUnder95Box, EscapeUnder100Box, EscapeAtLeast100Box,
            FollowSpouseOrOathBox, FollowFamilyBox, FollowMutualBox, FollowOneWayBox,
            WeightRulerBox, WeightArrivedBox, WeightStrongBox, WeightWeakBox,
            TroopsUnder70Box, TroopsUnder80Box, TroopsUnder90Box, TroopsUnder100Box, TroopsUnder110Box, TroopsAtLeast110Box
        ];
        if (frontierUpgrade) PresetHint.Text = "升级会保留原有归途设置，并提供战场选将开关。请退出游戏后在主页面点「保存并应用」。";
        else if (relocation) PresetHint.Text = "升级会保留五项已有设置，并为新增选项填入默认值。请退出游戏后在主页面点「保存并应用」。";
        else if (upgrade) PresetHint.Text = "旧版升级只继承名将评分，可在保存前调整下方设置。";
        if (!enabled) ConfirmButton.Content = "启用并确认";
        Fill(draft);
    }

    private void Fill(AllianceOptions draft)
    {
        ErrorText.Text = "";
        FillInputs(_homeInputs, draft.HomeValues());
        FillInputs(_tuningInputs, draft.Tuning.Values());
        FrontierWeightBox.Text = draft.FrontierWeight.ToString(CultureInfo.InvariantCulture);
        FrontierTransferBox.IsChecked = draft.FrontierTransfer;
        FrontierCombatBox.IsChecked = draft.FrontierCombat;
    }

    private static void FillInputs(TextBox[] inputs, int[] values)
    {
        for (int i = 0; i < inputs.Length; i++)
            inputs[i].Text = values[i].ToString(CultureInfo.InvariantCulture);
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => Fill(new());

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Span<int> values = stackalloc int[_homeInputs.Length];
        Span<int> tuning = stackalloc int[_tuningInputs.Length];
        for (int i = 0; i < values.Length; i++)
        {
            var (_, min, max) = AllianceOptions.HomeFields[i];
            var tab = i switch { 1 => DestinationTab, 3 or 4 => TroopsTab, _ => EscapeTab };
            if (!Read(_homeInputs[i], tab, min, max, out values[i])) return;
        }
        if (!Read(FrontierWeightBox, DestinationTab, 1, 10, out int weight)) return;
        for (int i = 0; i < tuning.Length; i++)
        {
            var (min, max) = AllianceTuning.Range(i);
            var tab = i < 5 ? EscapeTab : i < 9 ? CompanionsTab : i < 13 ? DestinationTab : TroopsTab;
            if (!Read(_tuningInputs[i], tab, min, max, out tuning[i])) return;
        }
        Result = AllianceOptions.Homecoming(values) with
        {
            FrontierWeight = weight,
            FrontierTransfer = FrontierTransferBox.IsChecked == true,
            FrontierCombat = FrontierCombatBox.IsChecked == true,
            Tuning = AllianceTuning.FromValues(tuning)
        };
        Close();
    }

    private bool Read(TextBox input, TabItem tab, int min, int max, out int value)
    {
        if (int.TryParse(input.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
            value >= min && value <= max) return true;
        ErrorText.Text = $"{AutomationProperties.GetName(input)}需为 {min}–{max} 的整数。";
        OptionsTabs.SelectedItem = tab;
        OptionsTabs.UpdateLayout();
        input.BringIntoView();
        input.Focus();
        input.SelectAll();
        return false;
    }
}
