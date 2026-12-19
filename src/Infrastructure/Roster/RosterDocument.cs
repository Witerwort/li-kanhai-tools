using System.Buffers.Binary;
using System.IO;
using System.Text;
using QuhaiPersonalityEditor;
using RulerSwitch;

namespace LiKanhaiTools;

internal enum RosterKind { FixedPersonality, CustomPersonality, ScenarioOfficer, CustomOfficer }

internal sealed record RosterEntry(int Id, int Offset, string Name, string Detail)
{
    public string Label => $"{Id:D4}  {Name}";
}

internal sealed class RosterDocument
{
    public static readonly string[] HeartNames =
        ["好战", "情义", "名声", "资金", "军粮", "士兵", "能力倾向", "外交", "汉朝", "野心", "计策", "建设"];
    private const int ScenarioStart = 0xABE8;
    private const int ScenarioCount = 1651;
    private const int ScenarioRecordSize = 363;
    private const int OfficerSize = 1153;
    private const int OfficerCount = 150;
    private const int PersonalitySize = 63;
    private const int PersonalityCount = 100;
    private const int OfficerPrefix = OfficerSize * OfficerCount;
    private static readonly int[] NonSupplyHeartSlots = [0, 1, 2, 6, 7, 8, 9, 10, 11];
    private const uint HeartTag = 0xA7800000;
    private const uint HeartMask = 0x007FFFFF;

    private readonly byte[]? original;
    public byte[] Data { get; }
    public string Path { get; }
    public RosterKind Kind { get; }
    public int FixedPersonalityCount { get; }

    public RosterDocument(string path, RosterKind kind, int fixedCount = 256, bool requireExisting = false)
    {
        Path = path;
        Kind = kind;
        FixedPersonalityCount = fixedCount;
        original = requireExisting || File.Exists(path) ? File.ReadAllBytes(path) : null;
        Data = original is null ? CreateEmpty(kind) : (byte[])original.Clone();
        switch (Kind)
        {
            case RosterKind.FixedPersonality:
                FixedPersonalityCount = ReadFixedPersonalityCount(path);
                break;
            case RosterKind.ScenarioOfficer:
                Data = DecodeScenario(Data);
                break;
            case RosterKind.CustomOfficer:
                ValidateCustomOfficers();
                break;
            case RosterKind.CustomPersonality:
                ValidateCustomPersonalities(fixedCount);
                break;
        }
    }

    private int ReadFixedPersonalityCount(string path)
    {
        TacticDataService.ValidateFile(Data, path);
        if (Data.Length < PersonalityCodec.TableStart + 259 * PersonalityCodec.RecordSize
            || ReadText(PersonalityCodec.TableStart, 12) != "无效")
            throw new InvalidDataException("共享剧本的个性表格式不匹配。");
        return ReadText(PersonalityCodec.TableStart + 256 * PersonalityCodec.RecordSize, 12).Length == 0 ? 256 : 259;
    }

    private static byte[] DecodeScenario(byte[] data)
    {
        if (data.Length < TacticDataService.BodyOffset + LwcCodec.HeaderSize ||
            ReadUInt32(data, 0) != 92 || Encoding.ASCII.GetString(data, 4, 16) != TacticDataService.HeaderMagic)
            throw new InvalidDataException("请选择曲海 v92 剧本 scedaex*.s14。");
        data = LwcCodec.Decompress(data.AsSpan(TacticDataService.BodyOffset));
        if (data.Length < ScenarioStart + ScenarioCount * ScenarioRecordSize + 4 ||
            ReadUInt32(data, 0) != 92 || ReadUInt32(data, ScenarioStart - 4) != ScenarioCount ||
            ReadUInt32(data, ScenarioStart + ScenarioCount * ScenarioRecordSize) != 11)
            throw new InvalidDataException("剧本武将段格式不匹配。");
        return data;
    }

    private void ValidateCustomOfficers()
    {
        if (Data.Length < OfficerPrefix) throw new InvalidDataException("自建武将文件长度异常。");
        ValidateHeartFooter(Data);
        for (int i = 0; i < OfficerCount; i++)
        {
            int at = i * OfficerSize;
            int id = ReadWord(at);
            if (ReadWord(at + 2) != 4 || (id != 0 && id != 3001 + i))
                throw new InvalidDataException("自建武将编号或版本不匹配。");
        }
    }

