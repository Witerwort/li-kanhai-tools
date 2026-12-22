using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal sealed record KarmaFrame(LiveBattle Battle, int Turn, string LogAnchor, int LogCount,
        Dictionary<int, KarmaOfficer> People, Dictionary<int, byte[]> Source, ulong[]? LogTrail = null)
    {
        public bool ReadOnlyResume { get; init; }
        public byte[]? Homecomings { get; init; }
    }

    internal int KarmaTurn(LiveBattle battle)
    {
        var day = Read(battle.Calendar + CalendarYearOffset, 4);
        if (BinaryPrimitives.ReadUInt16LittleEndian(day) != battle.Year || day[2] is < 1 or > 12 ||
            day[3] is < 1 or > 31) throw new IOException("无法确认战局日期。");
        return (battle.Year * 12 + day[2] - 1) * 3 + Math.Min(2, (day[3] - 1) / 10);
    }

    private (string Hash, ulong[] Trail) Progress()
    {
        const int stride = 0x140;
        long logs = TryUInt64(_root + 0x795B8);
        if (logs < 0x10000 || TryUInt64(_root + 0x795B8 + 2000 * 8) != logs + 2000 * stride)
            throw new IOException("战局日志尚未就绪");
        var raw = Read(logs, 2001 * stride);
        var trail = new List<ulong>();
        Span<byte> digest = stackalloc byte[32];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int i = 0; i <= 2000; ++i)
        {
            var row = raw.AsSpan(i * stride, stride);
            if (row[0x14] == 0 && row[0x15] == 0 && row[0x8A] == 0 && row[0x8B] == 0) continue;
            SHA256.HashData(row[0x10..0x13A], digest);
            trail.Add(BinaryPrimitives.ReadUInt64LittleEndian(digest));
            hash.AppendData(digest);
        }
        return (Convert.ToHexString(hash.GetHashAndReset()), trail.ToArray());
    }

    internal KarmaFrame ReadKarma(RecordCaptureHost.LiveFeed feed)
    {
        if (ProcessId != feed.Pid || (ulong)_root != feed.Root ||
            !StringComparer.OrdinalIgnoreCase.Equals(ExecutablePath, feed.Exe))
            throw new IOException("战绩与当前游戏进程不匹配");
        var battle = CurrentLiveBattle();
        int turn = KarmaTurn(battle);
        var (anchor, trail) = Progress();
        // 只采集本代归途模板已提交的入仕记录。先读环再读人物，换局中断时废弃本帧归途记录。
        const int returns = 0x21C8000;
        byte[]? outcomes = TryRead(_moduleBase + 0x21BA000, AllianceNativeCode.Homecoming.Length) is { } template &&
            template.AsSpan().SequenceEqual(AllianceNativeCode.Homecoming)
            ? TryRead(_moduleBase + returns, 32 + 512 * 20) : null;
        var rows = Read(_persons, (PersonCount + 1) * PersonStride);
        var pointers = Read(_root + 0x148, (MaxPersonId + 1) * sizeof(long));
        var corps = Read(_corps, CorpsCount * CorpsStride);
        Dictionary<int, KarmaOfficer> people = [];
        Dictionary<int, byte[]> source = [];
        for (int slot = 1; slot <= PersonCount; ++slot)
        {
            var row = rows.AsSpan(slot * PersonStride, PersonStride);
            byte state = row[PersonStatusOffset];
            if (state == 0) continue;
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(row[PersonIdOffset..]);
            if (state > 9 || PersonIndex(id) != slot ||
                BinaryPrimitives.ReadInt64LittleEndian(pointers.AsSpan(id * 8)) != _persons + slot * PersonStride)
                throw new IOException($"无法核实人物槽位 {slot}");
            int corpsId = row[0x118];
            int force = corpsId is > 0 and < CorpsCount ? corps[corpsId * CorpsStride + 0x10] : 0;
            string name = DecodeName(row.Slice(0x12, 18)) + DecodeName(row.Slice(0x24, 18));
            var person = new KarmaOfficer(id, name, force)
            {
                Status = state,
                Dead = state == 9,
                Available = state is >= 1 and <= 6 && name.Length > 0
            };
            for (int i = 0; i < RelationSlots * 2; ++i)
            {
                int target = BinaryPrimitives.ReadUInt16LittleEndian(row[(LikeOffset + i * 2)..]);
                if (target > 0) (i < RelationSlots ? person.Likes : person.Dislikes)[i % RelationSlots] = target;
            }
            people.Add(id, person);
            source.Add(id, row.ToArray());
        }
        RequireRelationshipRuler(source.Values.Any(row => row[PersonStatusOffset] == 1));
        // 同战局实时编辑页，以在位君主校验势力名称，未能核验时由查询显示势力编号。
        var forces = Read(_forces, ForceCount * ForceStride);
        foreach (var person in people.Values.Where(x => x.Force is > 0 and < ForceCount))
        {
            int ruler = BinaryPrimitives.ReadUInt16LittleEndian(forces.AsSpan(person.Force * ForceStride + 0x10));
            if (people.TryGetValue(ruler, out var leader) && leader.Force == person.Force &&
                source[ruler][PersonStatusOffset] == 1 && leader.Name.Length > 0)
            {
                person.RulerId = ruler;
                person.ForceName = leader.Name;
            }
        }
        CheckLiveBattle(battle);
        if (KarmaTurn(battle) != turn) throw new IOException("战局日期正在切换，请重新确认");
        if (outcomes != null && (TryRead(_moduleBase + returns, 12) is not { } head ||
            !head.AsSpan().SequenceEqual(outcomes.AsSpan(0, 12)))) outcomes = null;
        return new(battle, turn, anchor, trail.Length, people, source, trail) { Homecomings = outcomes };
    }

    internal static (List<RelationshipEdit> Edits, HashSet<int> Targets) PlanKarma(
        KarmaFrame frame, KarmaEngine next, Func<ushort, long> address)
    {
        var edits = new List<RelationshipEdit>();
        var targets = new HashSet<int>();
        foreach (var (id, person) in next.People)
        {
            if (person.Missing || person.Temporary) continue;
            if (!frame.Source.TryGetValue(id, out var row)) throw new IOException("武将身份待核实");
            var before = row.AsSpan(LikeOffset, RelationBytes).ToArray();
            var after = new byte[RelationBytes];
            int index = 0;
            foreach (int target in person.Likes.Concat(person.Dislikes))
            {
                int old = BinaryPrimitives.ReadUInt16LittleEndian(before.AsSpan(index));
                ushort value = target == -1 ? (ushort)0 : checked((ushort)target);
                if (old != value)
                {
                    if (old > 0) targets.Add(old);
                    if (value > 0) targets.Add(value);
                }
                BinaryPrimitives.WriteUInt16LittleEndian(after.AsSpan(index), value);
                index += 2;
            }
            if (!before.AsSpan().SequenceEqual(after))
                edits.Add(new(checked((ushort)id), address((ushort)id), before, after));
        }
        if (frame.ReadOnlyResume && edits.Count != 0)
            throw new IOException("同局接续时禁止修改名单");
        if (targets.Any(id => !next.Present(id) || !frame.Source.ContainsKey(id)))
            throw new IOException("关系涉及暂缺或临时武将");
        return (edits, targets);
    }

    internal void CommitKarma(KarmaFrame frame, KarmaEngine next, Action verifyFeed, Action commit)
    {
        var (edits, targets) = PlanKarma(frame, next, LiveOfficerAddress);
        if (!_writable && edits.Count > 0) throw new InvalidOperationException("未授权关系写入");
        void Check()
        {
            verifyFeed();
            CheckLiveBattle(frame.Battle);
        }
        byte[] VerifiedRow(int id)
        {
            if (!next.Present(id) || !frame.Source.TryGetValue(id, out var original)) throw new IOException("关系涉及暂缺或临时武将");
            var row = Read(LiveOfficerAddress(checked((ushort)id)), PersonStride);
            if (!row.AsSpan(0x10, 38).SequenceEqual(original.AsSpan(0x10, 38)) ||
                row[PersonStatusOffset] != original[PersonStatusOffset] || row[0x118] != original[0x118] ||
                LiveForceForCorps(row[0x118]) != next.People[id].Force)
                throw new IOException($"武将 {id} 身份有变化");
            return row;
        }
        byte[] Current(RelationshipEdit edit)
        {
            var row = VerifiedRow(edit.Id);
            return row.AsSpan(LikeOffset, RelationBytes).ToArray();
        }
        void CheckPosition()
        {
            Check();
            foreach (int target in targets) VerifiedRow(target);
            if (KarmaTurn(frame.Battle) != frame.Turn || Progress().Hash != frame.LogAnchor)
                throw new IOException("战局进度待确认，已停止关系变更");
        }
        if (edits.Count > 0) CheckPosition();
        ApplyRelationshipEdits(edits, Check, Current, (edit, bytes) =>
        {
            if (!WriteProcessMemory(_handle, new IntPtr(edit.Address + LikeOffset), bytes,
                    (nuint)bytes.Length, out nuint written) || written != (nuint)bytes.Length)
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"写入武将 {edit.Id} 的人物关系失败");
        }, () =>
        {
            if (edits.Count > 0 || frame.ReadOnlyResume) CheckPosition();
            commit();
        }, () =>
        {
            CheckLiveBattle(frame.Battle);
            if (KarmaTurn(frame.Battle) != frame.Turn) throw new IOException("恢复前战局已变化");
        });
    }
}
