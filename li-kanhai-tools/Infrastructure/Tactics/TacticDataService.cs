using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace LiKanhaiTools;

/// <summary>
/// 曲海金戈共享剧本（0010_SC/fixdataex.s14）里 CTacticsData 战法表的读写服务。
///
/// 表结构（2026-11-11 按用户游戏截图修正；旧静态报告对效果量/期间的命名有误）：
///   起点 0x2E376，每条 93 字节，ID 0..200。
///   +0x00 名称 UTF-16LE 10B（≤4 字，末尾保留NUL）、+0x0A 拼音 UTF-16LE 38B、
///   +0x30 系统类别（1攻击 2远程 3防御 4压制 5计略 6支援 7兵器）、
///   +0x33 对据点（2=×，3=○）、
///   +0x50/+0x51 效果 1/2（0=无，1..23）、+0x52/+0x53 效果 1/2 范围（0=—，1..3=半径N格）、
///   +0x54/+0x55 按效果类型解释：属性/异常类是期间×4，其余是效果参数；+0x56/+0x57 属性效果量、+0x58 凭借能力（0=—，1武力，2智力，3..5）。
///
/// 文件完整性字段：0x1CF 处 4 字节小端，正文 0x2F2..EOF 逐字节求和取低 16 位，
/// 写回 pow(sum, 0xAA4D601, 0x3FDE03A3)，校验 pow(value, 0x220F799, 0x3FDE03A3) == sum。
///
/// 支持编辑0..200；直接覆盖文件，原内容仅在内存中用于事务失败回退；
/// 不覆盖文件系统里与读取快照不一致的文件。真实战法（1..183，174 除外）只用来当模板。
/// </summary>
public static class TacticDataService
{
    // ---- 文件结构常量 ----
    public const int TableOffset = 0x2E376;
    public const int RecordSize = 93;
    public const int RecordCount = 201;
    public const int TableEnd = TableOffset + RecordSize * RecordCount;
    public const int BodyOffset = 0x2F2;
    public const int ChecksumOffset = 0x1CF;
    public const int HeaderMagicOffset = 4;
    public const string HeaderMagic = "SN14SCEXVER0001\0";
    private const uint LwcMagic = 0x1A43574C; // 压缩正文的魔数；共享剧本正常是已展开的，遇到要拒绝

    // ---- 记录内字段偏移 ----
    public const int FieldName = 0x00;
    public const int FieldPinyin = 0x0A;
    public const int FieldCategory = 0x30;
    public const int FieldTargetBase = 0x33;
    public const int FieldEffect1 = 0x50;
    public const int FieldEffect2 = 0x51;
    public const int FieldEffect1Range = 0x52;
    public const int FieldEffect2Range = 0x53;
    public const int FieldEffect1Value = 0x54;
    public const int FieldEffect2Value = 0x55;
    public const int FieldEffect1Duration = 0x56;
    public const int FieldEffect2Duration = 0x57;
    public const int FieldAbility = 0x58;

    public const int NameBytes = 10;
    public const int PinyinBytes = 38;
    public const int MaxNameChars = 4; // 10字节字段必须留2字节UTF-16结束标记
    public const int MaxPinyinChars = 18; // 38 字节 = 19 单元，留 1 个 '\0'

    private static readonly BigInteger ChecksumModulus = new(0x3FDE03A3);
    private static readonly BigInteger ChecksumVerifyExponent = new(0x220F799);
    private static readonly BigInteger ChecksumWriteExponent = new(0xAA4D601);

    /// <summary>可写入的空槽：174 与 184..200（共 18 个）。</summary>
    private static readonly int[] Placeholders =
        [174, 184, 185, 186, 187, 188, 189, 190, 191, 192, 193, 194, 195, 196, 197, 198, 199, 200];

    public static IReadOnlyList<int> PlaceholderSlotIds => Placeholders;

    public static bool IsPlaceholderSlot(int id) => Array.IndexOf(Placeholders, id) >= 0;

