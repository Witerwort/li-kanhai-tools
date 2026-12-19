using System.Buffers.Binary;
using System.Drawing;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace LiKanhaiTools;

// Builds each new title as a complete alias -> catalog -> mapping -> name/G1T chain.
public static class TacticIndependentResourceService
{
    private const uint AliasContainer = 0x208BE13A;
    private const uint MappingContainer = 0x2865E466;
    private const uint AliasRecord = 0xE0D0BB40;
    private const uint CatalogTemplate = 0x6BF994FE;
    private const uint MappingTemplate = 0x67B40053;
    private const uint NameTemplate = 0x6D9C32B9;
    private const uint AssetTemplate = 0x28648584;

    public static TacticTextureService.ApplyResult Apply(string fixPath, int slot, Bitmap big, Bitmap small)
    {
        var changes=Prepare(fixPath,slot,big,small);
        TacticFileTransaction.Commit(changes);
        return new(TacticTextureService.FindRdbPath(fixPath),"",$"ch_texture_senpo_{slot:D3}","独立标题目录");
    }

    public static IReadOnlyList<TacticFileChange> Prepare(string fixPath,int slot,Bitmap big,Bitmap small)
    {
        CheckSlot(slot);
        string screenPath = TacticTextureService.FindRdbPath(fixPath);
        string dir = Path.GetDirectoryName(screenPath)!;
        var screen = new Archive(screenPath);
        var kids = new Archive(Path.Combine(dir, "KIDSSystemResource.rdb"));
        uint nameId = Id(0xEE000000, slot), assetId = Id(0xEF000000, slot);
        uint catalogId = Id(0xEC000000, slot), mappingId = Id(0xED000000, slot);
        string title = $"ch_texture_senpo_{slot:D3}";

        byte[] names = BuildTitleNames(screen.Read(NameTemplate), title);
        byte[] image = FirstTexturePair(screen.Read(AssetTemplate));
        TacticTextureService.PatchG1T(image, big, small);

        var aliases = new ObjectFile(kids.Read(AliasContainer));
        var maps = new ObjectFile(kids.Read(MappingContainer));
        byte[] catalog = (byte[])aliases.Get(CatalogTemplate).Clone();
        WriteUInt(catalog, 12, catalogId);
        WriteUInt(catalog, 0x44, mappingId);
        byte[] mapping = (byte[])maps.Get(MappingTemplate).Clone();
        WriteUInt(mapping, 12, mappingId);
        WriteUInt(mapping, 0x3C, assetId);
        WriteUInt(mapping, 0x40, nameId);

        CheckExisting(screen, nameId, names, 0xF20DE437);
        CheckExisting(screen, assetId, image, 0xAFBEC60C);
        aliases.Upsert(catalogId, catalog, 0x79991E79);
        maps.Upsert(mappingId, mapping, 0x79991E79);
        EditAliases(aliases, slot, catalogId, false);
        screen.Put(nameId, names, NameTemplate);
        screen.Put(assetId, image, AssetTemplate);
        kids.Put(AliasContainer, aliases.Build(), AliasContainer);
        kids.Put(MappingContainer, maps.Build(), MappingContainer);

        VerifyChain(screen, kids, slot, names, image);
        return screen.ChangedFiles().Concat(kids.ChangedFiles()).Select(f=>new TacticFileChange(f.Path,f.Before,f.After)).ToList();
    }

    private static byte[] BuildTitleNames(byte[] sourceNames, string title)
    {
        int count = ReadInt(sourceNames, 0);
        byte[] names = new byte[212];
        WriteInt(names, 0, 2);
        for (int i = 0; i < 2; i++)
        {
            string sourceName = i == 0 ? "ch_texture_senpo_183" : "ch_texture_senpo_183_s";
            int row = FindName(sourceNames, count, sourceName);
            sourceNames.AsSpan(row, 104).CopyTo(names.AsSpan(4 + i * 104));
            string newName = title + (i == 0 ? "" : "_s");
            names.AsSpan(4 + i * 104, 64).Clear();
            Encoding.ASCII.GetBytes(newName).CopyTo(names, 4 + i * 104);
            WriteInt(names, 68 + i * 104, i == 0 ? 1 : 0);
        }
        return names;
    }

