using System.Buffers.Binary;
using System.Reflection.PortableExecutable;

namespace LiKanhaiTools;

internal static class BattlefieldCompatibility
{
    // The assembly adapters depend on the registers and stack frame at each SC call site.
    private static readonly (int Rva, byte[] Bytes)[] Sites =
    [
        (0x2B237, Convert.FromHexString("418B474C83F80B7512")),
        (0x2CBE1, Convert.FromHexString("4181FE88130000450F4CF2")),
        (0x1DAE3, Convert.FromHexString("E8D8222D00488BE8")),
        (0x1D375, Convert.FromHexString("83FD417D0583F8417C5383FE08")),
        (0x58C69, Convert.FromHexString("E862F32500B801000000")),
        (0x60D3D, Convert.FromHexString("E8EE722500488B5B08")),
        (0x303D1, Convert.FromHexString("488B4C2438E8D5AA1D00E91E020000")),
        (0x30192, Convert.FromHexString("E829950700488B10488BC8FF5260")),
        (0x2FDD9, Convert.FromHexString("7461488B1F488B4C2458488B03")),
        (0x2FF05, Convert.FromHexString("48896C242848896C24304533C033D2")),
    ];

    public static string? Issue(string path)
    {
        if (!File.Exists(path)) return "请先选择曲海 2.7 简中游戏主程序。";
        try
        {
            using var stream = File.OpenRead(path);
            using var image = new PEReader(stream);
            if (image.PEHeaders.CoffHeader is not { Machine: Machine.Amd64, TimeDateStamp: 0x607CDA13 }
                || image.PEHeaders.PEHeader is not { } header)
                return "AI 战场优化适用于已核对的曲海 2.7 简中主程序。";
            foreach (var (rva, expected) in Sites)
                if (!Read(image, stream, rva, expected.Length).AsSpan().SequenceEqual(expected))
                    return $"AI 战场优化的游戏入口 {rva:X} 与适配版本不符。";
            return BinaryPrimitives.ReadUInt64LittleEndian(Read(image, stream, 0x124AC70, 8)) == header.ImageBase + 0x65710
                ? null : "城市评分入口已经变更，无法启用 AI 战场优化。";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidDataException)
        {
            return "无法核对 AI 战场优化的游戏入口。" + e.Message;
        }
    }

    private static byte[] Read(PEReader image, Stream stream, int rva, int count)
    {
        foreach (var section in image.PEHeaders.SectionHeaders)
        {
            int offset = rva - section.VirtualAddress;
            if (offset < 0 || offset > section.SizeOfRawData - count) continue;
            stream.Position = (long)section.PointerToRawData + offset;
            byte[] data = new byte[count];
            stream.ReadExactly(data);
            return data;
        }
        throw new InvalidDataException("游戏主程序缺少所需的数据段。");
    }
}
