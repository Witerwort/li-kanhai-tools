namespace LiKanhaiTools;

internal static class LiveOfficerRules
{
    private const byte NotDebuted = 7;
    private const byte Dead = 9;

    internal static void RequireText(string value, string name, int max)
    {
        if (value.Length > max || value.Any(char.IsControl))
            throw new InvalidDataException($"{name}须为不超过 {max} 个字的文本。");
    }

    internal static int[] Numbers(string value, string name, int count, int min, int max)
    {
        var items = value.Split([',', '，', '、', ' ', '\t'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (items.Length > count || (count == 1 && items.Length != 1))
            throw new InvalidDataException($"{name}最多可填 {count} 项。");
        var numbers = new int[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            if (!int.TryParse(items[i], out int number) || number < min || number > max)
                throw new InvalidDataException($"{name}须填写 {min}–{max} 的整数。");
            numbers[i] = number;
        }
        return numbers;
    }

    internal static uint FormationBits(IEnumerable<int> formations)
    {
        uint bits = 0;
        foreach (int id in formations)
        {
            if (id is < 1 or > 10) throw new InvalidDataException("阵型编号应在 1–10 之间。");
            bits |= 1u << id;
        }
        return bits;
    }

    internal static void RequireTransferForce(int forceId)
    {
        if (forceId == 0) throw new InvalidOperationException("现役武将调动须选择目标势力。");
    }

    internal static void RequirePlacement(int city, int corps, int corpsCount, byte state, bool transfer)
    {
        if (city is < 1 or > 46 || corps is < 0 || corps >= corpsCount ||
            (transfer ? state != 4 || corps == 0 : state is not (NotDebuted or Dead or 5)))
            throw new InvalidOperationException("该武将状态或目标城市不支持此次调动。");
    }

    internal static void RequireSeparatePlacement(int changes, bool hasFormations)
    {
        if (changes != 0 || hasFormations)
            throw new InvalidOperationException("请先应用武将属性，再单独操作登场。");
    }

    internal static (ushort? Debut, ushort? Birth, ushort? Death) Years(byte state, ushort year, ushort debut,
        ushort birth, ushort death)
    {
        if (state is not (NotDebuted or Dead)) return default;
        return (debut > year || debut == 0 ? year : null,
            birth != 0 && birth > year - 15 ? (ushort)Math.Max(0, year - 15) : null,
            death != 350 && death <= year ? (ushort)350 : null);
    }

    internal static byte InitialLoyalty(bool fixedLoyalty, int corps) =>
        fixedLoyalty ? (byte)255 : corps == 0 ? (byte)0 : (byte)100;

    internal static bool IsForeign(int force, int city) => force is >= 46 and <= 50 || city is >= 47 and <= 51;

    internal static bool RelationshipCandidate(bool foreign, byte status, ushort debut, int year) =>
        !foreign && status is > 0 and not NotDebuted and not Dead && debut <= year;

    internal static bool RelationshipSubject(bool foreign, byte status) =>
        !foreign && status is > 0 and not Dead;
}
