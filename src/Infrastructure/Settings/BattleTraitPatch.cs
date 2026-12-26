using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace LiKanhaiTools;

// .khbt 存放只读代码和十个绑定编号。紧随其后的 .khbs 只读写、不执行，
// 仅保存当前对局的临时状态。始终在文件末尾追加，保留原来的附加数据。
internal static class BattleTraitPatch
{
    private const int CodeSpan = 0x8000, StateSpan = 0x20000, Header = 0x100, Sector = 0x200;
    private const int Begin = 0x40, RoundAttack = 0x68, Segment = 0x90, Reset = 0xB8;
    // KHB1～3 共用旧存根位置。KHB4 为概率和基础值的结算与说明扩展两段。
    private const int LegacyCollect = 0x2200, LegacyCodeBytes = LegacyCollect + Sector, LegacyTextBytes = 0x600;
    private const int Collect = 0x2A00, CodeBytes = Collect + Sector, TextBytes = 0x800;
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
            NeedsText(image) ||
            image.AsSpan(image.Length-CodeBytes-TextBytes-Sector,4).SequenceEqual("KHB4"u8)) return true;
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
        if (prefix.Length+5+suffix.Length>(at>=LegacyCollect ? 0x60 : 40)) throw Invalid();
        prefix.CopyTo(header[at..]);
        int call=at+prefix.Length;
        header[call]=0xE8;
        Put(header,call+1,function-call-5);
        suffix.CopyTo(header[(call+5)..]);
    }

    // 此处只查版本标识。是否允许更新，必须先由 Remove 完整重建校验。
    public static bool NeedsPeriod(byte[] image) => image.Length >= 0x1B00000 &&
        (image.AsSpan(image.Length-LegacyCodeBytes-Sector,4).SequenceEqual("KHB1"u8) ||
         image.AsSpan(image.Length-LegacyCodeBytes-LegacyTextBytes-Sector,4).SequenceEqual("KHB2"u8));

    public static bool NeedsText(byte[] image) => NeedsPeriod(image) || image.Length >= 0x1B00000 &&
        image.AsSpan(image.Length-LegacyCodeBytes-LegacyTextBytes-Sector,4).SequenceEqual("KHB3"u8);

    public static byte[] Install(byte[] original, byte[] slots) => Build(original, slots, 4);

    private static byte[] Build(byte[] original, byte[] slots, int version)
    {
        if (version is < 1 or > 4) throw Invalid();
        bool descriptions=version>=2;
        var payload=version switch
        {
            4 => BattleTraitCode.Payload,
            3 => BattleTraitCode.PeriodPayload,
            _ => BattleTraitCode.LegacyPayload
        };
        int collect=version==4 ? Collect : LegacyCollect;
        int codeBytes=collect+Sector;
        if (Header+payload.Length>collect) throw Invalid();
        int Entry(int function) => function switch
        {
            >= Collect => collect+(function-Collect),
            >= Header when version<4 => BattleTraitCode.LegacyEntry(function,version==3),
            _ => function
        };
        var (optional,table,count,rva)=Layout(original);
        int next=table+count*40;
        if (next+80>0x600 || original.AsSpan(next,80).IndexOfAnyExcept((byte)0)>=0 ||
            Detected(original) || slots.Length!=10 || slots.All(x=>x==0) ||
            slots.Any(x=>x!=0 && !EffectRegistry.GeneralSlot(x)) ||
            slots.Where(x=>x!=0).Distinct().Count()!=slots.Count(x=>x!=0)) throw Invalid();
        foreach (var f in Functions)
            if (!SHA256.HashData(At(original,f.Rva,f.Length)).AsSpan().SequenceEqual(Convert.FromHexString(f.Digest)))
                throw new InvalidDataException($"战斗结算 0x{f.Rva:X} 与支持版本不符。");
        int length=codeBytes+(version==4 ? TextBytes : descriptions ? LegacyTextBytes : 0);
        if (length>CodeSpan) throw Invalid();
        var image=new byte[checked(original.Length+length+Sector)];
        original.CopyTo(image,0);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(optional-18),(ushort)(count+2));
        Put(image,optional+56,rva+CodeSpan+StateSpan);
        Put(image,optional+60,0x600);
        Section(image.AsSpan(next),".khbt"u8,rva,CodeSpan,original.Length,length,0x60000020);
        Section(image.AsSpan(next+40),".khbs"u8,rva+CodeSpan,StateSpan,original.Length+length,Sector,unchecked((int)0xC0000040));
        var header=image.AsSpan(original.Length,Header);
        "KHB"u8.CopyTo(header);
        header[3]=(byte)('0'+version);
        Put(header,16,rva); Put(header,20,Get(original,optional+60));
        slots.CopyTo(header[32..]);
        // 保留原有 x64 调用栈、影子空间和后续比较条件。字段入口重放被替换指令。
        Stub(header,Begin,"66894616488BCE",Entry(BattleTraitCode.BattleStart),"418B7D08");
        Stub(header,RoundAttack,"F30F59F3F30F59F2488BCF0F28CE458BC64C8D4C2438",Entry(BattleTraitCode.BattleAttack),"0F28F0");
        Stub(header,Segment,"498BCF488B542440458BC6458BCC",Entry(BattleTraitCode.BattleSegment),"448BF041837F3000");
        Stub(header,Reset,"",Entry(BattleTraitCode.BattleReset),"33C04533F644897324");
        payload.CopyTo(image,original.Length+Header);
        // 两处收集分别以 EAX 和 EDX 计数。保留原循环计数、参数和槽号。
        // 原生 243EFE、2441EE 会把正数截至 2000。只对当前绑定的扣体力项
        // 重新读取被截字段。两路循环序号均为 1、2，对应 +B8、+BC。
        byte stamina=slots[(int)PersonalityEffectKey.Decapitate-(int)PersonalityEffectKey.Reflect];
        string Unclamp(string address) => version==4 && stamina!=0
            ? $"83FF{stamina:X2}75124181F8D00700007509440FBF84{address}B4000000" : "";
        Stub(image.AsSpan(original.Length),collect,"5052448BC2"+Unclamp("83")+"8BD7498BCC",
            Entry(BattleTraitCode.BattleCollect),"5A588BCF"); // rbx + rax*4
        Stub(image.AsSpan(original.Length),collect+0x60,"5152448BC1"+Unclamp("96")+"8BD7498BCC",
            Entry(BattleTraitCode.BattleCollect),"5A598BC7"); // rsi + rdx*4
        Stub(image.AsSpan(original.Length),collect+0xC0,"8BCE418BD6",Entry(BattleTraitCode.BattleAggregate),"894328");
        if (descriptions) header[42]=InstallText(image,slots,rva+codeBytes,original.Length+codeBytes,version);
        SHA256.HashData(header[..0xE0],header[0xE0..]);
        foreach (var (site,hex,entry) in Calls)
        {
            var bytes=Convert.FromHexString(hex);
            var span=At(image,site,bytes.Length);
            if (!span.SequenceEqual(bytes)) throw Invalid();
            span.Fill(0x90); span[0]=0xE8;
            Put(span,1,rva+Entry(entry)-site-5);
        }
        return image;
    }

    // 原生格式化、第一段拼接、第二段拼接。三处入口必须同时符合原版、
    // 旧三项或旧五项布局中的一种。未命中新绑定时回到对应的旧路径。
    private sealed record TextSite(int Rva, int Entry, string Original, int Basic, int Extended);
    private static readonly TextSite[] TextSites =
    [
        new(0x466F89,0,     "418D47FC8BF5F7DE",0x21DD700,0x21DDCB1),
        new(0x46735B,0x240, "B9530300004C8BE0",0x21DD900,0x21DD900),
        new(0x467495,0x300, "B953030000488BF8",0x21DD93D,0x21DD93D)
    ];

    private static byte[] Previous(TextSite site, byte mode)
    {
        if (mode==0) return Convert.FromHexString(site.Original);
        if (mode>2) throw Invalid();
        byte[] target=[0xE9,0,0,0,0,0x90,0x90,0x90];
        Put(target,1,(mode==1 ? site.Basic : site.Extended)-site.Rva-5);
        return target;
    }

    // 仅用于按原样重建 KHB2，避免旧版识别放宽成只检查版本号。
    private static readonly string[] LegacyTextFormats =
    [
        "受击反弹%d％兵损", "单段兵损至多为出征兵力的%d％", "每少一成兵增伤%d％（最多8档）",
        "当日受击攻军提高%d％（最多4层）", "普攻基础扣敌将%d点体力", "战法有%d％概率追加半威力伤害",
        "转移%d％战法兵损给两格内另一敌军", "己方每击破一队增伤%d％（最多10层）",
        "将%d％兵损转为士气损失", "被击破时使%d格内敌军混乱%d日"
    ];

    // 顺序与战斗头的槽号表一致。仅为已绑定的编号生成分支，数值每次从游戏读取。
    private static readonly string[] TextFormats =
    [
        "受普攻或战法时向攻击者反弹实际兵损的%d％，自身照扣",
        "所受普攻和战法每段兵损上限为出征兵力的%d％",
        "兵力比出征时每少一成增伤%d％，最多8档",
        "本旬每次受击损兵攻军增%d％，限4层，同次战法只计1次，换旬清零",
        "普攻伤敌，按武力差扣敌主将体力，基础%d点，对同一敌队每日限1次，每敌队日限30点",
        "每次伤害战法有%d％概率追加半威力伤害，不重复施加异常",
        "将所受战法兵损的%d％转给2格内另一敌军，施法者除外",
        "出征后己方每击破一队增伤%d％，最多10层",
        "将造成的兵损按%d％转为敌军士气损失，每50兵扣1点，每次限8点",
        "兵尽或士气溃败被击破时，使%d格内敌军混乱%d日"
    ];

    private static byte InstallText(byte[] image, byte[] slots, int start, int raw, int version)
    {
        var formats=version==2 ? LegacyTextFormats : TextFormats;
        byte mode=0;
        while (!TextSites.All(s => At(image,s.Rva,8).SequenceEqual(Previous(s,mode))))
            if (++mode>2) throw Invalid();
        // 对两版共同的取值、栈布局和原生拼接调用逐段核对，忽略上面已独立验证的入口。
        Check(0x466EA0,0x18C,"DE33DC453CD7648657399E19B923D358D96BBE4CD212B20704D6FED8D0DF0134");
        Check(0x467190,0x4C0,"E2634A5E6DAF9ADA5DF32BAD6438DD0E69BAAE266DDBEE869988BDA231DFFE4C");
        if (!At(image,0x129AE74,6).SequenceEqual(Encoding.Unicode.GetBytes("%s\0"))) throw Invalid();
        void Check(int address,int size,string hash)
        {
            var buffer=At(image,address,size).ToArray();
            foreach (var site in TextSites)
                if (site.Rva>=address && site.Rva<address+size) buffer.AsSpan(site.Rva-address,8).Clear();
            if (!SHA256.HashData(buffer).AsSpan().SequenceEqual(Convert.FromHexString(hash))) throw Invalid();
        }

        const int stamina=0x3C0;
        int offset=0, strings=version==4 ? 0x440 : stamina;
        void Emit(string hex)
        {
            byte[] bytes=Convert.FromHexString(hex);
            bytes.CopyTo(image.AsSpan(raw+offset,bytes.Length));
            offset+=bytes.Length;
        }
        void Relative(string prefix,int address)
        {
            Emit(prefix);
            Put(image,raw+offset,address-(start+offset+4));
            offset+=4;
        }
        void Format(string format)
        {
            var bytes=Encoding.Unicode.GetBytes(format+"\0");
            if (strings+bytes.Length>(version==4 ? TextBytes : LegacyTextBytes)) throw Invalid();
            bytes.CopyTo(image.AsSpan(raw+strings,bytes.Length));
            Relative("4C8D0D",start+strings); // lea r9,[rip+format]
            strings+=bytes.Length;
        }
        void Fallback(TextSite site)
        {
            if (mode==0)
            {
                Emit(site.Original);
                Relative("E9",site.Rva+8);
            }
            else Relative("E9",mode==1 ? site.Basic : site.Extended);
        }

        // R15D 是当前效果号，EBP 是该槽的有符号数值。跳回游戏原本的
        // 格式化调用和颜色处理，保留 RDI 输出缓冲、R12 颜色指针。
        const int rawValue=0x100, number=0x180, split=0x1A0, invalid=0x1E0, finish=0x200;
        for (int i=0;i<slots.Length;i++)
        {
            if (slots[i]==0) continue;
            Emit($"4183FF{slots[i]:X2}7511"); // cmp r15d,id / jne 跳过下面 17 字节
            Relative("E8",0x187750);
            bool cut=version==4 && i==(int)PersonalityEffectKey.Decapitate-(int)PersonalityEffectKey.Reflect;
            Format(cut ? "每次普攻使敌军损兵，%d％概率扣敌主将体力，基础%d点，武力差最多调2点，至少留1点" : formats[i]);
            Relative("E9",start+(cut ? rawValue : i==9 ? split : number));
        }
        Fallback(TextSites[0]);
        if (version==4)
        {
            if (offset>rawValue) throw Invalid();
            offset=rawValue;
            // 46732C、467466 只向格式器传入 -100～2000。核对这两个
            // 已验签的调用点后，才从调用方保存的 RDI 取对应槽原值。
            for (int i=1;i<=2;i++)
            {
                Relative("488D15",TextSites[i].Rva);
                Emit("48395424487511"); // cmp [rsp+48h],rdx，不是此返回地址则跳过
                Emit("488B542440"); // mov rdx,[rsp+40h]，调用方的 RDI
                Emit(i==1 ? "0FBFAAB8000000" : "0FBFAABC000000");
                Relative("E9",start+stamina);
            }
            Relative("E9",start+stamina);
        }
        if (offset>number) throw Invalid();
        offset=number;
        Emit("8D55FF83FA63"); // edx = value - 1，按无符号校验 1～100
        Relative("0F87",start+invalid);
        Emit("896C2420");
        Relative("E9",start+finish);
        offset=split;
        Emit("8D55F583FA58"); // 11～99，个位不能为 0
        Relative("0F87",start+invalid);
        Emit("488BC88BC533D241B80A00000041F7F085D2"); // 保存服务指针，除以 10
        Emit("4C8BD0488BC1"); // r10d = 格数，edx = 天数，恢复 rax
        Relative("0F84",start+invalid);
        Emit("448954242089542428");
        Relative("E9",start+finish);
        if (offset>invalid) throw Invalid();
        offset=invalid;
        Format("参数%d无效");
        Emit("896C2420");
        Relative("E9",start+finish);
        offset=finish;
        Emit("8BF5"); // esi = value，供原生着色
        Relative("E9",0x466FEA);

        if (version==4)
        {
            offset=stamina;
            Emit("8D55FF81FA0E270000"); // 1～9999
            Relative("0F87",start+invalid);
            Emit("448BD5BA3200000083FD64"); // r10d = 基础值，edx = 默认概率 50
            const int cutReady=stamina+0x50;
            Relative("0F82",start+cutReady);
            Emit("488BC88BC533D241B86400000041F7F0"); // 保存服务指针，除以 100
            Emit("448BD0488BC185D2410F44D0"); // r10d = 商，edx = 余数，00 取 100
            Relative("E9",start+cutReady);
            if (offset>cutReady) throw Invalid();
            offset=cutReady;
            Emit("895424204489542428"); // 概率、基础值
            Relative("E9",start+finish);
            if (offset>0x440) throw Invalid();
        }

        for (int i=1;i<=2;i++)
        {
            var site=TextSites[i];
            offset=site.Entry;
            int hit=offset+0x90;
            foreach (var id in slots)
            {
                if (id==0) continue;
                Emit($"80BF{(i==1 ? "B6" : "BA")}000000{id:X2}");
                Relative("0F84",start+hit);
            }
            Fallback(site);
            if (offset>hit) throw Invalid();
            offset=hit;
            // 与旧版说明相同，已生成的整段文字用原生 %s 写到对应槽。
            Emit(i==1 ? "4C8BE0" : "488BF8");
            Relative("E8",0x187750);
            Emit("488BC8");
            Emit(i==1 ? "4C89642420" : "48897C2420");
            Relative("4C8D0D",0x129AE74);
            Emit("41B800100000");
            Emit(i==1 ? "498BD6" : "488BD6");
            Relative("E9",i==1 ? 0x46741C : 0x46753E);
            if (offset>site.Entry+0xC0) throw Invalid();
        }
        foreach (var site in TextSites)
        {
            var target=At(image,site.Rva,8);
            target.Fill(0x90);
            target[0]=0xE9;
            Put(target,1,start+site.Entry-site.Rva-5);
        }
        return mode;
    }

    public static byte[] Remove(byte[] image,out byte[] slots)
    {
        var (optional,table,count,rva)=Layout(image);
        int next=table+(count-2)*40;
        if (count<12 || next+80>0x600) throw Invalid();
        int length=Get(image,next+16);
        bool descriptions=length==LegacyCodeBytes+LegacyTextBytes || length==CodeBytes+TextBytes;
        if (!descriptions && length!=LegacyCodeBytes) throw Invalid();
        int raw=image.Length-length-Sector;
        if (count<12 || raw<0x1B00000 || next+80>0x600) throw Invalid();
        var header=image.AsSpan(raw,Header);
        int version=length==CodeBytes+TextBytes ? 4 : !descriptions ? 1 : header[..4].SequenceEqual("KHB2"u8) ? 2 : 3;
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
        if (descriptions)
            foreach (var site in TextSites)
                Previous(site,header[42]).CopyTo(At(core,site.Rva,8));
        if (!image.AsSpan().SequenceEqual(Build(core,slots,version))) throw Invalid();
        return core;
    }
}
