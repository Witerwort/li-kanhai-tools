using System.Buffers.Binary;
using System.IO;
using QuhaiPersonalityEditor;

namespace LiKanhaiTools;

internal static class PercentDamageTraitValues
{
    private const short LegacyValue = 1;
    private const short PercentValue = 25;
    // Explicit slots keep custom traits and other effects out of the conversion.
    private static readonly (int Id, int EffectOffset)[] Slots = [(128, 7), (158, 4), (201, 4), (239, 4)];

    internal static Action? Apply(string path, bool enable)
    {
        string statePath = path + ".kanhai-040";
        var previous = ReadState(statePath);
        if (!enable && (previous is null || previous[0] == 0)) return null;

        var document = new RosterDocument(path, RosterKind.FixedPersonality, requireExisting: true);
        var before = document.Data;
        var after = (byte[])before.Clone();
        if (previous is null)
        {
            using var state = new FileStream(statePath, FileMode.CreateNew, FileAccess.Write);
            state.WriteByte(0);
            state.Flush(true);
            previous = [0];
        }
        int mask = ConvertSlots(after, previous[0], enable);
        if (!before.AsSpan().SequenceEqual(after))
        {
            TacticDataService.WriteChecksum(after);
            TacticDataService.ValidateFile(after, path);
        }
        var dataChange = new TacticFileChange(path, before, after);
        var stateChange = new TacticFileChange(statePath, previous, [enable ? (byte)mask : (byte)0]);
        TacticFileChange[] changes = enable ? [stateChange, dataChange] : [dataChange, stateChange];
        TacticFileTransaction.Commit(changes);
        return () => TacticFileTransaction.Commit(changes.Reverse().Select(change =>
            change with { Before = change.After, After = change.Before }));
    }

    private static byte[]? ReadState(string statePath)
    {
        byte[]? previous = File.Exists(statePath) ? File.ReadAllBytes(statePath) : null;
        if (previous is not null && (previous.Length != 1 || previous[0] >= 1 << Slots.Length))
            throw new InvalidDataException("040 数值恢复记录损坏，请保留该文件以便核对。");
        return previous;
    }

    private static int ConvertSlots(byte[] after, int mask, bool enable)
    {
        for (int i = 0; i < Slots.Length; i++)
        {
            var (id, effectOffset) = Slots[i];
            int at = PersonalityCodec.TableStart + id * PersonalityCodec.RecordSize + PersonalityCodec.DataOffset + effectOffset;
            if (after[at] != 40) continue;
            var field = after.AsSpan(at + 1, sizeof(short));
            short value = BinaryPrimitives.ReadInt16LittleEndian(field);
            if (enable && value == LegacyValue)
            {
                mask |= 1 << i;
                BinaryPrimitives.WriteInt16LittleEndian(field, PercentValue);
            }
            else if (!enable && (mask & (1 << i)) != 0 && value == PercentValue)
            {
                BinaryPrimitives.WriteInt16LittleEndian(field, LegacyValue);
            }
        }
        return mask;
    }
}
