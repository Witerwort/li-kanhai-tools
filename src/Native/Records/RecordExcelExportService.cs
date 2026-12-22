using System.Globalization;
using System.IO.Compression;
using System.Xml;

namespace LiKanhaiTools.Native.Records;

/// <summary>Native five-sheet export matching the legacy report_xlsx.py data columns.</summary>
internal sealed class RecordExcelExportService(string databasePath)
{
    private readonly RecordReadService _store = new(databasePath);
    private const string SpreadsheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string OfficeRelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private sealed record Sheet(string Name, string[] Headers, List<object?[]> Rows);
    private sealed record Battle(long Id, string Time, string Kind, long? CityId,
        long? ActorId, long? TargetId, long? OldForceId, long? NewForceId, string? Evidence);

    public void Export(string campaignName, string outputPath)
    {
        if (string.IsNullOrWhiteSpace(campaignName)) throw new ArgumentException("请选择存档。", nameof(campaignName));
        using var db = _store.Open();
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        var battles = ReadBattles(db, campaign);
        var duels = ReadDuels(db, campaign);
        var captures = ReadCaptures(db, campaign, battles);
        var falls = ReadCityFalls(db, campaign, battles);
        var officers = ReadOfficers(db, campaign);

        long cityCount = Count(db, "SELECT COUNT(*) FROM entities WHERE campaign_id=?1 AND kind='city'", campaign);
        long personCount = Count(db, "SELECT COUNT(*) FROM entities WHERE campaign_id=?1 AND kind='person'", campaign);
        string first = "", last = "";
        using (var range = db.Prepare("SELECT MIN(observed_at),MAX(observed_at) FROM events WHERE campaign_id=?1"))
        {
            range.BindInt64(1, campaign);
            if (range.Step()) { first = LocalTime(range.Text(0)); last = LocalTime(range.Text(1)); }
        }
        var overview = new List<object?[]>
        {
            new object?[] { "档案", campaignName },
            new object?[] { "记录起止", $"{first} 至 {last}" },
            new object?[] { "武将数", personCount },
            new object?[] { "城市数", cityCount },
            new object?[] { "观测单挑场次", duels.Count },
            new object?[] { "其中取得可核实胜负", duels.Count(row => row[3] is string text && text.Length > 0) },
            new object?[] { "抓捕记录", captures.Count },
            new object?[] { "其中已识别抓捕者", captures.Count(row => row[1] is string text && text.Length > 0) },
            new object?[] { "攻城记录", falls.Count },
            new object?[] { "数据边界", "空白的抓捕者或胜者表示监控没有核实到，不代表事件未发生；攻城只确认游戏记名的压制部队，不代表全部参战部队。" },
        };
        var sheets = new[]
        {
            new Sheet("总览", ["项目", "内容"], overview),
            new Sheet("单挑", ["时间", "武将甲", "武将乙", "胜者", "结果状态", "甲剩余体力", "乙剩余体力"], duels),
            new Sheet("抓捕", ["时间", "抓捕者", "被俘武将", "状态", "部队槽位", "证据"], captures),
            new Sheet("攻城", ["时间", "城市", "记名压制武将", "辅佐部队", "原势力 ID", "新势力 ID", "证据"], falls),
            new Sheet("武将战绩", ["武将 ID", "姓名", "单挑胜", "单挑负", "单挑出场", "抓捕人数", "被俘次数", "指名攻城", "辅佐攻城", .. BattleCareer.ExcelColumns], officers),
        };
        WriteWorkbook(outputPath, sheets);
    }

    private static List<Battle> ReadBattles(NativeSqliteConnection db, long campaign)
    {
        using var query = db.Prepare("""
            SELECT id,observed_at,kind,city_id,actor_id,target_id,old_force_id,new_force_id,evidence
            FROM battle_events WHERE campaign_id=?1 ORDER BY id
            """);
        query.BindInt64(1, campaign);
        var result = new List<Battle>();
        while (query.Step())
            result.Add(new Battle(query.Int64(0), query.Text(1) ?? "", query.Text(2) ?? "",
                query.NullableInt64(3), query.NullableInt64(4), query.NullableInt64(5),
                query.NullableInt64(6), query.NullableInt64(7), query.Text(8)));
        return result;
    }

