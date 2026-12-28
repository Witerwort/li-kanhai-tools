using System.Buffers.Binary;
using System.Reflection.PortableExecutable;

namespace LiKanhaiTools.Native.Game;

internal sealed record KarmaLegionFeed(long Address, uint Epoch, ulong Campaign, ulong Branch, uint Published,
    KarmaLegionEvent[] Events)
{
    internal bool Unbound => Campaign == 0 && Branch == 0;

    internal bool SameLoad(KarmaLegionFeed? other) => other != null && Address == other.Address &&
        Epoch == other.Epoch && Campaign == other.Campaign && Branch == other.Branch;
}

internal enum LegionTrialStatus : uint
{
    Unavailable, Ready, Executing, NoCandidate, Committed, Rejected, RollbackFailed,
    PublicationFailed, Concluded, UnsafeHistory, SnapshotUnavailable
}

internal sealed record LegionTrialSnapshot(int Pid, long ProcessStart, long Address, long Root,
    uint Epoch, LegionTrialStatus Status, uint RequestEpoch, ushort Corps, ushort Founded, ushort Capital)
{
    internal uint Failure { get; init; }
    internal bool Queued => Status == LegionTrialStatus.Ready && RequestEpoch == Epoch;

    internal bool SameLoad(LegionTrialSnapshot other) => Pid == other.Pid &&
        ProcessStart == other.ProcessStart && Address == other.Address && Root == other.Root && Epoch == other.Epoch;
}

internal sealed partial class NativeGameReader
{
    private const int LegionMailbox = 0xC0000;
    private const int LegionHeaderSize = 32;
    private const int LegionEntrySize = 4480;
    private const uint LegionMagic = 0x3145524c;

    internal LegionTrialSnapshot? ReadLegionTrial()
    {
        const int offset = 0xC9000, length = 48;
        using var input = new FileStream(ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var pe = new PEReader(input);
        var sections = pe.PEHeaders.SectionHeaders;
        var data = sections.SingleOrDefault(x => x.Name == ".khld");
        if (data.Name is null || data.VirtualSize < offset + length ||
            !data.SectionCharacteristics.HasFlag(SectionCharacteristics.MemWrite) ||
            data.SectionCharacteristics.HasFlag(SectionCharacteristics.MemExecute) ||
            !sections.Any(x => x.Name == ".khlx" && (long)x.VirtualAddress + 0x100000 == data.VirtualAddress))
            return null;

        long address = checked(_moduleBase + data.VirtualAddress + offset);
        for (int attempt = 0; attempt < 3; ++attempt)
        {
            byte[] row = Read(address, length);
            if ((row[0] & 1) != 0 || !row.AsSpan().SequenceEqual(Read(address, length))) continue;
            uint U32(int index) => BinaryPrimitives.ReadUInt32LittleEndian(row.AsSpan(index));
            ushort U16(int index) => BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(index));
            long root = BinaryPrimitives.ReadInt64LittleEndian(row.AsSpan(40));
            uint epoch = U32(8);
            var status = (LegionTrialStatus)U32(12);
            if (U32(4) != 0x3154524C || (U32(36) != 0 && status != LegionTrialStatus.Rejected) || epoch is 0 or >= 0x80000000 || status is LegionTrialStatus.Unavailable or > LegionTrialStatus.SnapshotUnavailable ||
                root != _root || TryUInt64(_moduleBase + 0x1FC91C0) != root)
                return null;
            return new(ProcessId, ProcessStart, address, root, epoch, status, U32(32), U16(20), U16(24), U16(26))
            { Failure = U32(36) };
        }
        throw new IOException("正在结算或换档。请重新查看试验状态。");
    }

    internal LegionTrialSnapshot SetLegionTrialRequest(LegionTrialSnapshot expected, bool queue)
    {
        if (!_writable) throw new InvalidOperationException("游戏进程未以写入权限打开。");
        if (ReadLegionTrial() is not { } current || !current.SameLoad(expected))
            throw new IOException("游戏进程或本局已变化。");
        if (current.Status != LegionTrialStatus.Ready || current.Queued == queue) return current;
        var word = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(word, queue ? current.Epoch : current.Epoch | 0x80000000u);
        if (!WriteProcessMemory(_handle, new IntPtr(current.Address + 32), word, 4, out nuint written) || written != 4)
            throw new IOException("未能写入军团叛乱试验请求，请重新查看状态。");
        if (ReadLegionTrial() is not { } confirmed || !confirmed.SameLoad(expected))
            throw new IOException("游戏进程或本局已切换，请查看当前试验状态。");
        return confirmed;
    }

