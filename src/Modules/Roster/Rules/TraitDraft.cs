namespace LiKanhaiTools;

internal sealed class TraitDraft
{
    // Mutable only by the active grid rows. Reset detaches all previous rows.
    public byte[] Buffer { get; private set; } = [];
    private const int Size = 63;
    private readonly Stack<(int Id, int Offset, byte[] Row)> deleted = new();
    public IReadOnlyCollection<int> DeletedIds => deleted.Select(item => item.Id).ToArray();

    public int[] ReferenceTargets(int? pendingId) => pendingId.HasValue
        ? DeletedIds.Append(pendingId.Value).Distinct().ToArray() : DeletedIds.ToArray();

    public void Reset(ReadOnlySpan<byte> source)
    {
        deleted.Clear();
        Buffer = source.ToArray();
    }

    public void Delete(byte[] original, int offset, int id, bool pending)
    {
        if (original.Length != Size * 100 || Buffer.Length != original.Length ||
            offset < 0 || offset > original.Length - Size || offset % Size != 0 || id is < 256 or > 355)
            throw new InvalidDataException("自建个性编号或位置无效。");
        var stored = original.AsSpan(offset, Size);
        var row = Buffer.AsSpan(offset, Size);
        if (!Matches(stored, id, !pending) || !Matches(row, id, true))
            throw new InvalidDataException("个性记录已变化，无法删除。");
        if (deleted.Any(item => item.Id == id || item.Offset == offset))
            throw new InvalidDataException("个性已经待删除。");
        EnsureUnique(offset, id);
        if (!pending) deleted.Push((id, offset, row.ToArray()));
        stored.CopyTo(row);
        row[2] = 0;
    }

    private static bool Matches(ReadOnlySpan<byte> row, int id, bool active) =>
        row[0] == 2 && (active ? row[2] == 1 && row[1] == id - 256 : row[2] == 0);

    private void EnsureUnique(int offset, int id)
    {
        for (int at = 0; at < Buffer.Length; at += Size)
            if (at != offset && Buffer[at + 2] == 1 && Buffer[at + 1] == id - 256)
                throw new InvalidDataException("个性编号重复，无法确认目标。");
    }

    public int UndoDelete()
    {
        if (!deleted.TryPeek(out var item)) throw new InvalidOperationException("没有待撤销的删除。");
        if (Buffer[item.Offset + 2] != 0)
            throw new InvalidOperationException("自建个性位置已被占用。");
        EnsureUnique(item.Offset, item.Id);
        item.Row.CopyTo(Buffer, item.Offset);
        deleted.Pop();
        return item.Id;
    }
    public bool Changed(ReadOnlySpan<byte> source) => !source.SequenceEqual(Buffer);
    public byte[] Snapshot() => (byte[])Buffer.Clone();

    public void Create(int offset, int id)
    {
        if (offset < 0 || offset > Buffer.Length - 63)
            throw new ArgumentOutOfRangeException(nameof(offset), "个性记录超出文件范围。");
        if (id is < 256 or > 511)
            throw new ArgumentOutOfRangeException(nameof(id), "自建个性编号超出单字节范围。");
        var fields = Buffer.AsSpan(offset + 1, 62);
        fields.Clear();
        fields[0] = (byte)(id - 256);
        fields[1] = 1;
    }
}

internal static class OfficerTraitSlots
{
    public const int Count = 9;
    public static int Offset(bool custom) => custom ? 0x73 : 0xE8;
}