    public static int RecordOffset(int id)
    {
        if (id < 0 || id >= RecordCount)
            throw new ArgumentOutOfRangeException(nameof(id), id, $"战法 ID 必须在 0..{RecordCount - 1} 之间");
        return TableOffset + id * RecordSize;
    }

    /// <summary>
    /// 属性增减类与混乱/止步/挑衅需要期间；界面显示整数天，磁盘记录四分之一天。
    /// 著火与全异常的期间也已由游戏截图确认，效果量显示—。
    /// </summary>
    public static bool IsAttributeEffect(int effectId) => TacticCatalog.IsAttributeEffect(effectId);
    public static bool IsStatusEffect(int effectId) => TacticCatalog.IsStatusEffect(effectId);
    public static bool RequiresDuration(int effectId) => TacticCatalog.RequiresDuration(effectId);

    private static (int Value, int Days) DecodeEffect(int effect, int parameter, int magnitude)
        => IsAttributeEffect(effect) ? (magnitude, parameter / 4)
         : IsStatusEffect(effect) ? (0, parameter / 4) : (parameter, 0);

    private static void EncodeEffect(byte[] record, int slot, int effect, int value, int days)
    {
        int parameterAt = FieldEffect1Value + slot, magnitudeAt = FieldEffect1Duration + slot;
        if (RequiresDuration(effect))
        {
            // Preserve the original sub-day remainder on an unchanged record.
            bool samePeriod = record[FieldEffect1 + slot] == effect && record[parameterAt] / 4 == days;
            record[parameterAt] = samePeriod ? record[parameterAt] : checked((byte)(days * 4));
            if (IsAttributeEffect(effect)) record[magnitudeAt] = checked((byte)value);
            else if (record[FieldEffect1 + slot] != effect) record[magnitudeAt] = 0;
        }
        else
        {
            record[parameterAt] = checked((byte)value);
            if (effect == 0 || record[FieldEffect1 + slot] != effect) record[magnitudeAt] = 0;
        }
    }

    // ------------------------------------------------------------------
    // 完整性字段
    // ------------------------------------------------------------------

    /// <summary>正文 0x2F2..EOF 逐字节求和，取低 16 位。</summary>
    public static int BodySum(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        int sum = 0;
        for (int i = BodyOffset; i < bytes.Length; i++) sum = (sum + bytes[i]) & 0xFFFF;
        return sum;
    }

