using System.Security.Cryptography;
using System.Text.Json;

namespace QuhaiSharedEditor;

internal sealed record RuntimePatchSite(string Field, string Label, int BranchOffset, byte Before, byte After);

internal sealed record RuntimePatchResult(
    byte[] Bytes,
    IReadOnlyList<RuntimePatchSite> Sites,
    string InputSha256,
    string OutputSha256);

internal static class FormationRuntimePatch
{
    private sealed record Definition(string Field, string Label, byte DirectFieldOffset);

    private static readonly Definition[] Definitions =
    [
        new("mobility", "机动", 0x7f),
        new("armyAttack", "攻军", 0x83),
        new("defense", "防御", 0x84),
        new("siegeTroops", "攻城", 0x85),
        new("siegeDurability", "破城", 0x86)
    ];

    public static RuntimePatchResult Build(string inputPath)
    {
        byte[] input = File.ReadAllBytes(inputPath);
        ValidatePe64(input);
        byte[] output = (byte[])input.Clone();
        List<RuntimePatchSite> sites = [];

        foreach (Definition definition in Definitions)
        {
            List<int> candidates = FindCandidates(input, definition.DirectFieldOffset);
            if (candidates.Count != 1)
                throw new InvalidDataException($"无法唯一定位{definition.Label}读取分支：找到 {candidates.Count} 个候选。请确认选择的是曲海金戈 V2.8 的 SAN14PK_SC.exe。");

            int branchOffset = candidates[0];
            byte before = output[branchOffset];
            if (before != 0x75)
                throw new InvalidDataException($"{definition.Label}读取分支不是预期的 JNZ 指令。");
            output[branchOffset] = 0xeb; // Always jump to the serialized direct field.
            sites.Add(new RuntimePatchSite(definition.Field, definition.Label, branchOffset, before, 0xeb));
        }

        int differingBytes = input.Zip(output).Count(pair => pair.First != pair.Second);
        if (differingBytes != Definitions.Length)
            throw new InvalidDataException($"内部验证失败：应修改 5 字节，实际修改 {differingBytes} 字节。");

        return new RuntimePatchResult(output, sites, Sha256(input), Sha256(output));
    }

    public static string CreateReportJson(string inputPath, string outputPath, RuntimePatchResult result)
    {
        var report = new
        {
            createdAt = DateTimeOffset.Now,
            purpose = "让阵型五项基础属性读取 fixdataex.s14 的直接字段；不涉及 DRM、密钥或联机功能。",
            input = Path.GetFullPath(inputPath),
            output = Path.GetFullPath(outputPath),
            inputSha256 = result.InputSha256,
            outputSha256 = result.OutputSha256,
            changedBytes = result.Sites.Count,
            sites = result.Sites.Select(x => new
            {
                field = x.Field,
                label = x.Label,
                fileOffset = x.BranchOffset,
                fileOffsetHex = $"0x{x.BranchOffset:X}",
                before = $"0x{x.Before:X2}",
                after = $"0x{x.After:X2}"
            })
        };
        return JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
    }

    private static List<int> FindCandidates(byte[] bytes, byte directFieldOffset)
    {
        List<int> result = [];
        ReadOnlySpan<byte> cmpAndBranch = [0x48, 0x83, 0xf8, 0x20, 0x75];
        for (int i = 0; i <= bytes.Length - 8; i++)
        {
            if (!bytes.AsSpan(i, cmpAndBranch.Length).SequenceEqual(cmpAndBranch)) continue;
            int branchOffset = i + 4;
            int target = i + 6 + unchecked((sbyte)bytes[i + 5]);
            if (target < 0 || target + 7 > bytes.Length) continue;

            if (MatchesField(bytes, target, directFieldOffset)) result.Add(branchOffset);
        }
        return result;
    }

    private static bool MatchesField(byte[] bytes, int target, byte directFieldOffset)
    {
        bool longForm = bytes[target] == 0x0f && bytes[target + 1] == 0xb6 &&
                        bytes[target + 2] == 0x81 && bytes[target + 3] == directFieldOffset &&
                        bytes[target + 4] == 0 && bytes[target + 5] == 0 && bytes[target + 6] == 0;
        bool shortForm = directFieldOffset == 0x7f && bytes[target] == 0x0f &&
                         bytes[target + 1] == 0xb6 && bytes[target + 2] == 0x41 &&
                         bytes[target + 3] == directFieldOffset;
        return longForm || shortForm;
    }

    private static void ValidatePe64(byte[] bytes)
    {
        if (bytes.Length < 0x100 || bytes[0] != (byte)'M' || bytes[1] != (byte)'Z')
            throw new InvalidDataException("所选文件不是 Windows PE 可执行文件。");
        int pe = BitConverter.ToInt32(bytes, 0x3c);
        if (pe < 0 || pe + 0x1a >= bytes.Length || bytes[pe] != (byte)'P' || bytes[pe + 1] != (byte)'E')
            throw new InvalidDataException("所选文件的 PE 头无效。");
        ushort machine = BitConverter.ToUInt16(bytes, pe + 4);
        if (machine != 0x8664) throw new InvalidDataException("所选文件不是 64 位 SAN14PK_SC.exe。");
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
