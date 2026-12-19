namespace LiKanhaiTools;

internal sealed class TraitDraft
{
    // Mutable only by the active grid rows. Reset detaches all previous rows.
    public byte[] Buffer { get; private set; } = [];
    public void Reset(ReadOnlySpan<byte> source) => Buffer = source.ToArray();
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
