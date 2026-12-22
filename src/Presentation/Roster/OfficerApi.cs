using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LiKanhaiTools;

// 仅在显式 --officer-api 调用时运行。请求不接受文件目标、偏移或原始字节。
internal sealed class OfficerApi
{
    private sealed record Option(int id, string name);
    private readonly RosterLoader.Snapshot data;
    private readonly OfficerLayout layout;
    private readonly string source;
    private readonly string[] dependencies;
    private readonly string fingerprint;
    private RosterDocument Document => data.Current;
    private readonly Dictionary<string, Option[]> options = [];

    internal static int Run(string requestPath, string responsePath)
    {
        try
        {
            var request = Path.GetFullPath(requestPath);
            var response = Path.GetFullPath(responsePath);
            RosterDocument.RequireRegular(request);
            string folder = Path.GetDirectoryName(request)!;
            if (!Path.GetExtension(request).Equals(".json", StringComparison.OrdinalIgnoreCase) ||
                !Path.GetExtension(response).Equals(".json", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(folder, Path.GetDirectoryName(response), StringComparison.OrdinalIgnoreCase) ||
                request.AsSpan(2).Contains(':') || response.AsSpan(2).Contains(':') ||
                request.StartsWith(@"\\") || response.StartsWith(@"\\") || new FileInfo(request).Length > 1024 * 1024)
                return 1;
            for (DirectoryInfo? parent = new(folder); parent != null; parent = parent.Parent)
                if (Directory.Exists(Path.Combine(parent.FullName, "0010_SC")) ||
                    Directory.Exists(Path.Combine(parent.FullName, "Profile"))) return 1;
            using var output = new FileStream(response, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using var input = JsonDocument.Parse(File.ReadAllText(request, new UTF8Encoding(false, true)));
                var result = Execute(input.RootElement);
                JsonSerializer.Serialize(output, result);
                return 0;
            }
            catch (Exception error)
            {
                JsonSerializer.Serialize(output, new { apiVersion = 1, ok = false, error = error.Message });
                return 1;
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static void CheckKeys(JsonElement obj, params string[] allowed)
    {
        var seen = new HashSet<string>();
        foreach (var property in obj.EnumerateObject())
        {
            if (!seen.Add(property.Name)) throw new InvalidDataException("重复字段：" + property.Name);
            if (allowed.Length > 0 && !allowed.Contains(property.Name))
                throw new InvalidDataException("未知字段：" + property.Name);
        }
    }

    private static string Text(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString()! :
            throw new InvalidDataException("缺少有效的字符串：" + name);

    private static object Execute(JsonElement request)
    {
        string action = Text(request, "action");
        string[] extra = action switch
        {
            "schema" => [],
            "list" => ["query"],
            "get" => ["id"],
            "preview" => ["id", "changes", "reset"],
            "apply" => ["id", "changes", "reset", "token"],
            _ => throw new InvalidDataException("action 须为 schema、list、get、preview 或 apply。")
        };
        CheckKeys(request, ["apiVersion", "action", "source", "root", "account", "scenario", .. extra]);
        if (request.TryGetProperty("apiVersion", out var version) && version.GetInt32() != 1)
            throw new InvalidDataException("仅支持 apiVersion 1。");
        return new OfficerApi(request).Respond(action, request);
    }

    private OfficerApi(JsonElement request)
    {
        source = Text(request, "source");
        if (source is not ("common" or "scenario" or "custom"))
            throw new InvalidDataException("source 须为 common、scenario 或 custom。");
        string root = Text(request, "root"), account = Text(request, "account"), scenario = Text(request, "scenario");
        if (!Path.IsPathFullyQualified(root) || root.StartsWith(@"\\") || root.AsSpan(2).Contains(':') ||
            account.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || account is "." or ".." ||
            account.EndsWith('.') || account != account.Trim() ||
            !Regex.IsMatch(scenario, @"\Ascedaex[0-9]{1,5}\.s14\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new InvalidDataException("请给出本地游戏根目录、单一账号目录名和编号剧本文件名。");
        root = Path.GetFullPath(root);
        string saves = Path.Combine(root, "Profile", account, "Saves");
        string shared = Path.Combine(root, "0010_SC", "fixdataex.s14");
        string reference = Path.Combine(root, "0010_SC", scenario);
        string custom = Path.Combine(saves, "editdataexSC.s14");
        string common = Path.Combine(saves, RosterDocument.CommonFile);
        string exe = Path.Combine(root, "SAN14PK_SC曲海金戈简中版.exe");
        RosterDocument.RequireRegular(saves);
        RosterDocument.RequireRegular(reference);
        RosterDocument.RequireRegular(shared);
        if (source == "common") RosterDocument.RequireRegular(common);
        if (source == "custom") RosterDocument.RequireRegular(custom);
        dependencies = [shared, reference, custom, Path.Combine(saves, "editpersonalitySC.s14"), exe,
            PatchService.BackupPath(exe), .. source == "common" ? new[] { common } : Array.Empty<string>()];
        fingerprint = Fingerprint();
        var files = new RosterSource(() => shared, () => exe);
        files.ConfigureFiles(null, saves);
        data = RosterLoader.Read(files, true, source == "custom", reference, source == "common");
        if (Document.Entries().GroupBy(row => row.Id).Any(group => group.Count() > 1))
            throw new InvalidDataException("武将编号重复，无法确认修改目标。");
        layout = new OfficerLayout(source == "custom", 0, false, source == "common");
        PopulateOptions();
    }

    private string Fingerprint()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var path in dependencies)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(path.ToUpperInvariant() + "\0"));
            if (!File.Exists(path)) { hash.AppendData([0]); continue; }
            RosterDocument.RequireRegular(path);
            using var stream = File.OpenRead(path);
            hash.AppendData(SHA256.HashData(stream));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private void PopulateOptions()
    {
        var none = new Option(0, "无");
        options["性别"] = [new(0, "男"), new(1, "女")];
        options["人物类型"] = OfficerLayout.Types.Select((name, id) => new Option(id, name)).ToArray();
        options["个性"] = [none, .. data.Personalities.Select(x => new Option(x.Id, x.Name))];
        options["战法"] = [none, .. RosterResources.Tactics(data.Fixed.Data).Select(x => new Option(x.Id, x.Name))];
        options["阵型"] = RosterResources.Formations().Where(x => x.Index < RosterEdits.FormationCount)
            .Select(x => new Option(x.Id, x.Name)).ToArray();
        options["政策"] = RosterResources.Policies(data.Fixed.Data).Select(x => new Option(x.Id, x.Name)).ToArray();
        options["主义"] = RosterEdits.Doctrines.Select(x => new Option(x.Id, x.Name)).ToArray();
        options["内心"] = RosterEdits.HeartLevels.Select(x => new Option(x, x.ToString())).ToArray();
        Option[] people = [none, .. data.Names.OrderBy(x => x.Key).Select(x => new Option(x.Key, x.Value))];
        foreach (var label in new[] { "父亲", "母亲", "配偶", "亲爱武将", "厌恶武将", "导入相性参考" })
            options[label] = people;
    }

    private IEnumerable<KeyValuePair<string, OfficerField>> Fields()
    {
        foreach (var field in layout.Fields)
            if (!field.Value.ReadOnly && field.Key != "类型派生") yield return field;
        if (source == "custom") yield return new("内心", new OfficerField(0, 2, 20, 12));
    }

    private object Schema(string name, OfficerField field)
    {
        bool text = field.Size > 4;
        var choices = options.GetValueOrDefault(name);
        return new
        {
            name, type = text ? "string" : field.Count > 1 || name == "阵型" ? "array" : "integer",
            min = name == "内心" ? -20 : 0,
            max = text ? field.Size / 2 - 1 : choices?.Max(x => x.id) ?? field.Max,
            count = name == "阵型" ? RosterEdits.FormationCount : field.Count,
            options = choices, nullable = name == "内心" && source == "custom",
            labels = name == "内心" ? RosterDocument.HeartNames : null
        };
    }

    private object Respond(string action, JsonElement request)
    {
        var result = new Dictionary<string, object?> { ["apiVersion"] = 1, ["ok"] = true, ["source"] = source };
        if (data.Warning != null) result["warning"] = data.Warning;
        if (action == "schema")
        {
            result["fields"] = Fields().Select(pair => Schema(pair.Key, pair.Value)).ToArray();
            return result;
        }
        if (action == "list")
        {
            string query = request.TryGetProperty("query", out var q) ? q.GetString()?.Trim() ?? "" : "";
            result["officers"] = data.Entries.Where(row => row.Label.Contains(query, StringComparison.OrdinalIgnoreCase))
                .Select(row => new { id = row.Id, name = row.Name, overridden = Document.IsOverridden(row.Id) }).ToArray();
            return result;
        }
        int id = request.GetProperty("id").GetInt32();
        var entry = data.Entries.SingleOrDefault(row => row.Id == id) ?? throw new InvalidDataException("找不到武将编号。");
        result["id"] = id;
        result["name"] = entry.Name;
        result["overridden"] = Document.IsOverridden(id);
        var before = Values(entry, Document.Data, Document.ReadCustomHeart(id));
        if (action == "get")
        {
            result["values"] = before;
            return result;
        }
        bool reset = request.TryGetProperty("reset", out var flag);
        bool changing = request.TryGetProperty("changes", out var changes);
        if (reset == changing || reset && (source != "common" || flag.ValueKind != JsonValueKind.True))
            throw new InvalidDataException("请提供 changes，或仅对通用武将提供 reset:true。");
        var edited = reset ? Document.ResetCommon(id) : Edit(entry, changes);
        Document.RequireOfficerName(edited, entry.Offset);
        if (edited.AsSpan().SequenceEqual(Document.Data)) throw new InvalidDataException("没有实际修改。");
        var heart = Document.ReadCustomHeart(id);
        if (source == "custom" && changes.TryGetProperty("内心", out var updated))
            heart = updated.ValueKind == JsonValueKind.Null ? null : Numbers(updated);
        var after = reset ? Values(entry, Document.CommonDefaults(id), null) : Values(entry, edited, heart);
        var token = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1, fingerprint, source, id, reset, after,
            keys = reset ? [] : changes.EnumerateObject().Select(x => x.Name).Order().ToArray(),
            target = Convert.ToHexString(SHA256.HashData(edited))
        })));
        result["before"] = before;
        result["after"] = after;
        if (action == "preview")
        {
            result["token"] = token;
            return result;
        }
        if (Text(request, "token") != token || fingerprint != Fingerprint())
            throw new InvalidDataException("预览令牌无效或来源已变化，请重新预览。");
        Document.EnsureCustomGameClosed();
        if (source != "common") Document.BackupOfficer();
        Document.Save(edited);
        result["backup"] = Document.LastBackup;
        result["overridden"] = source == "common" && !reset;
        return result;
    }

    private Dictionary<string, object?> Values(RosterEntry entry, byte[] bytes, int[]? heart)
    {
        var values = new Dictionary<string, object?>();
        foreach (var (name, field) in Fields())
        {
            int at = entry.Offset + field.Offset;
            int Number(int slot)
            {
                int index = entry.Offset + field.Slot(slot);
                if (!field.Wide) return bytes[index];
                var word = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(index));
                return name == "内心" ? unchecked((short)word) : word;
            }
            if (name == "内心" && source == "custom") values[name] = heart;
            else if (name == "阵型")
            {
                uint bits = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
                values[name] = RosterResources.Formations().Where(x => x.Index < RosterEdits.FormationCount &&
                    (bits & RosterEdits.FormationBit(x.Index)) != 0).Select(x => x.Id).ToArray();
            }
            else if (field.Size > 4)
                values[name] = Encoding.Unicode.GetString(bytes, at, field.Size).Split('\0')[0];
            else if (field.Count > 1) values[name] = Enumerable.Range(0, field.Count).Select(Number).ToArray();
            else values[name] = Number(0);
        }
        return values;
    }

