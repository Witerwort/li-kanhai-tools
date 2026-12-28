using System.Buffers.Binary;

namespace LiKanhaiTools;

// 2.7 V1.0 policy stack: same policy implementation as 2.8 V1.3.3, laid out for the 2.7 image.
internal static class PolicyPatch
{
    private static readonly (string Name, int Rva, int VirtualSize, string Hex)[] Sections =
    [
        (".govpad", 0x21DF000, 0x200, "0000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000"),
        (".govfix", 0x21E0000, 0xB0, "000000000f1f8400112233444883ec4848894c242089542428e842a802fe89442430488b4c2420e884bb02fe4533c94885c0741d440fb650144183fa2d721241b9010000004183fa3c720641b90200000044890da8ffffff448b4424308b54242885d2740583fa03750c418bc1443bc0410f4fc0eb03418bc04883c448c30f1f8400556677888b0574ffffff85c074180fb68aa000000085c9740583f90375084181460840420f00488d8298000000c3"),
        (".govopt", 0x21E1000, 0x2FE, "0f1f840031415926534883ec20488bdae883100000488bd34883c4205b4533c04183f808731f420fb684029800000085c0741283f814750841814608e803000041ffc0ebdb488d8298000000c30f1f84002718281050410fb687ba01000003848d1001000083f80b58c30f1f84004d41494e4d8db424980000004c8b5c24604533c04183f8087322430fb6040685c07419410fb68bba010000038c851001000083f90a7f0b41ffc0ebd8b801000000c333c0c30f1f84004d4149324d8dbd980000004c8b6da84533c04183f8087322430fb6040785c07419410fb68dba010000038c851001000083f90a7f0b41ffc0ebd8b801000000c333c0c30f1f840046494e41534883ec20488bd9e81e000000488bcbe8392d07fe488bcbe8f1910efe488bcbe889aa02fe4883c4205bc35355565741544155415641574881eca0010000488bd9488bf433c0b96500000089448efce2fa654c8b3c25600000004d8b7f104d8bb7c091fc010fb7430233d2e80e0100000fb7435233d2e803010000bd080000004533e44533ed418bc46bc01e428d3c680fb7443b5485c0742ae8a30000003bc575210fb7443b54ba01000000e8cd00000085c0750e66c7443b54000066c7443b62000041ffc54183fd077cba41ffc44183fc057caeffcd75a74533e44533ed33ed418bc46bc01e428d3c680fb74c3b5485c974278d1468443bed741d66894c13540fb74c3b6266894c136266c7443b54000066c7443b620000ffc541ffc54183fd077cbd41ffc44183fc057caf4881c4a0010000415f415e415d415c5f5e5d5bc33d7017000077334d8b9cc648010000410fb6838501000083f878771e4d8b9cc67884070033c083f80873114180bc0398000000007406ffc0ebec33c0c33d7017000077744d8b9cc648010000450fb693ba010000410fb6838501000083f87877574d8b9cc67884070085d274264533c04183f808731d430fb684039800000085c074108b0c864103ca83f90a7f2a41ffc0ebdd4533c04183f8087316430fb684039800000085c074094401148641ffc0ebe4b801000000c333c0c3"),
        (".govf2", 0x21E2000, 0xFA, "0000000000000000000000000f1f8400474f56334883ec4848894c242089542428e83a8802fe89442430488b4c2420e87c9b02fe4533c94885c0741d440fb650144183fa2d721241b9010000004183fa3c720641b90200000044890da0ffffff8b54242885d2750e33c0890594ffffff890592ffffff448b44243085d2740583fa03750c418bc1443bc0410f4fc0eb03418bc04883c448c30f1f8400534356338b055affffff85c074480fb68aa000000085c9740783f903741eeb368b0d42ffffff3bc8730841814608a00f0000ffc1890d2effffffeb1a8b0d2affffff3bc8730841814608b80b0000ffc1890d16ffffff488d8298000000c3"),
        (".govf3", 0x21E3000, 0x40, "0f1f8400464954344533c04183f8087326430fb684069800000085c07419410fb68fba010000038c851001000083f90a7f0b41ffc0ebd4b801000000c333c0c3"),
        (".govf4", 0x21E4000, 0x16B, "0f1f84004d415235534883ec40488bdae8ebcfffff4533c04533c94533d24d8b1e410fb68bba0100004183f8087334420fb684039800000085c07427ba0a0000002b9485100100007e113bd10f4fd14403ca8bc12bc24403d0eb034403d141ffc0ebc644894c24204489542424498b0e488d9548ffffff4533c0e8019b02fe69542420a086010069c0881300002bd069442424f40100002bd0837c242000750681ea40420f0041015608488d83980000004883c4405bc30f1f8400555345354533c04183f8087322430fb684069800000085c0741583bc85100100000a7c0541ffc0ebdeb801000000c333c0c30f1f8400505231354d8db424980000004533c04183f8087320430fb6040685c0741783bc85100100000a7c0541ffc0ebe2b80100000085c0c333c0c30f1f8400505232354d8dbd980000004c8b6da84533e44533c04183f8087320430fb6040785c0741783bc85100100000a7c0541ffc0ebe2b80100000085c0c333c0c3"),
        (".govf7", 0x21E5000, 0x1FE, "0f1f8400444f4339534883ec40488bdae8ebbfffff4533c04533c94d8b1e410fb68bba0100004183f8087328420fb684039800000085c0741bba0a0000002b9485100100007e083bd10f4fd14403ca41ffc0ebd244894c2420498b0e488d9548ffffff4533c0e8158b02fe8bc8418b560c6bd264410156088b54242003d14101560841817e086f1700007e0841c746086f170000488d83980000004883c4405bc39090909090909090909090909090909090909090909090900f1f8400555345374533c04183f8087326430fb684069800000085c07419410fb68fba010000038c851001000083f90a7f0b41ffc0ebd4b801000000c333c0c30f1f8400505531374d8db424980000004533c04183f8087327430fb6040685c0741e4c8b5c2460410fb68bba010000038c851001000083f90a7f0d41ffc0ebd3b80100000085c0c333c0c30f1f8400505532374d8dbd980000004c8b6da84533e44533c04183f8087322430fb6040785c07419410fb68dba010000038c851001000083f90a7f0d41ffc0ebd8b80100000085c0c333c0c30000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000085c00f84f964e7fd488b05e13fdeff488b80d83507000fb7402a69c0280000003945940f87d864e7fde9f762e7fd"),
    ];

