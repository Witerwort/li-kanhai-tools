using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace QuhaiSharedEditor;

internal sealed record FormationDefinition(int Id, string Name, string Pinyin, int PhysicalIndex);

internal sealed record FormationRecord(
    FormationDefinition Definition,
    int PinyinOffset,
    string Role,
    IReadOnlyDictionary<string, int> FieldOffsets,
    IReadOnlyDictionary<string, int> Values);

internal sealed record FieldChange(
    int FormationId,
    string FormationName,
    string Field,
    string Label,
    int Offset,
    int Before,
    int After);

internal sealed record ChecksumState(bool Valid, uint Stored, int ExpectedBodySum, int ActualBodySum);

internal sealed class SharedScenarioDocument
{
    public required string InputPath { get; init; }
    public required byte[] OriginalBytes { get; init; }
    public required IReadOnlyList<FormationRecord> Formations { get; init; }
    public required ChecksumState? Checksum { get; init; }
    public string InputSha256 => SharedScenarioCodec.Sha256(OriginalBytes);
}

internal sealed record BuildResult(
    byte[] Bytes,
    IReadOnlyList<FieldChange> Changes,
    uint ChecksumBefore,
    uint ChecksumAfter,
    int BodyByteSum,
    string OutputSha256);

internal static class SharedScenarioCodec
{
    private static readonly byte[] Signature = Encoding.ASCII.GetBytes("SN14SCEXVER0001\0");
    // Physical records are contiguous at 0x97 bytes. The editable entries
    // combine the ten screenshot entries with the five interleaved entries.
    private const int PhysicalRecordStride = 0x97;
    private const int ChecksumOffset = 0x1cf;
    private const int BodyOffset = 0x2f2;
    private static readonly BigInteger ChecksumModulus = new(0x3fde03a3);
    private static readonly BigInteger ChecksumVerifyExponent = new(0x220f799);
    private static readonly BigInteger ChecksumWriteExponent = new(0xaa4d601);

    internal static readonly IReadOnlyList<FormationDefinition> FormationDefinitions =
    [
        new(10, "丹阳", "Danyang", 0), new(11, "射手", "Sheshou", 2),
        new(12, "虎铠", "Hukai", 4), new(13, "铁车", "Tieche", 6),
        new(14, "冲车", "Chongch", 8), new(15, "舟舸", "Zhouge", 10),
        new(16, "楼船", "Louchua", 12), new(17, "民兵", "Minbing", 14),
        new(18, "输船", "Shuchua", 19), new(19, "运送", "Yunsong", 18),
        new(20, "突骑", "Tuqi", 1), new(21, "盾卫", "Dunwei", 3),
        new(22, "大戟", "Daji", 5), new(23, "井阑", "Jinglan", 7),
        new(24, "霹雳", "Pili", 9), new(25, "蒙冲", "Mengcho", 11), new(26, "四夷", "Siyi", 13)
    ];

    internal static readonly IReadOnlyDictionary<string, (string Label, int RelativeOffset, int Width, int Scale)> Fields =
        new Dictionary<string, (string, int, int, int)>
        {
            ["cost"] = ("费用", 0x83, 2, 1),
            ["ranged"] = ("远距离", 0x8f, 1, 1),
            ["capture3"] = ("占领幅度3", 0x6a, 1, 100),
            ["capture5"] = ("占领幅度5", 0x6b, 1, 100),
            ["mobility"] = ("机动", 0x69, 1, 1),
            ["armyAttack"] = ("攻军", 0x6d, 1, 1),
            ["defense"] = ("防御", 0x70, 1, 1),
            ["siegeTroops"] = ("攻城", 0x6e, 1, 1),
            ["siegeDurability"] = ("破城", 0x6f, 1, 1)
        };

    public static SharedScenarioDocument Load(string path, bool verifyIntegrity = true) =>
        ReadDocument(path, File.ReadAllBytes(path), verifyIntegrity);