    public static TacticTextureService.DeleteResult Delete(string fixPath, int slot)
    {
        var changes=PrepareDelete(fixPath,slot);
        TacticFileTransaction.Commit(changes);
        return new(TacticTextureService.FindRdbPath(fixPath),"",$"ch_texture_senpo_{slot:D3}");
    }

    public static IReadOnlyList<TacticFileChange> PrepareDelete(string fixPath,int slot)
    {
        // Existing titles are retained when their definition is cleared; never destroy original aliases.
        if(slot<190) return Array.Empty<TacticFileChange>();
        CheckSlot(slot);
        string path = TacticTextureService.FindRdbPath(fixPath);
        var screen = new Archive(path);
        var kids = new Archive(Path.Combine(Path.GetDirectoryName(path)!, "KIDSSystemResource.rdb"));
        var aliases = new ObjectFile(kids.Read(AliasContainer));
        uint catalogId = Id(0xEC000000, slot);
        if (!aliases.Contains(catalogId))
            return Array.Empty<TacticFileChange>();
        byte[] catalog = aliases.Get(catalogId);
        if (ReadUInt(catalog, 0x44) != Id(0xED000000, slot))
            throw new InvalidDataException("独立目录 ID 已被其他资源使用。");
        var maps = new ObjectFile(kids.Read(MappingContainer));
        EditAliases(aliases, slot, catalogId, true);
        aliases.Remove(catalogId);
        maps.Remove(Id(0xED000000, slot));
        screen.Remove(Id(0xEE000000, slot));
        screen.Remove(Id(0xEF000000, slot));
        kids.Put(AliasContainer, aliases.Build(), AliasContainer);
        kids.Put(MappingContainer, maps.Build(), MappingContainer);
        return screen.ChangedFiles().Concat(kids.ChangedFiles()).Select(f=>new TacticFileChange(f.Path,f.Before,f.After)).ToList();
    }

    public static Bitmap? ReadTitle(string fixPath,int slot)
    {
        CheckSlot(slot);
        string path=TacticTextureService.FindRdbPath(fixPath);
        var screen=new Archive(path);
        var kids=new Archive(Path.Combine(Path.GetDirectoryName(path)!,"KIDSSystemResource.rdb"));
        var objects=new ObjectFile(kids.Read(AliasContainer));
        byte[] aliases=objects.Get(AliasRecord);int n=ReadInt(aliases,0x58);
        uint key=Hash($"texture_stl_senpo_text_ch_{slot:D3}");
        int at=Enumerable.Range(0,n).FirstOrDefault(i=>ReadUInt(aliases,0x128+i*4)==key,-1);
        if(at<0)return null;
        uint id=ReadUInt(aliases,0x128+n*4+at*4);
        if(!objects.Contains(id))return null;
        byte[] cat=objects.Get(id);
        var maps=new ObjectFile(kids.Read(MappingContainer));
        if(!maps.Contains(ReadUInt(cat,0x44)))return null;
        byte[] map=maps.Get(ReadUInt(cat,0x44));
        byte[] names=screen.ReadResource(ReadUInt(map,0x40),0xF20DE437);
        string wanted=$"ch_texture_senpo_{slot:D3}";
        int count=ReadInt(names,0),row=-1;
        for(int i=0;i<count;i++)
            if(Encoding.ASCII.GetString(names,4+i*104,64).TrimEnd('\0')==wanted){row=i;break;}
        if(row<0)
            for(int i=0;i<count;i++)
                if(!Encoding.ASCII.GetString(names,4+i*104,64).TrimEnd('\0').EndsWith("_s")){row=i;break;}
        if(row<0)return null;
        byte[] image=screen.ReadResource(ReadUInt(map,0x3C),0xAFBEC60C);
        return TacticTextureService.DecodeG1T(image,ReadInt(names,4+row*104+64));
    }

