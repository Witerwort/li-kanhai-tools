namespace LiKanhaiTools;

internal sealed partial class RosterDocument
{
    internal const string CommonFile = "edithpdataexSC.s14";
    private const int CommonSize = 152, HistoricalCount = 1000;
    private RosterDocument? reference;
    private readonly Dictionary<int, string> referenceNames = [];
    internal string? LastBackup { get; private set; }

    // 通用记录没有姓名及内心。只从同编号的剧本武将复制确认的基础字段。
    private static readonly (int To, int From, int Size)[] CommonFields =
    [
        (0x3A, 0xCC, 2), (0x3C, 0x110, 1), (0x3D, 0x113, 4),
        (0x41, 0x118, 6), (0x47, 0xD0, 4), (0x4D, 0x11F, 33),
        (0x6E, 0xDE, 5), (0x73, 0xE8, 18), (0x85, 0xFA, 14),
        (0x93, 0x14A, 1), (0x94, 0x108, 1), (0x95, 0x164, 1), (0x96, 0x10B, 1)
    ];

    private static byte[] EmptyCommon()
    {
        var empty = new byte[CommonSize];
        empty[2] = 4;
        empty.AsSpan(0x6E, 5).Fill(50);
        return empty;
    }

    internal static void RequireRegular(string path)
    {
        for (string? current = System.IO.Path.GetFullPath(path); current != null;
            current = System.IO.Path.GetDirectoryName(current))
            if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException($"不能使用链接文件或目录：{current}");
    }

    private void ValidateCommon()
    {
        RequireRegular(Path);
        var file = new FileInfo(Path);
        if (!file.Name.Equals(CommonFile, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(file.Directory?.Name, "Saves", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(file.Directory?.Parent?.Parent?.Name, "Profile", StringComparison.OrdinalIgnoreCase) ||
            Data.Length != CommonSize * 1100)
            throw new InvalidDataException("请选择当前账号 Saves 下完整的通用武将文件。");
        var empty = EmptyCommon();
        for (int i = 0; i < HistoricalCount; i++)
        {
            int at = i * CommonSize;
            if (ReadWord(at + 2) != 4 || (ReadWord(at) == 0
                ? !Data.AsSpan(at, CommonSize).SequenceEqual(empty) : ReadWord(at) != i + 1))
                throw new InvalidDataException($"通用武将第 {i + 1} 槽的编号、版本或空槽内容不符。");
        }
    }

    internal void AttachScenario(RosterDocument scenario)
    {
        if (Kind != RosterKind.CommonOfficer || scenario.Kind != RosterKind.ScenarioOfficer || reference != null)
            throw new InvalidDataException("通用武将参考剧本无效。");
        RequireRegular(scenario.Path);
        reference = scenario;
        foreach (var row in scenario.Entries().Where(row => row.Id is >= 1 and <= HistoricalCount))
        {
            if (!referenceNames.TryAdd(row.Id, row.Name))
                throw new InvalidDataException($"参考剧本的武将编号 {row.Id} 重复。");
            if (string.IsNullOrWhiteSpace(row.Name) || IsOverridden(row.Id)) continue;
            int at = (row.Id - 1) * CommonSize;
            // 仅供预览。保存时以账号原文件为底稿，只覆盖实际编辑的一条。
            foreach (var field in CommonFields)
                scenario.Data.AsSpan(row.Offset + field.From, field.Size).CopyTo(Data.AsSpan(at + field.To));
        }
    }

    internal bool IsOverridden(int id) => Kind == RosterKind.CommonOfficer && id is >= 1 and <= HistoricalCount &&
        ReadWord((id - 1) * CommonSize) == id;

    private IEnumerable<RosterEntry> CommonEntries()
    {
        for (int id = 1; id <= HistoricalCount; id++)
        {
            bool active = IsOverridden(id);
            if (!referenceNames.TryGetValue(id, out var name) && !active) continue;
            if (reference != null && string.IsNullOrWhiteSpace(name)) continue;
            yield return new(id, (id - 1) * CommonSize, name ?? "", active ? "已设通用" : "参考剧本");
        }
    }

    internal void RequireCurrent()
    {
        RequireRegular(Path);
        if (original == null || !File.ReadAllBytes(Path).AsSpan().SequenceEqual(original))
            throw new IOException($"来源已变化，请重新载入：{Path}");
    }

    internal void BackupOfficer()
    {
        EnsureCustomGameClosed();
        RequireCurrent();
        reference?.RequireCurrent();
        var path = Path + ".kanhai-" + Guid.NewGuid().ToString("N") + ".bak";
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(original!);
            stream.Flush(true);
        }
        if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(original))
            throw new IOException("武将备份回读失败，已停止保存。");
        LastBackup = path;
    }

    internal byte[] CommonDefaults(int id)
    {
        var bytes = ResetCommon(id);
        var row = reference!.Entries().Single(x => x.Id == id);
        foreach (var field in CommonFields)
            reference.Data.AsSpan(row.Offset + field.From, field.Size).CopyTo(bytes.AsSpan((id - 1) * CommonSize + field.To));
        return bytes;
    }

    internal byte[] ResetCommon(int id)
    {
        if (!IsOverridden(id) || !referenceNames.ContainsKey(id))
            throw new InvalidDataException("未找到已设置的通用武将。");
        var result = Data.ToArray();
        EmptyCommon().CopyTo(result, (id - 1) * CommonSize);
        return result;
    }

    private void SaveCommon(byte[] edited)
    {
        if (reference == null || edited.Length != Data.Length || !edited.AsSpan(HistoricalCount * CommonSize)
                .SequenceEqual(Data.AsSpan(HistoricalCount * CommonSize)))
            throw new InvalidDataException("通用武将来源或保留区异常。");
        int id = Enumerable.Range(1, HistoricalCount).Where(n =>
            !edited.AsSpan((n - 1) * CommonSize, CommonSize).SequenceEqual(Data.AsSpan((n - 1) * CommonSize, CommonSize))).Single();
        if (!referenceNames.TryGetValue(id, out var name) || string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("参考剧本没有对应的武将。");
        int at = (id - 1) * CommonSize;
        var target = original!.ToArray();
        var row = edited.AsSpan(at, CommonSize);
        if (IsOverridden(id) && row.SequenceEqual(EmptyCommon())) row.CopyTo(target.AsSpan(at));
        else
        {
            foreach (var field in CommonFields)
                row.Slice(field.To, field.Size).CopyTo(target.AsSpan(at + field.To));
            PutWord(target, at, id);
        }
        BackupOfficer();
        reference.RequireCurrent();
        TacticFileTransaction.Commit([new(Path, original!, target)]);
    }
}
