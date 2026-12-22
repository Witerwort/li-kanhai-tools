using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace LiKanhaiTools;

// .khbt 存放只读代码和十个绑定编号。紧随其后的 .khbs 只读写、不执行，
// 仅保存当前对局的临时状态。始终在文件末尾追加，保留原来的附加数据。
internal static class BattleTraitPatch
{
    private const int CodeSpan = 0x8000, StateSpan = 0x20000, Header = 0x100, Sector = 0x200;
    private const int Begin = 0x40, RoundAttack = 0x68, Segment = 0x90, Reset = 0xB8;
    private static int Collect => (Header + BattleTraitCode.Payload.Length + Sector - 1) & -Sector;
    private static int CodeBytes => Collect + Sector;
    private static readonly (int Rva, string Before, int Function)[] Calls =
    [
        (0x2A1F70, "66894616418B7D08", Begin),
        (0x283B53, "F30F59F3F30F59F2", RoundAttack),
        (0x168C6C, "41837F3000", Segment),
        (0x168F02, "428D0436894328", Collect+0xC0),
        (0x2EAE22, "4533F644897324", Reset),
        (0x2E73AB, "E8E0180C00", BattleTraitCode.BattleLoad),
        (0x16C170, "E86B5CFFFF", BattleTraitCode.BattleRound),
        (0x15BCBD, "E8CEA80000", BattleTraitCode.BattleNormal),
        (0x16590E, "E86D490000", BattleTraitCode.BattleCast),
        (0x165EFB, "E880430000", BattleTraitCode.BattleCast),
        (0x255B3E, "E88DA1FBFF", BattleTraitCode.BattleInjury),
        (0x243F0B, "8BCF410114BC", Collect),
        (0x2441FB, "8BC741010CBC", Collect+0x60),
        (0x16A4B6, "E8D5E1FFFF", BattleTraitCode.BattleTactic),
        (0x168985, "E8D668FFFF", BattleTraitCode.BattlePower),
        (0x168C97, "E8B41A0000", BattleTraitCode.BattleDirect),
        (0x1663A6, "E8A5DD0C00", BattleTraitCode.BattleDefeat),
        (0x166402, "E849DD0C00", BattleTraitCode.BattleDefeat),
        (0x2499E8, "E863A7FEFF", BattleTraitCode.BattleDefeat),
        (0x3FB835, "E81689E3FF", BattleTraitCode.BattleDefeat)
    ];

    // 排除已有减伤、混乱、士气及战绩采集各自管理的入口。两版独立核过相同的指令片段。
    private static readonly (int Rva, int Length, string Digest)[] Functions =
    [
        (0x243DE0,0x484,"88AD7753D6D8F7F9BDBF6EE75FB9407A82B79670D01E1244FE5FD4AB64D1F61B"),
        (0x234150,0x2DEA,"7BB0E39F8B3B09A7C946BD28D4C1969A916D364007A016ACAEE6F73E98FD1E39"),
        (0x16A750,0x292,"E26812D9255A84C61C52A5B8E2EA464711D8E51305509CE8D6557F6FB6DEF8D7"),
        (0x16A9F0,0x1E1,"3BBED5854E8D5803153A51ED7AD3F7A37427DE54275D6589AF2A801AFC02F11B"),
        (0x16ABE0,0x3A1,"731CFF932BB97F25B406AB3F326D790C421AB5C892F8C274E93457502F6C6D18"),
        (0x249180,0x8A1,"63C50892C35673B6EA2F4CA897AF41E66B06BF7D58CAB360AF4B45A93396729C"),
        (0x283950,0x23E,"83FCD1A4CCD908E836F6DB2B80A098782F5A1456D4E66BC10440C8B47E2C54A4"),
        (0x168690,0x5F1,"34F7EBD1AF2E39471DC839C33437C35FA38AACDE8C9EBDB0A9F9657463163F74"),
        (0x168C88,0x2F8,"08EBDC05A54F614D49BD61712A5E87E01B5C22D4BA6CCDEB5D6A944160495EA5"),
        (0x166590,0x212,"35C4276F36E070FC3EA6096928701A4A4764923575B4C8F63C18B7B8E8E12BF0"),
        (0x2BBC40,0xA0,"79A0967BD97B1921B2B981A93FDE63D4B5E10C6BEB59ADD759D820D2D25715CB"),
        (0x2A1EEA,0x98,"82FA4A78E36FFF40A06D22A4E6DF14EE6FD49ECAAE840BA74BBE0F7CA31A51E3"),
        (0x166110,0x301,"B61BDCC69A5700FB41579BA287538AEF7271B63AA4AA4548B14AA9576D32D5D9")
    ];