    private static void CheckSlot(int slot)
    {
        if (slot is < 0 or > 200) throw new ArgumentOutOfRangeException(nameof(slot));
    }

    private static uint Id(uint prefix, int slot) => prefix | (uint)slot;

    private static int FindName(byte[] bytes, int count, string name)
    {
        if (count < 2 || bytes.Length != 4 + count * 104)
            throw new InvalidDataException("标题目录长度错误。");
        for (int i = 0; i < count; i++)
            if (Encoding.ASCII.GetString(bytes, 4 + i * 104, 64).TrimEnd('\0') == name)
                return 4 + i * 104;
        throw new InvalidDataException($"标题模板缺少 {name}。");
    }

    private static byte[] FirstTexturePair(byte[] source)
    {
        int table = ReadInt(source, 12), count = ReadInt(source, 16);
        if (!source.AsSpan(0, 4).SequenceEqual("GT1G"u8) || count < 2)
            throw new InvalidDataException("战法标题 G1T 模板错误。");
        int first = table + ReadInt(source, table);
        int end = count == 2 ? source.Length : table + ReadInt(source, table + 8);
        int shift = count * 4 - 8;
        var output = new byte[end - shift];
        source.AsSpan(0, table).CopyTo(output);
        WriteInt(output, 8, output.Length);
        WriteInt(output, 16, 2);
        WriteInt(output, table, 8);
        WriteInt(output, table + 4, ReadInt(source, table + 4) - shift);
        source.AsSpan(first, end - first).CopyTo(output.AsSpan(table + 8));
        return output;
    }

    private static void CheckExisting(Archive archive, uint id, byte[] expected, uint type)
    {
        if (!archive.Contains(id)) return;
        if (archive.Type(id) != type) throw new InvalidDataException($"资源 {id:X8} 类型冲突。");
        byte[] old = archive.Read(id);
        if (type == 0xF20DE437 && !old.AsSpan(4, 64).SequenceEqual(expected.AsSpan(4, 64)))
            throw new InvalidDataException($"资源 {id:X8} 已由其他名称占用。");
        if (type == 0xAFBEC60C && !old.AsSpan(0, 4).SequenceEqual("GT1G"u8))
            throw new InvalidDataException($"资源 {id:X8} 不是纹理。");
    }

    private static void EditAliases(ObjectFile objects, int slot, uint catalogId, bool delete)
    {
        byte[] source = objects.Get(AliasRecord);
        int count = ReadInt(source, 0x58);
        if (count != ReadInt(source, 0x64) || source.Length != 0x128 + count * 8)
            throw new InvalidDataException("别名表边界错误。");
        var pairs = new List<(uint Key, uint Value)>();
        for (int i = 0; i < count; i++)
            pairs.Add((ReadUInt(source, 0x128 + i * 4), ReadUInt(source, 0x128 + count * 4 + i * 4)));
        uint title = Hash($"texture_stl_senpo_text_ch_{slot:D3}");
        uint unique = Hash($"texture_unique_senpo_{slot:D3}");
        uint uniqueTemplate = pairs.Single(x => x.Key == Hash("texture_unique_senpo_189")).Value;
        pairs.RemoveAll(x => x.Key == title);
        if(delete) pairs.RemoveAll(x=>x.Key==unique);
        else
        {
            pairs.Add((title,catalogId));
            // Original battle presentations remain untouched. Missing new-slot presentations use 189.
            if(!pairs.Any(x=>x.Key==unique)) pairs.Add((unique,uniqueTemplate));
        }
        byte[] updated = new byte[0x128 + pairs.Count * 8];
        source.AsSpan(0, 0x128).CopyTo(updated);
        WriteInt(updated, 8, updated.Length);
        WriteInt(updated, 0x58, pairs.Count);
        WriteInt(updated, 0x64, pairs.Count);
        for (int i = 0; i < pairs.Count; i++)
        {
            WriteUInt(updated, 0x128 + i * 4, pairs[i].Key);
            WriteUInt(updated, 0x128 + pairs.Count * 4 + i * 4, pairs[i].Value);
        }
        objects.Replace(AliasRecord, updated);
    }

