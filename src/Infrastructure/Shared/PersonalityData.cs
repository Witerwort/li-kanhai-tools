using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace QuhaiPersonalityEditor;

internal sealed class PersonalityRecord
{
    public required int Id { get; init; }
    public required int Offset { get; init; }
    public required string Name { get; set; }
    public required string Pinyin { get; set; }
    public required string Description { get; set; }
    public required byte[] Data { get; set; }
    public string OriginalFingerprint { get; init; } = "";
    public bool IsChanged => Fingerprint() != OriginalFingerprint;
    public string Fingerprint() => $"{Name}\0{Pinyin}\0{Description}\0{Convert.ToHexString(Data)}";
}

internal sealed record ChecksumState(bool Valid, uint Stored, int ExpectedBodySum, int ActualBodySum);

internal sealed class PersonalityDocument
{
    public required string InputPath { get; init; }
    public required byte[] OriginalBytes { get; init; }
    public required IReadOnlyList<PersonalityRecord> Records { get; init; }
    public required ChecksumState Checksum { get; init; }
    public string InputSha256 => PersonalityCodec.Sha256(OriginalBytes);
}

internal sealed record PersonalityChange(int Id, string Name, int Offset, string Field, string Before, string After);
internal sealed record PersonalityBuildResult(byte[] Bytes, IReadOnlyList<PersonalityChange> Changes, uint ChecksumBefore,
    uint ChecksumAfter, int BodyByteSum, string OutputSha256);

internal static class PersonalityCatalog
{
    public static readonly string[] Conditions =
    [
        "无", "自部队", "相邻友军生效", "相邻敌军生效", "粮道被切断", "异常状态", "混乱", "止步", "挑衅",
        "范围内友军", "范围内敌军", "有效范围", "兵器阵型", "运输部队", "大河", "森林/密林", "低山/山路等",
        "森林等/湿地/浅滩/河川", "毒沼", "大河以外", "兵力低于指定值", "范围内友军男性", "范围内敌军男性",
        "相邻友军男性", "相邻敌军男性", "撤退中", "被包围", "同势力指定武将出阵", "停留在府", "攻击时",
        "受到攻击时", "范围内友军数量", "范围内敌军数量", "陷阱有效范围", "己方势力范围", "面对大势力",
        "所有部队", "船舰与兵器除外", "范围内敌方异民族", "范围内友军被击破", "范围内敌军被击破",
        "撤退中（船舰、兵器除外）", "未知条件 42", "未知条件 43", "未知条件 44", "未知条件 45",
        "未知条件 46", "未知条件 47", "未知条件 48", "未知条件 49", "3格内不分敌我女性部队"
    ];

    public static readonly string[] Effects = BuildEffectNames();

    private static string[] BuildEffectNames()
    {
        string[] names = Enumerable.Range(0, 119).Select(i => $"未知效果 {i}").ToArray();
        string[] first =
        [
            "无", "莽撞效果", "胆小效果", "虚荣效果", "机动增减", "攻军增减", "攻城增减", "防御增减", "破城增减",
            "异常状态时间增减", "混乱时间增减", "止步时间增减", "挑衅时间增减", "士气衰减增减", "占领范围所需兵力减少",
            "区域官占领扩大", "训练担当效果增加", "募兵担当效果增加", "登用/探索所需天数减少", "全能力增减", "兵粮消耗减少",
            "异常状态无效", "混乱无效", "止步无效", "挑衅无效", "火伤无效/火计成功", "火伤减少/火计成功率增加",
            "陷阱伤害减少", "建设速度增加", "单挑发生优待", "单挑伤害增加", "旺盛效果", "运输量增加",
            "区域官开发增加", "区域官治安增加", "区域官人口增减", "区域官资金收入增减", "区域官兵粮收入增减",
            "区域官士兵收入增减", "区域官费用增减"
        ];
        first.CopyTo(names, 0);
        var known = new Dictionary<int, string>
        {
            [40] = "所受伤害减少", [41] = "战法伤害减少", [42] = "受普攻时概率使攻击者混乱",
            [43] = "所属据点耐久恢复优待", [44] = "所属都市伤兵恢复增加",
            [45] = "所属都市区域发展增加", [46] = "俸禄增减", [47] = "伤病概率降低", [48] = "同主义经验获得",
            [49] = "可建设石兵八阵", [50] = "提案优待", [51] = "无视ZOC", [53] = "不会负伤/战死",
            [54] = "不会被俘", [55] = "包围无效", [57] = "捕获概率增加", [62] = "回合开始恢复伤兵",
            [63] = "登用/探索优待", [64] = "外交优待", [65] = "计略优待", [66] = "所属都市不出现盗匪",
            [67] = "占卜效果", [68] = "所属都市反击伤害增加", [70] = "所属都市兵粮消耗减少",
            [71] = "所属都市固定资金收入", [72] = "所属都市固定兵粮收入", [74] = "所属都市治安增加",
            [75] = "能力经验增加", [76] = "主义经验增加", [77] = "指挥兵力增加", [79] = "士气增减",
            [80] = "回合开始士气增减", [81] = "解除陷阱", [82] = "负伤/战死概率增加", [83] = "乌桓亲善效果",
            [84] = "鲜卑亲善效果", [85] = "羌亲善效果", [86] = "山越亲善效果", [87] = "南蛮亲善效果",
            [94] = "运输机动增加", [96] = "断粮时异常状态无效", [98] = "异常战法成功/延长/解除陷阱",
            [99] = "异常状态战法成功率增减", [100] = "防止区域怀柔", [101] = "维持太守忠诚",
            [102] = "移动目标土地灭火", [103] = "对建筑伤害增加", [106] = "体力充足时接受单挑",
            [107] = "防止太守俘虏逃亡", [108] = "连携攻击参加概率优待", [109] = "击破部队获得资金",
            [110] = "击破部队获得兵粮", [111] = "伤兵比例增减", [112] = "军事设施伤害减少",
            [113] = "交易友好度增加", [114] = "交易天数减少", [115] = "伪报无效",
            [116] = "伪报时机动增加", [117] = "解除伪报", [118] = "伪报成功率增加"
        };
        foreach ((int id, string name) in known) names[id] = name;
        return names;
    }