    private static int[] Numbers(JsonElement value) => value.EnumerateArray().Select(x => x.GetInt32()).ToArray();

    private byte[] Edit(RosterEntry entry, JsonElement changes)
    {
        CheckKeys(changes);
        var writable = Fields().ToDictionary(x => x.Key, x => x.Value);
        var bytes = Document.Data.ToArray();
        foreach (var pair in changes.EnumerateObject())
        {
            string name = pair.Name;
            if (!writable.TryGetValue(name, out var field))
                throw new InvalidDataException("字段不存在或不可编辑：" + name);
            var value = pair.Value;
            int at = entry.Offset + field.Offset;
            if (name == "内心" && source == "custom" && value.ValueKind == JsonValueKind.Null)
            {
                bytes = Document.RemoveCustomHeart(bytes, entry.Id);
                continue;
            }
            if (field.Size > 4)
            {
                string text = value.GetString() ?? throw new InvalidDataException("需要文字：" + name);
                RosterDocument.PutText(bytes, at, field.Size, RosterEdits.Text(name, text, field.Required));
                continue;
            }
            int[] ids = field.Count > 1 || name == "阵型" ? Numbers(value) : [value.GetInt32()];
            if (ids.Length > (name == "阵型" ? RosterEdits.FormationCount : field.Count))
                throw new InvalidDataException(name + "超过槽位上限。");
            if (options.TryGetValue(name, out var choices) && ids.Where((id, i) =>
                !choices.Any(c => c.id == id) && (name switch
                {
                    "阵型" => true,
                    "内心" => source != "scenario" ||
                        id != BinaryPrimitives.ReadInt16LittleEndian(Document.Data.AsSpan(at + i * 2)),
                    _ => id != (field.Wide ? Document.ReadWord(at + i * 2) : Document.Data[at + i])
                })).Any())
                throw new InvalidDataException(name + "包含无法选择的值。");
            if (name == "内心")
            {
                if (ids.Length != 12) throw new InvalidDataException("内心须提供 12 项。");
                if (source == "custom")
                {
                    if (Document.ReadCustomHeart(entry.Id)?.SequenceEqual(ids) != true)
                        bytes = Document.WriteCustomHeart(bytes, entry.Id, ids);
                }
                else for (int i = 0; i < 12; i++) RosterEdits.HeartGrade(at + 2 * i, ids[i])(bytes);
                continue;
            }
            if (name == "阵型")
            {
                if (ids.Distinct().Count() != ids.Length) throw new InvalidDataException("阵型重复。");
                uint selected = 0;
                foreach (var item in RosterResources.Formations().Where(x => ids.Contains(x.Id)))
                    selected |= RosterEdits.FormationBit(item.Index);
                RosterEdits.Formations(at, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)), selected)(bytes);
                continue;
            }
            if (ids.Where((id, i) => (id < 0 || id > field.Max) &&
                id != (field.Wide ? Document.ReadWord(at + i * 2) : Document.Data[at + i])).Any())
                throw new InvalidDataException(name + "超出范围。");
            if (name is "亲爱武将" or "厌恶武将" && ids.Where(id => id != 0).GroupBy(id => id).Any(group => group.Count() > 1))
                throw new InvalidDataException(name + "重复。");
            for (int i = 0; i < field.Count; i++)
                RosterEdits.ChoiceEdit(name, i < ids.Length ? ids[i] : 0, entry.Offset + field.Slot(i), field.Wide)(bytes);
            if (name == "人物类型" && layout.Has("类型派生"))
                RosterEdits.DerivedType(at, entry.Offset + layout["类型派生"].Offset, Document.Data[at])(bytes);
        }
        return bytes;
    }
}
