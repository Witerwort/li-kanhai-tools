using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RulerSwitch;

namespace LiKanhaiTools;

internal static class MufuDataService
{
    private const int Body = 0x2f2, PolicyStart = 0x3aac2, EffectStart = 0x4f2d5;
    private static readonly string Description = "5级政80起减1；10级政70起减2；本政策不减；最低1；君主军师除外。";
    internal sealed record Officer(int Id, string Name, int Policy, int Level);
    internal static readonly Officer[] Officers = [
        new(22,"公孙侨",45,2),new(88,"申不害",38,3),new(135,"李斯",44,5),new(194,"邴吉",43,3),
        new(256,"荀彧",44,4),new(335,"谢安",40,2),new(407,"刘穆之",37,3),new(531,"苏绰",38,3),
        new(574,"长孙无忌",37,3),new(576,"杜如晦",38,4),new(599,"姚崇",38,3),new(600,"宋璟",39,2),
        new(617,"裴度",45,2),new(758,"赵普",37,4),new(796,"李沆",37,2),new(851,"韩德让",37,3),
        new(886,"耶律楚材",44,4),new(930,"杨士奇",40,3),new(928,"杨荣",38,2),new(990,"张廷玉",40,2)];
    public sealed record Field(int Offset, string Before, string After);
    public sealed record FileEntry(string Relative, bool Compressed, List<Field> Fields);
    public sealed record Manifest(int Schema, bool Enabled, List<FileEntry> Files);
    internal sealed record Write(string Path, byte[] Before, byte[] After);
    internal sealed class Change
    {
        private readonly List<Write> writes;
        internal Change(List<Write> writes, string message) { this.writes=writes; Message=message; }
        public string Message { get; }
        public void Rollback() => Restore(writes);
    }