    private static uint Hash(string value)
    {
        uint hash = 0, power = 1;
        foreach (char c in value) { power = unchecked(power * 31); hash = unchecked(hash + power * c); }
        return hash;
    }

    private static void VerifyChain(Archive screen, Archive kids, int slot, byte[] names, byte[] image)
    {
        var objects = new ObjectFile(kids.Read(AliasContainer));
        var maps = new ObjectFile(kids.Read(MappingContainer));
        byte[] alias = objects.Get(AliasRecord);
        int count = ReadInt(alias, 0x58);
        uint key = Hash($"texture_stl_senpo_text_ch_{slot:D3}");
        var indices = Enumerable.Range(0, count).Where(i => ReadUInt(alias, 0x128 + i * 4) == key).ToArray();
        if (indices.Length != 1 || ReadUInt(alias, 0x128 + count * 4 + indices[0] * 4) != Id(0xEC000000, slot))
            throw new InvalidDataException("标题别名未指向独立目录。");
        byte[] cat = objects.Get(Id(0xEC000000, slot));
        byte[] map = maps.Get(ReadUInt(cat, 0x44));
        if (ReadUInt(map, 0x3C) != Id(0xEF000000, slot) || ReadUInt(map, 0x40) != Id(0xEE000000, slot)
            || !screen.Read(ReadUInt(map, 0x3C)).AsSpan().SequenceEqual(image)
            || !screen.Read(ReadUInt(map, 0x40)).AsSpan().SequenceEqual(names))
            throw new InvalidDataException("独立标题资源链回读失败。");
    }

    internal sealed class ObjectFile
    {
        private readonly byte[] _header;
        private readonly List<byte[]> _records = [];
        public ObjectFile(byte[] data)
        {
            if (!data.AsSpan(0, 8).SequenceEqual("_DOK0000"u8) || ReadInt(data, 8) != 28 || ReadInt(data, 24) != data.Length)
                throw new InvalidDataException("KIDS 对象集合格式错误。");
            _header = data[..28];
            int pos = 28;
            for (int i = 0; i < ReadInt(data, 16); i++)
            {
                pos = (pos + 3) & ~3;
                int size = ReadInt(data, pos + 8);
                if (size < 24 || pos + size > data.Length || !data.AsSpan(pos, 8).SequenceEqual("IDOK0000"u8))
                    throw new InvalidDataException("KIDS 对象记录边界错误。");
                _records.Add(data.AsSpan(pos, size).ToArray()); pos += size;
            }
            if (pos != data.Length) throw new InvalidDataException("KIDS 对象集合存在尾部残余。");
        }
        public bool Contains(uint id) => _records.Any(r => ReadUInt(r, 12) == id);
        public byte[] Get(uint id) => _records.Single(r => ReadUInt(r, 12) == id);
        public void Replace(uint id, byte[] bytes) => _records[_records.FindIndex(r => ReadUInt(r, 12) == id)] = bytes;
        public void Remove(uint id) => _records.RemoveAll(r => ReadUInt(r, 12) == id);
        public void Upsert(uint id, byte[] bytes, uint type)
        {
            if (Contains(id))
            {
                byte[] old = Get(id);
                if (ReadUInt(old, 16) != type || old.Length != bytes.Length
                    || !old.AsSpan(0x3C, 12).SequenceEqual(bytes.AsSpan(0x3C, 12)))
                    throw new InvalidDataException($"对象 {id:X8} 类型冲突。");
                Replace(id, bytes);
            }
            else _records.Add(bytes);
        }
        public byte[] Build()
        {
            using var output = new MemoryStream();
            output.Write(_header);
            foreach (byte[] record in _records)
            {
                output.Write(new byte[(4 - output.Length % 4) % 4]);
                output.Write(record);
            }
            byte[] data = output.ToArray();
            WriteInt(data, 16, _records.Count); WriteInt(data, 24, data.Length);
            return data;
        }
    }

