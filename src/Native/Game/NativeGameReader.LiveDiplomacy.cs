using System.Buffers.Binary;
using System.IO;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    private const int LiveImpressionOffset = 0x13;
    private const int LiveAllianceOffset = 0xEA;
    private const byte LiveAllianceMonthsMask = 0x7F;

    private IEnumerable<LiveRecordRow> LoadLiveDiplomacy(LiveOfficerCatalog roster)
    {
        // CurHai 2.7 force serialization reads both 52-byte relation arrays.
        RequireLiveBytes(0x214994, "488D5713488BCBE8A0A7FEFF");
        RequireLiveBytes(0x214B08, "488D97EA000000488BCBE829A6FEFF");
        byte[] data = Read(_forces, ForceCount * ForceStride);
        foreach (var first in roster.Forces)
        {
            int a = first.Id * ForceStride;
            ushort ruler = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(a + 0x10));
            foreach (var second in roster.Forces.Where(force => force.Id > first.Id))
            {
                int b = second.Id * ForceStride;
                int firstImpression = a + LiveImpressionOffset + second.Id;
                int secondImpression = b + LiveImpressionOffset + first.Id;
                int firstAlliance = a + LiveAllianceOffset + second.Id;
                int secondAlliance = b + LiveAllianceOffset + first.Id;
                byte raw = data[firstAlliance], reverse = data[secondAlliance];
                int months = ExtractPackedByte(raw, LiveAllianceMonthsMask);
                int reverseMonths = ExtractPackedByte(reverse, LiveAllianceMonthsMask);
                var fields = new List<LiveRecordField>
                {
                    new("势力 A", $"{first.Id:D3} {first.Name}"),
                    new("势力 B", $"{second.Id:D3} {second.Name}"),
                    new("A 对 B 的心证", data[firstImpression].ToString(), _forces + firstImpression, 1, 0, 200),
                    new("B 对 A 的心证", data[secondImpression].ToString(), _forces + secondImpression, 1, 0, 200)
                };
                if (first.Id < 46 && second.Id < 46)
                    fields.Add(new("同盟期限（月）", months.ToString(), _forces + firstAlliance, 1, 0, 48)
                    { Mask = LiveAllianceMonthsMask, MirrorAddress = _forces + secondAlliance, MirrorRaw = reverse });
                else fields.Add(new("同盟期限（月）", months.ToString()));
                fields.Add(new("对方当前期限（月）", reverseMonths.ToString()));
                yield return new LiveRecordRow(LiveCategory.Diplomacy, first.Id * ForceCount + second.Id,
                    $"{first.Id:D2} {first.Name} ⇄ {second.Id:D2} {second.Name}", _forces + a, ruler, fields.ToArray())
                { OtherOwner = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(b + 0x10)) };
            }
        }
    }

    private bool LiveDiplomacyStillMatches(LiveRecordRow row) =>
        TryUInt64(_root + 0xDCA0) == _forces &&
        ReadUInt16(row.Identity + 0x10) == row.Owner &&
        ReadUInt16(_forces + row.Id % ForceCount * ForceStride + 0x10) == row.OtherOwner;

    private void CheckLiveAllianceObjectives(LiveRecordRow row)
    {
        if (TryUInt64(_root + 0xDE40) != _corps || TryUInt64(_root + 0xDAA8) != _cities)
            throw new IOException("军团或据点资料已变化，请重新读取战局。");
        int first = row.Id / ForceCount, second = row.Id % ForceCount;
        byte[] districts = Read(_corps, CorpsCount * CorpsStride);
        Dictionary<int, GateTerritory>? gates = null;
        for (int id = 1; id < CorpsCount; id++)
        {
            var district = districts.AsSpan(id * CorpsStride, CorpsStride);
            byte owner = district[0x10];
            if (owner != first && owner != second) continue;
            int target = district[0x18];
            int kind = district[0x19];
            var objective = LiveGovernanceRules.AllianceTarget(kind, target, CityCount);
            int targetForce = objective.Kind switch
            {
                AllianceKind.City => LiveForceForCorps(Read(CityRecord(objective.Id) + 0x30, 1)[0]),
                AllianceKind.Gate => GateForce(objective.Id),
                _ => objective.Id
            };
            LiveGovernanceRules.RequireAlliance(id, owner, first, second, targetForce);
        }

        int GateForce(int id) => (gates ??= ReadGateTerritories()).GetValueOrDefault(id)?.Force ?? 0;
    }
}