    private static List<object?[]> ReadDuels(NativeSqliteConnection db, long campaign)
    {
        bool linkedSchema = db.HasColumn("duel_resolution_observations", "linked_battle_event_id");
        string sql = linkedSchema ? """
            SELECT r.first_id,r.second_id,r.observed_at,r.winner_id,r.first_hp,r.second_hp
            FROM battle_events b
            JOIN duel_resolution_observations r ON r.id=(
                SELECT x.id FROM duel_resolution_observations x
                WHERE x.linked_battle_event_id=b.id ORDER BY x.id DESC LIMIT 1)
            WHERE b.campaign_id=?1 AND b.kind='duel' ORDER BY b.id
            """ : """
            SELECT h.first_id,h.second_id,h.observed_at,r.winner_id,r.first_hp,r.second_hp
            FROM duel_hook_observations h
            LEFT JOIN duel_resolution_observations r ON r.id=(
                SELECT x.id FROM duel_resolution_observations x
                WHERE x.campaign_id=h.campaign_id AND x.first_id=h.first_id AND x.second_id=h.second_id
                  AND ABS((julianday(x.observed_at)-julianday(h.observed_at))*86400)<=5
                ORDER BY x.id DESC LIMIT 1)
            WHERE h.campaign_id=?1 ORDER BY h.id
            """;
        using var query = db.Prepare(sql);
        query.BindInt64(1, campaign);
        var rows = new List<object?[]>();
        while (query.Step())
        {
            // report_xlsx.py appends "" when the duel has no resolution observation (an empty
            // string cell) and None when a stored HP is NULL (no cell at all).
            rows.Add([
                LocalTime(query.Text(2)), NameOf(db, campaign, "person", query.NullableInt64(0)),
                NameOf(db, campaign, "person", query.NullableInt64(1)),
                NameOf(db, campaign, "person", query.NullableInt64(3)),
                query.NullableInt64(3) is null ? "未核实" : "已核实",
                (object?)query.NullableInt64(4) ?? (linkedSchema ? null : ""),
                (object?)query.NullableInt64(5) ?? (linkedSchema ? null : ""),
            ]);
        }
        return rows;
    }

    private static List<object?[]> ReadCaptures(NativeSqliteConnection db, long campaign, IReadOnlyList<Battle> battles)
    {
        var rows = new List<object?[]>();
        foreach (var battle in battles.Where(item => item.Kind == "capture"))
        {
            long? slot = null;
            using (var query = db.Prepare("SELECT unit_slot FROM battle_units WHERE battle_event_id=?1 LIMIT 1"))
            {
                query.BindInt64(1, battle.Id);
                if (query.Step()) slot = query.NullableInt64(0);
            }
            rows.Add([
                LocalTime(battle.Time), NameOf(db, campaign, "person", battle.ActorId),
                NameOf(db, campaign, "person", battle.TargetId),
                battle.ActorId is null or 0 ? "抓捕者未识别" : "", slot ?? (object)"", battle.Evidence,
            ]);
        }
        return rows;
    }

    private static List<object?[]> ReadCityFalls(NativeSqliteConnection db, long campaign, IReadOnlyList<Battle> battles)
    {
        var rows = new List<object?[]>();
        foreach (var battle in battles.Where(item => item.Kind == "city_fall"))
        {
            string assisting = "";
            using (var query = db.Prepare("""
                SELECT GROUP_CONCAT(p.name,'、') FROM battle_participants bp
                JOIN entities p ON p.campaign_id=?1 AND p.kind='person' AND p.entity_id=bp.person_id
                WHERE bp.battle_event_id=?2 AND bp.role='assisted_siege'
                """))
            {
                query.BindInt64(1, campaign);
                query.BindInt64(2, battle.Id);
                if (query.Step()) assisting = query.Text(0) ?? "";
            }
            rows.Add([
                LocalTime(battle.Time), NameOf(db, campaign, "city", battle.CityId),
                NameOf(db, campaign, "person", battle.ActorId), assisting,
                battle.OldForceId, battle.NewForceId, battle.Evidence,
            ]);
        }
        return rows;
    }