    private static Span<byte> At(byte[] image, int rva, int length) =>
        image.AsSpan(PatchService.Offset(image, rva, length), length);
    private static void Put(Span<byte> row, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(row[at..], value);
    private static int Get(ReadOnlySpan<byte> row, int at) => BinaryPrimitives.ReadInt32LittleEndian(row[at..]);
    private static InvalidDataException Invalid() => new("十项战斗个性程序、入口或原版布局不匹配，请重新核对备份。");

    public static bool Detected(byte[] image)
    {
        if (image.Length < 0x1B00000) return false;
        if (image.AsSpan(0,0x600).IndexOf(".khbt"u8) >= 0 ||
            image.AsSpan(0,0x600).IndexOf(".khbs"u8) >= 0 ||
            image.AsSpan(image.Length-CodeBytes-Sector,4).SequenceEqual("KHB1"u8)) return true;
        try
        {
            return Calls.Any(s => At(image,s.Rva,5)[0] == 0xE8 &&
                (long)Get(At(image,s.Rva,5),1)+s.Rva+5-s.Function >= 0x21DF000 &&
                ((Get(At(image,s.Rva,5),1)+s.Rva+5-s.Function)&0xFFF)==0);
        }
        catch (InvalidDataException) { return false; }
    }

    private static (int Optional, int Table, int Count, int Rva) Layout(byte[] image)
    {
        try
        {
            using var reader = new PEReader(new MemoryStream(image, false));
            var h = reader.PEHeaders;
            var count = h.SectionHeaders.Length;
            if (h.CoffHeader is not { Machine: Machine.Amd64, TimeDateStamp: 0x607CDA13 } ||
                h.PEHeader is not { Magic: PEMagic.PE32Plus, ImageBase: 0x140000000, AddressOfEntryPoint: 0xEF9E38,
                    SectionAlignment: 4096, FileAlignment: Sector, SizeOfHeaders: 0x400 or 0x600 } p ||
                count is < 10 or > 22 || h.SectionHeaders[0].PointerToRawData!=0x600 ||
                (image.Length & 511)!=0 || p.SizeOfImage is < 0x21DF000 or > 0x2300000 ||
                h.SectionHeaders.Any(s => s.VirtualAddress<0x1000 || s.PointerToRawData<0x600 ||
                    (long)s.PointerToRawData+s.SizeOfRawData>image.Length ||
                    (long)s.VirtualAddress+Math.Max(s.SizeOfRawData,s.VirtualSize)>p.SizeOfImage)) throw Invalid();
            return (h.PEHeaderStartOffset,h.PEHeaderStartOffset+h.CoffHeader.SizeOfOptionalHeader,count,p.SizeOfImage);
        }
        catch (Exception e) when (e is BadImageFormatException or ArgumentException or OverflowException or IOException)
        { throw Invalid(); }
    }

    private static void Section(Span<byte> row, ReadOnlySpan<byte> name, int rva, int size, int raw, int length, int attributes)
    {
        name.CopyTo(row);
        Put(row,8,size); Put(row,12,rva); Put(row,16,length); Put(row,20,raw); Put(row,36,attributes);
    }

    private static void Stub(Span<byte> header, int at, string before, int function, string after)
    {
        var prefix = Convert.FromHexString(before + "4883EC28");
        var suffix = Convert.FromHexString("4883C428" + after + "C3");
        if (prefix.Length+5+suffix.Length>40) throw Invalid();
        prefix.CopyTo(header[at..]);
        int call=at+prefix.Length;
        header[call]=0xE8;
        Put(header,call+1,function-call-5);
        suffix.CopyTo(header[(call+5)..]);
    }

    public static byte[] Install(byte[] original, byte[] slots)
    {
        var (optional,table,count,rva)=Layout(original);
        int next=table+count*40;
        if (next+80>0x600 || original.AsSpan(next,80).IndexOfAnyExcept((byte)0)>=0 ||
            Detected(original) || slots.Length!=10 || slots.All(x=>x==0) ||
            slots.Any(x=>x!=0 && !EffectRegistry.GeneralSlot(x)) ||
            slots.Where(x=>x!=0).Distinct().Count()!=slots.Count(x=>x!=0)) throw Invalid();
        foreach (var f in Functions)
            if (!SHA256.HashData(At(original,f.Rva,f.Length)).AsSpan().SequenceEqual(Convert.FromHexString(f.Digest)))
                throw new InvalidDataException($"战斗结算 0x{f.Rva:X} 与支持版本不符。");
        var image=new byte[checked(original.Length+CodeBytes+Sector)];
        original.CopyTo(image,0);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(optional-18),(ushort)(count+2));
        Put(image,optional+56,rva+CodeSpan+StateSpan);
        Put(image,optional+60,0x600);
        Section(image.AsSpan(next),".khbt"u8,rva,CodeSpan,original.Length,CodeBytes,0x60000020);
        Section(image.AsSpan(next+40),".khbs"u8,rva+CodeSpan,StateSpan,original.Length+CodeBytes,Sector,unchecked((int)0xC0000040));
        var header=image.AsSpan(original.Length,Header);
        "KHB1"u8.CopyTo(header);
        Put(header,16,rva); Put(header,20,Get(original,optional+60));
        slots.CopyTo(header[32..]);
        // 保留原有 x64 调用栈、影子空间和后续比较条件。字段入口重放被替换指令。
        Stub(header,Begin,"66894616488BCE",BattleTraitCode.BattleStart,"418B7D08");
        Stub(header,RoundAttack,"F30F59F3F30F59F2488BCF0F28CE458BC64C8D4C2438",BattleTraitCode.BattleAttack,"0F28F0");
        Stub(header,Segment,"498BCF488B542440458BC6458BCC",BattleTraitCode.BattleSegment,"448BF041837F3000");
        Stub(header,Reset,"",BattleTraitCode.BattleReset,"33C04533F644897324");
        BattleTraitCode.Payload.CopyTo(image,original.Length+Header);
        // 两处收集分别以 EAX 和 EDX 计数。保留原循环计数、参数和槽号。
        Stub(image.AsSpan(original.Length),Collect,"5052448BC28BD7498BCC",BattleTraitCode.BattleCollect,"5A588BCF");
        Stub(image.AsSpan(original.Length),Collect+0x60,"5152448BC18BD7498BCC",BattleTraitCode.BattleCollect,"5A598BC7");
        Stub(image.AsSpan(original.Length),Collect+0xC0,"8BCE418BD6",BattleTraitCode.BattleAggregate,"894328");
        SHA256.HashData(header[..0xE0],header[0xE0..]);
        foreach (var (site,hex,entry) in Calls)
        {
            var bytes=Convert.FromHexString(hex);
            var span=At(image,site,bytes.Length);
            if (!span.SequenceEqual(bytes)) throw Invalid();
            span.Fill(0x90); span[0]=0xE8;
            Put(span,1,rva+entry-site-5);
        }
        return image;
    }

    public static byte[] Remove(byte[] image,out byte[] slots)
    {
        var (optional,table,count,rva)=Layout(image);
        int next=table+(count-2)*40, raw=image.Length-CodeBytes-Sector;
        if (count<12 || raw<0x1B00000 || next+80>0x600) throw Invalid();
        var header=image.AsSpan(raw,Header);
        if (Get(header,16)!=rva-CodeSpan-StateSpan || Get(header,20) is not (0x400 or 0x600)) throw Invalid();
        slots=header.Slice(32,10).ToArray();
        var core=image.AsSpan(0,raw).ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(core.AsSpan(optional-18),(ushort)(count-2));
        Put(core,optional+56,Get(header,16)); Put(core,optional+60,Get(header,20));
        core.AsSpan(next,80).Clear();
        foreach (var (site,hex,_) in Calls)
        {
            var bytes=Convert.FromHexString(hex);
            bytes.CopyTo(At(core,site,bytes.Length));
        }
        if (!image.AsSpan().SequenceEqual(Install(core,slots))) throw Invalid();
        return core;
    }
}
