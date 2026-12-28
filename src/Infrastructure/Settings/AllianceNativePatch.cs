using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace LiKanhaiTools;

// 十种旧布局仍按原样识别。新版程序共用后续阶段检查与同局诊断区。
// Plan 只是内存布局转换。持久化由 PatchService 对照可信备份重建全部开关。
internal static class AllianceNativePatch
{
    private const int Start = 0x21BA000, Length = 0x2000, Original = 0x25CBA0;
    private const int OptionsOffset = 0x1F80;
    private const int Shift = 0x400, RelocatedStart = Start + Shift;
    internal const int ResultsOffset = 0xE000, JournalOffset = 0x11000;
    private const int StagedLength = 0x4000, ConvoyLength = 0x5000, DispersalLength = 0x6000, LeaderRatioOffset = ConvoyLength - 4;
    private const int PartySizeOffset = LeaderRatioOffset - 4, PartySizeDigest = PartySizeOffset - 32;
    private const int DispersalOffset = DispersalLength - 10, DispersalDigest = DispersalOffset - 32;
    private const int LeaderRatioDigest = LeaderRatioOffset - 32, Parameters = 0x3F80, Reserved = 0x21000;
    private const int MoveState = 0x21DB400, MoveStateLength = 0x800;
    private const int MoveCode = 0x21DE000, MoveCodeLength = 0x1000, FrontierParameters = 0xFB0;
    private const int CombatCode = 0x21DC000, CombatCodeLength = 0x1000;
    private const int CombatSetting = MoveCode + MoveCodeLength - 1;
    private static readonly (int Site, int Old, int Next)[] CombatCalls =
    [
        (0x51402, 0x53B20, AllianceNativeCode.FrontierDefend),
        (0x3E696, 0xC59D0, AllianceNativeCode.FrontierAttack22),
        (0x406EF, 0xC59D0, AllianceNativeCode.FrontierAttack8),
        (0x42895, 0xC59D0, AllianceNativeCode.FrontierAttack9),
        (0x45566, 0xC59D0, AllianceNativeCode.FrontierAttack10),
        (0x44686, 0x1FC00, AllianceNativeCode.FrontierAttack11)
    ];
    private static readonly (int Site, int Old, int Next)[] ConvoyCombatCalls =
    [
        (0x51402, 0x53B20, AllianceNativeCode.ConvoyDefend),
        (0x3E696, 0xC59D0, AllianceNativeCode.ConvoyAttack22),
        (0x406EF, 0xC59D0, AllianceNativeCode.ConvoyAttack8),
        (0x42895, 0xC59D0, AllianceNativeCode.ConvoyAttack9),
        (0x45566, 0xC59D0, AllianceNativeCode.ConvoyAttack10),
        (0x44686, 0x1FC00, AllianceNativeCode.ConvoyAttack11)
    ];
    private static readonly (int Site, int Old, int Next)[] LeaderRatioCombatCalls =
    [
        (0x51402, 0x53B20, AllianceNativeCode.LeaderRatioDefend),
        (0x3E696, 0xC59D0, AllianceNativeCode.LeaderRatioAttack22),
        (0x406EF, 0xC59D0, AllianceNativeCode.LeaderRatioAttack8),
        (0x42895, 0xC59D0, AllianceNativeCode.LeaderRatioAttack9),
        (0x45566, 0xC59D0, AllianceNativeCode.LeaderRatioAttack10),
        (0x44686, 0x1FC00, AllianceNativeCode.LeaderRatioAttack11)
    ];
    private static readonly (int Site, int Old, int Next)[] PartySizeCombatCalls =
    [
        (0x51402, 0x53B20, AllianceNativeCode.PartySizeDefend),
        (0x3E696, 0xC59D0, AllianceNativeCode.PartySizeAttack22),
        (0x406EF, 0xC59D0, AllianceNativeCode.PartySizeAttack8),
        (0x42895, 0xC59D0, AllianceNativeCode.PartySizeAttack9),
        (0x45566, 0xC59D0, AllianceNativeCode.PartySizeAttack10),
        (0x44686, 0x1FC00, AllianceNativeCode.PartySizeAttack11)
    ];
    private static readonly (int Site, int Old, int Next)[] DispersalCombatCalls =
    [
        (0x51402, 0x53B20, AllianceNativeCode.DispersalDefend),
        (0x3E696, 0xC59D0, AllianceNativeCode.DispersalAttack22),
        (0x406EF, 0xC59D0, AllianceNativeCode.DispersalAttack8),
        (0x42895, 0xC59D0, AllianceNativeCode.DispersalAttack9),
        (0x45566, 0xC59D0, AllianceNativeCode.DispersalAttack10),
        (0x44686, 0x1FC00, AllianceNativeCode.DispersalAttack11)
    ];
    private static readonly (int Rva, int Length, string Hash)[] CombatRoutines =
    [
        (0x12455C0, 0x8, "E0665F95AE38FC934019619888E7A7BC2BD1C2A32780AE3807D211466243F71A"),
        (0x513A0, 0x62, "8B830CC6828EA0FEBF28912116A419D5D05AC2AE74095F9891607FC91A43DB61"),
        (0x51407, 0x23D, "A131538D5364E9C2A5F94E8C4412235D6C8A57F8EB16C6DEEC91BC6569E9A54C"),
        (0x53B20, 0x330, "59DED6400B8A7890E07D315D7F57AB52CB409B1A5ADD40A31DD063C094D1A5BA"),
        (0xAF7660, 0x19, "087CE0A5262E9EDCF60F96D8793FC70084FCCAC368467F198524D4D6EBEB9F5B"),
        (0xA26280, 0xB6, "314DCE45063485298A65959C2FA514DE70CC407106D68A874D3E58E574388C43"),
        (0x1FC00, 0x12A, "4434E3CF416AED591E37193EB256BE4BB0688D3D76FADF859E4AA1EF33041322"),
        (0xC59D0, 0x374, "E0B2834680D0503758802ADDC9ED11F1210BDA77A81D170D136635D8853B260A"),
        (0x20F810, 0x34, "00C493AC3330C030E4EAEFB849F474F1028D874B1E59163C1AC77322E2847489"),
        (0x3E410, 0x286, "5AB25E061855040CFC20D7CBF5101545C72D6B235A6539822213EF1917AFF87D"),
        (0x3E69B, 0x68, "EB656AEBA5355D013B126F4E0336863DD898F96A16A037C257F86B12FC90216D"),
        (0x40470, 0x27F, "FDA57EF7B8240AAA62D2582D0959AC865A3526F1CAC5EF7C093645BBCC1C31A9"),
        (0x406F4, 0x6F, "308A79E6A30BE24FB18E52188CE9F4F7574482944F9C5BA540ADA3D54E3997F5"),
        (0x42530, 0x365, "07FE9BDA867D04099185EED7C44E099D8EA79871081A20EB137FCC6AEE984EFB"),
        (0x4289A, 0x6A, "9D645FB2CCE8A874E482DA80EF961DCC51C88F6C22FCDB2F07133077C7C63A1B"),
        (0x452E0, 0x286, "E02B15E08190C343AA978BCF0E41447A287D04BD6765FC0F65532DCA9EE93275"),
        (0x4556B, 0x68, "530E10A705C6BD4E96F7E919DFF8082F1A4BD64EE068F4517BBDD3B87A2F3D8B"),
        (0x44440, 0x246, "81F774616C509C2A7D74CA30E89EB9FB013EE7E945084F1097B3F8E3C477ED06"),
        (0x4468B, 0xCC, "3B7B55063AF8CDA4F5C44DDD3F91260F7A85FF05D4F8DCF0BA8E80A0E6ACAEEF")
    ];
    private static readonly (int Site, int Old, int Next)[] FrontierMoves =
    [
        (0x4D7FD, 0x48C70, AllianceNativeCode.FrontierSort),
        (0x4D996, 0x1D54A0, AllianceNativeCode.FrontierSubmit),
        (0x1C90FA, 0x2EEA40, AllianceNativeCode.FrontierComplete)
    ];
    private static readonly (int Site, int Old, int Next)[] ConvoyMoves =
    [
        (0x4D7FD, 0x48C70, AllianceNativeCode.ConvoySort),
        (0x4D996, 0x1D54A0, AllianceNativeCode.ConvoySubmit),
        (0x1C90FA, 0x2EEA40, AllianceNativeCode.ConvoyComplete)
    ];
    private static readonly (int Site, int Old, int Next)[] LeaderRatioMoves =
    [
        (0x4D7FD, 0x48C70, AllianceNativeCode.LeaderRatioSort),
        (0x4D996, 0x1D54A0, AllianceNativeCode.LeaderRatioSubmit),
        (0x1C90FA, 0x2EEA40, AllianceNativeCode.LeaderRatioComplete)
    ];
    private static readonly (int Site, int Old, int Next)[] PartySizeMoves =
    [
        (0x4D7FD, 0x48C70, AllianceNativeCode.PartySizeSort),
        (0x4D996, 0x1D54A0, AllianceNativeCode.PartySizeSubmit),
        (0x1C90FA, 0x2EEA40, AllianceNativeCode.PartySizeComplete)
    ];
    private static readonly (int Site, int Old, int Next)[] DispersalMoves =
    [
        (0x4D7FD, 0x48C70, AllianceNativeCode.DispersalSort),
        (0x4D996, 0x1D54A0, AllianceNativeCode.DispersalSubmit),
        (0x1C90FA, 0x2EEA40, AllianceNativeCode.DispersalComplete)
    ];
    private static readonly (int Rva, int Length, string Hash)[] MovementRoutines =
    [
        (0x4CC80, 0xB7D, "A4FE48FD0685F5F068F0B7190A61EF2FC9B24307B8CF35E7944B2D5CF35D0C66"),
        (0x4D802, 0x194, "B349ABD65A589CE6612D13EE9541A12B87B17B6E3CBC614666AFDF5D4D063362"),
        (0x4D99B, 0x997, "71D767BB661A3500A03B461A0FD6624076DC3837BB23FE23A18DBE88801333BF"),
        (0x1C9050, 0xAA, "A39B9DAE8CE006B6EF581E41F31D2A50F32627EC5E447C35ABB6E3A7FD8FB7EB"),
        (0x1C90FF, 0x3A, "CEEDEB3A74A316A589FC84ECAACE9B84180524ED20E9F75B7E967B3A230E43D7"),
        (0x2EEA40, 0x2B4, "F41B639F2AE7DCF8FBFAEFB0832CA2D54A7C017F5EA1D0D4D1E5AE0CABF86692"),
        (0x249B30, 0x5B7, "754E52C6913B01ED0C5C5D41FE9297C22F5C3FE9FB531442FF1C3DB9543ACF95"),
        (0x48C70, 0x1A0, "3469DAEEC0AC8D74142D4783DB17A4A9E8A54793E1CAC0AD8C60D8DC534078C6"),
        (0x1D54A0, 0x101, "8DE082393E220B3B9D1A2251E07508EFD6C07E4908377D6E763B03E3692C14D6"),
        (0x1D9CF0, 0x31B, "58B1A0FEFADA38AC9F41F274FB8B7CC7BA68034D51F7278F3292FFA166B529A6"),
        (0x1C5CA0, 0x28, "C3E9C8AA85B475BD09D554093F40035ACA1E50F377C252E8C465C9D3F3ADC604"),
        (0x299A40, 0x152, "D1BC029A00F9E0615DAE644C12BDD8935F97367098F21ED49B672A0E455A8EF2"),
        (0x129BB48, 0x130, "7DA174248D22047FB5A804D2DBFC8A59C58D9F73607FCB67DAE822992D0BF629"),
        (0x208A30, 0xD0, "DBF1560C412EC8F9D664C197276ACA53BD659EA35B42A093DFA4B128AA070109"),
        (0x211F60, 0xF0, "E9FE8B7AC4A1F5C472BCF4DB89978494A5DE4BDE96BFB1B593F7BD22F978B805"),
        (0x21DC70, 0xF8, "E8B5A71F5AD4891EB4B4CBD4437D0F818CD57AFD84D9699F1174951739C27297"),
        (0x2E2EF0, 0x55, "693A79937E30F1852049FAF5147C4A6A479BFC7FA39B8AB74FAAFF57B56DDB7D"),
        (0x2FB1F0, 0x90, "EEF1E6F254CE5ACE40ECBCAC6CD06B4C80E400EAAD48ECD359A6BCB552F29077")
    ];
    private static readonly (int Site, int Old, int Next)[] Stages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.QueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.PostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.PostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.BusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.LoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.LoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.NewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.NewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] HomeStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.HomeQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.HomePostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.HomePostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.HomeBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.HomeLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.HomeLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.HomeNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.HomeNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] RelocatedStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.RelocatedQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.RelocatedPostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.RelocatedPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.RelocatedBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.RelocatedLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.RelocatedLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.RelocatedNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.RelocatedNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] RecognizedStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.RecognizedQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.RecognizedPostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.RecognizedPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.RecognizedBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.RecognizedLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.RecognizedLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.RecognizedNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.RecognizedNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] CompanionsStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.CompanionsQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.CompanionsPostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.CompanionsPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.CompanionsBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.CompanionsLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.CompanionsLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.CompanionsNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.CompanionsNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] AwardNewsStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.AwardNewsQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.AwardNewsPostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.AwardNewsPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.AwardNewsBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.AwardNewsLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.AwardNewsLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.AwardNewsNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.AwardNewsNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] StoryStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.StoryQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.StoryPostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.StoryPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.StoryBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.StoryLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.StoryLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.StoryNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.StoryNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] FrontierStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.FrontierQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.FrontierPostMoves),
        (0x3F8D18,0x265A70,AllianceNativeCode.FrontierPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.FrontierBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.FrontierLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.FrontierLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.FrontierNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.FrontierNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] ConvoyStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.ConvoyQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.ConvoyPostMoves),
        (0x3F8D18,0x265A70,AllianceNativeCode.ConvoyPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.ConvoyBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.ConvoyLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.ConvoyLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.ConvoyNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.ConvoyNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] LeaderRatioStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.LeaderRatioQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.LeaderRatioPostMoves),
        (0x3F8D18,0x265A70,AllianceNativeCode.LeaderRatioPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.LeaderRatioBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.LeaderRatioLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.LeaderRatioLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.LeaderRatioNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.LeaderRatioNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] PartySizeStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.PartySizeQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.PartySizePostMoves),
        (0x3F8D18,0x265A70,AllianceNativeCode.PartySizePostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.PartySizeBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.PartySizeLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.PartySizeLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.PartySizeNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.PartySizeNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] DispersalStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.DispersalQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.DispersalPostMoves),
        (0x3F8D18,0x265A70,AllianceNativeCode.DispersalPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.DispersalBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.DispersalLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.DispersalLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.DispersalNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.DispersalNewWorld)
    ];
    private enum Edition { Legacy, Settlement, Homecoming, Relocated, Recognized, Companions, AwardNews, Story, Frontier, Convoy, LeaderRatio, PartySize, Dispersal }
    private static (int Site, int Old, int Next)[] Calls(Edition edition) => edition switch
    {
        Edition.Frontier => FrontierStages,
        Edition.Convoy => ConvoyStages,
        Edition.LeaderRatio => LeaderRatioStages,
        Edition.PartySize => PartySizeStages,
        Edition.Dispersal => DispersalStages,
        Edition.Story => StoryStages,
        Edition.AwardNews => AwardNewsStages,
        Edition.Companions => CompanionsStages,
        Edition.Recognized => RecognizedStages,
        Edition.Relocated => RelocatedStages,
        Edition.Homecoming => HomeStages,
        _ => Stages
    };
    private static (int Site, int Old, int Next)[] MoveCalls(Edition edition) => edition switch
    {
        Edition.LeaderRatio => LeaderRatioMoves,
        Edition.PartySize => PartySizeMoves,
        Edition.Dispersal => DispersalMoves,
        Edition.Convoy => ConvoyMoves,
        _ => FrontierMoves
    };

    private static (int Site, int Old, int Next)[] BattleCalls(Edition edition) => edition switch
    {
        Edition.LeaderRatio => LeaderRatioCombatCalls,
        Edition.PartySize => PartySizeCombatCalls,
        Edition.Dispersal => DispersalCombatCalls,
        Edition.Convoy => ConvoyCombatCalls,
        _ => CombatCalls
    };

    private static byte[] CombatPayload(Edition edition) => edition switch
    {
        Edition.LeaderRatio => AllianceNativeCode.LeaderRatioCombat,
        Edition.PartySize => AllianceNativeCode.PartySizeCombat,
        Edition.Dispersal => AllianceNativeCode.DispersalCombat,
        Edition.Convoy => AllianceNativeCode.ConvoyCombat,
        _ => AllianceNativeCode.FrontierCombat
    };

    private static readonly int[] Sites = [0x271C49, 0x3FB8DC];
    private static readonly (int Rva, int Length, string Hash)[] Routines =
    [
        (Original, 0x32BA, "2E599A601381A1754328B9375AC88A1FEE5A2DFAB6568963C5913D45C4C4AC3E"),
        (0x24A300, 0x92E, "CB3A7639F48206A1422544FF3D35C2BA3A51C08F17B05005BAF2B31FE84EB61D"),
        (0x377560, 0x72, "AD6499CD7DC577E6D83163793CAEA8D23C368C0A0DD3568C595D231597714550"),
        (0x266E40, 0x1312, "5D06301A56A03D3D9F629E4E5A83B96481E03346C7C9CADA74B19C8E51BB128A")
    ];

    internal static bool Trusted(byte[] original, bool v28) => CompatibilityIssue(original, v28) == null;

    // 仅验证当前模板使用的原生布局。已开启的程序由现有模板识别与原件重建一并核对。
    internal static string? CompatibilityIssue(byte[] original, bool v28)
    {
        try
        {
            if (PatchService.IsCustomTraits28Image(original) != v28)
                return "主程序与备份的曲海版本不一致。";
            if (DependenciesIssue(original, v28) is { } issue) return issue;
            if (!Sites.All(site => Call(original, site) == Original) ||
                !Stages.All(stage => Call(original, stage.Site) == stage.Old))
                return "灭国或结算入口已修改，无法用于败军归途。";
            if (At(original, Start, Reserved + Shift).IndexOfAnyExcept((byte)0) >= 0)
                return "败军归途预留代码区已被占用，或备份里已经开启了归途。";
            return FrontierMovementIssue(original, installed: null);
        }
        catch (Exception error) when (Malformed(error)) { return "主程序不是可识别的曲海 2.7 或 2.8 简中布局。"; }
    }

    private static Span<byte> At(byte[] image, int rva, int size) =>
        image.AsSpan(PatchService.Offset(image, rva, size), size);

    private static string? FrontierMovementIssue(byte[] image, AllianceOptions? installed, byte combat = 0, Edition edition = Edition.Frontier)
    {
        var code = At(image, MoveCode, MoveCodeLength);
        if (At(image, MoveState, MoveStateLength).IndexOfAnyExcept((byte)0) >= 0 ||
            (installed == null ? code.IndexOfAnyExcept((byte)0) >= 0 : !code.SequenceEqual(EncodeFrontierMove(installed, combat, edition))))
            return "旧臣赴边的代码或状态预留区不符。";
        if (!MoveCalls(edition).All(move => Call(image, move.Site) == (installed?.FrontierTransfer == true ? move.Next : move.Old)) ||
            !MovementRoutines.All(routine => Convert.ToHexString(SHA256.HashData(At(image, routine.Rva, routine.Length))) == routine.Hash))
            return "旧臣赴边依赖的原生武将移动或外交判定已修改。";
        return null;
    }

    private static bool CombatTraces(byte[] image) =>
        CombatCalls.Concat(ConvoyCombatCalls).Concat(LeaderRatioCombatCalls).Concat(PartySizeCombatCalls).Concat(DispersalCombatCalls).Any(s => Call(image, s.Site) == s.Next) ||
        At(image, CombatCode, 16).SequenceEqual(AllianceNativeCode.DispersalCombat.AsSpan(0, 16)) ||
        At(image, CombatCode, 16).SequenceEqual(AllianceNativeCode.PartySizeCombat.AsSpan(0, 16)) ||
        At(image, CombatCode, 16).SequenceEqual(AllianceNativeCode.LeaderRatioCombat.AsSpan(0, 16)) ||
        At(image, CombatCode, 16).SequenceEqual(AllianceNativeCode.ConvoyCombat.AsSpan(0, 16)) ||
        At(image, CombatCode, 16).SequenceEqual(AllianceNativeCode.FrontierCombat.AsSpan(0, 16));

    private static string? FrontierCombatIssue(byte[] image, bool installed, Edition edition = Edition.Frontier)
    {
        var code = At(image, CombatCode, CombatCodeLength);
        var payload = CombatPayload(edition);
        if (installed ? !code.StartsWith(payload) || code[payload.Length..].IndexOfAnyExcept((byte)0) >= 0
            : code.IndexOfAnyExcept((byte)0) >= 0)
            return "旧臣战场选将的预留区不符。可关闭战场选将后应用其他归途设置。";
        if (!BattleCalls(edition).All(s => Call(image, s.Site) == (installed ? s.Next : s.Old)) ||
            !CombatRoutines.All(r => Convert.ToHexString(SHA256.HashData(At(image, r.Rva, r.Length))) == r.Hash))
            return "旧臣战场选将依赖的原生入口已修改。可关闭战场选将后应用其他归途设置。";
        return null;
    }

    private static int Call(byte[] image, int site)
    {
        var code = At(image, site, 5);
        return code[0] == (site == 0x3FB90C ? 0xE9 : 0xE8) ? site + 5 + BinaryPrimitives.ReadInt32LittleEndian(code[1..]) : -1;
    }

    internal static bool HasTraces(byte[] image)
    {
        try
        {
            return CombatTraces(image) || DispersalMoves.Any(s => Call(image,s.Site)==s.Next) ||
                DispersalStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.Dispersal.AsSpan(0,16)) ||
                PartySizeMoves.Any(s => Call(image,s.Site)==s.Next) ||
                PartySizeStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.PartySize.AsSpan(0,16)) ||
                LeaderRatioMoves.Any(s => Call(image,s.Site)==s.Next) ||
                LeaderRatioStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.LeaderRatio.AsSpan(0,16)) ||
                ConvoyMoves.Any(s => Call(image,s.Site)==s.Next) ||
                ConvoyStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.Convoy.AsSpan(0,16)) ||
                FrontierMoves.Any(s => Call(image,s.Site)==s.Next) ||
                FrontierStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.Frontier.AsSpan(0,16)) ||
                StoryStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.Story.AsSpan(0,16)) ||
                AwardNewsStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.AwardNews.AsSpan(0,16)) ||
                CompanionsStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.Companions.AsSpan(0,16)) ||
                RecognizedStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.Recognized.AsSpan(0,16)) ||
                RelocatedStages.Any(s => Call(image, s.Site) == s.Next) ||
                Sites.Any(s => Call(image, s) == RelocatedStart) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.Relocated.AsSpan(0, 16)) ||
                HomeStages.Any(s => Call(image, s.Site) == s.Next) ||
                At(image, Start, 16).SequenceEqual(AllianceNativeCode.Homecoming.AsSpan(0, 16)) ||
                Sites.Any(s => Call(image, s) == Start) || Stages.Any(s => Call(image, s.Site) == s.Next) ||
                At(image, Start, 16).SequenceEqual(AllianceNativeCode.Settlement.AsSpan(0, 16)) ||
                At(image, Start, 16).SequenceEqual(AllianceNativeCode.Payload.AsSpan(0, 16)) ||
                At(image, Start, 16).SequenceEqual(AllianceNativeCode.Advanced.AsSpan(0, 16)) ||
                At(image, Start, 16).SequenceEqual(AllianceNativeCode.Chronicle.AsSpan(0, 16)) ||
                At(image, Start, 16).SequenceEqual(AllianceNativeCode.Breakout.AsSpan(0, 16));
        }
        catch (Exception error) when (Malformed(error)) { return false; }
    }

    private static bool Malformed(Exception error) => error is InvalidDataException or IOException
        or BadImageFormatException or ArgumentException or OverflowException;

    // 运行时原入口附近可能是成长临时数据。只接受整段代码完全匹配的版本。
    internal static int? RuntimeStart(Func<int, int, byte[]?> read)
    {
        bool Matches(int start, byte[] code) => read(start, code.Length) is { } bytes && bytes.AsSpan().SequenceEqual(code);
        if (Matches(RelocatedStart, AllianceNativeCode.Dispersal) && Matches(MoveCode, AllianceNativeCode.DispersalMove)) return RelocatedStart;
        if (Matches(RelocatedStart, AllianceNativeCode.PartySize) && Matches(MoveCode, AllianceNativeCode.PartySizeMove)) return RelocatedStart;
        if (Matches(RelocatedStart, AllianceNativeCode.LeaderRatio) && Matches(MoveCode, AllianceNativeCode.LeaderRatioMove)) return RelocatedStart;
        if (Matches(RelocatedStart, AllianceNativeCode.Convoy) && Matches(MoveCode, AllianceNativeCode.ConvoyMove)) return RelocatedStart;
        if (Matches(RelocatedStart, AllianceNativeCode.Frontier) && Matches(MoveCode, AllianceNativeCode.FrontierMove)) return RelocatedStart;
        if (Matches(RelocatedStart, AllianceNativeCode.Story) || Matches(RelocatedStart, AllianceNativeCode.AwardNews) || Matches(RelocatedStart, AllianceNativeCode.Companions) || Matches(RelocatedStart, AllianceNativeCode.Recognized) || Matches(RelocatedStart, AllianceNativeCode.Relocated)) return RelocatedStart;
        return Matches(Start, AllianceNativeCode.Homecoming) ? Start : null;
    }

    internal const int NewsRva = RelocatedStart + ResultsOffset + 11296;
    internal static bool IsFrontier(byte[] image) => IsCurrentFrontier(image) || IsPreviousPartySize(image) || IsPreviousLeaderRatio(image) || IsPreviousConvoy(image) || IsPreviousFrontier(image);

    internal static bool IsPreviousFrontier(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, StagedLength).StartsWith(AllianceNativeCode.Frontier);

    internal static bool IsFrontierLegacy(byte[] image) => IsPreviousFrontier(image) && At(image, CombatSetting, 1)[0] == 0;
    internal static bool IsCurrentFrontier(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, DispersalLength).StartsWith(AllianceNativeCode.Dispersal);

    internal static bool IsPreviousPartySize(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, ConvoyLength).StartsWith(AllianceNativeCode.PartySize);

    internal static bool IsPreviousLeaderRatio(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, ConvoyLength).StartsWith(AllianceNativeCode.LeaderRatio);

    internal static bool IsPreviousConvoy(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, ConvoyLength).StartsWith(AllianceNativeCode.Convoy);

    internal static bool IsStoryLegacy(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, StagedLength).StartsWith(AllianceNativeCode.Story);

    internal static bool IsStory(byte[] image) => IsFrontier(image) || IsStoryLegacy(image);

    internal static bool IsAwardNews(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, StagedLength).StartsWith(AllianceNativeCode.AwardNews);

    internal static bool IsCompanions(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, StagedLength).StartsWith(AllianceNativeCode.Companions);

    internal static bool IsRecognized(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, StagedLength).StartsWith(AllianceNativeCode.Recognized);

    internal static bool IsRelocated(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, StagedLength).StartsWith(AllianceNativeCode.Relocated);

    internal static bool IsHomecoming(byte[] image) => Inspect(image) == true &&
        At(image, Start, StagedLength).StartsWith(AllianceNativeCode.Homecoming);

    internal static bool IsSettlement(byte[] image) => Inspect(image) == true &&
        At(image, Start, StagedLength).StartsWith(AllianceNativeCode.Settlement);

    internal static bool? Inspect(byte[] image) => Inspect(image, out _);

    internal static AllianceOptions ReadOptions(byte[] image) =>
        Inspect(image, out var options).HasValue ? options :
            throw new InvalidDataException("败军归途设置无法核实，已保留原文件。");

    private static bool? Inspect(byte[] image, out AllianceOptions options)
    {
        options = new();
        try
        {
            bool v28 = PatchService.IsCustomTraits28Image(image);
            if (DependenciesIssue(image, v28, latest: false) != null) return null;
            // 磁盘须同时核对两代布局的并集，拒绝混合入口、非零尾部和迁移后遗留的旧代码。
            var storage = At(image, Start, Reserved + Shift);
            var edition = storage[Shift..].StartsWith(AllianceNativeCode.Dispersal) ? Edition.Dispersal :
                storage[Shift..].StartsWith(AllianceNativeCode.PartySize) ? Edition.PartySize :
                storage[Shift..].StartsWith(AllianceNativeCode.LeaderRatio) ? Edition.LeaderRatio :
                storage[Shift..].StartsWith(AllianceNativeCode.Convoy) ? Edition.Convoy :
                storage[Shift..].StartsWith(AllianceNativeCode.Frontier) ? Edition.Frontier :
                storage[Shift..].StartsWith(AllianceNativeCode.Story) ? Edition.Story :
                storage[Shift..].StartsWith(AllianceNativeCode.AwardNews) ? Edition.AwardNews :
                storage[Shift..].StartsWith(AllianceNativeCode.Companions) ? Edition.Companions :
                storage[Shift..].StartsWith(AllianceNativeCode.Recognized) ? Edition.Recognized :
                storage[Shift..].StartsWith(AllianceNativeCode.Relocated) ? Edition.Relocated : Edition.Homecoming;
            bool moved = edition >= Edition.Relocated;
            if (edition < Edition.Frontier && (FrontierMoves.Concat(ConvoyMoves).Concat(LeaderRatioMoves).Concat(PartySizeMoves).Concat(DispersalMoves).Any(move => Call(image, move.Site) == move.Next) ||
                CombatTraces(image))) return null;
            int stagedLength = EditionLength(edition);
            if (moved)
            {
                if (storage[..Shift].IndexOfAnyExcept((byte)0) >= 0) return null;
                storage = storage[Shift..];
            }
            if (storage[stagedLength..].IndexOfAnyExcept((byte)0) >= 0) return null;
            if (moved || storage.StartsWith(AllianceNativeCode.Homecoming))
            {
                int origin = moved ? RelocatedStart : Start;
                if (!Sites.All(s => Call(image,s)==origin) ||
                    !Calls(edition).All(s => Call(image,s.Site)==s.Next)) return null;
                bool frontier = edition >= Edition.Frontier;
                bool convoy = edition >= Edition.Convoy;
                ReadOnlySpan<byte> parameters = frontier
                    ? At(image, MoveCode + FrontierParameters, MoveCodeLength - FrontierParameters)
                    : storage[Parameters..];
                int offset = 0;
                var data = new int[5];
                for (int i = 0; i < data.Length; i++, offset += sizeof(int))
                    data[i] = BinaryPrimitives.ReadInt32LittleEndian(parameters[offset..]);
                var settings = AllianceOptions.Homecoming(data);
                if (frontier)
                {
                    byte combat = At(image, CombatSetting, 1)[0];
                    if (combat > 2 || convoy && combat == 0 ||
                        (combat == 2 ? FrontierCombatIssue(image, installed: true, edition) != null : CombatTraces(image)))
                        return null;
                    int weight = parameters[offset++];
                    byte transfer = parameters[offset++];
                    var tuningValues = new int[AllianceTuning.Count];
                    for (int i = 0; i < tuningValues.Length; i++) tuningValues[i] = parameters[offset+i];
                    settings = (settings with
                    {
                        FrontierWeight = weight, FrontierTransfer = transfer == 1,
                        FrontierCombat = combat != 1,
                        Tuning = AllianceTuning.FromValues(tuningValues)
                    }).AsHomecoming();
                    if (FrontierMovementIssue(image, installed: settings, combat, edition) != null) return null;
                }
                int ratioOffset = stagedLength - 4;
                if (edition >= Edition.LeaderRatio)
                {
                    settings = (settings with
                    {
                        LeaderMinPermille = BinaryPrimitives.ReadUInt16LittleEndian(storage[ratioOffset..]),
                        LeaderMaxPermille = BinaryPrimitives.ReadUInt16LittleEndian(storage[(ratioOffset + 2)..])
                    }).AsHomecoming();
                }
                if (edition >= Edition.PartySize)
                {
                    int partyOffset = ratioOffset - 4;
                    settings = (settings with
                    {
                        DeputyMin = storage[partyOffset], DeputyMax = storage[partyOffset + 1],
                        OrdinaryMin = storage[partyOffset + 2], OrdinaryMax = storage[partyOffset + 3]
                    }).AsHomecoming();
                }
                if (edition == Edition.Dispersal)
                {
                    settings = (settings with
                    {
                        OrdinaryEscapePercent = storage[DispersalOffset],
                        EscapeInfluencePercent = storage[DispersalOffset + 1]
                    }).AsHomecoming();
                }
                if (!storage[..stagedLength].SequenceEqual(EncodeStaged(settings, edition)) ||
                    !ValidLogRoutines(image) || !ValidBreakoutRoutines(image)) return null;
                options = settings;
                return true;
            }
            if (storage.StartsWith(AllianceNativeCode.Settlement))
            {
                if (!Sites.All(s => Call(image,s)==Start) || !Stages.All(s => Call(image,s.Site)==s.Next)) return null;
                var data = new int[12];
                for (int i=0;i<data.Length;i++)
                    data[i]=BinaryPrimitives.ReadInt32LittleEndian(storage[(Parameters+i*4)..]);
                var settings = AllianceOptions.FromValues(data.AsSpan(0,9)) with
                    { Chronicle = data[9]==1, Enhanced = data[10]==1, Breakout = data[11]==1 };
                if (!storage[..StagedLength].SequenceEqual(EncodeStaged(settings)) ||
                    settings.Chronicle && !ValidLogRoutines(image) ||
                    !ValidBreakoutRoutines(image)) return null;
                options = settings;
                return true;
            }
            if (!Stages.All(s => Call(image,s.Site)==s.Old) ||
                storage[Length..StagedLength].IndexOfAnyExcept((byte)0)>=0) return null;
            var payload = AllianceNativeCode.Payload;
            var region = At(image, Start, Length);
            if (Sites.All(s => Call(image, s) == Original) && region.IndexOfAnyExcept((byte)0) < 0) return false;
            if (!Sites.All(s => Call(image, s) == Start)) return null;
            if (region.StartsWith(payload) && region[payload.Length..].IndexOfAnyExcept((byte)0) < 0)
            {
                options = AllianceOptions.Legacy;
                return true;
            }
            bool breakout = region.StartsWith(AllianceNativeCode.Breakout);
            bool extended = breakout || region.StartsWith(AllianceNativeCode.Chronicle);
            if (!extended && !region.StartsWith(AllianceNativeCode.Advanced)) return null;
            Span<int> values = stackalloc int[9];
            for (int i = 0; i < values.Length; i++)
                values[i] = BinaryPrimitives.ReadInt32LittleEndian(region[(OptionsOffset + i * 4)..]);
            var candidate = AllianceOptions.FromValues(values);
            if (extended)
            {
                int flags = OptionsOffset + values.Length * sizeof(int);
                int chronicle = BinaryPrimitives.ReadInt32LittleEndian(region[flags..]);
                int enhanced = BinaryPrimitives.ReadInt32LittleEndian(region[(flags + 4)..]);
                if (chronicle is < 0 or > 1 || enhanced is < 0 or > 1) return null;
                if (chronicle == 1 && !ValidLogRoutines(image)) return null;
                if (breakout && (BinaryPrimitives.ReadInt32LittleEndian(region[(flags + 8)..]) != 1 ||
                    !ValidBreakoutRoutines(image))) return null;
                candidate = candidate with { Chronicle = chronicle == 1, Enhanced = enhanced == 1, Breakout = breakout };
            }
            // 逐字节核对代码、参数、校验摘要及所有留白。三项都关闭时只认可原有模板。
            if (!region.SequenceEqual(Encode(candidate))) return null;
            options = candidate;
            return true;
        }
        catch (Exception error) when (Malformed(error)) { return null; }
    }

    private static string? DependenciesIssue(byte[] image, bool v28, bool latest = true)
    {
        using var reader = new PEReader(new MemoryStream(image, false));
        var headers = reader.PEHeaders;
        const SectionCharacteristics access = SectionCharacteristics.MemRead | SectionCharacteristics.MemWrite |
            SectionCharacteristics.MemExecute;
        if (headers.CoffHeader.Machine != Machine.Amd64 ||
            headers.PEHeader is not { Magic: PEMagic.PE32Plus, ImageBase: 0x140000000,
                AddressOfEntryPoint: 0xEF9E38, SectionAlignment: 0x1000, FileAlignment: 0x200, SizeOfHeaders: 0x400 or 0x600 } ||
            !Mapped(".pacth", 0x21B7000, 0x1B21E00, 0x28000, access) ||
            !Mapped(".text", 0x1000, 0x600, 0x123A400, SectionCharacteristics.MemExecute) ||
            !Mapped(".rdata", 0x123C000, 0x123AA00, 0x68C800, SectionCharacteristics.MemRead) ||
            !Mapped(".data", 0x18C9000, 0x18C7200, 0x114600, SectionCharacteristics.MemWrite))
            return "PE 布局不符合曲海 2.7 或 2.8 简中主程序。";
        if (!At(image, 0x21B9890, 16).SequenceEqual(Convert.FromHexString(v28 ?
                "BD3C010000E9B8120DFE4881EC180200" : "BD3C010000E9B8120DFE000000000000")) ||
            !At(image, 0x20B900, 8).SequenceEqual(Convert.FromHexString("4883EC38488D4424")) ||
            BinaryPrimitives.ReadInt64LittleEndian(At(image, 0x129FDD8, 8)) != 0x14020B900) return "武将成长或城池容量布局已修改。";
        foreach (var (rva, size, digest) in Routines)
            if (Convert.ToHexString(SHA256.HashData(At(image, rva, size))) != digest) return $"归途依赖的原生函数（RVA 0x{rva:X}）已修改。";
        if (latest)
        {
            foreach (var (rva, size, digest) in StageRoutines)
                if (Convert.ToHexString(SHA256.HashData(At(image, rva, size))) != digest)
                    return $"归途依赖的原生函数（RVA 0x{rva:X}）已修改。";
            if (!ValidLogRoutines(image)) return "归途依赖的事件履历函数已修改。";
            if (!ValidBreakoutRoutines(image)) return "归途依赖的武将行动或城市识别函数已修改。";
        }
        return null;

        bool Mapped(string name, int rva, int raw, int size, SectionCharacteristics requiredAccess) =>
            headers.SectionHeaders.Any(section => section.Name == name && section.VirtualAddress == rva &&
                section.PointerToRawData == raw && section.SizeOfRawData == size &&
                section.VirtualSize >= size && section.SectionCharacteristics.HasFlag(requiredAccess)) &&
            headers.SectionHeaders.Count(section => section.VirtualAddress < (long)rva + size &&
                (long)section.VirtualAddress + Math.Max(section.VirtualSize, section.SizeOfRawData) > rva) == 1 &&
            headers.SectionHeaders.Count(section => section.SizeOfRawData > 0 &&
                section.PointerToRawData < (long)raw + size &&
                (long)section.PointerToRawData + section.SizeOfRawData > raw) == 1 &&
            PatchService.Offset(image, rva, size) == raw;
    }

    // 取两版原件中共同的函数边界，含阶段回调的原生目标。
    private static readonly (int Rva, int Length, string Hash)[] StageRoutines =
    [
        (0x2F21F0, 0x24, "595E7687DEF4EB6AAD77E19452BA4FA572CC910A6C238E0BE46D3266B88A0002"),
        (0x20B900, 0x2B, "CB08B86DA3AD713CA22DB0871DA7E1E3C1551728E19BC9ACAA70B8FBBD3110D2"),
        (0x2EADC0, 0x25, "AD08CD5EA33EFA5863D8203BB412AAEB99E1FC6BC03362813F94D05EF76D68D3"),
        (0x2CACE0, 0x209, "18E06C8C3E3741C58AC106764FCEAE5F7763395D3E98288620CF93F2BDA017C1"),
        (0x265A70, 0x11B, "2A4915A0A0C39F1B2F2C34C17B31809DE3E16BED52F832E98576C2EC9284CEC0"),
        (0x2C6200, 0x69, "B09DBC799EA6FD50A829EFA61914B2A487FB5362796476AED93BF1F537E7454F"),
        (0x2E7360, 0xE3, "36C5B67449C67FBBFDA7C0D1C74FF63796D7964DFDA9A0856AA798D2C4CBBB4C"),
        (0x2EADF0, 0x4A9, "6C31E5535D1D65398FCC06302CAC46C02018FAB190C33D6C10FCE140FE3F9DFA")
    ];

    private static bool ValidBreakoutRoutines(byte[] image) =>
        Convert.ToHexString(SHA256.HashData(At(image, 0x208A30, 0xE3))) ==
            "F3A6CC732FEF0191CE035E58FE2A70BC45DE33BF5C628C4FFC546C05755BD1F8" &&
        Convert.ToHexString(SHA256.HashData(At(image, 0x2EFDC0, 0xCD))) ==
            "174F12DBE3E8A6035CA1E08EAFC8DFE88AA654A7617329DDB66486934E4AD7F7";

    private static bool ValidLogRoutines(byte[] image) =>
        Convert.ToHexString(SHA256.HashData(At(image, 0x160BF0, 0x70))) ==
            "DDD9AB1DD006F9F99B6273CB65D22C3B1109E97C0FDA07E4B6B485F67C5A6EBB" &&
        Convert.ToHexString(SHA256.HashData(At(image, 0x835140, 0x527))) ==
            "4B3F1E47F06E8411F5E460B2F22B444929034732BD9170F63F0BAA1B001C61E9" &&
        Convert.ToHexString(SHA256.HashData(At(image, 0x3E7480, 0x1D))) ==
            "F40AA35C7B0DA9B098163F433ED13F41FE881031B5784AE3186E9B0082B737D4" &&
        Convert.ToHexString(SHA256.HashData(At(image, 0x5D3FA0, 0x11C))) ==
            "08EA6D28063F8FDD298A567787404BEF979644B34F80A6DBB162056A67FCBB5B";

    private static byte[] Encode(AllianceOptions options)
    {
        options.Validate();
        var area = new byte[Length];
        if (options == AllianceOptions.Legacy)
        {
            AllianceNativeCode.Payload.CopyTo(area, 0);
            return area;
        }
        bool extended = options.Chronicle || options.Enhanced;
        byte[] code = options.Breakout ? AllianceNativeCode.Breakout :
            extended ? AllianceNativeCode.Chronicle : AllianceNativeCode.Advanced;
        code.CopyTo(area, 0);
        int cursor = OptionsOffset;
        int[] values = options.Values();
        if (extended || options.Breakout)
            values = [.. values, options.Chronicle ? 1 : 0, options.Enhanced ? 1 : 0];
        if (options.Breakout) values = [.. values, 1];
        foreach (int value in values)
        {
            BinaryPrimitives.WriteInt32LittleEndian(area.AsSpan(cursor), value);
            cursor += sizeof(int);
        }
        SHA256.HashData(area.AsSpan(0, cursor)).CopyTo(area, cursor);
        return area;
    }

    private static int EditionLength(Edition edition) => edition == Edition.Dispersal ? DispersalLength :
        edition >= Edition.Convoy ? ConvoyLength : StagedLength;

    private static byte[] EncodeStaged(AllianceOptions options, Edition edition = Edition.Settlement)
    {
        bool home = edition >= Edition.Homecoming;
        if (!home) options.Validate();
        byte[] result = new byte[EditionLength(edition)];
        var code = edition switch
        {
            Edition.Frontier => AllianceNativeCode.Frontier,
            Edition.Convoy => AllianceNativeCode.Convoy,
            Edition.LeaderRatio => AllianceNativeCode.LeaderRatio,
            Edition.PartySize => AllianceNativeCode.PartySize,
            Edition.Dispersal => AllianceNativeCode.Dispersal,
            Edition.Story => AllianceNativeCode.Story,
            Edition.AwardNews => AllianceNativeCode.AwardNews,
            Edition.Companions => AllianceNativeCode.Companions,
            Edition.Recognized => AllianceNativeCode.Recognized,
            Edition.Relocated => AllianceNativeCode.Relocated,
            Edition.Homecoming => AllianceNativeCode.Homecoming,
            Edition.Settlement => AllianceNativeCode.Settlement,
            _ => throw new InvalidDataException("无法核实归途版本。")
        };
        code.CopyTo(result,0);
        if (edition >= Edition.LeaderRatio)
        {
            int ratioOffset = result.Length - 4;
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(ratioOffset), (ushort)options.LeaderMinPermille);
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(ratioOffset + 2), (ushort)options.LeaderMaxPermille);
            if (edition >= Edition.PartySize)
            {
                int partyOffset = ratioOffset - 4;
                result[partyOffset] = (byte)options.DeputyMin;
                result[partyOffset + 1] = (byte)options.DeputyMax;
                result[partyOffset + 2] = (byte)options.OrdinaryMin;
                result[partyOffset + 3] = (byte)options.OrdinaryMax;
            }
            if (edition == Edition.Dispersal)
            {
                result[DispersalOffset] = (byte)options.OrdinaryEscapePercent;
                result[DispersalOffset + 1] = (byte)options.EscapeInfluencePercent;
            }
            int digestOffset = edition == Edition.Dispersal ? DispersalDigest :
                edition == Edition.PartySize ? PartySizeDigest : LeaderRatioDigest;
            SHA256.HashData(result).CopyTo(result, digestOffset);
        }
        if (edition >= Edition.Frontier) return result;
        int[] data = home ? options.HomeValues() : [.. options.Values(), options.Chronicle?1:0, options.Enhanced?1:0, options.Breakout?1:0];
        int position = Parameters;
        foreach (int value in data)
        {
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(position),value);
            position+=4;
        }
        SHA256.HashData(result.AsSpan(0,position)).CopyTo(result,position);
        return result;
    }

    private static byte[] EncodeFrontierMove(AllianceOptions options, byte combat, Edition edition)
    {
        var code = new byte[MoveCodeLength];
        var payload = edition switch
        {
            Edition.LeaderRatio => AllianceNativeCode.LeaderRatioMove,
            Edition.PartySize => AllianceNativeCode.PartySizeMove,
            Edition.Dispersal => AllianceNativeCode.DispersalMove,
            Edition.Convoy => AllianceNativeCode.ConvoyMove,
            _ => AllianceNativeCode.FrontierMove
        };
        payload.CopyTo(code, 0);
        int position = FrontierParameters;
        foreach (int value in options.HomeValues())
        {
            BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(position), value);
            position += sizeof(int);
        }
        code[position++] = (byte)options.FrontierWeight;
        code[position++] = options.FrontierTransfer ? (byte)1 : (byte)0;
        foreach (int value in options.Tuning.Values()) code[position++] = (byte)value;
        if (combat != 0) code[position++] = combat;
        SHA256.HashData(code.AsSpan(0, position)).CopyTo(code, position);
        code[^1] = combat;
        return code;
    }

    internal static byte[] PlanLegacy(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Legacy);

    internal static byte[] PlanSettlement(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Settlement);

    internal static byte[] PlanHomecoming(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Homecoming);

    internal static byte[] PlanRelocated(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Relocated);

    internal static byte[] PlanRecognized(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Recognized);

    internal static byte[] Plan(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Dispersal);

    internal static byte[] PlanPartySizePrevious(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.PartySize);

    internal static byte[] PlanLeaderRatioPrevious(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.LeaderRatio);

    internal static byte[] PlanConvoyPrevious(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Convoy);

    internal static byte[] PlanFrontierPrevious(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Frontier);

    internal static byte[] PlanFrontierLegacy(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Frontier, frontierLegacy: true);

    internal static byte[] PlanStory(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Story);

    internal static byte[] PlanAwardNews(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.AwardNews);

    internal static byte[] PlanCompanions(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Companions);

    private static byte[] Layout(byte[] current, bool enabled, AllianceOptions? allianceOptions, Edition edition,
        bool frontierLegacy = false)
    {
        if (!Inspect(current, out var before).HasValue)
            throw new InvalidDataException("败军归途仅支持已核对的曲海 2.7 和 2.8 简中主程序，入口或预留区不匹配。");
        var existingCode = At(current, RelocatedStart, DispersalLength);
        bool beforeDispersal = existingCode.StartsWith(AllianceNativeCode.Dispersal);
        bool beforeConvoy = beforeDispersal || existingCode.StartsWith(AllianceNativeCode.Convoy) ||
            existingCode.StartsWith(AllianceNativeCode.LeaderRatio) || existingCode.StartsWith(AllianceNativeCode.PartySize);
        bool beforeFrontier = beforeConvoy || At(current, RelocatedStart, StagedLength).StartsWith(AllianceNativeCode.Frontier);
        bool beforeCombat = beforeFrontier && At(current, CombatSetting, 1)[0] == 2;
        bool frontier = enabled && edition >= Edition.Frontier;
        if (frontier && !beforeFrontier && FrontierMovementIssue(current, installed: null) is { } issue)
            throw new InvalidDataException(issue);
        var target = current.ToArray();
        bool staged = edition >= Edition.Settlement, home = edition >= Edition.Homecoming;
        int origin = edition >= Edition.Relocated ? RelocatedStart : Start;
        foreach (int site in Sites)
            BinaryPrimitives.WriteInt32LittleEndian(At(target, site, 5)[1..], (enabled ? origin : Original) - site - 5);
        foreach (var (site,old,next) in Calls(edition))
            BinaryPrimitives.WriteInt32LittleEndian(At(target,site,5)[1..], (enabled && staged ? next : old) - site - 5);
        int lengthBefore = beforeDispersal ? DispersalLength : beforeConvoy ? ConvoyLength : StagedLength;
        int lengthAfter = EditionLength(edition);
        At(target, Start, Math.Max(lengthBefore, lengthAfter) + Shift).Clear();
        var area = At(target, origin, lengthAfter);
        var expected = enabled ? allianceOptions ?? before : new AllianceOptions();
        if (home) expected = edition >= Edition.Frontier
            ? expected.AsHomecoming()
            : AllianceOptions.Homecoming(expected.HomeValues());
        if (frontierLegacy) expected = expected with { FrontierCombat = true };
        bool combat = frontier && !frontierLegacy && expected.FrontierCombat;
        if (combat && !beforeCombat && FrontierCombatIssue(current, installed: false) is { } combatIssue)
            throw new InvalidDataException(combatIssue);
        if (enabled) (staged ? EncodeStaged(expected, edition) : Encode(expected)).CopyTo(area);
        if (beforeFrontier || frontier)
        {
            var moveCode = At(target, MoveCode, MoveCodeLength);
            moveCode.Clear();
            if (frontier) EncodeFrontierMove(expected, frontierLegacy ? (byte)0 : combat ? (byte)2 : (byte)1, edition).CopyTo(moveCode);
            foreach (var (site, old, next) in MoveCalls(edition))
                BinaryPrimitives.WriteInt32LittleEndian(At(target, site, 5)[1..],
                    (frontier && expected.FrontierTransfer ? next : old) - site - 5);
        }
        if (beforeCombat || combat)
        {
            var combatCode = At(target, CombatCode, CombatCodeLength);
            combatCode.Clear();
            if (combat) CombatPayload(edition).CopyTo(combatCode);
            foreach (var (site, old, next) in BattleCalls(edition))
                BinaryPrimitives.WriteInt32LittleEndian(At(target, site, 5)[1..], (combat ? next : old) - site - 5);
        }
        if (Inspect(target, out var read) != enabled || read != expected) throw new InvalidDataException("败军归途开关组合回读不匹配。");
        return target;
    }
}