    private static List<object?[]> ReadOfficers(NativeSqliteConnection db, long campaign)
    {
        var rows = new List<object?[]>();
        var byId = new Dictionary<long, object?[]>();
        using (var query = db.Prepare("SELECT entity_id,name FROM entities WHERE campaign_id=?1 AND kind='person' ORDER BY entity_id"))
        {
            query.BindInt64(1, campaign);
            while (query.Step())
            {
                var row = new object?[] { query.Int64(0), query.Text(1) ?? "", 0L, 0L, 0L, 0L, 0L, 0L, 0L };
                rows.Add(row);
                byId[(long)row[0]!] = row;
            }
        }
        CountOfficerBattles(db, campaign, byId);
        CountDuelAppearances(db, campaign, byId);
        CountSiegeAssists(db, campaign, byId);
        rows.Sort((a, b) =>
        {
            long scoreA = (long)a[2]! + (long)a[3]! + (long)a[5]! + (long)a[7]!;
            long scoreB = (long)b[2]! + (long)b[3]! + (long)b[5]! + (long)b[7]!;
            int compare = scoreB.CompareTo(scoreA);
            return compare != 0 ? compare : ((long)a[0]!).CompareTo((long)b[0]!);
        });
        var careers = BattleCareer.Read(db, campaign, byId.Keys);
        return rows.Select(row => row.Concat(careers[(long)row[0]!].ExcelValues()).ToArray()).ToList();
    }

    private static void CountOfficerBattles(NativeSqliteConnection db, long campaign, Dictionary<long, object?[]> byId)
    {
        using (var query = db.Prepare("SELECT kind,actor_id,target_id FROM battle_events WHERE campaign_id=?1 AND kind IN ('duel','capture','city_fall')"))
        {
            query.BindInt64(1, campaign);
            while (query.Step())
            {
                string kind = query.Text(0) ?? "";
                long? actor = query.NullableInt64(1), target = query.NullableInt64(2);
                CountActor(byId, actor, kind);
                CountTarget(byId, target, kind);
            }
        }
    }

    private static void CountActor(Dictionary<long, object?[]> byId, long? actor, string kind)
    {
        if (actor is long a && byId.TryGetValue(a, out var row))
        {
            int field = kind switch { "duel" => 2, "capture" => 5, "city_fall" => 7, _ => -1 };
            if (field > 0) row[field] = (long)row[field]! + 1;
        }
    }

    private static void CountTarget(Dictionary<long, object?[]> byId, long? target, string kind)
    {
        if (target is long t && byId.TryGetValue(t, out var row))
        {
            int field = kind switch { "duel" => 3, "capture" => 6, _ => -1 };
            if (field > 0) row[field] = (long)row[field]! + 1;
        }
    }

    private static void CountDuelAppearances(NativeSqliteConnection db, long campaign, Dictionary<long, object?[]> byId)
    {
        string appearanceSql = db.HasColumn("duel_resolution_observations", "linked_battle_event_id") ? """
            SELECT r.first_id,r.second_id FROM battle_events b
            JOIN duel_resolution_observations r ON r.id=(
                SELECT x.id FROM duel_resolution_observations x
                WHERE x.linked_battle_event_id=b.id ORDER BY x.id DESC LIMIT 1)
            WHERE b.campaign_id=?1 AND b.kind='duel'
            """ : "SELECT first_id,second_id FROM duel_hook_observations WHERE campaign_id=?1";
        using (var query = db.Prepare(appearanceSql))
        {
            query.BindInt64(1, campaign);
            while (query.Step())
            {
                long? first = query.NullableInt64(0), second = query.NullableInt64(1);
                if (first is long a && byId.TryGetValue(a, out var row)) row[4] = (long)row[4]! + 1;
                if (second is long b && second != first && byId.TryGetValue(b, out row)) row[4] = (long)row[4]! + 1;
            }
        }
    }

