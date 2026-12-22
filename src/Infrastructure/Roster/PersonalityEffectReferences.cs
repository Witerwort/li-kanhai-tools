using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace LiKanhaiTools;

internal sealed class PersonalityEffectReferences
{
    private readonly Dictionary<string,string> fingerprints = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<EffectReference> rows = [];
    private readonly string[] accounts;
    private readonly string root;
    private readonly string exe;

    public IReadOnlyList<EffectReference> Rows => rows.AsReadOnly();
    public IReadOnlyList<string> Table { get; private set; } = [];
    private string MessagePath => Path.Combine(root, "0001_SC", "msgdata.bin");
    public int AccountCount => accounts.Length;

    private PersonalityEffectReferences(string root, string exe, string[] accounts)
    {
        this.root = root;
        this.exe = exe;
        this.accounts = accounts;
    }

    internal static string Check(string path)
    {
        var full = Path.GetFullPath(path);
        for (string? current = full; current != null; current = Path.GetDirectoryName(current))
            if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("个性来源包含链接，请使用实际目录：" + current);
        return full;
    }

    public static string[] Accounts(string root)
    {
        var profile = Check(Path.Combine(root, "Profile"));
        var found = Directory.GetDirectories(profile).Select(Check).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        if (found.Length == 0 || found.Distinct(StringComparer.OrdinalIgnoreCase).Count() != found.Length)
            throw new InvalidDataException("未能确认所有 Profile 账号目录，请检查来源。");
        return found;
    }