    public static bool VerifyChecksum(byte[] bytes)
    {
        if (bytes is null || bytes.Length <= ChecksumOffset + 4) return false;
        var stored = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(ChecksumOffset));
        return BigInteger.ModPow(stored, ChecksumVerifyExponent, ChecksumModulus) == BodySum(bytes);
    }

    public static void WriteChecksum(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length <= ChecksumOffset + 4) throw new InvalidDataException("文件太短，放不下 0x1CF 校验字段");
        var value = (uint)BigInteger.ModPow(BodySum(bytes), ChecksumWriteExponent, ChecksumModulus);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(ChecksumOffset), value);
    }

    public static string ComputeSha256(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes ?? throw new ArgumentNullException(nameof(bytes))));

    // ------------------------------------------------------------------
    // 读取
    // ------------------------------------------------------------------

    /// <summary>
    /// 读取并校验共享剧本，返回空槽列表、可当模板的真实战法列表和全部 201 条记录。
    /// 校验失败抛 <see cref="InvalidDataException"/>。
    /// </summary>
    public static TacticFile Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("未指定共享剧本路径", nameof(path));
        string full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new FileNotFoundException($"找不到共享剧本：{full}", full);

        byte[] bytes = File.ReadAllBytes(full);
        ValidateFile(bytes, full);

        var all = new List<TacticRecordInfo>(RecordCount);
        for (int id = 0; id < RecordCount; id++) all.Add(ReadRecord(bytes, id));

        var slots = Enumerable.Range(0, RecordCount).Select(id => new TacticSlotInfo(id, ReadRecord(bytes, id).Name, IsPlaceholderSlot(id))).ToList();
        // 真实战法 1..183（其中 174 是空槽，跳过）→ 用于复制隐藏字段
        var bases = all.Where(r => IsValidTemplate(bytes, r.Id)).ToList();

        return new TacticFile { Path = full, Bytes = bytes, Slots = slots, BaseTactics = bases, AllRecords = all };
    }

    public static TacticRecordInfo ReadRecord(byte[] bytes, int id)
    {
        int at = RecordOffset(id);
        return new TacticRecordInfo(
            id,
            DecodeText(bytes, at + FieldName, NameBytes),
            DecodeText(bytes, at + FieldPinyin, PinyinBytes),
            bytes[at + FieldCategory]);
    }

    /// <summary>把当前槽位的原始 93 字节记录整条取出来（界面“复制/查看”用）。</summary>
    public static byte[] GetRecordBytes(byte[] bytes, int id) =>
        bytes.AsSpan(RecordOffset(id), RecordSize).ToArray();

    public static string DecodeText(byte[] bytes, int offset, int size) =>
        Encoding.Unicode.GetString(bytes, offset, size).Split('\0')[0];

    // ------------------------------------------------------------------
    // 校验
    // ------------------------------------------------------------------

    /// <summary>校验文件头/长度/正文形态/0x1CF 完整性；origin 只用于错误信息。</summary>
    public static void ValidateFile(byte[] bytes, string? origin = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        string who = origin is null ? "共享剧本" : origin;
        if (bytes.Length < TableEnd)
            throw new InvalidDataException($"{who}长度 {bytes.Length} 字节，不足战法表末尾 0x{TableEnd:X}，不是曲海共享剧本");
        if (bytes.Length <= ChecksumOffset + 4 || bytes.Length <= HeaderMagicOffset + HeaderMagic.Length)
            throw new InvalidDataException($"{who}长度异常（{bytes.Length} 字节）");

        string magic = Encoding.ASCII.GetString(bytes, HeaderMagicOffset, HeaderMagic.Length);
        if (magic != HeaderMagic)
            throw new InvalidDataException($"{who}格式标记不是 {HeaderMagic.TrimEnd('\0')}，不是曲海金戈共享剧本");

        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(BodyOffset)) == LwcMagic)
            throw new InvalidDataException($"{who}正文是压缩块（LWC），当前只支持已展开的共享剧本");

        if (!VerifyChecksum(bytes))
            throw new InvalidDataException($"{who}的 0x1CF 完整性校验失败（正文被改过但没有重算校验，或文件已损坏）");
    }

    /// <summary>
    /// 把「效果=无」时本该为空的范围/效果量/基准期间自动清零，其余原样返回。
    /// 现有 201 条数据里这个约束 0 例外，界面应先 Normalize 再 Validate/Save。
    /// </summary>
    public static TacticDraft Normalize(TacticDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var copy = Copy(draft);
        if (copy.Effect1Id == 0) { copy.Effect1Range = 0; copy.Effect1Value = 0; copy.Effect1Duration = 0; }
        if (copy.Effect2Id == 0) { copy.Effect2Range = 0; copy.Effect2Value = 0; copy.Effect2Duration = 0; }
        if (copy.Effect1Id != 0 && !RequiresDuration(copy.Effect1Id)) copy.Effect1Duration = 0;
        if (copy.Effect2Id != 0 && !RequiresDuration(copy.Effect2Id)) copy.Effect2Duration = 0;
        if (IsStatusEffect(copy.Effect1Id)) copy.Effect1Value = 0;
        if (IsStatusEffect(copy.Effect2Id)) copy.Effect2Value = 0;
        return copy;
    }

    /// <summary>返回全部问题（空列表=通过）。中文可读，界面可直接显示。</summary>
    public static IReadOnlyList<string> Validate(TacticDraft draft, bool keepTemplate = false)
    {
        var errors = new List<string>();
        if (draft is null) { errors.Add("草稿为空"); return errors; }

        CheckText(errors, draft);
        if (draft.SlotId is < 0 or >= RecordCount) errors.Add("战法编号必须是0..200");
        if (draft.BaseTacticId is < 0 or >= RecordCount) errors.Add("基础记录编号必须是0..200");

        if (keepTemplate) return errors;

        if (draft.Category is < 0 or > 9) errors.Add("系统类别必须是0..9");
        if (draft.Ability is < 0 or > 5) errors.Add("凭借能力必须是 0..5");
        CheckEffect(errors, 1, draft.Effect1Id, draft.Effect1Range, draft.Effect1Value, draft.Effect1Duration);
        CheckEffect(errors, 2, draft.Effect2Id, draft.Effect2Range, draft.Effect2Value, draft.Effect2Duration);
        return errors;
    }

    private static void CheckText(List<string> errors, TacticDraft draft)
    {
        string name = (draft.Name ?? "").Trim();
        if (name.Length == 0) errors.Add("战法名不能为空");
        else if (name.Length > MaxNameChars) errors.Add($"战法名最多 {MaxNameChars} 个字，当前 {name.Length} 个");
        if (name.Contains('\0')) errors.Add("战法名不能包含空字符");

        // 拼音按界面要求可空：空串就是清空 +0x0A..+0x2F 的 38 字节，不做强制。
        string pinyin = (draft.Pinyin ?? "").Trim();
        if (pinyin.Length > MaxPinyinChars) errors.Add($"拼音最多 {MaxPinyinChars} 个字符，当前 {pinyin.Length} 个");
        if (pinyin.Any(char.IsControl)) errors.Add("拼音不能包含控制字符");
    }

    private static void CheckEffect(List<string> errors, int slot, int id, int range, int value, int duration)
    {
        if (id is < 0 or > 23) { errors.Add($"效果{slot} ID 必须是 0..23"); return; }
        if (range is < 0 or > 255) errors.Add($"效果{slot} 范围码必须是0..255");
        if (value is < 0 or > 255) errors.Add($"效果{slot} 效果量必须是 0..255");
        if (duration is < 0 or > 63) { errors.Add($"效果{slot} 基准期间必须是 0..63 天"); return; }
        if (id == 0)
        {
            CheckEmptyEffect(errors, slot, range, value, duration);
            return;
        }
        string name = TacticCatalog.EffectName(id);
        if (RequiresDuration(id))
        {
            if (duration == 0) errors.Add($"效果{slot}「{name}」需要基准期间（建议 4..10 天）");
        }
        else if (duration != 0)
        {
            errors.Add($"效果{slot}「{name}」不使用此基准期间，必须是 0（当前 {duration}）");
        }
    }

    private static void CheckEmptyEffect(List<string> errors, int slot, int range, int value, int duration)
    {
        if (range != 0) errors.Add($"效果{slot} 设为「无」时范围必须是 0");
        if (value != 0) errors.Add($"效果{slot} 设为「无」时效果量必须是 0");
        if (duration != 0) errors.Add($"效果{slot} 设为「无」时基准期间必须是 0");
    }

    private static TacticDraft Copy(TacticDraft d) => new()
    {
        SlotId = d.SlotId,
        BaseTacticId = d.BaseTacticId,
        Name = d.Name,
        Pinyin = d.Pinyin,
        Category = d.Category,
        Ability = d.Ability,
        CanTargetBase = d.CanTargetBase,
        Effect1Id = d.Effect1Id,
        Effect2Id = d.Effect2Id,
        Effect1Value = d.Effect1Value,
        Effect2Value = d.Effect2Value,
        Effect1Duration = d.Effect1Duration,
        Effect2Duration = d.Effect2Duration,
        Effect1Range = d.Effect1Range,
        Effect2Range = d.Effect2Range,
    };

    // ------------------------------------------------------------------
    // 保存
    // ------------------------------------------------------------------

    /// <summary>
    /// 把模板战法的整条 93 字节记录复制到空槽，再按草稿覆盖字段，重算 0x1CF，
    /// 内存事务 → 临时替换 → 重读校验。不会生成持久备份。
    /// 失败抛 <see cref="InvalidDataException"/> 或 <see cref="IOException"/>，不会留下半成品。
    /// </summary>
    public static bool IsValidTemplate(byte[] bytes, int id)
    {
        if (id is < 0 or >= RecordCount) return false;
        int at = RecordOffset(id);
        return bytes[at + FieldCategory] != 0 && bytes[at+FieldTargetBase] is >=1 and <=3
            && (bytes[at + FieldEffect1] != 0 || bytes[at + FieldEffect2] != 0);
    }

    public static int ChooseInitializedTemplate(byte[] bytes,TacticDraft draft)
    {
        return Enumerable.Range(1,RecordCount-1).Where(id=>IsValidTemplate(bytes,id))
            .OrderByDescending(id=> {
                int at=RecordOffset(id);
                return (bytes[at+FieldCategory]==draft.Category?100:0)
                    +(bytes[at+FieldEffect1]==draft.Effect1Id?8:0)
                    +(bytes[at+FieldEffect2]==draft.Effect2Id?8:0)
                    +(bytes[at+FieldAbility]==draft.Ability?1:0);
            }).ThenBy(id=>id).First();
    }

    public static TacticDraft ReadDraft(byte[] bytes, int id)
    {
        int at = RecordOffset(id);
        var effect1 = DecodeEffect(bytes[at+FieldEffect1], bytes[at+FieldEffect1Value], bytes[at+FieldEffect1Duration]);
        var effect2 = DecodeEffect(bytes[at+FieldEffect2], bytes[at+FieldEffect2Value], bytes[at+FieldEffect2Duration]);
        return new TacticDraft {
            SlotId=id, BaseTacticId=id, Name=DecodeText(bytes,at+FieldName,NameBytes),
            Pinyin=DecodeText(bytes,at+FieldPinyin,PinyinBytes), Category=bytes[at+FieldCategory],
            Ability=bytes[at+FieldAbility], CanTargetBase=bytes[at+FieldTargetBase]==3,
            Effect1Id=bytes[at+FieldEffect1], Effect2Id=bytes[at+FieldEffect2],
            Effect1Range=bytes[at+FieldEffect1Range], Effect2Range=bytes[at+FieldEffect2Range],
            Effect1Value=effect1.Value, Effect2Value=effect2.Value,
            Effect1Duration=effect1.Days, Effect2Duration=effect2.Days
        };
    }

    public static TacticFileChange PrepareSave(TacticFile file, TacticDraft draft, bool keepTemplate=false)
    {
        var normalized=Normalize(draft);
        var errors=Validate(normalized,keepTemplate);
        if(errors.Count>0) throw new InvalidDataException(string.Join("；",errors));
        byte[] original=File.ReadAllBytes(file.Path);
        if(!original.AsSpan().SequenceEqual(file.Bytes)) throw new IOException("共享剧本已修改，请重新载入。");
        ValidateFile(original,file.Path);
        int baseAt=RecordOffset(normalized.BaseTacticId);
        if(normalized.Category>0 && original[baseAt+FieldTargetBase]==0)
        {
            int seed=ChooseInitializedTemplate(original,normalized);
            if(keepTemplate && original[baseAt+FieldCategory]!=0)
            {
                var retained=ReadDraft(original,normalized.BaseTacticId);
                retained.Name=normalized.Name;retained.Pinyin=normalized.Pinyin;
                retained.SlotId=normalized.SlotId;retained.BaseTacticId=seed;
                normalized=Normalize(retained);keepTemplate=false;
            }
            else normalized.BaseTacticId=seed;
        }
        if(normalized.BaseTacticId!=normalized.SlotId && !IsValidTemplate(original,normalized.BaseTacticId))
            throw new InvalidDataException("选择的模板是空记录，请选择有效战法。");
        byte[] updated=(byte[])original.Clone();
        BuildSlotRecord(original,normalized,keepTemplate).CopyTo(updated,RecordOffset(normalized.SlotId));
        WriteChecksum(updated);
        return new(file.Path,original,updated);
    }

    public static TacticFileChange PrepareDelete(TacticFile file,int slotId)
    {
        byte[] original=File.ReadAllBytes(file.Path);
        if(!original.AsSpan().SequenceEqual(file.Bytes))throw new IOException("共享剧本已修改，请重新载入。");
        byte[] record=new byte[RecordSize];
        // Canonical V2.7 empty record: eight 100-valued coefficients, no active effects.
        for(int i=0x36;i<=0x44;i+=2) record[i]=100;
        PutText(record,FieldName,NameBytes,$"战{slotId:D3}");
        PutText(record,FieldPinyin,PinyinBytes,$"Zhan{slotId:D3}");
        byte[] updated=(byte[])original.Clone();record.CopyTo(updated,RecordOffset(slotId));WriteChecksum(updated);
        return new(file.Path,original,updated);
    }

    public static TacticSaveResult Save(TacticFile file,TacticDraft draft,bool keepTemplate=false)
    {
        var change=PrepareSave(file,draft,keepTemplate);
        TacticFileTransaction.Commit([change]);
        change.After.CopyTo(file.Bytes,0);
        return new(file.Path,"",draft.SlotId,CountChanged(change.Before,change.After),ComputeSha256(change.After));
    }

    public static TacticSaveResult Delete(TacticFile file,int slotId)
    {
        var change=PrepareDelete(file,slotId);
        TacticFileTransaction.Commit([change]);
        change.After.CopyTo(file.Bytes,0);
        return new(file.Path,"",slotId,CountChanged(change.Before,change.After),ComputeSha256(change.After));
    }

    private static byte[] BuildSlotRecord(byte[] source, TacticDraft d, bool keepTemplate)
    {
        byte[] record = source.AsSpan(RecordOffset(d.BaseTacticId), RecordSize).ToArray();
        PutText(record, FieldName, NameBytes, d.Name);
        PutText(record, FieldPinyin, PinyinBytes, d.Pinyin);
        if (keepTemplate) return record;
        record[FieldCategory] = (byte)d.Category;
        if (d.CanTargetBase != (record[FieldTargetBase] == 3))
            record[FieldTargetBase] = (byte)(d.CanTargetBase ? 3 : 2); // 3=○ 可对据点，2=×
        EncodeEffect(record, 0, d.Effect1Id, d.Effect1Value, d.Effect1Duration);
        EncodeEffect(record, 1, d.Effect2Id, d.Effect2Value, d.Effect2Duration);
        record[FieldEffect1] = (byte)d.Effect1Id;
        record[FieldEffect2] = (byte)d.Effect2Id;
        record[FieldEffect1Range] = (byte)d.Effect1Range;
        record[FieldEffect2Range] = (byte)d.Effect2Range;
        record[FieldAbility] = (byte)d.Ability;
        return record;
    }

    /// <summary>写入定长 UTF-16LE 文本：先清零，再复制（超出长度直接抛错，不做截断）。</summary>
    private static void PutText(byte[] record, int offset, int size, string? text)
    {
        string value = (text ?? "").Trim();
        byte[] encoded = Encoding.Unicode.GetBytes(value);
        if (encoded.Length > size - 2)
            throw new InvalidDataException($"文本「{value}」超出文本容量（{size - 2} 字节，另留2字节结束标记），拒绝截断写入");
        record.AsSpan(offset, size).Clear();
        encoded.CopyTo(record, offset);
    }

    private static int CountChanged(byte[] before, byte[] after)
    {
        int changed = 0;
        int n = Math.Min(before.Length, after.Length);
        for (int i = 0; i < n; i++) if (before[i] != after[i]) changed++;
        changed += Math.Abs(before.Length - after.Length);
        return changed;
    }
}
