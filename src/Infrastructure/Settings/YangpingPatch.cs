using System.Buffers.Binary;

namespace LiKanhaiTools;

/// <summary>
/// 「梓潼屯兵 bug」定向修复：只改写两处「出征计划周边的关隘敌对否决」判断。
///
/// 现场原因（2026-10-30 复核）：
///   AI 在为 梓潼(42) → 汉中(41) 组建出征计划时，会检查相关周边据点；当某个关隘
///   （此局为阳平关，中心格 19178，归属势力 30）既不属于攻击方、也不属于目标方，
///   且与攻击方势力敌对时，两处判断会否决整份计划（plans=0、组队跳过）。
///   RVA 0x92F19（FUN_140091D20 内）与 0xAF850（FUN_1400AE850 内）都会走到这个判断。
///
/// 本补丁把这两条 CALL 换成新节 .ypfix 内的判定桩：
///   仅当调用帧满足「来源=梓潼 / 目标=汉中 / 当前检查据点=阳平关」时返回 0（不敌对），
///   其余情况原样跳到 FUN_140299A40。实际行军、攻城、兵力等条件仍走原逻辑。
/// </summary>
internal static class YangpingPatch
{
    private const int Call1Rva = 0x92F14;
    private const int Call2Rva = 0xAF84B;
    private const int HostilityRva = 0x299A40;
    private const string SectionName = ".ypfix";
    private const int SectionHeaderSize = 40;
    // 战绩钩子的注入区，判定桩不得占用
    private const int UnitCaveRva = 0x123B340;
    private const int CityCaveRva = 0x123B3C0;
    private const int CityRegionLen = 0x40;

    private static readonly byte[] SectionNameBytes = [.. System.Text.Encoding.ASCII.GetBytes(SectionName), 0, 0];
    private const uint SectionCharacteristics = 0x60000020; // CODE | EXECUTE | READ

    private sealed record PeLayout(int Pe, int OptionalHeader, int SectionTable, List<Section> Sections);
    private sealed record Section(string Name, int VirtualSize, int VirtualAddress, int RawSize, int RawPointer, uint Characteristics);