    private void ValidateCustomPersonalities(int fixedCount)
    {
        if (Data.Length != PersonalityCount * PersonalitySize)
            throw new InvalidDataException("自建个性文件长度异常。");
        var ids = new HashSet<int>();
        for (int i = 0; i < PersonalityCount; i++)
        {
            int at = i * PersonalitySize;
            if (Data[at] != 2 || Data[at + 2] > 1 ||
                (Data[at + 2] == 1 && (256 + Data[at + 1] < fixedCount ||
                    Data[at + 1] >= PersonalityCount || !ids.Add(Data[at + 1]))))
                throw new InvalidDataException("自建个性编号与当前游戏个性表不兼容。");
        }
    }

    public IEnumerable<RosterEntry> Entries()
    {
        int count = Kind switch
        {
            RosterKind.CustomPersonality => PersonalityCount,
            RosterKind.FixedPersonality => FixedPersonalityCount,
            RosterKind.CustomOfficer => OfficerCount,
            _ => ScenarioCount
        };
        for (int i = 0; i < count; i++)
        {
            int at = RecordOffset(i);
            switch (Kind)
            {
                case RosterKind.FixedPersonality:
                    yield return new(i, at, ReadText(at, 12), ReadText(at + 44, 104));
                    break;
                case RosterKind.CustomPersonality when Data[at + 2] == 1:
                    yield return new(256 + Data[at + 1], at, ReadText(at + 3, 12), "自建个性");
                    break;
                case RosterKind.ScenarioOfficer when ReadWord(at + 0xCE) != 0:
                    yield return new(ReadWord(at + 0xCE), at, ReadText(at, 18) + ReadText(at + 18, 18), "剧本武将");
                    break;
                case RosterKind.CustomOfficer when ReadWord(at) != 0:
                    yield return new(ReadWord(at), at, ReadText(at + 4, 18) + ReadText(at + 22, 18), "自建武将");
                    break;
            }
        }
    }

    public RosterEntry NewEntry()
    {
        if (Kind == RosterKind.CustomPersonality)
        {
            int index = Enumerable.Range(0, PersonalityCount).FirstOrDefault(i => Data[RecordOffset(i) + 2] == 0, -1);
            int id = Enumerable.Range(FixedPersonalityCount, 356 - FixedPersonalityCount).Except(Entries().Select(e => e.Id)).FirstOrDefault(-1);
            if (index >= 0 && id >= 0) return new(id, RecordOffset(index), "", "自建个性");
        }
        else if (Kind == RosterKind.CustomOfficer)
        {
            int index = Enumerable.Range(0, OfficerCount).FirstOrDefault(i => ReadWord(RecordOffset(i)) == 0, -1);
            if (index >= 0) return new(3001 + index, RecordOffset(index), "", "自建武将");
        }
        throw new InvalidOperationException("没有可用的自建槽位。");
    }

    private int RecordOffset(int index) => Kind switch
    {
        RosterKind.FixedPersonality => PersonalityCodec.TableStart + index * PersonalityCodec.RecordSize,
        RosterKind.CustomPersonality => index * PersonalitySize,
        RosterKind.CustomOfficer => index * OfficerSize,
        _ => ScenarioStart + index * ScenarioRecordSize
    };