    public static PersonalityEffectReferences Read(string root, string exe, string[] approved)
    {
        string[] accounts = Accounts(root);
        if (!accounts.SequenceEqual(approved, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("账号列表已变化，请重新确认来源。");
        if (!string.Equals(Path.GetDirectoryName(Check(exe)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("程序与共享个性表不属于同一目录。");
        var result = new PersonalityEffectReferences(root, exe, accounts);
        result.Track(exe);
        byte[] messages = File.ReadAllBytes(Check(result.MessagePath));
        result.Table = ParseTable(messages);
        result.fingerprints.Add(result.MessagePath, Convert.ToHexString(SHA256.HashData(messages)));
        string shared = Check(Path.Combine(root, "0010_SC", "fixdataex.s14"));
        var traits = new RosterDocument(shared, RosterKind.FixedPersonality, requireExisting: true);
        result.Add(traits, "固定", RosterResources.TraitDataOffset + 4);
        result.TrackOptional(shared + ".kanhai-040");
        result.TrackOptional(PatchService.BackupPath(exe));
        result.TrackOptional(exe + ".custom-traits-28-backup");
        foreach (var account in accounts)
        {
            string path = Check(Path.Combine(account, "Saves", "editpersonalitySC.s14"));
            // 这里只读检查全部磁盘记录，包括未迁移账号的低编号，不能据此允许编辑这些行。
            var custom = new RosterDocument(path, RosterKind.CustomPersonality, 256, requireExisting: true);
            result.Add(custom, "自建 " + Path.GetFileName(account), 49);
        }
        return result;
    }

    internal static IReadOnlyList<string> ParseTable(byte[] data)
    {
        static InvalidDataException Invalid() => new("msgdata.bin 的个性效果索引缺失、损坏或不唯一。");
        int Field(int at) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at, 4));

        // 简中 2.7 消息包的首个 XL 索引。限于已识别的容器，不在任意正文中猜测偏移。
        const int container = 0x800, group = container + 12, header = group + 36, index = header + 24;
        if (data.Length < index || Field(container) != 1 || Field(container + 4) != 12 ||
            Field(group) != 4 || Field(group + 4) != 36 || Field(header) != 0x134C58 ||
            Field(header + 16) != 24) throw Invalid();
        int groupSize = Field(container + 8), size = Field(group + 8);
        if (groupSize > data.Length - group || groupSize < 36 || size < 24 || size > groupSize - 36)
            throw Invalid();
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(header + 8));
        const int effects = 119, total = effects + 3;
        if (count < total || Field(header + 8) != (4 << 16 | count) ||
            size - 24 < 6 * count || Field(index) != count * 4) throw Invalid();

        int[] offsets = new int[count + 1];
        offsets[count] = header + size;
        for (int i = count - 1; i >= 0; i--)
        {
            int relative = Field(index + 4 * i);
            if (relative < 4 * count || relative % 2 != 0 || relative > offsets[i + 1] - index - 2)
                throw Invalid();
            offsets[i] = index + relative;
        }

        var unicode = new UnicodeEncoding(false, false, true);
        string Row(int i)
        {
            var span = data.AsSpan(offsets[i], offsets[i + 1] - offsets[i]);
            if (span.Length % 2 != 0 || span[^1] != 0 || span[^2] != 0) throw Invalid();
            string value;
            try { value = unicode.GetString(span[..^2]); }
            catch (DecoderFallbackException error)
            {
                throw new InvalidDataException("msgdata.bin 的个性效果名称编码损坏。", error);
            }
            if (value.Any(char.IsControl)) throw Invalid();
            return value;
        }

        int found = -1;
        for (int i = 0; i <= count - total; i++)
        {
            if (offsets[i + 1] - offsets[i] != 4 || Field(offsets[i]) != '无' ||
                Row(i + 1) != "个性「莽撞」效果" || Row(i + 2) != "个性「胆小」效果" ||
                Row(i + 3) != "个性「功名」效果") continue;
            if (found >= 0 || Row(i + effects - 1) != "伪报成功机率增加" ||
                Row(i + effects) != "无" || Row(i + effects + 1) != "部队" ||
                Row(i + effects + 2) != "我方邻接效果") throw Invalid();
            found = i;
        }
        if (found < 0) throw Invalid();
        return Array.AsReadOnly(Enumerable.Range(found, effects).Select(Row).ToArray());
    }

    // 战局未必按磁盘布局启动。只扩大保护范围，绝不授予战局写入权限。
    internal static HashSet<byte> ProtectedLiveSlots(string program)
    {
        string directory = Path.GetDirectoryName(Check(program)) ?? throw new InvalidDataException("无法确认战局来源。");
        var table = ParseTable(File.ReadAllBytes(Check(Path.Combine(directory, "0001_SC", "msgdata.bin"))));
        var state = PatchService.InspectFeatures(program);
        if (state.UnverifiedEffects)
            throw new InvalidDataException("无法确认战局个性效果绑定。");
        return Enumerable.Range(1, table.Count - 1).Select(i => (byte)i)
            .Where(id => table[id] == "" || state.Bindings.Get(id) != null).ToHashSet();
    }

    private void TrackOptional(string path)
    {
        try { Track(path); }
        catch (FileNotFoundException) { fingerprints.Add(path, "缺失"); }
    }

    private void Track(string path)
    {
        using var stream = File.OpenRead(Check(path));
        fingerprints.Add(path, Convert.ToHexString(SHA256.HashData(stream)));
    }

    private void Add(RosterDocument document, string source, int offset)
    {
        fingerprints.Add(document.Path, Convert.ToHexString(SHA256.HashData(document.Data)));
        foreach (var entry in document.Entries())
            for (int i = 0; i < 2; i++)
            {
                int at = entry.Offset + offset + i * 3;
                byte slot = document.Data[at];
                if (slot == 0) continue;
                short value = BinaryPrimitives.ReadInt16LittleEndian(document.Data.AsSpan(at + 1));
                rows.Add(new(slot, source, entry.Id, entry.Name, i + 1, value));
            }
    }

    public void Validate(EffectBindings before, EffectBindings after)
    {
        after.EnsureExecutableLayout();
        after.CheckTable(before, Table);
        after.RequireUnreferenced(before, rows.Where(r => !PercentDamageTraitValues.IsHistorical(r)));
    }

    public void RequireCurrent(string directory, string program)
    {
        if (directory != root || program != exe || !Read(root, exe, accounts).fingerprints.SequenceEqual(fingerprints))
            throw new InvalidDataException("程序、账号、个性表或效果名称表已变化，请重新读取并检查来源。");
    }

    public void VerifyProgram(byte[] current, byte[] original)
    {
        string prior = fingerprints[PatchService.BackupPath(exe)];
        string actual = Convert.ToHexString(SHA256.HashData(current));
        if (actual != fingerprints[exe] || (prior == "缺失" ? !current.SequenceEqual(original)
            : prior != Convert.ToHexString(SHA256.HashData(original))))
            throw new InvalidDataException("程序或备份已更换，不能继续应用个性绑定。");
    }

    public void VerifyApplied(EffectBindings before, EffectBindings after)
    {
        var actual = Read(root, exe, accounts);
        if (actual.fingerprints[MessagePath] != fingerprints[MessagePath])
            throw new IOException("应用期间个性效果名称表发生变化，已停止继续操作。");
        foreach (var account in accounts)
        {
            string file = Path.Combine(account, "Saves", "editpersonalitySC.s14");
            if (actual.fingerprints[file] != fingerprints[file])
                throw new IOException("应用期间自建个性发生变化，已停止继续操作。");
        }
        static IEnumerable<EffectReference> Fixed(IEnumerable<EffectReference> list) =>
            list.Where(r => r.Source == "固定" && !PercentDamageTraitValues.IsHistorical(r));
        if (!Fixed(actual.rows).SequenceEqual(Fixed(rows)))
            throw new IOException("应用期间固定个性引用发生变化，已停止继续操作。");
        actual.Validate(before, after);
        if (after.Get(40) != null)
            PercentDamageTraitValues.RequireReceipt(Path.Combine(root, "0010_SC", "fixdataex.s14"));
        var state = PatchService.InspectFeatures(exe);
        if (!state.SupportsEffects || state.Bindings != after)
            throw new IOException("应用后无法确认完整个性绑定，请检查原版备份。");
    }

    public void Verify(string directory, string program, PatchService.FeatureState previous, EffectBindings after)
    {
        if (directory != root || program != exe || !previous.SupportsEffects)
            throw new InvalidDataException("个性设置目标变化或不支持，请重新读取。");
        var current = Read(root, exe, accounts);
        if (!current.fingerprints.SequenceEqual(fingerprints) || PatchService.InspectFeatures(exe) != previous)
            throw new InvalidDataException("程序、备份、账号或个性文件已变化，请重新读取并检查来源。");
        var before = previous.Bindings;
        current.Validate(before, after);
        if (before.Get(40) != null && after.Get(40) == null)
            PercentDamageTraitValues.RequireReceipt(Path.Combine(root, "0010_SC", "fixdataex.s14"));
    }
}