    private static PeLayout ReadLayout(byte[] data)
    {
        if (data.Length < 0x100 || data[0] != (byte)'M' || data[1] != (byte)'Z')
            throw new InvalidDataException("不是有效的 PE 主程序。");
        int pe = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(0x3C));
        if (pe < 0 || pe + 24 > data.Length || !data.AsSpan(pe, 4).SequenceEqual("PE\0\0"u8))
            throw new InvalidDataException("PE 文件头无效。");
        if (BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 4)) != 0x8664)
            throw new InvalidDataException("只支持 x64 游戏主程序。");
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 6));
        int optional = pe + 24;
        int table = optional + BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 20));
        if (count <= 0 || table + count * SectionHeaderSize > data.Length)
            throw new InvalidDataException("PE 节表无效。");
        var sections = new List<Section>(count);
        for (int i = 0; i < count; i++)
        {
            int p = table + i * SectionHeaderSize;
            string name = System.Text.Encoding.ASCII.GetString(data, p, 8).TrimEnd('\0');
            int vsize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 8));
            int va = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 12));
            int rawSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 16));
            int raw = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 20));
            uint characteristics = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 36));
            sections.Add(new Section(name, vsize, va, rawSize, raw, characteristics));
        }
        return new PeLayout(pe, optional, table, sections);
    }

    private static int Align(int value, int alignment)
    {
        if (alignment <= 1) return value;
        return (value + alignment - 1) / alignment * alignment;
    }

    private static int Offset(byte[] data, int rva, int count)
    {
        var layout = ReadLayout(data);
        foreach (var section in layout.Sections)
        {
            long offset = (long)section.RawPointer + rva - section.VirtualAddress;
            if (section.VirtualAddress <= rva && (long)rva + count <= (long)section.VirtualAddress + section.RawSize
                && offset >= 0 && offset + count <= data.Length)
                return (int)offset;
        }
        throw new InvalidDataException($"RVA 0x{rva:X} 不在 EXE 文件数据中。");
    }

    private static void VerifyOriginalCall(byte[] data, int callRva)
    {
        int offset = Offset(data, callRva, 5);
        int expected = HostilityRva - (callRva + 5);
        if (data[offset] != 0xE8
            || BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 1, 4)) != expected)
            throw new InvalidDataException(
                $"RVA 0x{callRva:X} 的调用与已验证版本不一致，已拒绝写入（可能版本不同或已被其它补丁修改）。");
    }

    /// <summary>检测补丁：.ypfix 节（2.7 原版路线）或两条 CALL 已跳入可识别的判定桩（2.8/V1.3.x 的空白代码区路线）。</summary>
    public static bool IsApplied(byte[] data)
    {
        try
        {
            var layout = ReadLayout(data);
            if (layout.Sections.Any(section => section.Name == SectionName)) return true;
            int target1 = CallTarget(data, Call1Rva);
            int target2 = CallTarget(data, Call2Rva);
            return LooksLikeStub(data, target1, 0) && LooksLikeStub(data, target2, 1);
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>
    /// 把两条 CALL 改为跳入判定桩。优先追加 .ypfix 节；
    /// 若 PE 头没有空位（如 2.8/V1.3.x 这类自定义节很多的改版），则把判定桩放进已有可执行节的尾部空白区。
    /// </summary>
    public static byte[] Apply(byte[] source)
    {
        var layout = ReadLayout(source);
        if (layout.Sections.Any(section => section.Name == SectionName) || IsApplied(source))
            throw new InvalidDataException("该 EXE 已包含梓潼屯兵修复，无法重复写入。");
        VerifyOriginalCall(source, Call1Rva);
        VerifyOriginalCall(source, Call2Rva);

        int stub1Len = BuildThunk(0, 0).Length;
        int stub2Offset = Align(stub1Len, 16);
        int payloadLength = Align(stub2Offset + BuildThunk(1, 0).Length, 16);

        int slot = layout.SectionTable + layout.Sections.Count * SectionHeaderSize;
        int firstRaw = layout.Sections.Min(section => section.RawPointer);
        bool canAddSection = slot + SectionHeaderSize <= firstRaw
            && source.AsSpan(slot, SectionHeaderSize).SequenceEqual(new byte[SectionHeaderSize]);

        return canAddSection
            ? AddSection(source, layout, payloadLength, slot)
            : InjectIntoExistingCave(source, layout, payloadLength);
    }

    internal static int PayloadSize => BuildPayload(0).Length;

    internal static byte[] Strip(byte[] current)
    {
        var layout = ReadLayout(current);
        var section = layout.Sections.SingleOrDefault(s => s.Name == SectionName);
        if (!IsApplied(current)) return current;
        int target = CallTarget(current, Call1Rva);
        var payload = BuildPayload(target);
        var at = Offset(current, target, payload.Length);
        if (!current.AsSpan(at, payload.Length).SequenceEqual(payload) ||
            CallTarget(current, Call2Rva) != target + Align(BuildThunk(0, 0).Length, 16))
            throw new InvalidDataException("梓潼屯兵补丁代码或调用入口已被其他修改覆盖。");
        var result = section == null ? current.ToArray() :
            LocalPatchRecovery.StripSections(current, "梓潼屯兵", SectionName);
        if (section == null) result.AsSpan(at, payload.Length).Clear();
        else
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(result.AsSpan(layout.OptionalHeader + 4));
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(layout.OptionalHeader + 4), checked(size - section.RawSize));
        }
        WriteJump(result, Call1Rva, HostilityRva);
        WriteJump(result, Call2Rva, HostilityRva);
        if (!LocalPatchRecovery.SameImage(current, Apply(result)))
            throw new InvalidDataException("梓潼屯兵补丁无法按当前主程序的局部布局恢复。");
        return result;
    }

    private static byte[] AddSection(byte[] source, PeLayout layout, int payloadLength, int slot)
    {
        int sectionAlignment = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(layout.OptionalHeader + 32));
        int fileAlignment = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(layout.OptionalHeader + 36));
        if (sectionAlignment <= 0 || fileAlignment <= 0)
            throw new InvalidDataException("PE 对齐参数无效，已拒绝写入。");

        int stub1Rva = Align(layout.Sections.Max(section => section.VirtualAddress + section.VirtualSize), sectionAlignment);
        int stub2Rva = stub1Rva + Align(BuildThunk(0, 0).Length, 16);
        byte[] payload = BuildPayload(stub1Rva);
        int rawPointer = Align(source.Length, fileAlignment);
        int rawSize = Align(payload.Length, fileAlignment);

        var result = new byte[rawPointer + rawSize];
        source.CopyTo(result, 0);
        payload.CopyTo(result, rawPointer);
        for (int i = rawPointer + payload.Length; i < result.Length; i++) result[i] = 0xCC;

        // 新节头
        SectionNameBytes.CopyTo(result, slot);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(slot + 8), payload.Length);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(slot + 12), stub1Rva);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(slot + 16), rawSize);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(slot + 20), rawPointer);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(slot + 36), SectionCharacteristics);

        // PE 头字段
        int count = layout.Sections.Count;
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(layout.Pe + 6), (ushort)(count + 1));
        int sizeOfCode = BinaryPrimitives.ReadInt32LittleEndian(result.AsSpan(layout.OptionalHeader + 4));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(layout.OptionalHeader + 4), sizeOfCode + rawSize);
        int sizeOfImage = Align(stub1Rva + payload.Length, sectionAlignment);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(layout.OptionalHeader + 56), sizeOfImage);

        WriteJump(result, Call1Rva, stub1Rva);
        WriteJump(result, Call2Rva, stub2Rva);
        return result;
    }

    /// <summary>
    /// 2.8 / V1.3.x 的 PE 节表通常已满，无法再追加节；改用已有可执行节末尾的连续空白区放判定桩。
    /// 只接受：可执行节、整段空白到节尾、位于 VirtualSize 以内、且不与战绩钩子的注入区重叠。
    /// </summary>
    private static byte[] InjectIntoExistingCave(byte[] source, PeLayout layout, int payloadLength)
    {
        Section? bestSection = null;
        int bestStart = 0;
        int bestLength = 0;
        foreach (var section in layout.Sections)
        {
            if (!IsUsableSection(section, source.Length)) continue;
            int virtualSize = section.VirtualSize > 0 ? section.VirtualSize : section.RawSize;
            int effective = Math.Min(section.RawSize, virtualSize);
            if (effective < payloadLength) continue;
            var span = source.AsSpan(section.RawPointer, effective);
            int lastNonZero = span.Length - 1;
            while (lastNonZero >= 0 && span[lastNonZero] == 0) lastNonZero--;
            int start = lastNonZero + 1;
            int length = effective - start;
            if (length < payloadLength) continue;
            int caveRva = section.VirtualAddress + start;
            int caveEnd = caveRva + payloadLength;
            if (Overlaps(caveRva, caveEnd, UnitCaveRva, CityCaveRva + CityRegionLen)) continue;
            if (caveRva <= Call1Rva && Call1Rva < caveEnd) continue;
            if (caveRva <= Call2Rva && Call2Rva < caveEnd) continue;
            if (length > bestLength)
            {
                bestSection = section;
                bestStart = start;
                bestLength = length;
            }
        }
        if (bestSection is null)
            throw new InvalidDataException("当前 EXE 的 PE 头没有节表空位，也找不到可用的空白代码区；已拒绝写入（请确认是曲海 2.7/2.8 的游戏主程序）。");

        int stub1Rva = bestSection.VirtualAddress + bestStart;
        int stub2Rva = stub1Rva + Align(BuildThunk(0, 0).Length, 16);
        byte[] payload = BuildPayload(stub1Rva);
        var result = (byte[])source.Clone();
        payload.CopyTo(result, bestSection.RawPointer + bestStart);
        WriteJump(result, Call1Rva, stub1Rva);
        WriteJump(result, Call2Rva, stub2Rva);
        return result;
    }

    private static bool IsUsableSection(Section section, int fileSize)
    {
        if ((section.Characteristics & 0x20000000u) == 0) return false; // 必须可执行
        if (section.RawSize <= 0 || section.RawPointer < 0) return false;
        if ((long)section.RawPointer + section.RawSize > fileSize) return false;
        return true;
    }

    private static bool Overlaps(int start, int end, int otherStart, int otherEnd) => start < otherEnd && otherStart < end;

    private static byte[] BuildPayload(int stub1Rva)
    {
        byte[] stub1 = BuildThunk(0, stub1Rva);
        int stub2Offset = Align(stub1.Length, 16);
        byte[] stub2 = BuildThunk(1, stub1Rva + stub2Offset);
        var payload = new List<byte>(stub2Offset + stub2.Length + 16);
        payload.AddRange(stub1);
        while (payload.Count % 16 != 0) payload.Add(0xCC);
        payload.AddRange(stub2);
        while (payload.Count % 16 != 0) payload.Add(0xCC);
        return payload.ToArray();
    }

    private static int CallTarget(byte[] data, int callRva)
    {
        int offset = Offset(data, callRva, 5);
        byte opcode = data[offset];
        if (opcode is not (0xE8 or 0xE9)) return -1;
        return callRva + 5 + BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 1, 4));
    }

    private static bool LooksLikeStub(byte[] data, int rva, int kind)
    {
        if (rva <= 0) return false;
        byte[] signature = kind == 0
            ? [0x48, 0x8B, 0x45, 0x47, 0x48, 0x85, 0xC0, 0x0F, 0x84]
            : [0x48, 0x8B, 0x45, 0x70, 0x48, 0x85, 0xC0, 0x0F, 0x84];
        try
        {
            int offset = Offset(data, rva, signature.Length);
            return data.AsSpan(offset, signature.Length).SequenceEqual(signature);
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static void WriteJump(byte[] data, int fromRva, int stubRva)
    {
        int offset = Offset(data, fromRva, 5);
        data[offset] = 0xE8; // CALL：判定桩返回后回到原调用点
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset + 1, 4), stubRva - (fromRva + 5));
    }

    /// <summary>
    /// 判定桩。kind 0 = FUN_140091D20 的帧（来源地区/目标据点/当前检查据点），
    /// kind 1 = FUN_1400AE850 的帧（来源据点/目标据点/当前检查据点=r14）。
    /// 命中时返回 0（不敌对）；未命中时跳回原 FUN_140299A40。
    /// </summary>
    private static byte[] BuildThunk(int kind, int stubRva)
    {
        var code = new List<byte>(96);
        var jumpOffsets = new List<int>();

        void Emit(params byte[] bytes) => code.AddRange(bytes);

        void BranchJcc(byte op1, byte op2)
        {
            Emit(op1, op2);
            jumpOffsets.Add(code.Count);
            Emit(0, 0, 0, 0);
        }

        void Pointer(int displacement)
        {
            Emit(0x48, 0x8B, 0x45, (byte)displacement); // mov rax,[rbp+disp]
            Emit(0x48, 0x85, 0xC0);                     // test rax,rax
            BranchJcc(0x0F, 0x84);                      // je normal
        }

        void CompareCenter(int displacement, ushort value)
        {
            Emit(0x66, 0x81, 0x78, (byte)displacement); // cmp word [rax+disp], imm16
            Emit((byte)(value & 0xFF), (byte)(value >> 8));
            BranchJcc(0x0F, 0x85);                      // jne normal
        }

        void CompareId(int displacement, ushort value)
        {
            Emit(0x66, 0x81, 0x78, (byte)displacement); // cmp word [rax+disp], imm16
            Emit((byte)(value & 0xFF), (byte)(value >> 8));
            BranchJcc(0x0F, 0x85);                      // jne normal
        }

        if (kind == 0)
        {
            Pointer(0x47); CompareCenter(0x3A, 25778); // 来源地区中心 = 梓潼
            Pointer(0x57); CompareId(0x4E, 41);        // 目标据点 id = 汉中
            Pointer(0xEF); CompareCenter(0x3A, 19178); // 当前检查据点中心 = 阳平关
        }
        else
        {
            Pointer(0x70); CompareId(0x4E, 42);        // 来源据点 id = 梓潼
            Pointer(0x78); CompareId(0x4E, 41);        // 目标据点 id = 汉中
            Emit(0x4C, 0x89, 0xF0);                    // mov rax,r14（当前检查据点）
            Emit(0x48, 0x85, 0xC0);                    // test rax,rax
            BranchJcc(0x0F, 0x84);
            CompareCenter(0x3A, 19178);                // 阳平关中心格
        }

        Emit(0x31, 0xC0, 0xC3); // xor eax,eax; ret（命中：不敌对）
        int normal = code.Count;
        for (int i = 0; i < jumpOffsets.Count; i++)
        {
            int at = jumpOffsets[i];
            WriteInt32(code, at, normal - (at + 4));
        }

        code.Add(0xE9); // 未命中：跳回原敌对判断
        int afterOpcode = code.Count;
        code.AddRange(new byte[4]);
        WriteInt32(code, afterOpcode, HostilityRva - (stubRva + afterOpcode + 4));
        return code.ToArray();
    }

    private static void WriteInt32(List<byte> code, int offset, int value)
    {
        code[offset] = (byte)(value & 0xFF);
        code[offset + 1] = (byte)((value >> 8) & 0xFF);
        code[offset + 2] = (byte)((value >> 16) & 0xFF);
        code[offset + 3] = (byte)((value >> 24) & 0xFF);
    }
}