    public string ReadText(int offset, int length) => TacticDataService.DecodeText(Data, offset, length);
    public ushort ReadWord(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(offset));
    private static uint ReadUInt32(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));

    public static void PutWord(byte[] bytes, int offset, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), checked((ushort)value));

    public static void PutText(byte[] bytes, int offset, int length, string value)
    {
        if (value.Length * 2 >= length || value.Any(char.IsControl))
            throw new InvalidDataException($"文字最多可用 {length / 2 - 1} 个字符，且不可包含控制字符。");
        if (TacticDataService.DecodeText(bytes, offset, length) == value) return;
        var field = bytes.AsSpan(offset, length);
        field.Clear();
        new UnicodeEncoding(false, false, true).GetBytes(value, field);
    }

    public void Save(byte[] edited)
    {
        if (Data.AsSpan().SequenceEqual(edited)) return;
        byte[] output = edited;
        switch (Kind)
        {
            case RosterKind.FixedPersonality:
                TacticDataService.WriteChecksum(output);
                TacticDataService.ValidateFile(output);
                break;
            case RosterKind.ScenarioOfficer:
                byte[] compressed = LwcCodec.Compress(edited);
                if (!LwcCodec.Decompress(compressed).AsSpan().SequenceEqual(edited))
                    throw new InvalidDataException("剧本重新压缩后校验失败。");
                output = [.. original!.AsSpan(0, TacticDataService.BodyOffset), .. compressed];
                break;
            case RosterKind.CustomOfficer when output.Length > OfficerPrefix:
                BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(OfficerPrefix + 12), Crc32(output.AsSpan(0, OfficerPrefix)));
                BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(output.Length - 4), Crc32(output.AsSpan(OfficerPrefix, output.Length - OfficerPrefix - 4)));
                ValidateHeartFooter(output);
                break;
        }
        if (original is not null)
        {
            TacticFileTransaction.Commit([new(Path, original, output)]);
            return;
        }
        string temp = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, output);
            File.Move(temp, Path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public void ExportVanOfficerFile(string destination)
    {
        if (Kind != RosterKind.CustomOfficer) throw new InvalidOperationException("请先载入自建武将档。");
        if (File.Exists(destination)) throw new IOException("请选择新文件位置，已有文件不会被覆盖。");
        using var file = new FileStream(destination, FileMode.CreateNew);
        file.Write(Data, 0, OfficerPrefix);
    }

    public bool HasCustomHeartExtension => Kind == RosterKind.CustomOfficer && Data.Length > OfficerPrefix;

    public void ClearCustomHearts()
    {
        if (Kind != RosterKind.CustomOfficer) throw new InvalidOperationException("请先载入自建武将档。");
        if (!HasCustomHeartExtension) return;
        EnsureCustomGameClosed();
        Save(Data.AsSpan(0, OfficerPrefix).ToArray());
    }

    public void ImportVanOfficerFile(string source)
    {
        if (Kind != RosterKind.CustomOfficer) throw new InvalidOperationException("请先载入自建武将档。");
        EnsureCustomGameClosed();
        var incoming = new RosterDocument(source, RosterKind.CustomOfficer, requireExisting: true);
        if (incoming.Data.Length != OfficerPrefix) throw new InvalidDataException("请选择 172,950 字节的 V 大兼容副本。");
        if (Data.Length == OfficerPrefix) { Save(incoming.Data); return; }

        var retained = new List<byte>();
        for (int at = OfficerPrefix + 16; at < Data.Length - 4; at += 8)
        {
            int slotOffset = ReadWord(at) * OfficerSize;
            if (incoming.ReadWord(slotOffset) != 0 && incoming.ReadWord(slotOffset) == ReadWord(slotOffset))
                retained.AddRange(Data.AsSpan(at, 8).ToArray());
        }
        byte[] merged = [.. incoming.Data, .. Data.AsSpan(OfficerPrefix, 16), .. retained, 0, 0, 0, 0];
        PutWord(merged, OfficerPrefix + 10, retained.Count / 8);
        Save(merged);
    }

    public void EnsureCustomGameClosed()
    {
        if (Kind is not (RosterKind.CustomOfficer or RosterKind.CustomPersonality)) return;
        var processes = System.Diagnostics.Process.GetProcesses();
        try
        {
            if (processes.Any(process => process.ProcessName.StartsWith("SAN14PK_", StringComparison.OrdinalIgnoreCase)))
                throw new IOException("请先退出游戏，再写入自建内容。");
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static byte[] CreateEmpty(RosterKind kind)
    {
        if (kind == RosterKind.CustomPersonality)
        {
            var data = new byte[PersonalityCount * PersonalitySize];
            for (int i = 0; i < PersonalityCount; i++) data[i * PersonalitySize] = 2;
            return data;
        }
        if (kind == RosterKind.CustomOfficer)
        {
            var data = new byte[OfficerPrefix];
            for (int i = 0; i < OfficerCount; i++)
            {
                int at = i * OfficerSize;
                data[at + 2] = 4;
                data.AsSpan(at + 0x6E, 5).Fill(50);
            }
            return data;
        }
        throw new FileNotFoundException("找不到剧本文件。");
    }

    public int[]? ReadCustomHeart(int id)
    {
        int slot = id - 3001;
        if (Kind != RosterKind.CustomOfficer || slot is < 0 or >= OfficerCount || Data.Length == OfficerPrefix)
            return null;
        for (int at = OfficerPrefix + 16; at < Data.Length - 4; at += 8)
        {
            if (ReadWord(at) != slot) continue;
            uint token = ReadUInt32(Data, at + 4) & HeartMask;
            var values = new int[12];
            values[3 + token % 3] = 20;
            token /= 3;
            foreach (int i in NonSupplyHeartSlots)
            {
                values[i] = (int)(token % 5) * 10 - 20;
                token /= 5;
            }
            return values;
        }
        return null;
    }

    public byte[] WriteCustomHeart(byte[] edited, int id, int[] values)
    {
        int slot = id - 3001;
        if (Kind != RosterKind.CustomOfficer || slot is < 0 or >= OfficerCount)
            throw new InvalidOperationException("自建武将槽位无效。");
        int material = Array.IndexOf(values, 20, 3, 3);
        if (material < 0 || Enumerable.Range(3, 3).Any(i => i != material && values[i] != 0) ||
            NonSupplyHeartSlots.Any(i => values[i] is < -20 or > 20 || values[i] % 10 != 0))
            throw new InvalidDataException("自建武将的固定内心须在资金、军粮、士兵三项中选一项为 +20，另外两项为 0。其余内心可填 -20、-10、0、10、20。");

        uint value = 0, scale = 1;
        foreach (int i in NonSupplyHeartSlots)
        {
            value += (uint)((values[i] + 20) / 10) * scale;
            scale *= 5;
        }
        var entries = new SortedDictionary<int, uint>();
        for (int at = OfficerPrefix + 16; at < edited.Length - 4; at += 8)
            entries[BinaryPrimitives.ReadUInt16LittleEndian(edited.AsSpan(at))] = ReadUInt32(edited, at + 4);
        entries[slot] = HeartTag | (value * 3 + (uint)(material - 3));

        var result = new byte[OfficerPrefix + 20 + entries.Count * 8];
        edited.AsSpan(0, OfficerPrefix).CopyTo(result);
        "KHHEART\u0001"u8.CopyTo(result.AsSpan(OfficerPrefix));
        PutWord(result, OfficerPrefix + 8, 1);
        PutWord(result, OfficerPrefix + 10, entries.Count);
        int offset = OfficerPrefix + 16;
        foreach (var entry in entries)
        {
            PutWord(result, offset, entry.Key);
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(offset + 4), entry.Value);
            offset += 8;
        }
        return result; // Save recalculates the prefix and footer CRC.
    }

    private static void ValidateHeartFooter(byte[] bytes)
    {
        if (bytes.Length == OfficerPrefix) return;
        var footer = bytes.AsSpan(OfficerPrefix);
        if (footer.Length < 20 || !footer[..8].SequenceEqual("KHHEART\u0001"u8) ||
            BinaryPrimitives.ReadUInt16LittleEndian(footer[8..]) != 1 ||
            footer.Length != 20 + BinaryPrimitives.ReadUInt16LittleEndian(footer[10..]) * 8 ||
            ReadUInt32(bytes, OfficerPrefix + 12) != Crc32(bytes.AsSpan(0, OfficerPrefix)) ||
            ReadUInt32(bytes, bytes.Length - 4) != Crc32(footer[..^4]))
            throw new InvalidDataException("自建武将内心扩展格式或校验不匹配。");
        ValidateHeartSlots(footer);
    }

    private static void ValidateHeartSlots(ReadOnlySpan<byte> footer)
    {
        var slots = new HashSet<int>();
        for (int at = 16; at < footer.Length - 4; at += 8)
        {
            int slot = BinaryPrimitives.ReadUInt16LittleEndian(footer[at..]);
            uint token = BinaryPrimitives.ReadUInt32LittleEndian(footer[(at + 4)..]);
            if (slot >= OfficerCount || !slots.Add(slot) || BinaryPrimitives.ReadUInt16LittleEndian(footer[(at + 2)..]) != 0 ||
                (token & ~HeartMask) != HeartTag || (token & HeartMask) >= 5_859_375)
                throw new InvalidDataException("自建武将内心扩展中存在无效记录。");
        }
    }

    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }
}