    private KarmaLegionFeed? ReadLegionFeed()
    {
        using var input = new FileStream(ExecutablePath, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var pe = new PEReader(input);
        var sections = pe.PEHeaders.SectionHeaders;
        var data = sections.SingleOrDefault(x => x.Name == ".khld");
        if (data.Name == null) return null;
        if (!sections.Any(x => x.Name == ".khlx" && (long)x.VirtualAddress + 0x100000 == data.VirtualAddress) ||
            data.VirtualSize < LegionMailbox + LegionHeaderSize + LegionEntrySize * 5 ||
            !data.SectionCharacteristics.HasFlag(SectionCharacteristics.MemWrite) ||
            data.SectionCharacteristics.HasFlag(SectionCharacteristics.MemExecute))
            throw new IOException("军团分家事件区段不受支持");
        long address = checked(_moduleBase + data.VirtualAddress + LegionMailbox);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            byte[] first = Read(address, LegionHeaderSize);
            uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(first.AsSpan(8));
            if (sequence > 5) throw new IOException("军团分家事件序号无效");
            byte[] dataRows = sequence == 0 ? [] : Read(address + LegionHeaderSize, (int)sequence * LegionEntrySize);
            if (first.AsSpan().SequenceEqual(Read(address, LegionHeaderSize)))
                return ParseLegionFeed(address, first, dataRows);
        }
        throw new IOException("军团分家事件正在切换，无法核实联动");
    }

    private void EnsureLegionFeed(KarmaLegionFeed? expected, bool allowNewEvents = false)
    {
        if (expected == null) return;
        byte[] header = Read(expected.Address, LegionHeaderSize);
        if (expected.Epoch == 0 && header.AsSpan().IndexOfAnyExcept((byte)0) < 0) return;
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != LegionMagic ||
            BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)) != expected.Epoch ||
            BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(16)) != expected.Campaign ||
            BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(24)) != expected.Branch ||
            !allowNewEvents && BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8)) != expected.Published)
            throw new IOException("军团分家事件或载入代次已变化");
    }

    internal static KarmaLegionFeed ParseLegionFeed(long address, byte[] header, byte[] rows)
    {
        static uint U32(ReadOnlySpan<byte> source, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(source[offset..]);
        static int U16(ReadOnlySpan<byte> source, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(source[offset..]);
        if (header.Length != LegionHeaderSize) throw new IOException("军团分家事件头长度无效");
        if (header.AsSpan().IndexOfAnyExcept((byte)0) < 0 && rows.Length == 0)
            return new(address, 0, 0, 0, 0, []);
        uint epoch = U32(header, 4);
        uint published = U32(header, 8);
        ulong campaign = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(16));
        ulong branch = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(24));
        bool unbound = campaign == 0 && branch == 0 && published == 0;
        if (U32(header, 0) != LegionMagic || U32(header, 12) != 0 || epoch == 0 ||
            (!unbound && (campaign == 0 || branch == 0)) || published > 5 || rows.Length != published * LegionEntrySize)
            throw new IOException("军团分家事件头无效");
        var events = new KarmaLegionEvent[(int)published];
        var eventIds = new HashSet<uint>();
        for (int index = 0; index < events.Length; ++index)
        {
            var row = rows.AsSpan(index * LegionEntrySize, LegionEntrySize);
            uint sequence = U32(row, 0);
            uint turn = U32(row, 4);
            int oldRuler = U16(row, 8), newRuler = U16(row, 10), oldForce = row[12], newForce = row[13];
            int count = U16(row, 16);
            uint eventId = U32(row, 20);
            if (sequence != index + 1 || turn is < 1 or > 99999 || oldRuler is < 1 or > 5200 ||
                newRuler is < 1 or > 5200 || oldRuler == newRuler || oldForce is < 1 or > 51 ||
                newForce is < 1 or > 51 || oldForce == newForce || row[14] > 1 || row[15] != 0 ||
                U16(row, 18) != 0 || count > 1100 || eventId == 0 || !eventIds.Add(eventId))
                throw new IOException("军团分家事件内容无效");
            var followers = new KarmaLegionFollower[count];
            var ids = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                int offset = 32 + i * 4;
                int id = U16(row, offset);
                int draw = row[offset + 2];
                if (id is < 1 or > 5200 || id == newRuler || id == oldRuler ||
                    draw >= 100 || row[offset + 3] != 0 || !ids.Add(id))
                    throw new IOException("军团分家事件追随名单无效");
                followers[i] = new(id, draw);
            }
            events[index] = new(sequence, (int)turn, oldRuler, newRuler, oldForce, newForce,
                row[14] == 1, eventId, U32(row, 24), U32(row, 28), followers);
        }
        return new(address, epoch, campaign, branch, published, events);
    }
}