    public static string ConditionName(byte id) => id < Conditions.Length ? Conditions[id] : $"未知条件 {id}";
    public static string EffectName(byte id) => id < Effects.Length ? Effects[id] : $"未知效果 {id}";
    public static string TypeName(byte value) => value switch { 0 => "0 无效", 1 => "1 正面", 2 => "2 负面", 3 => "3 固有/金色", _ => $"{value} 未知" };
}

internal static class PersonalityCodec
{
    private static readonly byte[] Signature = Encoding.ASCII.GetBytes("SN14SCEXVER0001\0");
    internal const int TableStart = 0x407b1;
    internal const int RecordSize = 0xa9;
    internal const int RecordCount = 259;
    internal const int NameOffset = 0;
    internal const int NameLength = 12;
    internal const int PinyinOffset = 0x0c;
    internal const int PinyinLength = 32;
    internal const int DescriptionOffset = 0x2c;
    internal const int DescriptionLength = 104;
    internal const int DataOffset = 0x94;
    internal const int DataLength = 0x15;
    private const int ChecksumOffset = 0x1cf;
    private const int BodyOffset = 0x2f2;
    private static readonly BigInteger ChecksumModulus = new(0x3fde03a3);
    private static readonly BigInteger ChecksumVerifyExponent = new(0x220f799);
    private static readonly BigInteger ChecksumWriteExponent = new(0xaa4d601);

    public static PersonalityDocument Load(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < TableStart + RecordCount * RecordSize || !bytes.AsSpan(4, Signature.Length).SequenceEqual(Signature))
            throw new InvalidDataException("不是受支持的曲海金戈展开版 fixdataex.s14。\n当前支持 V2.7/V2.8 简中共享扩展文件。");
        ChecksumState checksum = VerifyChecksum(bytes);
        if (!checksum.Valid)
            throw new InvalidDataException($"文件完整性校验失败：正文和={checksum.ActualBodySum}，校验字段解出={checksum.ExpectedBodySum}。");
        if (ReadUtf16(bytes, TableStart, NameLength) != "无效")
            throw new InvalidDataException("个性表锚点不匹配，拒绝按固定偏移写入。");

