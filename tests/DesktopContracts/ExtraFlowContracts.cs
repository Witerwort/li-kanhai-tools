using System.Buffers.Binary;
using System.Text.RegularExpressions;
using LiKanhaiTools;
using static LiKanhaiTools.Native.Game.NativeGameReader;

internal static class ExtraFlowContracts
{
    public static void Run(string output, Action<bool, string> check)
    {
        var root = CreateFixture(output);
        Traits(root, check);
        EffectSourceContracts.Run(root, check);
        foreach (bool full in new[] { false, true })
        foreach (bool local in new[] { false, true })
            Relationships(full, local, check);
        for (int item = 1; item <= 3; item++) Readback(item, check);
        Restore(false, check);
        Restore(true, check);
    }

    private static string CreateFixture(string path)
    {
        var checks = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../.."));
        string fixtures = Path.Combine(checks, "fixtures");
        if (!checks.EndsWith(@"\outputs\dev\栗子看海工具\2.0.1\checks", StringComparison.OrdinalIgnoreCase) ||
            !Path.IsPathFullyQualified(path) || path != Path.GetFullPath(path) ||
            !string.Equals(Path.GetDirectoryName(path), fixtures, StringComparison.OrdinalIgnoreCase) ||
            !Regex.IsMatch(Path.GetFileName(path), @"\Auser-flows-extra-[a-f0-9]{32}\z"))
            throw new ArgumentException("Expected a fresh user-flows-extra fixture under checks/fixtures.");
        for (DirectoryInfo? node = new(fixtures); node != null; node = node.Parent)
            if (!node.Exists || node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Missing or linked fixture parent.");
        if (Directory.EnumerateFileSystemEntries(fixtures, Path.GetFileName(path)).Any())
            throw new IOException("Fixture already exists.");
        var output = Directory.CreateDirectory(path);
        if (output.Attributes.HasFlag(FileAttributes.ReparsePoint) || output.EnumerateFileSystemInfos().Any())
            throw new IOException("Unsafe fixture.");
        return output.FullName;
    }

    private static void Traits(string root, Action<bool, string> check)
    {
        byte[] data = new byte[6300];
        for (int i = 0; i < 100; i++) data[i * 63] = 2;
        data[1] = 3;
        data[2] = 1;
        data[3] = 65;
        data[49] = 6;
        data[50] = 11;
        foreach (string mode in new[] { "truncated", "marker", "duplicate", "id", "collision", "flag", "valid" })
        {
            string file = Path.Combine(root, mode + ".dat");
            var bytes = data.ToArray();
            switch (mode)
            {
                case "truncated": bytes = bytes[..^1]; break;
                case "marker": bytes[63] = 0; break;
                case "duplicate": bytes[64] = 3; bytes[65] = 1; break;
                case "id": bytes[1] = 100; break;
                case "collision": bytes[1] = 2; break;
                case "flag": bytes[2] = 2; break;
            }
            using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write)) stream.Write(bytes);
            RosterDocument Load() => new(file, RosterKind.CustomPersonality, 259, true);
            if (mode == "valid")
            {
                var document = Load();
                var edited = document.Data.ToArray();
                edited[50] = 12;
                document.Save(edited);
                bytes[50] = 12;
                check(Load().Data.SequenceEqual(bytes), "F08 single field roundtrip");
            }
            else
            {
                try { Load(); throw new Exception("F08 accepted " + mode); }
                catch (InvalidDataException) { }
            }
            check(File.ReadAllBytes(file).SequenceEqual(bytes), "F08 all bytes " + mode);
        }
    }

    private static void Relationships(bool full, bool local, Action<bool, string> check)
    {
        byte[] original = new byte[32];
        foreach (int i in full ? Enumerable.Range(0, 16) : new[] { 0, 2, 8, 15 })
            BinaryPrimitives.WriteUInt16LittleEndian(original.AsSpan(i * 2), 77);
        RelationshipOfficer[] people = [
            new(1, 1, 4, 100, original.ToArray(), CityId: 1),
            new(2, 2, 4, 100, new byte[32], CityId: 1),
            new(77, 77, 9, 100, original.ToArray(), CityId: 1)];
        var distances = local ? BuildCityDistances(new Dictionary<int, int[]> { [1] = [] }) : null;
        var (edits, first) = PlanRelationshipFill(people, 200, new Random(15), local ? 0 : null, distances);
        var next = people.Select(o => o with
        {
            Relations = (edits.FirstOrDefault(e => e.Id == o.Id)?.After ?? o.Relations).ToArray()
        }).ToArray();
        var (again, result) = PlanRelationshipFill(next, 200, new Random(16), local ? 0 : null, distances);
        string label = $"F10 full={full} local={local}";
        check(edits.Count == (full ? 1 : 2) && again.Count == 0 && result.Changed == 0 &&
            result.Empty == first.Empty && result.Hidden == first.Hidden && first.Hidden == (full ? 16 : 4),
            label + " second pass");
        var expected = original.ToArray();
        if (!full) expected[2] = 2;
        check(next[0].Relations.SequenceEqual(expected) && next[2].Relations.SequenceEqual(original)
            && people[0].Relations.SequenceEqual(original), label + " hidden slots");
    }

    private static LiveOfficerWrite[] Edits() =>
        Enumerable.Range(1, 3).Select(i => new LiveOfficerWrite(i, [0], [1])).ToArray();

    private static void Readback(int item, Action<bool, string> check)
    {
        byte[] state = new byte[4];
        int writes = 0;
        try
        {
            ApplyLiveWrites(Edits(), () => { }, e => [state[e.Offset]], (e, bytes) =>
            {
                if (bytes[0] == 1) writes++;
                if (e.Offset != item) state[e.Offset] = bytes[0];
            });
            throw new Exception("F11 missing rejection");
        }
        catch (IOException error)
        {
            check(writes == item && state.All(v => v == 0), $"F11 stop and restore {item}");
            check(error.Message.Contains($"第 {item} 项回读校验失败") && error.Message.Contains("已回退本次改动")
                && error.InnerException is IOException, $"F11 identify {item}");
        }
    }

    private static void Restore(bool faults, Action<bool, string> check)
    {
        byte[] state = new byte[4];
        var order = new List<int>();
        var primary = new IOException("primary");
        var second = new IOException("rollback-two");
        var third = new IOException("rollback-three");
        try
        {
            ApplyLiveWrites(Edits(), () => { }, e => [state[e.Offset]], (e, bytes) =>
            {
                if (bytes[0] == 0)
                {
                    order.Add(e.Offset);
                    if (faults && e.Offset != 1) throw e.Offset == 2 ? second : third;
                }
                state[e.Offset] = bytes[0];
            }, () => throw primary);
            throw new Exception("F11 missing completion failure");
        }
        catch (IOException error)
        {
            check(order.SequenceEqual([3, 2, 1]) && state[1] == 0 && error.Message.Contains("提交后复核失败")
                && error.Message.Contains("primary"), "F11 continue reverse restore");
            if (!faults)
            {
                check(error.InnerException == primary && state.All(v => v == 0), "F11 single error");
                return;
            }
            check(error.InnerException is AggregateException group &&
                group.InnerExceptions.SequenceEqual([primary, third, second]), "F11 original exception objects");
            int first = error.Message.IndexOf("第 3 项回退失败：rollback-three", StringComparison.Ordinal);
            check(first >= 0 && first < error.Message.IndexOf("第 2 项回退失败：rollback-two", StringComparison.Ordinal)
                && error.Message.Contains("已尝试 3 项，其中 1 项已回退"), "F11 ordered recovery details");
        }
    }
}
