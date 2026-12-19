using System.Buffers.Binary;
using System.Security.Cryptography;

namespace LiKanhaiTools;

/// <summary>只支持已验证的曲海2.7数据；仅移动交易子树并放宽两项交易入口条件。</summary>
internal static class TradePriorityService
{
    public sealed record State(bool Supported, bool Enabled, string Message);
    public sealed record Change(bool Before, bool After, bool Changed, string Message,
        string? BeforeHash = null, string? AfterHash = null);
    internal const string OriginalHash = "0C783B62AF3F882983C310BCBD54555C33B6E81FF1F2F28CD2F12FCD2AB7F24D";
    internal const string LegacyPatchedHash = "36BED6EAFE610270A6976FC81E3257A9DCCB8D0AE8A3E0CA522B4084C45FA762";
    internal const string PatchedHash = "9F73FA3F14EFF33685456CC104BDE63F81F9B08987AD2A842E1DF6735025F0D6";
    internal const string CautionPatchedHash = "1857E725CB0F5C1F283B5F616190FCB8A1BA276280AF5D15AD371B991B07D42F";
    internal const string FrontlinePatchedHash = "278189120F12567162228E777CC907F67472B8F1F9266283AF2E0255CC5B1C71";
    internal static readonly uint[] FrontlineArgs = [0, 1, 0, 1, 2, 1, 0x18, 0, 3, 5, 0xDDC21D22, 0x5480BF39];
    // 类型0x13只读取前两个操作数：比较已初始化的君主外交数值 >= 自身。
    // 保留第三个未使用操作数，维持原记录长度及所有节点拓扑；子节点仍正常读取金钱。
    internal static readonly uint[] FrontlineBypassArgs = [0, 1, 0, 1, 2, 0, 0x13, 0, 3, 0x4E4CB46A, 0x4E4CB46A, 0];
    internal static readonly uint[] CautionArgs = [0x0, 0x1, 0x0, 0x1, 0x2, 0x1, 0x14, 0x0, 0x2, 0x26FB5E6E, 0x0];
    internal const string BackupSuffix = ".kanhai-trade-priority.original";
    private static readonly (int First, int Last, int Before)[] Moves = [(3286, 3355, 892), (5736, 5805, 3617), (7379, 7448, 6067)];
    private static readonly (int First, int Last, int Before)[] LegacyMoves = [(3286, 3355, 687), (5736, 5805, 3412), (7379, 7448, 5862)];
    // 故障注入只跳过一次提交后校验，不允许指定或写入任意路径。
    internal static bool FailNextPostCommitVerificationForTests { get; set; }
    private static string Target(string root) => Path.Combine(root, "0000", "bt_ex.bin");
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    public static State Inspect(string root)
    {
        try
        {
            var plan = Prepare(root, null);
            string message = plan.CurrentHash switch
            {
                LegacyPatchedHash => "已启用海外交易优先（旧顺序；保存后迁移到奖赏后并跳过警戒限制）",
                PatchedHash => "已启用海外交易优先（未跳过军团警戒限制；保存后补充）",
                CautionPatchedHash => "已启用海外交易（仍有君主前线限制；保存后取消）",
                FrontlinePatchedHash => "已启用海外交易，并跳过警戒和君主前线限制",
                _ => "未启用海外交易优先",
            };
            return new(true, plan.Enabled, message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return new(false, false, "海外交易优先不可用：" + ex.Message);
        }
    }

    /// <summary>纯只读；包含格式/哈希、备份冲突、目标属性及锁定预检。Apply仍重新检查，避免使用过期结果。</summary>
    public static void Validate(string root, bool enabled) => Prepare(root, enabled);

    public static string Apply(string root, bool enabled) => ApplyChange(root, enabled).Message;

    public static Change ApplyChange(string root, bool enabled) => ApplyCore(root, enabled, null);

    public static void Rollback(string root, Change change)
    {
        if (!change.Changed) return;
        if (!IsKnownHash(change.BeforeHash) || !IsKnownHash(change.AfterHash)
            || change.BeforeHash == change.AfterHash
            || change.Before != (change.BeforeHash != OriginalHash)
            || change.After != (change.AfterHash != OriginalHash))
            throw new InvalidOperationException("海外交易优先回滚凭据无效或缺少文件哈希。");
        ApplyCore(root, change.Before, change.AfterHash, change.BeforeHash);
    }

    private static bool IsKnownHash(string? hash) => hash is OriginalHash or PatchedHash or CautionPatchedHash or FrontlinePatchedHash or LegacyPatchedHash;
    private static byte[] Variant(byte[] original, string hash) => hash switch
    {
        OriginalHash => original,
        PatchedHash => Transform(original),
        CautionPatchedHash => ApplyCaution(Transform(original)),
        FrontlinePatchedHash => ApplyFrontline(ApplyCaution(Transform(original))),
        LegacyPatchedHash => Transform(original, legacy: true),
        _ => throw new InvalidOperationException("海外交易优先版本未知。"),
    };

    private static Change ApplyCore(string root, bool enabled, string? expectedCurrentHash, string? desiredHash = null)
    {
        desiredHash ??= enabled ? FrontlinePatchedHash : OriginalHash;
        var plan = Prepare(root, null);
        if (expectedCurrentHash != null && plan.CurrentHash != expectedCurrentHash)
            throw new InvalidOperationException("海外交易优先文件在保存后发生变化，拒绝回滚覆盖其他修改。");
        if (plan.CurrentHash == desiredHash)
            return new(plan.Enabled, enabled, false, "海外交易优先未变化", plan.CurrentHash, desiredHash);
        Commit(root, enabled, plan, desiredHash);
        string message = enabled
            ? desiredHash == FrontlinePatchedHash
                ? "已把海外交易移到奖赏后、道具前，并跳过警戒和君主前线限制（下次启动游戏生效）"
                : "已启用海外交易优先（下次启动游戏生效）"
            : "已关闭海外交易优先（已逐字节恢复原始数据，下次启动游戏生效）";
        return new(plan.Enabled, enabled, true, message, plan.CurrentHash, desiredHash);
    }

    private static void Commit(string root, bool enabled, Plan plan, string desiredHash)
    {
        CheckWritable(Target(root));
        var path = Target(root);
        var backup = path + BackupSuffix;
        EnsureBackup(backup, plan);
        var desired = Variant(plan.Original, desiredHash);
        var temp = path + ".trade-priority-" + Guid.NewGuid().ToString("N") + ".tmp";
        bool committed = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(desired);
                stream.Flush(true);
            }
            if (!File.ReadAllBytes(temp).AsSpan().SequenceEqual(desired))
                throw new IOException("海外交易优先临时文件校验失败。");
            // 在提交前重新预检备份和目标；禁止覆盖打开期间被其他工具修改的数据。
            var latest = Prepare(root, enabled);
            if (!latest.Current.AsSpan().SequenceEqual(plan.Current))
                throw new IOException("bt_ex.bin 已被其他程序修改，请重新加载。");
            File.Replace(temp, path, null);
            committed = true;
            if (FailNextPostCommitVerificationForTests)
            {
                FailNextPostCommitVerificationForTests = false;
                throw new IOException("测试注入：提交后读回失败。");
            }
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(desired))
                throw new IOException("海外交易优先写入后校验失败。");
        }
        catch (Exception failure) when (committed)
        {
            try
            {
                RestoreCommittedFile(path, desired, plan.Current);
            }
            catch (Exception rollbackFailure)
            {
                throw new IOException("海外交易优先提交后发生错误且回滚失败；未覆盖无法确认归属的数据。请停止保存并人工检查。原始备份：" + backup,
                    new AggregateException(failure, rollbackFailure));
            }
            throw new IOException("海外交易优先提交后校验失败，已原子恢复调用前的文件；其他设置不应继续保存。原始备份：" + backup, failure);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static void EnsureBackup(string backup, Plan plan)
    {
        if (!File.Exists(backup))
        {
            // CreateNew不覆盖任何并发创建的备份。写失败即停止，不能拿不完整备份继续修改原件。
            using var stream = new FileStream(backup, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(plan.Original);
            stream.Flush(true);
        }
        if (!File.ReadAllBytes(backup).AsSpan().SequenceEqual(plan.Original))
            throw new InvalidOperationException("海外交易优先备份冲突，已停止。请保留备份并人工检查。");
    }

    private static void RestoreCommittedFile(string path, byte[] desired, byte[] before)
    {
        byte[] current = File.ReadAllBytes(path);
        if (current.AsSpan().SequenceEqual(before)) return;
        if (!current.AsSpan().SequenceEqual(desired))
            throw new IOException("bt_ex.bin 已被外部程序改变，拒绝覆盖外部改动。");
        var temp = path + ".trade-priority-rollback-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(before);
                stream.Flush(true);
            }
            if (!File.ReadAllBytes(temp).AsSpan().SequenceEqual(before))
                throw new IOException("回滚临时文件校验失败。");
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(desired))
                throw new IOException("bt_ex.bin 在回滚前被外部程序改变，拒绝覆盖。");
            File.Replace(temp, path, null);
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(before))
                throw new IOException("回滚后读回校验失败。");
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private sealed record Plan(bool Enabled, string CurrentHash, byte[] Current, byte[] Original);
    private static Plan Prepare(string root, bool? desired)
    {
        var path = Target(root);
        RejectLink(path);
        var bytes = File.ReadAllBytes(path);
        string hash = Hash(bytes);
        bool enabled = hash is PatchedHash or CautionPatchedHash or FrontlinePatchedHash or LegacyPatchedHash;
        if (hash != OriginalHash && !enabled)
            throw new InvalidOperationException("bt_ex.bin 不是已验证的曲海2.7原件或本工具补丁，拒绝修改。");
        byte[] original = ReadOriginal(path, bytes, enabled);
        if (enabled && !Variant(original, hash).AsSpan().SequenceEqual(bytes))
            throw new InvalidOperationException("补丁与原始备份不匹配。");
        // 旧补丁true→true仍需写入，不能按布尔值相等跳过预检。
        if (desired.HasValue && hash != (desired.Value ? FrontlinePatchedHash : OriginalHash))
            CheckWritable(path);
        return new(enabled, hash, bytes, original);
    }

    private static byte[] ReadOriginal(string path, byte[] bytes, bool enabled)
    {
        var backup = path + BackupSuffix;
        if (Directory.Exists(backup)) throw new InvalidOperationException("海外交易优先备份路径被目录占用。");
        byte[] original;
        if (File.Exists(backup))
        {
            RejectLink(backup);
            original = File.ReadAllBytes(backup);
            if (Hash(original) != OriginalHash)
                throw new InvalidOperationException("海外交易优先备份冲突，拒绝覆盖或修改。");
        }
        else
        {
            if (enabled) throw new InvalidOperationException("已启用补丁但缺少独立原始备份，拒绝切换。");
            original = bytes;
        }
        return original;
    }

    private static void CheckWritable(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
            throw new UnauthorizedAccessException("bt_ex.bin 为只读，无法切换海外交易优先。");
        // 只读打开且不共享：预检运行中/其他工具持有的文件，不创建探测文件。
        using var check = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    private static void RejectLink(string path)
    {
        for (string? current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("海外交易优先不处理链接或重解析路径。");
    }

    private sealed record Node(int Start, int End, int ParentOffset, int ArgsOffset, int Argc, uint Parent, uint Children);
    private sealed record Tree(int Start, int End, Node[] Nodes);
    private static uint U32(byte[] data, ref int offset)
    {
        if (offset < 0 || offset > data.Length - 4) throw new InvalidDataException("KTBT记录越界。");
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));
        offset += 4;
        return value;
    }
    private static void Skip(byte[] data, ref int offset, uint length)
    {
        if (length > int.MaxValue || offset > data.Length - (long)length)
            throw new InvalidDataException("KTBT变长数据越界。");
        offset += (int)length;
    }
    private static Tree Parse(byte[] data, int start)
    {
        int offset = checked(start + 16);
        uint count = U32(data, ref offset);
        if (count is 0 or > 100000) throw new InvalidDataException("KTBT节点数无效。");
        var nodes = new Node[(int)count];
        for (int i = 0; i < nodes.Length; i++)
        {
            int record = offset;
            uint flags = U32(data, ref offset);
            U32(data, ref offset); // raw type_id
            if ((flags & 4) != 0) U32(data, ref offset);
            int parentOffset = offset;
            uint parent = U32(data, ref offset), children = U32(data, ref offset), argc = U32(data, ref offset);
            int argsOffset = offset;
            if (argc > 128) throw new InvalidDataException("KTBT参数数目无效。");
            Skip(data, ref offset, argc * 4);
            if ((flags & 2) != 0) { uint length = U32(data, ref offset); Skip(data, ref offset, length); }
            if ((flags & 8) != 0) { uint length = U32(data, ref offset); if (length > int.MaxValue / 4) throw new InvalidDataException("KTBT数组过长。"); Skip(data, ref offset, length * 4); }
            nodes[i] = new(record, offset, parentOffset, argsOffset, (int)argc, parent, children);
        }
        ValidateTopology(nodes);
        return new(start, offset, nodes);
    }
    private static void ValidateTopology(Node[] nodes)
    {
        var counts = new int[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            uint parent = nodes[i].Parent;
            if (parent == uint.MaxValue) continue;
            // 已验证文件的父亲总在子节点前，也排除环和不可达分量。
            if (parent >= i) throw new InvalidDataException("KTBT父节点拓扑无效。");
            counts[(int)parent]++;
        }
        for (int i = 0; i < nodes.Length; i++)
            if (nodes[i].Children != counts[i]) throw new InvalidDataException("KTBT子节点计数不匹配。");
    }
    private static List<Tree> Trees(byte[] data)
    {
        var trees = new List<Tree>();
        for (int cursor = 0; cursor <= data.Length - 4; cursor++)
        {
            if (!data.AsSpan(cursor, 4).SequenceEqual("KTBT"u8)) continue;
            try
            {
                var tree = Parse(data, cursor);
                trees.Add(tree);
                cursor = tree.End - 1;
            }
            catch (InvalidDataException) { } // 和现有导出工具一样略过包装内的伪magic。
        }
        return trees;
    }
    internal static byte[] Transform(byte[] original, bool legacy = false)
    {
        if (Hash(original) != OriginalHash) throw new InvalidDataException("原始SHA256不匹配。");
        var trees = Trees(original);
        if (trees.Count != 4 || trees[1].Start != 0x2682 || trees[1].Nodes.Length != 7784)
            throw new InvalidDataException("KTBT文件结构不是已验证版本。");
        var tree = trees[1];
        var nodes = tree.Nodes;
        var order = BuildNodeOrder(nodes, legacy);
        var (result, offset) = CopyNodes(original, nodes, order);
        if (offset != tree.End || Hash(result) != (legacy ? LegacyPatchedHash : PatchedHash))
            throw new InvalidDataException("海外交易优先输出SHA256校验失败。");
        var outputTrees = Trees(result);
        if (outputTrees.Count != trees.Count) throw new InvalidDataException("输出KTBT树数校验失败。");
        return result;
    }

    private static List<int> BuildNodeOrder(Node[] nodes, bool legacy)
    {
        var order = Enumerable.Range(0, nodes.Length).ToList();
        foreach (var (first, last, before) in legacy ? LegacyMoves : Moves)
        {
            CheckSubtree(nodes, first, last, before);
            order.RemoveRange(order.IndexOf(first), last - first + 1);
            order.InsertRange(order.IndexOf(before), Enumerable.Range(first, last - first + 1));
        }
        return order;
    }

    private static void CheckSubtree(Node[] nodes, int first, int last, int before)
    {
        if (nodes[first].Parent != nodes[before].Parent)
            throw new InvalidDataException("交易子树与插入位置不是预期同级关系。");
        // 完整子树检查：根之外每个后代在块内，块外无节点以块内节点为父。
        for (int i = 0; i < nodes.Length; i++)
        {
            bool childInside = i > first && i <= last;
            bool parentInside = nodes[i].Parent >= first && nodes[i].Parent <= last;
            if (childInside != parentInside) throw new InvalidDataException("交易移动范围不是完整子树。");
        }
    }

    private static (byte[] Result, int Offset) CopyNodes(byte[] original, Node[] nodes, List<int> order)
    {
        int[] mapping = new int[nodes.Length];
        for (int i = 0; i < order.Count; i++) mapping[order[i]] = i;
        var result = (byte[])original.Clone();
        int offset = nodes[0].Start;
        foreach (int index in order)
        {
            var node = nodes[index];
            int length = node.End - node.Start;
            original.AsSpan(node.Start, length).CopyTo(result.AsSpan(offset, length));
            uint parent = node.Parent == uint.MaxValue ? uint.MaxValue : (uint)mapping[(int)node.Parent];
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(offset + node.ParentOffset - node.Start, 4), parent);
            offset += length;
        }
        return (result, offset);
    }

    /// <summary>把三档交易子树里“军团警戒部队列表必须为空”的条件改成恒真。</summary>
    internal static byte[] ApplyFrontline(byte[] cautionTree)
    {
        if (Hash(cautionTree) != CautionPatchedHash) throw new InvalidDataException("取消君主前线限制的输入SHA256不匹配。");
        var trees = Trees(cautionTree);
        var result = (byte[])cautionTree.Clone();
        int patched = 0;
        foreach (var node in trees[1].Nodes)
        {
            if (node.Argc != FrontlineArgs.Length) continue;
            var args = new uint[node.Argc];
            for (int i = 0; i < args.Length; i++)
                args[i] = BinaryPrimitives.ReadUInt32LittleEndian(result.AsSpan(node.ArgsOffset + i * 4, 4));
            if (!args.AsSpan().SequenceEqual(FrontlineArgs)) continue;
            for (int i = 0; i < args.Length; i++)
                BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(node.ArgsOffset + i * 4, 4), FrontlineBypassArgs[i]);
            patched++;
        }
        if (patched != 3 || Hash(result) != FrontlinePatchedHash)
            throw new InvalidDataException("取消君主前线限制的节点数量或输出SHA256校验失败。");
        if (Trees(result).Count != trees.Count) throw new InvalidDataException("取消君主前线限制后KTBT结构校验失败。");
        return result;
    }

    internal static byte[] ApplyCaution(byte[] priorityTree)
    {
        if (Hash(priorityTree) != PatchedHash) throw new InvalidDataException("交易优先中间结果SHA256不匹配。");
        var trees = Trees(priorityTree);
        if (trees.Count != 4 || trees[1].Start != 0x2682 || trees[1].Nodes.Length != 7784)
            throw new InvalidDataException("KTBT文件结构不是已验证版本。");
        var result = (byte[])priorityTree.Clone();
        int patched = PatchCautionNodes(trees[1].Nodes, result);
        if (patched != 3) throw new InvalidDataException($"警戒条件节点数量不是预期值：{patched}");
        if (Hash(result) != CautionPatchedHash) throw new InvalidDataException("跳过警戒输出SHA256校验失败。");
        var outputTrees = Trees(result);
        if (outputTrees.Count != trees.Count || outputTrees[1].Nodes.Length != trees[1].Nodes.Length)
            throw new InvalidDataException("跳过警戒后KTBT结构校验失败。");
        return result;
    }

    private static int PatchCautionNodes(Node[] nodes, byte[] result)
    {
        int patched = 0;
        foreach (var node in nodes)
        {
            if (node.Argc != CautionArgs.Length) continue;
            var args = new uint[node.Argc];
            for (int i = 0; i < node.Argc; i++)
                args[i] = BinaryPrimitives.ReadUInt32LittleEndian(result.AsSpan(node.ArgsOffset + i * 4, 4));
            if (!args.AsSpan().SequenceEqual(CautionArgs)) continue;
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(node.ArgsOffset + 5 * 4, 4), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(node.ArgsOffset + 10 * 4, 4), uint.MaxValue);
            patched++;
        }
        return patched;
    }
}

