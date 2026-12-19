namespace LiKanhaiTools;

internal static class SettingsGuard
{
    private static readonly (string Group, int Id, string Name)[] Effects =
    [
        ("战斗",1,"薄战纵猎"),("战斗",2,"突骑训射"),("战斗",3,"试射比弩"),("战斗",4,"禁卫统御"),
        ("战斗",5,"傅籍谪戍"),("战斗",6,"持戈向边"),("战斗",7,"宿卫亲军"),("战斗",8,"军械统制"),
        ("支援",9,"舟师伐渡"),("支援",10,"演武治军"),("支援",11,"屯田渠犁"),("支援",12,"均输筑仓"),("支援",13,"土木工法"),("支援",14,"舟车创制"),
        ("谋略",19,"猛火制法"),("谋略",20,"城防制备"),("谋略",21,"画疆墨守"),("谋略",22,"烽火连劫"),("谋略",23,"纵横捭阖"),("谋略",24,"依山据险"),
        ("内政",28,"募兵军制"),("内政",29,"休养生息"),("内政",30,"宵禁律令"),("内政",31,"材士练兵"),("内政",32,"瓮城筑法"),
        ("人事",37,"王政律令"),("人事",38,"政简刑清"),("人事",39,"守时力民"),("人事",40,"生聚教训"),("人事",41,"本草医道"),("人事",42,"一夜良城"),("人事",43,"幕府协同")
    ];

    public static (string Group, int Id, string Name, int Default)[] WeightRows(
        bool mufu, IReadOnlyDictionary<int, int> defaults) =>
        Effects.Where(effect => effect.Id != 43 || mufu)
            .Select(effect => (effect.Group, effect.Id, effect.Name, defaults[effect.Id])).ToArray();

    public static int[] CurveDefaults(IReadOnlyList<int> defaults)
    {
        if (defaults.Count != 6 || defaults.Any(value => value is < 1 or > 100))
            throw new ArgumentException("默认曲线必须包含六个 1–100 的整数。");
        return defaults.ToArray();
    }

    public static bool ManageTrade(bool supported, bool enabled) => supported || enabled;
    public static bool RefreshTraits(bool supported, bool previous, bool requested) =>
        supported && (previous || requested);
    public static bool HasConflict(bool refresh, Func<bool> editing, Func<bool> dirty) =>
        refresh && editing() && dirty();

    public static bool TradeAvailable(bool hasExe, bool supported) => hasExe && supported;
    public static bool MissingBackup(string detail) => detail.Contains("缺少原版备份", StringComparison.Ordinal);
    public static bool Unknown(bool hasExe, string detail) => !hasExe || MissingBackup(detail) ||
        detail.Contains("不匹配", StringComparison.Ordinal) || detail.Contains("无法", StringComparison.Ordinal);
    public static bool CanDisableExisting(string? issue, bool enabled) => issue is null || enabled;
    public static bool TryCurvePoint(string text, out int value) =>
        int.TryParse(text, out value) && value is >= 1 and <= 100;

    public static bool TryCurve(IReadOnlyList<string> inputs, out int[] result)
    {
        result = [];
        if (inputs.Count != 6) return false;
        var values = new int[6];
        for (int i = 0; i < values.Length; i++)
            if (!TryCurvePoint(inputs[i], out values[i])) return false;
        result = values;
        return true;
    }

    public static bool TryWeights(IReadOnlyDictionary<int, int> current,
        IReadOnlyDictionary<int, string> inputs, out Dictionary<int, int> result, out int invalidId)
    {
        result = new(current);
        var values = new Dictionary<int, int>();
        foreach (var (id, text) in inputs)
        {
            if (!int.TryParse(text, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int value) || value is < 0 or > 100)
            {
                invalidId = id;
                return false;
            }
            values[id] = value;
        }
        foreach (var (id, value) in values) result[id] = value;
        invalidId = 0;
        return true;
    }
}