    internal sealed class Archive
    {
        private readonly string _path;
        private readonly byte[] _original;
        private readonly List<byte[]> _rows = [];
        private readonly Dictionary<string, (byte[] Before, MemoryStream After)> _bins = new();
        public Archive(string path)
        {
            _path = path; _original = File.ReadAllBytes(path);
            int pos = ReadInt(_original, 8), count = ReadInt(_original, 16);
            for (int i = 0; i < count; i++)
            {
                pos = (pos + 3) & ~3;
                int size = checked((int)BinaryPrimitives.ReadUInt64LittleEndian(_original.AsSpan(pos + 8)));
                if (size < 48 || pos + size > _original.Length || !_original.AsSpan(pos, 8).SequenceEqual("IDRK0000"u8))
                    throw new InvalidDataException("RDB 索引边界错误。");
                _rows.Add(_original.AsSpan(pos, size).ToArray()); pos += size;
            }
            if (pos != _original.Length) throw new InvalidDataException("RDB 索引尾部错误。");
        }
        private byte[] Row(uint id) => _rows.Single(r => ReadUInt(r, 36) == id);
        public bool Contains(uint id) => _rows.Any(r => ReadUInt(r, 36) == id);
        public byte[] ReadResource(uint id,uint type)
        {
            if(Contains(id))return Read(id);
            var candidates=_rows.Where(r=>ReadUInt(r,40)==type && (ReadUInt(r,36)&0xFFFFFF)==(id&0xFFFFFF)).ToArray();
            if(candidates.Length!=1)throw new InvalidDataException($"找不到资源 {id:X8}");
            return Read(ReadUInt(candidates[0],36));
        }
        public uint Type(uint id) => ReadUInt(Row(id), 40);
        public void Remove(uint id) => _rows.RemoveAll(r => ReadUInt(r, 36) == id);
        private (string Path, long Offset) Locate(byte[] row)
        {
            int length = ReadInt(row, 16);
            string address = Encoding.ASCII.GetString(row, row.Length - length, length).TrimEnd('\0');
            var m = Regex.Match(address, "^([0-9a-fA-F]+)@([0-9a-fA-F]+)(?:#([0-9a-fA-F]+))?(?:&([0-9a-fA-F]+))?$");
            if (!m.Success) throw new InvalidDataException("RDB 分包地址格式错误。");
            string suffix = m.Groups[3].Success ? Convert.ToInt32(m.Groups[3].Value, 16).ToString() : "";
            if(m.Groups[4].Success)suffix+="_"+Convert.ToInt32(m.Groups[4].Value,16);
            return (_path + ".bin" + suffix, Convert.ToInt64(m.Groups[1].Value, 16));
        }
        private byte[] Block(byte[] row)
        {
            var (path, offset) = Locate(row);
            Stream stream = _bins.TryGetValue(path, out var bin) ? bin.After : File.OpenRead(path);
            try
            {
                stream.Position = offset;
                byte[] head = new byte[48]; stream.ReadExactly(head);
                int size = checked((int)BinaryPrimitives.ReadUInt64LittleEndian(head.AsSpan(8)));
                byte[] data = new byte[size]; head.CopyTo(data, 0); stream.ReadExactly(data.AsSpan(48));
                return data;
            }
            finally { if (!_bins.ContainsKey(path)) stream.Dispose(); }
        }
        public byte[] Read(uint id)
        {
            byte[] row = Row(id), block = Block(row);
            int stored = ReadInt(block, 16), size = ReadInt(block, 24), pos = block.Length - stored;
            if ((ReadUInt(row, 44) & 0x20000) == 0) return block.AsSpan(pos, size).ToArray();
            using var output = new MemoryStream();
            while (true)
            {
                int length = ReadInt(block, pos); pos += 4;
                if (length == 0) break;
                if (length < 0 || pos + length > block.Length) throw new InvalidDataException("压缩块越界。");
                using var z = new ZLibStream(new MemoryStream(block, pos, length), CompressionMode.Decompress);
                z.CopyTo(output); pos += length;
                if (output.Length > size) throw new InvalidDataException("解压长度越界。");
            }
            if (output.Length != size) throw new InvalidDataException("解压长度错误。");
            return output.ToArray();
        }
        public void Put(uint id, byte[] raw, uint templateId)
        {
            byte[] template = Contains(id) ? Row(id) : Row(templateId);
            byte[] old = Block(template);
            int headerLength = old.Length - ReadInt(old, 16);
            byte[] header = old[..headerLength];
            using var compressed = new MemoryStream();
            for (int pos = 0; pos < raw.Length; pos += 0x4000)
            {
                using var chunk = new MemoryStream();
                using (var z = new ZLibStream(chunk, CompressionLevel.SmallestSize, true))
                    z.Write(raw, pos, Math.Min(0x4000, raw.Length - pos));
                compressed.Write(BitConverter.GetBytes(checked((int)chunk.Length))); compressed.Write(chunk.ToArray());
            }
            compressed.Write(new byte[4]);
            WriteLong(header, 8, header.Length + compressed.Length);
            WriteInt(header, 16, checked((int)compressed.Length));
            WriteLong(header, 24, raw.Length); WriteUInt(header, 36, id);
            string path = Locate(template).Path;
            if (!_bins.TryGetValue(path, out var bin))
            {
                byte[] before = File.ReadAllBytes(path);
                var after = new MemoryStream(); after.Write(before);
                bin = (before, after); _bins.Add(path, bin);
            }
            bin.After.Position = bin.After.Length;
            bin.After.Write(new byte[(4 - bin.After.Length % 4) % 4]);
            string suffix = path[(_path.Length + 4)..];
            string address = $"{bin.After.Position:x}@{header.Length + compressed.Length:x}" +
                (suffix.Length == 0 ? "" : "#" + string.Join("&",suffix.Split('_').Select(s=>int.Parse(s).ToString("x"))));
            bin.After.Write(header); bin.After.Write(compressed.ToArray());
            int oldAddress = ReadInt(template, 16);
            byte[] newAddress = Encoding.ASCII.GetBytes(address + "\0");
            byte[] updated = template[..^oldAddress].Concat(newAddress).ToArray();
            WriteLong(updated, 8, updated.Length); WriteInt(updated, 16, newAddress.Length);
            WriteLong(updated, 24, raw.Length); WriteUInt(updated, 36, id);
            if (Contains(id)) _rows[_rows.IndexOf(Row(id))] = updated;
            else
            {
                int terminal = _rows.FindIndex(r => ReadInt(r, 16) == 0);
                if (terminal < 0) terminal = _rows.Count;
                int position = _rows.FindIndex(0, terminal, r => ReadUInt(r, 36) > id);
                _rows.Insert(position < 0 ? terminal : position, updated);
            }
        }
        public IEnumerable<(string Path, byte[] Before, byte[] After)> ChangedFiles()
        {
            foreach (var pair in _bins) yield return (pair.Key, pair.Value.Before, pair.Value.After.ToArray());
            using var output = new MemoryStream();
            int start = ReadInt(_original, 8);
            byte[] header = _original[..start]; WriteInt(header, 16, _rows.Count); output.Write(header);
            foreach (byte[] row in _rows)
            {
                output.Write(new byte[(4 - output.Length % 4) % 4]); output.Write(row);
            }
            yield return (_path, _original, output.ToArray());
        }
    }

    private static int ReadInt(byte[] b, int o) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(o));
    private static uint ReadUInt(byte[] b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o));
    private static void WriteInt(byte[] b, int o, int n) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(o), n);
    private static void WriteUInt(byte[] b, int o, uint n) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o), n);
    private static void WriteLong(byte[] b, int o, long n) => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(o), n);
}