    private static SharedScenarioDocument ReadDocument(string path, byte[] bytes, bool verifyIntegrity)
    {
        if (bytes.Length < 0x200 || !bytes.AsSpan(4, Signature.Length).SequenceEqual(Signature))
            throw new InvalidDataException("不是受支持的曲海金戈展开版 fixdataex.s14：文件标记不匹配。");

        ChecksumState? checksum = verifyIntegrity ? VerifyChecksum(bytes) : null;
        if (checksum is { Valid: false })
            throw new InvalidDataException($"文件完整性校验失败：正文和={checksum.ActualBodySum}，校验字段解出={checksum.ExpectedBodySum}。");

        int firstAnchor = FindFormationTable(bytes);
        List<FormationRecord> records = [];
        for (int index = 0; index < FormationDefinitions.Count; index++)
        {
            int anchor = firstAnchor + FormationDefinitions[index].PhysicalIndex * PhysicalRecordStride;
            Dictionary<string, int> offsets = Fields.ToDictionary(x => x.Key, x => anchor + x.Value.RelativeOffset);
            Dictionary<string, int> values = offsets.ToDictionary(x => x.Key, x => ReadField(bytes, x.Value, x.Key));
            string role = Encoding.Unicode.GetString(bytes, anchor + 0x0e, 14).Split('\0')[0];
            records.Add(new FormationRecord(FormationDefinitions[index], anchor, role, offsets, values));
        }

        return new SharedScenarioDocument
        {
            InputPath = Path.GetFullPath(path),
            OriginalBytes = bytes,
            Formations = records,
            Checksum = checksum
        };
    }

    private static int FindFormationTable(byte[] bytes)
    {
        List<int> candidates = [];
        byte[] firstPattern = Encoding.Unicode.GetBytes(FormationDefinitions[0].Pinyin);
        for (int offset = 0; offset <= bytes.Length - firstPattern.Length; offset++)
        {
            if (!bytes.AsSpan(offset, firstPattern.Length).SequenceEqual(firstPattern)) continue;
            bool allMatch = true;
            for (int index = 0; index < FormationDefinitions.Count; index++)
            {
                byte[] expected = Encoding.Unicode.GetBytes(FormationDefinitions[index].Pinyin);
                int anchor = offset + FormationDefinitions[index].PhysicalIndex * PhysicalRecordStride;
                if (anchor + expected.Length > bytes.Length ||
                    !bytes.AsSpan(anchor, expected.Length).SequenceEqual(expected))
                {
                    allMatch = false;
                    break;
                }
            }
            if (allMatch) candidates.Add(offset);
        }

        if (candidates.Count != 1)
            throw new InvalidDataException($"无法唯一定位扩展阵型表：找到 {candidates.Count} 个候选。");
        return candidates[0];
    }

    public static BuildResult Build(SharedScenarioDocument document, IReadOnlyDictionary<int, IReadOnlyDictionary<string, int>> edits)
    {
        var (output, changes, checksumBefore, checksumAfter, bodySum) = ApplyEdits(document, edits);
        if (changes.Count == 0) throw new InvalidOperationException("数值没有变化，无需生成文件。");
        if (!VerifyChecksum(output).Valid)
            throw new InvalidDataException("内部错误：重算后的完整性校验未通过。");
        return new BuildResult(output, changes, checksumBefore, checksumAfter, bodySum, Sha256(output));
    }