    private static void CountSiegeAssists(NativeSqliteConnection db, long campaign, Dictionary<long, object?[]> byId)
    {
        using (var query = db.Prepare("""
            SELECT bp.person_id FROM battle_participants bp JOIN battle_events b ON b.id=bp.battle_event_id
            WHERE b.campaign_id=?1 AND b.kind='city_fall' AND bp.role='assisted_siege'
            """))
        {
            query.BindInt64(1, campaign);
            while (query.Step())
                if (query.NullableInt64(0) is long id && byId.TryGetValue(id, out var row))
                    row[8] = (long)row[8]! + 1;
        }
    }

    private static string NameOf(NativeSqliteConnection db, long campaign, string kind, long? id)
    {
        if (id is null) return "";
        using var query = db.Prepare("SELECT name FROM entities WHERE campaign_id=?1 AND kind=?2 AND entity_id=?3 LIMIT 1");
        query.BindInt64(1, campaign);
        query.BindText(2, kind);
        query.BindInt64(3, id.Value);
        return query.Step() ? query.Text(0) ?? id.Value.ToString(CultureInfo.InvariantCulture)
            : id.Value.ToString(CultureInfo.InvariantCulture);
    }

    private static long Count(NativeSqliteConnection db, string sql, long campaign)
    {
        using var query = db.Prepare(sql);
        query.BindInt64(1, campaign);
        return query.Step() ? query.Int64(0) : 0;
    }

