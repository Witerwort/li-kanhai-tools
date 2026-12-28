using System.IO;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal sealed class CityShufflePreviewMutationUncertainException(Exception cause) :
        IOException("无法核对换城预览写入的回退结果。请重新读取存档。", cause);

    internal sealed record CityShuffleWriteTransition(
        IReadOnlyList<LiveWriteRecord> Changes, IReadOnlyList<LiveWriteRecord> Ledger,
        IReadOnlyList<LiveWriteRecord> Comparisons, IReadOnlyList<long[]> Identities,
        IReadOnlyList<long> IdentityChecks);

    internal static CityShuffleWriteTransition ComposeCityShuffleWrites(
        IReadOnlyList<LiveWriteRecord> previous, IReadOnlyList<LiveWriteRecord> next)
    {
        var former = Index(previous, out var formerOrder);
        var latter = Index(next, out var order);
        // Keep the new plan's dependency order. Restore fields exclusive to the
        // outgoing preview in reverse of their original write order.
        for (int i = formerOrder.Count - 1; i >= 0; i--)
        {
            var address = formerOrder[i];
            if (latter.ContainsKey(address))
                continue;
            // Preserve byte order inside the outgoing field.
            int start = i;
            while (start > 0 && formerOrder[start - 1] + 1 == formerOrder[start] &&
                   !latter.ContainsKey(formerOrder[start - 1]))
                start--;
            for (int j = start; j <= i; j++)
                order.Add(formerOrder[j]);
            i = start;
        }

        var changes = new List<(long Address, byte Before, byte After)>();
        var ledger = new List<(long Address, byte Before, byte After)>();
        var comparisons = new List<(long Address, byte Before, byte After)>();
        foreach (long address in order)
        {
            bool had = former.TryGetValue(address, out var old);
            bool has = latter.TryGetValue(address, out var replacement);
            byte original = had ? old.Before : replacement.Before;
            if (had && has && original != replacement.Before)
                throw new CityShufflePreflightException("两次换城预览的原始字段不一致，已保留当前预览。");
            byte current = had ? old.After : original;
            byte target = has ? replacement.After : original;
            comparisons.Add((address, current, target));
            if (current != target)
                changes.Add((address, current, target));
            if (original != target)
                ledger.Add((address, original, target));
        }
        var delta = Coalesce(changes);
        var fields = previous.Concat(next).SelectMany(entry =>
            (entry.IdentityAddresses ?? [entry.Address]).Select(anchor =>
                (entry.Address, End: entry.Address + entry.Before.Length, Anchor: anchor)))
            .Distinct().OrderBy(field => field.Address).ToArray();
        var maximumEnd = new long[fields.Length];
        for (int i = 0; i < fields.Length; i++)
            maximumEnd[i] = i == 0 ? fields[i].End : Math.Max(maximumEnd[i - 1], fields[i].End);
        long[] IdentityAddresses(LiveWriteRecord change)
        {
            int lo = 0, hi = fields.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (maximumEnd[mid] <= change.Address) lo = mid + 1;
                else hi = mid;
            }
            var addresses = new List<long>();
            for (int i = lo; i < fields.Length && fields[i].Address < change.Address + change.Before.Length; i++)
                if (fields[i].End > change.Address && (addresses.Count == 0 || addresses[^1] != fields[i].Anchor))
                    addresses.Add(fields[i].Anchor);
            return addresses.Distinct().ToArray();
        }
        var nextLedger = Coalesce(ledger).Select(entry => entry with
        {
            IdentityAddresses = IdentityAddresses(entry)
        }).ToArray();
        return new(delta, nextLedger, Coalesce(comparisons), delta.Select(IdentityAddresses).ToArray(),
            fields.Select(field => field.Anchor).Distinct().ToArray());

        static Dictionary<long, (byte Before, byte After)> Index(
            IReadOnlyList<LiveWriteRecord> entries, out List<long> addresses)
        {
            var values = new Dictionary<long, (byte, byte)>();
            addresses = [];
            foreach (var entry in entries)
            {
                if (entry.Address <= 0 || entry.Before.Length == 0 ||
                    entry.Before.Length != entry.After.Length || entry.Address > long.MaxValue - entry.Before.Length)
                    throw new CityShufflePreflightException("换城预览包含无效的写入区间。");
                for (int i = 0; i < entry.Before.Length; i++)
                {
                    var value = (entry.Before[i], entry.After[i]);
                    long address = entry.Address + i;
                    if (values.TryAdd(address, value))
                        addresses.Add(address);
                    else if (values[address] != value)
                        throw new CityShufflePreflightException("换城预览包含互相冲突的重叠字段。");
                }
            }
            return values;
        }

        static LiveWriteRecord[] Coalesce(List<(long Address, byte Before, byte After)> bytes)
        {
            var entries = new List<LiveWriteRecord>();
            for (int start = 0; start < bytes.Count;)
            {
                int end = start + 1;
                while (end < bytes.Count && bytes[end - 1].Address + 1 == bytes[end].Address)
                    end++;
                var before = new byte[end - start];
                var after = new byte[end - start];
                for (int i = start; i < end; i++)
                {
                    before[i - start] = bytes[i].Before;
                    after[i - start] = bytes[i].After;
                }
                entries.Add(new(bytes[start].Address, before, after));
                start = end;
            }
            return entries.ToArray();
        }
    }

    internal static void ExecuteCityShuffleTransition(CityShuffleWriteTransition transition,
        Action requireAction, Action requireCampaign, Func<long, int, byte[]> read, Action<long, byte[]> write,
        Action? verifyCompleted = null, Action<long>? verifyIdentity = null, Action? verifyUnchanged = null)
    {
        bool attempted = false;
        bool rolledBack = false;
        try
        {
            requireAction();
            VerifyCityShuffleWriteBytes(transition.Comparisons, false, requireAction, read);
            if (verifyIdentity is not null)
                foreach (long address in transition.IdentityChecks)
                    verifyIdentity(address);
            if (transition.Changes.Count == 0)
            {
                verifyCompleted?.Invoke();
                return;
            }
            var edits = transition.Changes.Select((change, i) =>
                new LiveOfficerWrite(i, change.Before, change.After)).ToArray();
            ApplyLiveWrites(edits, requireAction,
                edit =>
                {
                    var change = transition.Changes[edit.Offset];
                    if (verifyIdentity is not null)
                        foreach (long address in transition.Identities[edit.Offset])
                            verifyIdentity(address);
                    return read(change.Address, change.Before.Length);
                },
                (edit, bytes) =>
                {
                    attempted = true;
                    write(transition.Changes[edit.Offset].Address, bytes);
                }, () =>
                {
                    verifyCompleted?.Invoke();
                    VerifyCityShuffleWriteBytes(transition.Comparisons, true, requireAction, read);
                }, requireCampaign, () => rolledBack = true);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or
                                      System.ComponentModel.Win32Exception or UnauthorizedAccessException or
                                      NotSupportedException or RecordCaptureException)
        {
            if (attempted && !rolledBack || error is LiveRosterRegistrationUncertainException)
                throw new CityShufflePreviewMutationUncertainException(error);
            try
            {
                if (attempted)
                    VerifyCityShuffleWriteBytes(transition.Comparisons, false, requireCampaign, read);
                else
                    verifyUnchanged?.Invoke();
            }
            catch (Exception recoveryError)
            {
                throw new CityShufflePreviewMutationUncertainException(recoveryError);
            }
            if (error is CityShufflePreflightException)
                throw;
            throw new CityShufflePreflightException($"{error.Message} 本次换城保留原预览。");
        }
    }

    private static void VerifyCityShuffleWriteBytes(IReadOnlyList<LiveWriteRecord> entries, bool after,
        Action requireAction, Func<long, int, byte[]> read)
    {
        const int pageSize = 4096;
        var sorted = entries.OrderBy(entry => entry.Address).ToArray();
        for (int start = 0; start < sorted.Length;)
        {
            requireAction();
            long address = sorted[start].Address;
            long page = address / pageSize;
            long endAddress = address + sorted[start].Before.Length;
            int end = start + 1;
            while (end < sorted.Length && (sorted[end].Address + sorted[end].Before.Length - 1) / pageSize == page)
            {
                endAddress = Math.Max(endAddress, sorted[end].Address + sorted[end].Before.Length);
                end++;
            }
            var buffer = read(address, checked((int)(endAddress - address)));
            for (int i = start; i < end; i++)
            {
                var entry = sorted[i];
                var expected = after ? entry.After : entry.Before;
                if (!buffer.AsSpan(checked((int)(entry.Address - address)), expected.Length).SequenceEqual(expected))
                    throw new CityShufflePreflightException(after ? "换城写入结果与最新预览不符。" :
                        "游戏字段已偏离当前预览，无法安全重抽。");
            }
            start = end;
        }
    }

    // Only a dedicated reader's planning scope uses this view. Uncovered bytes
    // stay fresh. Covered bytes must still match the current preview before use.
    internal sealed class CityShuffleOriginalView
    {
        private readonly LiveWriteRecord[] _records;

        internal CityShuffleOriginalView(IReadOnlyList<LiveWriteRecord> current) =>
            _records = current.OrderBy(entry => entry.Address).ToArray();

        internal void Overlay(long address, byte[] data)
        {
            int lo = 0;
            int hi = _records.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (_records[mid].Address + _records[mid].After.Length <= address)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            for (int i = lo; i < _records.Length && _records[i].Address < address + data.Length; i++)
            {
                var entry = _records[i];
                long first = Math.Max(address, entry.Address);
                int length = checked((int)(Math.Min(address + data.Length, entry.Address + entry.After.Length) - first));
                int entryOffset = checked((int)(first - entry.Address));
                var slice = data.AsSpan(checked((int)(first - address)), length);
                if (!slice.SequenceEqual(entry.After.AsSpan(entryOffset, length)))
                    throw new CityShufflePreviewMutationUncertainException(
                        new IOException("游戏字段已偏离当前预览，无法安全重抽。"));
                entry.Before.AsSpan(entryOffset, length).CopyTo(slice);
            }
        }
    }
}