    public static int SaveInPlace(SharedScenarioDocument document,
        IReadOnlyDictionary<int, IReadOnlyDictionary<string, int>> edits)
    {
        var changed = document.Formations.Where(record => edits.ContainsKey(record.Definition.Id))
            .ToDictionary(record => record.Definition.Id, record =>
                (IReadOnlyDictionary<string, int>)edits[record.Definition.Id]
                    .Where(field => record.Values[field.Key] != field.Value)
                    .ToDictionary(field => field.Key, field => field.Value));

        using var stream = new FileStream(document.InputPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        byte[] current = new byte[checked((int)stream.Length)];
        stream.ReadExactly(current);
        var latest = ReadDocument(document.InputPath, current, verifyIntegrity: false);
        var (output, changes, _, _, _) = ApplyEdits(latest, changed);
        if (changes.Count != 0)
        {
            stream.Position = 0;
            stream.Write(output);
        }
        return changes.Count;
    }

    private static (byte[] Bytes, List<FieldChange> Changes, uint Before, uint After, int BodySum) ApplyEdits(
        SharedScenarioDocument document, IReadOnlyDictionary<int, IReadOnlyDictionary<string, int>> edits)
    {
        byte[] output = (byte[])document.OriginalBytes.Clone();
        List<FieldChange> changes = [];

        foreach (FormationRecord record in document.Formations)
        {
            if (!edits.TryGetValue(record.Definition.Id, out IReadOnlyDictionary<string, int>? values)) continue;
            foreach ((string field, int after) in values)
            {
                if (!Fields.TryGetValue(field, out var metadata))
                    throw new InvalidDataException($"不支持的字段：{field}");
                int offset = record.FieldOffsets[field];
                int before = ReadField(output, offset, field);
                if (before == after) continue;
                if (!IsFieldValueValid(field, after))
                    throw new InvalidDataException($"{metadata.Label}超出可保存范围。");
                if (metadata.Width == 2)
                    BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(offset), (ushort)(after / metadata.Scale));
                else
                    output[offset] = (byte)(after / metadata.Scale);
                changes.Add(new FieldChange(record.Definition.Id, record.Definition.Name, field,
                    metadata.Label, offset, before, after));
            }
        }

        uint checksumBefore = BitConverter.ToUInt32(document.OriginalBytes, ChecksumOffset);
        int bodySum = BodyByteSum(output);
        uint checksumAfter = (uint)BigInteger.ModPow(bodySum, ChecksumWriteExponent, ChecksumModulus);
        BitConverter.GetBytes(checksumAfter).CopyTo(output, ChecksumOffset);

        return (output, changes, checksumBefore, checksumAfter, bodySum);
    }

    private static int ReadField(byte[] bytes, int offset, string field)
    {
        var metadata = Fields[field];
        return (metadata.Width == 2 ? BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset)) : bytes[offset])
            * metadata.Scale;
    }

    internal static bool IsFieldValueValid(string field, int value)
    {
        var metadata = Fields[field];
        int max = field == "ranged" ? 2 : metadata.Width == 2 ? ushort.MaxValue : byte.MaxValue;
        return value >= 0 && value % metadata.Scale == 0 && value / metadata.Scale <= max;
    }

    public static ChecksumState VerifyChecksum(byte[] bytes)
    {
        if (bytes.Length <= BodyOffset) throw new InvalidDataException("文件过短，无法读取共享剧本正文。");
        uint stored = BitConverter.ToUInt32(bytes, ChecksumOffset);
        int expected = (int)BigInteger.ModPow(stored, ChecksumVerifyExponent, ChecksumModulus);
        int actual = BodyByteSum(bytes);
        return new ChecksumState(expected == actual, stored, expected, actual);
    }

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    public static string CreateReportJson(SharedScenarioDocument document, string outputPath, BuildResult result)
    {
        var report = new
        {
            createdAt = DateTimeOffset.Now,
            input = document.InputPath,
            output = Path.GetFullPath(outputPath),
            inputSha256 = document.InputSha256,
            outputSha256 = result.OutputSha256,
            sizeUnchanged = document.OriginalBytes.Length == result.Bytes.Length,
            changes = result.Changes.Select(c => new
            {
                formationId = c.FormationId,
                formationName = c.FormationName,
                field = c.Field,
                label = c.Label,
                offset = c.Offset,
                offsetHex = $"0x{c.Offset:X}",
                before = c.Before,
                after = c.After
            }),
            checksum = new
            {
                offsetHex = $"0x{ChecksumOffset:X}",
                before = $"0x{result.ChecksumBefore:X8}",
                after = $"0x{result.ChecksumAfter:X8}",
                bodyByteSum = result.BodyByteSum,
                verified = true
            }
        };
        return JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
    }

    private static int BodyByteSum(byte[] bytes)
    {
        int sum = 0;
        for (int offset = BodyOffset; offset < bytes.Length; offset++) sum = (sum + bytes[offset]) & 0xffff;
        return sum;
    }
}