    private static string LocalTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
            ? time.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : raw;
    }

    private static void WriteWorkbook(string path, Sheet[] sheets)
    {
        string target = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, ".kanhai-xlsx-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                WriteContentTypes(zip, sheets.Length);
                WriteRootRelationships(zip);
                WriteWorkbookXml(zip, sheets);
                WriteWorkbookRelationships(zip, sheets.Length);
                WriteStyles(zip);
                for (int i = 0; i < sheets.Length; i++) WriteSheet(zip, i + 1, sheets[i]);
            }
            File.Move(temp, target, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static XmlWriter StartXml(ZipArchive zip, string path)
    {
        var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
        var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false), Indent = false, CloseOutput = true });
        xml.WriteStartDocument();
        return xml;
    }

    private static void WriteContentTypes(ZipArchive zip, int count)
    {
        using var xml = StartXml(zip, "[Content_Types].xml");
        xml.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
        ContentType(xml, "Default", "Extension", "rels", "application/vnd.openxmlformats-package.relationships+xml");
        ContentType(xml, "Default", "Extension", "xml", "application/xml");
        ContentType(xml, "Override", "PartName", "/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
        ContentType(xml, "Override", "PartName", "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
        for (int i = 1; i <= count; i++)
            ContentType(xml, "Override", "PartName", $"/xl/worksheets/sheet{i}.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
        xml.WriteEndElement();
    }

    private static void ContentType(XmlWriter xml, string element, string attribute, string value, string contentType)
    {
        xml.WriteStartElement(element);
        xml.WriteAttributeString(attribute, value);
        xml.WriteAttributeString("ContentType", contentType);
        xml.WriteEndElement();
    }

    private static void WriteRootRelationships(ZipArchive zip)
    {
        using var xml = StartXml(zip, "_rels/.rels");
        xml.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
        Relationship(xml, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", "xl/workbook.xml");
        xml.WriteEndElement();
    }

    private static void WriteWorkbookRelationships(ZipArchive zip, int count)
    {
        using var xml = StartXml(zip, "xl/_rels/workbook.xml.rels");
        xml.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
        for (int i = 1; i <= count; i++)
            Relationship(xml, $"rId{i}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet", $"worksheets/sheet{i}.xml");
        Relationship(xml, $"rId{count + 1}", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles", "styles.xml");
        xml.WriteEndElement();
    }

    private static void Relationship(XmlWriter xml, string id, string type, string target)
    {
        xml.WriteStartElement("Relationship");
        xml.WriteAttributeString("Id", id);
        xml.WriteAttributeString("Type", type);
        xml.WriteAttributeString("Target", target);
        xml.WriteEndElement();
    }

    private static void WriteWorkbookXml(ZipArchive zip, Sheet[] sheets)
    {
        using var xml = StartXml(zip, "xl/workbook.xml");
        xml.WriteStartElement("workbook", SpreadsheetNs);
        xml.WriteAttributeString("xmlns", "r", null, OfficeRelNs);
        xml.WriteStartElement("sheets", SpreadsheetNs);
        for (int i = 0; i < sheets.Length; i++)
        {
            xml.WriteStartElement("sheet", SpreadsheetNs);
            xml.WriteAttributeString("name", sheets[i].Name);
            xml.WriteAttributeString("sheetId", (i + 1).ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("r", "id", OfficeRelNs, $"rId{i + 1}");
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void WriteStyles(ZipArchive zip)
    {
        using var xml = StartXml(zip, "xl/styles.xml");
        xml.WriteStartElement("styleSheet", SpreadsheetNs);
        xml.WriteRaw("<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>");
        xml.WriteRaw("<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>");
        xml.WriteRaw("<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>");
        xml.WriteRaw("<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>");
        xml.WriteRaw("<cellXfs count=\"2\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
                     "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" " +
                     "applyAlignment=\"1\"><alignment horizontal=\"center\"/></xf></cellXfs>");
        xml.WriteRaw("<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>");
        xml.WriteEndElement();
    }

    private static void WriteSheet(ZipArchive zip, int sheetNumber, Sheet sheet)
    {
        using var xml = StartXml(zip, $"xl/worksheets/sheet{sheetNumber}.xml");
        xml.WriteStartElement("worksheet", SpreadsheetNs);
        xml.WriteStartElement("sheetViews", SpreadsheetNs);
        xml.WriteStartElement("sheetView", SpreadsheetNs);
        xml.WriteAttributeString("workbookViewId", "0");
        xml.WriteStartElement("pane", SpreadsheetNs);
        xml.WriteAttributeString("ySplit", "1");
        xml.WriteAttributeString("topLeftCell", "A2");
        xml.WriteAttributeString("activePane", "bottomLeft");
        xml.WriteAttributeString("state", "frozen");
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteStartElement("cols", SpreadsheetNs);
        for (int column = 0; column < sheet.Headers.Length; column++)
        {
            int width = Math.Max(sheet.Headers[column].Length, sheet.Rows.Select(row => (row[column]?.ToString() ?? "").Length).DefaultIfEmpty().Max());
            xml.WriteStartElement("col", SpreadsheetNs);
            xml.WriteAttributeString("min", (column + 1).ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("max", (column + 1).ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("width", Math.Clamp(width + 2, 8, 60).ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("customWidth", "1");
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
        xml.WriteStartElement("sheetData", SpreadsheetNs);
        WriteRow(xml, 1, sheet.Headers.Cast<object?>().ToArray(), header: true);
        for (int i = 0; i < sheet.Rows.Count; i++) WriteRow(xml, i + 2, sheet.Rows[i], header: false);
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void WriteRow(XmlWriter xml, int rowNumber, object?[] values, bool header)
    {
        xml.WriteStartElement("row", SpreadsheetNs);
        xml.WriteAttributeString("r", rowNumber.ToString(CultureInfo.InvariantCulture));
        for (int column = 0; column < values.Length; column++)
        {
            // report_xlsx.py/openpyxl writes an empty cell (no <v>) for "", and no cell at all
            // for a missing value. Keep that distinction: null = absent cell, "" = empty string cell.
            if (values[column] is null) continue;
            xml.WriteStartElement("c", SpreadsheetNs);
            xml.WriteAttributeString("r", $"{ColumnName(column + 1)}{rowNumber}");
            if (header) xml.WriteAttributeString("s", "1");
            if (values[column] is string text)
            {
                xml.WriteAttributeString("t", "inlineStr");
                xml.WriteStartElement("is", SpreadsheetNs);
                xml.WriteStartElement("t", SpreadsheetNs);
                if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])))
                    xml.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
                xml.WriteString(text);
                xml.WriteEndElement();
                xml.WriteEndElement();
            }
            else
            {
                xml.WriteStartElement("v", SpreadsheetNs);
                xml.WriteString(Convert.ToString(values[column], CultureInfo.InvariantCulture) ?? "0");
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
    }

    private static string ColumnName(int number)
    {
        string result = "";
        while (number > 0) { number--; result = (char)('A' + number % 26) + result; number /= 26; }
        return result;
    }
}