        List<PersonalityRecord> records = [];
        for (int id = 0; id < RecordCount; id++)
        {
            int offset = TableStart + id * RecordSize;
            var record = new PersonalityRecord
            {
                Id = id,
                Offset = offset,
                Name = ReadUtf16(bytes, offset + NameOffset, NameLength),
                Pinyin = ReadUtf16(bytes, offset + PinyinOffset, PinyinLength),
                Description = ReadUtf16(bytes, offset + DescriptionOffset, DescriptionLength),
                Data = bytes.AsSpan(offset + DataOffset, DataLength).ToArray()
            };
            record = new PersonalityRecord
            {
                Id = record.Id, Offset = record.Offset, Name = record.Name, Pinyin = record.Pinyin,
                Description = record.Description, Data = record.Data, OriginalFingerprint = record.Fingerprint()
            };
            records.Add(record);
        }
        return new PersonalityDocument { InputPath = Path.GetFullPath(path), OriginalBytes = bytes, Records = records, Checksum = checksum };
    }

    public static PersonalityBuildResult Build(PersonalityDocument document)
    {
        byte[] output = (byte[])document.OriginalBytes.Clone();
        List<PersonalityChange> changes = [];
        foreach (PersonalityRecord record in document.Records)
        {
            int o = record.Offset;
            WriteTextField(output, o + NameOffset, NameLength, record.Name, record, "名称", changes);
            WriteTextField(output, o + PinyinOffset, PinyinLength, record.Pinyin, record, "拼音", changes);
            WriteTextField(output, o + DescriptionOffset, DescriptionLength, record.Description, record, "说明", changes);
            byte[] beforeData = document.OriginalBytes.AsSpan(o + DataOffset, DataLength).ToArray();
            if (!beforeData.AsSpan().SequenceEqual(record.Data))
            {
                record.Data.CopyTo(output, o + DataOffset);
                changes.Add(new PersonalityChange(record.Id, record.Name, o + DataOffset, "参数区",
                    Convert.ToHexString(beforeData), Convert.ToHexString(record.Data)));
            }
        }
        if (changes.Count == 0) throw new InvalidOperationException("数据没有变化，无需生成文件。");

        uint checksumBefore = BitConverter.ToUInt32(document.OriginalBytes, ChecksumOffset);
        int bodySum = BodyByteSum(output);
        uint checksumAfter = (uint)BigInteger.ModPow(bodySum, ChecksumWriteExponent, ChecksumModulus);
        BitConverter.GetBytes(checksumAfter).CopyTo(output, ChecksumOffset);
        if (!VerifyChecksum(output).Valid) throw new InvalidDataException("内部错误：重算后的完整性校验未通过。");
        return new PersonalityBuildResult(output, changes, checksumBefore, checksumAfter, bodySum, Sha256(output));
    }

    private static void WriteTextField(byte[] output, int offset, int length, string value, PersonalityRecord record,
        string field, List<PersonalityChange> changes)
    {
        byte[] encoded = Encoding.Unicode.GetBytes(value);
        if (encoded.Length > length - 2) throw new InvalidDataException($"个性 {record.Id}“{record.Name}”的{field}过长，最多 {(length / 2) - 1} 个 UTF-16 字符。");
        string before = ReadUtf16(output, offset, length);
        if (before == value) return;
        output.AsSpan(offset, length).Clear();
        encoded.CopyTo(output, offset);
        changes.Add(new PersonalityChange(record.Id, record.Name, offset, field, before, value));
    }

    public static ChecksumState VerifyChecksum(byte[] bytes)
    {
        uint stored = BitConverter.ToUInt32(bytes, ChecksumOffset);
        int expected = (int)BigInteger.ModPow(stored, ChecksumVerifyExponent, ChecksumModulus);
        int actual = BodyByteSum(bytes);
        return new ChecksumState(expected == actual, stored, expected, actual);
    }

    private static int BodyByteSum(byte[] bytes)
    {
        int sum = 0;
        for (int i = BodyOffset; i < bytes.Length; i++) sum = (sum + bytes[i]) & 0xffff;
        return sum;
    }

    private static string ReadUtf16(byte[] bytes, int offset, int byteLength)
    {
        int length = 0;
        while (length + 1 < byteLength && (bytes[offset + length] != 0 || bytes[offset + length + 1] != 0)) length += 2;
        return Encoding.Unicode.GetString(bytes, offset, length);
    }

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    public static string CreateReportJson(PersonalityDocument document, string outputPath, PersonalityBuildResult result)
    {
        var report = new
        {
            createdAt = DateTimeOffset.Now,
            purpose = "编辑曲海金戈 V2.7/V2.8 fixdataex.s14 个性表；不覆盖输入文件。",
            input = document.InputPath,
            output = Path.GetFullPath(outputPath),
            inputSha256 = document.InputSha256,
            outputSha256 = result.OutputSha256,
            sizeUnchanged = document.OriginalBytes.Length == result.Bytes.Length,
            checksum = new { before = $"0x{result.ChecksumBefore:X8}", after = $"0x{result.ChecksumAfter:X8}", bodyByteSum = result.BodyByteSum, verified = true },
            changes = result.Changes.Select(x => new { x.Id, x.Name, offset = $"0x{x.Offset:X}", x.Field, x.Before, x.After })
        };
        return JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
    }
}