    private static readonly (int Rva, string OriginalHex, string PatchedHex)[] Hooks =
    [
        (0x23CDB8, "e8a3dafcff", "e84f52fa01"),
        (0x23D811, "488d8298000000", "e8ea77fa019090"),
        (0x23E482, "4d8db42498000000660f1f44", "e8726cfa019090900f84b801"),
        (0x23E8A8, "4d8be04d8dbd980000004c8b6da8", "e89768fa010f84e3ffffff909090"),
        (0x23ED76, "83bc8d1001", "e83e63fa01"),
        (0x23ED7B, "00000a7c2448ffc34883fb087ca7e93e010000", "85c00f8449010000e91c000000909090909090"),
        (0x23F0EA, "83bc8d1001", "e8ca5ffa01"),
        (0x23F0EF, "00000a7c0e48ffc34883fb087ca3e941010000", "85c00f844c010000e906000000909090909090"),
    ];

    private static int PeOffset(byte[] data)
    {
        if (data.Length < 0x100 || data[0] != 'M' || data[1] != 'Z') throw new InvalidDataException("不是有效的 PE 主程序。");
        int pe = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(0x3C));
        if (pe < 0 || pe + 24 > data.Length || !data.AsSpan(pe, 4).SequenceEqual("PE\0\0"u8)) throw new InvalidDataException("PE 文件头无效。");
        return pe;
    }
    private static (int Count, int Table, int Optional) Layout(byte[] data)
    {
        int pe = PeOffset(data);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 6));
        int optional = pe + 24;
        int table = optional + BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 20));
        return (count, table, optional);
    }
    private static int Align(int value, int alignment) => (value + alignment - 1) / alignment * alignment;
    private static bool HasSection(byte[] data, string name)
    {
        var (count, table, _) = Layout(data);
        var expected = System.Text.Encoding.ASCII.GetBytes(name.PadRight(8, '\0'));
        for (int i = 0; i < count; i++)
        {
            int h = table + 40 * i;
            if (h + 40 > data.Length) break;
            if (data.AsSpan(h, 8).SequenceEqual(expected)) return true;
        }
        return false;
    }
    public static bool IsApplied(byte[] data) => HasSection(data, ".govfix") && HasSection(data, ".govf7");
    public static bool IsLegacyApplied(byte[] data) => HasSection(data, ".gov") || HasSection(data, ".govfix");
    internal static byte[] Strip(byte[] current)
    {
        if (!IsLegacyApplied(current)) return current;
        if (!IsApplied(current))
            throw new InvalidDataException("无法核实旧版施政节的所有原字节，已保留当前主程序。");
        var names = Sections.Select(section => section.Name).Where(name => HasSection(current, name)).ToArray();
        var result = LocalPatchRecovery.StripSections(current, "施政", names);
        LocalPatchRecovery.RestoreSites(result, current, "施政", Hooks);
        LocalPatchRecovery.RestoreSectionHeaderSize(result);
        if (!LocalPatchRecovery.SameImage(current, Apply(result)))
            throw new InvalidDataException("施政节内容与现有布局不匹配。");
        return result;
    }
    private static bool Occupied(byte[] data, int rva)
    {
        var (count, table, _) = Layout(data);
        for (int i = 0; i < count; i++)
        {
            int h = table + 40 * i;
            int va = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(h + 12));
            int vs = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(h + 8));
            int rs = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(h + 16));
            if (va <= rva && rva < va + Math.Max(vs, rs)) return true;
        }
        return false;
    }
    private static int Offset(byte[] data, int rva, int size)
    {
        var (count, table, _) = Layout(data);
        for (int i = 0; i < count; i++)
        {
            int h = table + 40 * i;
            int va = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(h + 12));
            int vs = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(h + 8));
            int rs = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(h + 16));
            int rp = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(h + 20));
            long o = (long)rp + rva - va;
            if (va <= rva && (long)rva + size <= (long)va + Math.Max(vs, rs) && o >= 0 && o + size <= data.Length) return (int)o;
        }
        throw new InvalidDataException($"RVA 0x{rva:X} 不在 EXE 文件数据中。");
    }
    public static byte[] Apply(byte[] original)
    {
        if (IsApplied(original)) throw new InvalidDataException("EXE 已包含施政优化补丁。");
        foreach (var (rva, originalHex, _) in Hooks)
        {
            var expected = Convert.FromHexString(originalHex);
            if (!original.AsSpan(Offset(original, rva, expected.Length), expected.Length).SequenceEqual(expected))
                throw new InvalidDataException($"施政补丁点 0x{rva:X} 与已验证版本不一致，已拒绝写入。");
        }
        var (count, table, optional) = Layout(original);
        int sa = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(optional + 32));
        int fa = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(optional + 36));
        int firstRaw = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(table + 20));
        // 梓潼修复的 .ypfix 已占用 0x21DF000 时不再加占位节，施政节直接从 0x21E0000 开始。
        var sections = Sections.Where(s => s.Name != ".govpad" || !Occupied(original, 0x21DF000)).ToArray();
        if (table + 40 * (count + sections.Length) > firstRaw) throw new InvalidDataException("EXE 没有足够的节表空间，无法加入施政优化节。");
        int raw = Align(original.Length, fa);
        var patched = new byte[raw + sections.Sum(s => Align(s.VirtualSize, fa))];
        original.CopyTo(patched, 0);
        int header = table + 40 * count;
        int cursor = raw;
        int image = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(optional + 56));
        foreach (var (name, rva, virtualSize, hex) in sections)
        {
            var code = Convert.FromHexString(hex);
            int rawSize = Align(code.Length, fa);
            patched.AsSpan(header, 8).Clear();
            System.Text.Encoding.ASCII.GetBytes(name).CopyTo(patched, header);
            BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 8), code.Length);
            BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 12), rva);
            BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 16), rawSize);
            BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 20), cursor);
            BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 36), name == ".govpad" ? 0x40000040 : unchecked((int)0xE0000020));
            code.CopyTo(patched, cursor);
            image = Math.Max(image, Align(rva + code.Length, sa));
            cursor += rawSize;
            header += 40;
        }
        int pe = PeOffset(original);
        BinaryPrimitives.WriteUInt16LittleEndian(patched.AsSpan(pe + 6), (ushort)(count + sections.Length));
        int sizeOfHeaders = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(optional + 60));
        sizeOfHeaders = Math.Max(sizeOfHeaders, Align(table + 40 * (count + sections.Length), fa));
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(optional + 60), sizeOfHeaders);
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(optional + 56), image);
        foreach (var (rva, _, patchedHex) in Hooks)
        {
            var bytes = Convert.FromHexString(patchedHex);
            bytes.CopyTo(patched, Offset(patched, rva, bytes.Length));
        }
        return patched;
    }
}