    private static void Restore(List<Write> writes, Exception? original = null)
    {
        var failures = new List<Exception>();
        for (int i = writes.Count - 1; i >= 0; i--)
        {
            var write = writes[i];
            try
            {
                if (write.Before.Length == 0) File.Delete(write.Path);
                else Atomic(write.Path, write.Before);
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }
        if (failures.Count == 0) return;
        if (original is not null) failures.Insert(0, original);
        throw new AggregateException("幕府协同回滚未完成，请检查备份和文件占用。", failures);
    }

    private static string ManifestPath(string root) => Path.Combine(root, "幕府协同备份", "manifest.json");

    private static Manifest? ReadManifest(string root)
    {
        string path = ManifestPath(root);
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path))
            ?? throw new InvalidDataException("幕府协同备份清单为 null，请保留原文件并检查备份。");
    }

    public static string Inspect(string root)
    {
        try { var m=ReadManifest(root);return m is null?"未安装数据":m.Enabled?$"数据已启用，{m.Files.Count-1}个剧本":"数据已恢复"; }
        catch(Exception e){return "备份状态异常："+e.Message;}
    }
    private static void Atomic(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary=path+".mufu-"+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temporary,data);File.Move(temporary,path,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    private static byte[] Encode(string text,int size)
    {
        var bytes=Encoding.Unicode.GetBytes(text+"\0");if(bytes.Length>size)throw new InvalidDataException("幕府协同文字超长");
        return bytes.Concat(new byte[size-bytes.Length]).ToArray();
    }
    private static string Text(byte[] bytes,int start,int size)=>Encoding.Unicode.GetString(bytes,start,size).Split('\0')[0];
    private static void Check(byte[] bytes)
    {
        if(bytes.Length<=Body || Encoding.ASCII.GetString(bytes,4,16)!="SN14SCEXVER0001\0")throw new InvalidDataException("不支持的共享数据/剧本版本");
        if(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(Body))==LwcCodec.Magic){LwcCodec.ReadHeader(bytes.AsSpan(Body));return;}
        int sum=0;for(int i=Body;i<bytes.Length;i++)sum=(sum+bytes[i])&65535;
        if(BigInteger.ModPow(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0x1cf)),0x220f799,0x3fde03a3)!=sum)
            throw new InvalidDataException("共享数据/剧本完整性校验失败");
    }
    private static byte[] Pack(byte[] original,byte[] content,bool compressed)
    {
        byte[] result=compressed?original[..Body].Concat(LwcCodec.Compress(content)).ToArray():content;
        if(!compressed) {
        int sum=0;for(int i=Body;i<result.Length;i++)sum=(sum+result[i])&65535;
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(0x1cf),(uint)BigInteger.ModPow(sum,0xaa4d601,0x3fde03a3));
        }
        Check(result);
        if(compressed&&!LwcCodec.Decompress(result.AsSpan(Body)).SequenceEqual(content))throw new IOException("剧本重压缩回读失败");
        return result;
    }
    private static void Patch(byte[] data,int offset,byte[] after,List<Field> fields)
    {
        var before=data.AsSpan(offset,after.Length).ToArray();if(before.SequenceEqual(after))return;
        fields.Add(new(offset,Convert.ToHexString(before),Convert.ToHexString(after)));after.CopyTo(data,offset);
    }
    private static string PathInRoot(string root,string relative)
    {
        string path=Path.GetFullPath(Path.Combine(root,relative));
        if(!path.StartsWith(Path.GetFullPath(root).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("备份文件路径越界");
        return path;
    }
    private static Change UpgradeDescription(string shared,string manifestPath,Manifest existing)
    {
        const int policySize=0x94,effectSize=0x86;
        int p58=PolicyStart+58*policySize,e43=EffectStart+43*effectSize;
        byte[] disk=File.ReadAllBytes(shared),data=(byte[])disk.Clone(),text=Encode(Description,92);
        Check(disk);
        if(data.AsSpan(p58+44,92).SequenceEqual(text)&&data.AsSpan(e43+22,92).SequenceEqual(text))
            return new(new(),"幕府协同数据已验证，无需重复修改");
        var sharedEntry=existing.Files.Single(entry=>entry.Relative=="0010_SC/fixdataex.s14"&&!entry.Compressed);
        foreach(var (offset,length) in new[]{(p58,policySize),(e43,effectSize)})
        {
            var field=sharedEntry.Fields.Single(field=>field.Offset==offset);
            if(Convert.FromHexString(field.After).Length!=length||Convert.FromHexString(field.Before).Length!=length)
                throw new IOException("幕府协同备份字段长度不符，拒绝更新文案");
        }
        text.CopyTo(data,p58+44);text.CopyTo(data,e43+22);
        var updatedFields=sharedEntry.Fields.Select(field=>field.Offset==p58||field.Offset==e43
            ? field with { After=Convert.ToHexString(data.AsSpan(field.Offset,field.Offset==p58?policySize:effectSize)) }
            : field).ToList();
        var entries=existing.Files.Select(entry=>entry==sharedEntry?entry with { Fields=updatedFields }:entry).ToList();
        byte[] manifestBefore=File.ReadAllBytes(manifestPath);
        byte[] manifestAfter=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Manifest(1,true,entries),new JsonSerializerOptions{WriteIndented=true}));
        var plans=new List<Write>{new(shared,disk,Pack(disk,data,false)),new(manifestPath,manifestBefore,manifestAfter)};
        var done=new List<Write>();
        try
        {
            foreach(var plan in plans)
            {
                if(!File.ReadAllBytes(plan.Path).SequenceEqual(plan.Before))throw new IOException("更新期间文件发生变化："+plan.Path);
                Atomic(plan.Path,plan.After);done.Add(plan);
            }
        }
        catch (Exception error)
        {
            Restore(done, error);
            throw;
        }
        return new(done,"幕府协同说明已更新为5级/10级规则");
    }
    // Read and validate every file before writing any file. Manifest contains
    // field-level restore data; unrelated user edits survive a switch cycle.
    public static Change Apply(string root, bool enabled)
    {
        string shared = Path.Combine(root, "0010_SC", "fixdataex.s14");
        string manifestPath = ManifestPath(root);
        var existing = ReadManifest(root);
        if (existing is not null && existing.Schema != 1)
            throw new IOException("不支持的幕府协同备份版本");

        var plans = new List<Write>();
        var entries = new List<FileEntry>();
        if (existing is not null && existing.Enabled)
        {
            foreach (var entry in existing.Files)
                VerifyEntry(root, entry, enabled, plans);
            if (enabled) return UpgradeDescription(shared, manifestPath, existing);
            entries = existing.Files;
        }
        else if (enabled)
        {
            var data = PrepareShared(shared, entries, plans);
            foreach (string path in Directory.EnumerateFiles(Path.GetDirectoryName(shared)!, "scedaex*.s14")
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                PrepareScenario(root, path, data, entries, plans);
            if (entries.Count == 1) throw new IOException("没有找到支持的曲海剧本，未安装");
        }
        else return new(new(), "幕府协同数据未安装，无需恢复");

        return CommitChanges(root, manifestPath, enabled, entries, plans);
    }

    private static Change CommitChanges(string root, string manifestPath, bool enabled,
        List<FileEntry> entries, List<Write> plans)
    {
        var manifest = new Manifest(1, enabled, entries);
        byte[] previous = File.Exists(manifestPath) ? File.ReadAllBytes(manifestPath) : [];
        plans.Add(new(manifestPath, previous, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest,
            new JsonSerializerOptions { WriteIndented = true }))));
        var done = CommitPlans(root, manifestPath, plans);
        return new(done, enabled ? $"幕府协同已启用；{entries.Count - 1}个剧本按20人名单匹配，先从隗始包含E43"
            : "幕府协同数据已恢复；其他字段保留");
    }

    private static void VerifyEntry(string root, FileEntry entry, bool enabled, List<Write> plans)
    {
        string path = PathInRoot(root, entry.Relative);
        byte[] disk = File.ReadAllBytes(path);
        Check(disk);
        byte[] data = entry.Compressed ? LwcCodec.Decompress(disk.AsSpan(Body)) : (byte[])disk.Clone();
        foreach (var field in entry.Fields)
        {
            byte[] before = Convert.FromHexString(field.Before), after = Convert.FromHexString(field.After);
            if (before.Length != after.Length || field.Offset < 0 || field.Offset + after.Length > data.Length)
                throw new IOException("幕府协同备份字段无效");
            if (!data.AsSpan(field.Offset, after.Length).SequenceEqual(after))
                throw new IOException($"相关字段已被其他修改覆盖：{entry.Relative} +0x{field.Offset:X}；停止操作以保留数据");
            if (!enabled) before.CopyTo(data, field.Offset);
        }
        if (!enabled) plans.Add(new(path, disk, Pack(disk, data, entry.Compressed)));
    }

    private static byte[] PrepareShared(string shared, List<FileEntry> entries, List<Write> plans)
    {
        byte[] disk = File.ReadAllBytes(shared);
        Check(disk);
        byte[] data = (byte[])disk.Clone();
        var fields = new List<Field>();
        if (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(PolicyStart - 4)) != 121 ||
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(EffectStart - 4)) != 101)
            throw new IOException("政策表数量不匹配");
        int p58 = PolicyStart + 58 * 0x94, e43 = EffectStart + 43 * 0x86, p50 = PolicyStart + 50 * 0x94;
        PreparePlaceholders(data, p58, e43);

        byte[] record = data.AsSpan(PolicyStart + 42 * 0x94, 0x94).ToArray();
        Encode("幕府协同", 12).CopyTo(record, 0);
        Encode("Mufuxietong", 32).CopyTo(record, 12);
        Encode(Description, 92).CopyTo(record, 44);
        Array.Clear(record, 0x88, 8);
        record[0x88] = 43;
        record[0x90] = 4;
        Patch(data, p58, record, fields);

        record = data.AsSpan(e43, 0x86).ToArray();
        Encode("幕府协同", 22).CopyTo(record, 0);
        Encode(Description, 92).CopyTo(record, 22);
        for (int i = 0; i < 10; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(114 + i * 2), (ushort)(i + 1));
        Patch(data, e43, record, fields);

        byte[] effects = data.AsSpan(p50 + 0x88, 8).ToArray();
        if (!effects.Take(6).SequenceEqual(new byte[] { 37, 38, 39, 40, 41, 42 }) || effects[6] != 0)
            throw new IOException("先从隗始效果配置不匹配");
        effects[6] = 43;
        Patch(data, p50 + 0x88, effects, fields);
        entries.Add(new("0010_SC/fixdataex.s14", false, fields));
        plans.Add(new(shared, disk, Pack(disk, data, false)));
        return data;
    }

    private static void PreparePlaceholders(byte[] data, int p58, int e43)
    {
        if (Text(data, p58, 12) != "幕府协同")
        {
            if (Text(data, p58, 12) != "政策" || data[p58 + 0x88] != 0) throw new IOException("P58已被占用");
            if (Text(data, e43, 22) is not ("0" or "效果值种类43")) throw new IOException("E43已被占用");
            return;
        }
        // 早期试验版恢复占位内容作为关闭基线，不改动 P57。
        if (data[p58 + 0x88] != 43 || data[p58 + 0x90] != 4 || Text(data, e43, 22) != "幕府协同")
            throw new IOException("未知幕府协同试验数据");
        byte[] oldPolicy = data.AsSpan(PolicyStart + 59 * 0x94, 0x94).ToArray();
        byte[] oldEffect = data.AsSpan(EffectStart + 44 * 0x86, 0x86).ToArray();
        Encode("效果值种类43", 22).CopyTo(oldEffect, 0);
        oldPolicy.CopyTo(data, p58);
        oldEffect.CopyTo(data, e43);
    }

    private static void PrepareScenario(string root, string path, byte[] data,
        List<FileEntry> entries, List<Write> plans)
    {
        byte[] original = File.ReadAllBytes(path);
        Check(original);
        byte[] body = LwcCodec.Decompress(original.AsSpan(Body));
        if (body.Length < 0x9d0fd || BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(0xabe4)) != 1651 ||
            BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(0x9d0f9)) != 11)
            throw new IOException($"武将段不兼容：{Path.GetFileName(path)}");
        var edits = new List<Field>();
        foreach (var officer in Officers)
            PrepareOfficer(path, body, data, officer, edits);
        if (edits.Count == 0) return;
        entries.Add(new(Path.GetRelativePath(root, path), true, edits));
        plans.Add(new(path, original, Pack(original, body, true)));
    }

    private static void PrepareOfficer(string path, byte[] body, byte[] data, Officer officer, List<Field> edits)
    {
        var matches = Enumerable.Range(1, 1650).Select(i => 0xabe8 + i * 363)
            .Where(at => Text(body, at, 18) + Text(body, at + 18, 18) == officer.Name).ToArray();
        if (matches.Length == 0) return;
        if (matches.Length != 1) throw new IOException($"武将姓名不唯一：{Path.GetFileName(path)} / {officer.Name}");
        int at = matches[0];
        int policy = body[at + 0x108], level = body[at + 0x164];
        if (policy < 1 || policy > 120 || level < 1 || level > 10)
            throw new IOException($"武将原政策字段无效：{Path.GetFileName(path)} / {officer.Name}");
        // 同名武将在不同剧本中可能持有不同政策，只替换人事政策。
        if (data[PolicyStart + policy * 0x94 + 0x90] != 4) return;
        Patch(body, at + 0x108, [(byte)58], edits);
        Patch(body, at + 0x164, [(byte)officer.Level], edits);
    }

    private static List<Write> CommitPlans(string root, string manifestPath, List<Write> plans)
    {
        var done = new List<Write>();
        try
        {
            foreach (var plan in plans)
            {
                if (plan.Path != manifestPath)
                {
                    if (!File.ReadAllBytes(plan.Path).SequenceEqual(plan.Before))
                        throw new IOException("保存期间文件发生变化：" + plan.Path);
                    string backup = Path.Combine(root, "幕府协同备份", "原文件", Path.GetRelativePath(root, plan.Path));
                    if (!File.Exists(backup))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                        File.WriteAllBytes(backup, plan.Before);
                    }
                }
                Atomic(plan.Path, plan.After);
                done.Add(plan);
            }
        }
        catch (Exception error)
        {
            Restore(done, error);
            throw;
        }
        return done;
    }
}
