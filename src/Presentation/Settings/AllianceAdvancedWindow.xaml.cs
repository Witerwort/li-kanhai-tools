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
        bool frontierUpgrade = false, bool leaderRatioUpgrade = false)
    {
        InitializeComponent();
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 28);
        LeaderMinPercentBox.TextChanged += (_, _) => UpdateLeaderPreview();
        LeaderMaxPercentBox.TextChanged += (_, _) => UpdateLeaderPreview();
        _homeInputs = [StarScoreBox, MaxHopsBox, QuotaPercentBox, SoldiersBox, WoundedBox];
        _tuningInputs =
        [
            EscapeUnder85Box, EscapeUnder90Box, EscapeUnder95Box, EscapeUnder100Box, EscapeAtLeast100Box,
            FollowSpouseOrOathBox, FollowFamilyBox, FollowMutualBox, FollowOneWayBox,
            WeightRulerBox, WeightArrivedBox, WeightStrongBox, WeightWeakBox,
            TroopsUnder70Box, TroopsUnder80Box, TroopsUnder90Box, TroopsUnder100Box, TroopsUnder110Box, TroopsAtLeast110Box
        ];
        if (frontierUpgrade) PresetHint.Text = "升级会保留原有归途设置，并提供战场选将开关。请退出游戏后在主页面点「保存并应用」。";
        else if (leaderRatioUpgrade) PresetHint.Text = "升级保留原有归途设置。逃脱规则提供普通旧部突围基础率及内心与旧主相性修正。";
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
        LeaderMinPercentBox.Text = (draft.LeaderMinPermille / 10m).ToString("0.#", CultureInfo.InvariantCulture);
        LeaderMaxPercentBox.Text = (draft.LeaderMaxPermille / 10m).ToString("0.#", CultureInfo.InvariantCulture);
        FillInputs([DeputyMinBox, DeputyMaxBox, OrdinaryMinBox, OrdinaryMaxBox],
            [draft.DeputyMin, draft.DeputyMax, draft.OrdinaryMin, draft.OrdinaryMax]);
        FillInputs([OrdinaryEscapePercentBox, EscapeInfluencePercentBox],
            [draft.OrdinaryEscapePercent, draft.EscapeInfluencePercent]);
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
        if (!ReadLeaderRange(out int leaderMinimum, out int leaderMaximum, showError: true)) return;
        if (!Read(OrdinaryEscapePercentBox, EscapeTab, 0, 100, out int ordinaryEscape) ||
            !Read(EscapeInfluencePercentBox, EscapeTab, 0, 200, out int escapeInfluence)) return;
        if (!ReadPartyRange(DeputyMinBox, DeputyMaxBox, AllianceOptions.DeputyLimit, out int deputyMin, out int deputyMax) ||
            !ReadPartyRange(OrdinaryMinBox, OrdinaryMaxBox, AllianceOptions.OrdinaryLimit, out int ordinaryMin, out int ordinaryMax)) return;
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
            LeaderMinPermille = leaderMinimum,
            LeaderMaxPermille = leaderMaximum,
            DeputyMin = deputyMin,
            DeputyMax = deputyMax,
            OrdinaryMin = ordinaryMin,
            OrdinaryMax = ordinaryMax,
            OrdinaryEscapePercent = ordinaryEscape,
            EscapeInfluencePercent = escapeInfluence,
            Tuning = AllianceTuning.FromValues(tuning)
        };
        Close();
    }

    private bool Read(TextBox input, TabItem tab, int min, int max, out int value)
    {
        if (int.TryParse(input.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
            value >= min && value <= max) return true;
        return InvalidInput(input, tab, $"{AutomationProperties.GetName(input)}需为 {min}–{max} 的整数。");
    }

    private void UpdateLeaderPreview()
    {
        if (!ReadLeaderRange(out int minimum, out int maximum, showError: false))
        {
            LeaderRatioPreview.Text = "请输入有效的领队比例区间。";
            return;
        }
        string Counts(int eligible) =>
            $"战前 {eligible} 名达标者抽 {AllianceOptions.LeaderCount(eligible, minimum)}–{AllianceOptions.LeaderCount(eligible, maximum)} 名领队";
        LeaderRatioPreview.Text = $"{Counts(8)}，{Counts(16)}。仍受全部投奔名额限制。";
    }

    private bool ReadPartyRange(TextBox minimumBox, TextBox maximumBox, int limit, out int minimum, out int maximum)
    {
        maximum = 0;
        if (!Read(minimumBox, CompanionsTab, 0, limit, out minimum) ||
            !Read(maximumBox, CompanionsTab, 0, limit, out maximum)) return false;
        return minimum <= maximum ||
            InvalidInput(minimumBox, CompanionsTab, $"{AutomationProperties.GetName(minimumBox)}不得高于上限。");
    }

    private bool ReadLeaderRange(out int minimum, out int maximum, bool showError)
    {
        bool validMinimum = TryPercent(LeaderMinPercentBox.Text, out minimum);
        bool validMaximum = TryPercent(LeaderMaxPercentBox.Text, out maximum);
        if (validMinimum && validMaximum && AllianceOptions.ValidLeaderRange(minimum, maximum)) return true;
        if (!showError) return false;
        if (validMinimum && validMaximum)
            return InvalidInput(LeaderMinPercentBox, EscapeTab, "名将领队比例下限不得高于上限。");
        var input = validMinimum ? LeaderMaxPercentBox : LeaderMinPercentBox;
        return InvalidInput(input, EscapeTab, $"{AutomationProperties.GetName(input)}需为 0–100，最多一位小数。");
    }

    private static bool TryPercent(string text, out int value)
    {
        value = 0;
        string input = text.Trim();
        int point = input.IndexOf('.');
        if (point >= 0 && (point == 0 || point != input.Length - 2) ||
            !decimal.TryParse(input, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal percent) ||
            percent is < 0 or > 100) return false;
        value = (int)(percent * 10);
        return true;
    }

    private bool InvalidInput(TextBox input, TabItem tab, string message)
    {
        ErrorText.Text = message;
        OptionsTabs.SelectedItem = tab;
        OptionsTabs.UpdateLayout();
        input.BringIntoView();
        input.Focus();
        input.SelectAll();
        return false;
    }
}
