using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace LiKanhaiTools;

internal sealed record RosterScenarioChoice(int Id, string Path, string? Title, string? Error)
{
    public string Label => $"{Id:D2}  {Title ?? "（名称读取失败）"}  ·  {System.IO.Path.GetFileName(Path)}";
}

internal static class RosterScenarioCatalog
{
    // The v92 scenario title is stored in the uncompressed file header.
    private const int TitleOffset = 0x1A6;
    private const int TitleSize = 18;
    private const string Prefix = "scedaex";

    public static RosterScenarioChoice Read(string path, int id)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var header = new byte[TitleOffset + TitleSize];
            stream.ReadExactly(header);
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != 92 ||
                Encoding.ASCII.GetString(header, 4, 16) != "SN14SCEXVER0001\0")
                throw new InvalidDataException("非曲海 v92 剧本");
            string title = new UnicodeEncoding(false, false, true)
                .GetString(header, TitleOffset, TitleSize).Split('\0')[0].Trim();
            if (string.IsNullOrWhiteSpace(title)) throw new InvalidDataException("剧本标题为空");
            return new(id, path, title, null);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return new(id, path, null, ex.Message);
        }
    }

    public static RosterScenarioChoice[] ReadDirectory(string? directory)
    {
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return [];
        return Paths(directory).Select(item => Read(item.Path, item.Number)).ToArray();
    }

    internal static IEnumerable<(string Path, int Number)> Paths(string directory) =>
        Directory.EnumerateFiles(directory, "scedaex*.s14")
            .Select(path => (Path: path, Stem: Path.GetFileNameWithoutExtension(path)))
            .Where(item => item.Stem.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            .Select(item => (item.Path, Number: int.TryParse(item.Stem.AsSpan(Prefix.Length), out int id) ? id : -1))
            .Where(item => item.Number >= 0)
            .OrderBy(item => item.Number)
            .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase);
}
