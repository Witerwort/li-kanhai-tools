namespace LiKanhaiTools;

internal sealed class CapacityViewModel
{
    public static string? ConfigPath(string root) =>
        string.IsNullOrWhiteSpace(root) ? null : Path.Combine(root, "kanhai-policy.json");

    private readonly int?[,] _cells = new int?[2, 30];

    public (int[] Initial, int[] Maximum) Load(string config, string preset, Func<string, bool> exists,
        Func<string, (int[] Initial, int[] Maximum)> read) =>
        Restore(() => read(exists(config) ? config : preset));

    public (int[] Initial, int[] Maximum) Restore(Func<(int[] Initial, int[] Maximum)> read)
    {
        var (initial, maximum) = read();
        if (!CapacityRules.Valid(initial, maximum))
            throw new InvalidDataException("施政格子配置无效，已保留原文件。");
        for (int i = 0; i < initial.Length; i++)
        {
            _cells[0, i] = initial[i];
            _cells[1, i] = maximum[i];
        }
        return Snapshot();
    }

    public (int[] Initial, int[] Maximum) Save(bool personal, string config, string preset,
        Action<string, int[], int[]> write)
    {
        var value = Snapshot();
        write(personal ? preset : config, value.Initial.ToArray(), value.Maximum.ToArray());
        return value;
    }

    public string Update(int stage, int index, string text)
    {
        _cells[stage, index] = CapacityRules.Parse(text, out int value) ? value : null;
        int first = index / 5 * 5;
        int total = 0;
        for (int i = first; i < first + 5; i++)
        {
            if (_cells[stage, i] is not int cell) return "—";
            total += cell;
        }
        return total.ToString();
    }

    public (int[] Initial, int[] Maximum) Snapshot()
    {
        int[] initial = new int[30], maximum = new int[30];
        for (int i = 0; i < 30; i++)
        {
            initial[i] = _cells[0, i] ?? -1;
            maximum[i] = _cells[1, i] ?? -1;
        }
        if (!CapacityRules.Valid(initial, maximum))
            throw new ArgumentException("请输入0–7整数，且初始不能大于最终");
        return (initial, maximum);
    }
}
