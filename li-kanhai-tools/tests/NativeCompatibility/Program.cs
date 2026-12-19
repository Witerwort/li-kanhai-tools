using LiKanhaiTools.Native.Compatibility;

var root = Path.Combine(Directory.GetCurrentDirectory(), "outputs", "kanhai-native-compat-" + Guid.NewGuid().ToString("N"));
try
{
    var bili = Path.Combine(root, "features", "bili");
    var records = Path.Combine(root, "features", "records");
    Directory.CreateDirectory(bili);
    Directory.CreateDirectory(records);
    var biliFile = Path.Combine(bili, "settings.json");
    var recordFile = Path.Combine(records, "config.json");
    var biliText = """
        {"record_database":"../records/data/war_records.sqlite3","record_campaign":"本局",
         "troop_amount":2500,"gold_amount":2000,"food_amount":3000,
         "city_cooldown_minutes":15,"cooldown_enabled":false,
         "overlay_duration":"45秒","overlay_mode":"直播姬实底捕获",
         "overlay_width":"1024","overlay_height":300,
         "custom_future":4,
         "overlay_style":{"font":"SimHei","header_size":18,"result_size":22,"future":1,
           "header_color":"#ff0000","result_color":"#00ff00","rows":4,
           "top_gap":50,"line_gap":10,"columns":2},"style_version":2,
         "city_cooldowns":{"troops:1":123456.5,"1":123457},
         "features":{"officer":false,"record":true,"troops":false,"future":true}}
        """;
    var recordText = """
        {"exe":"D:/Games/SAN14PK_SC.exe","db":"data/war_records.sqlite3",
         "campaign":"本局","capture_hook":false}
        """;
    File.WriteAllText(biliFile, biliText);
    File.WriteAllText(recordFile, recordText);

    var b = LegacySettingsReader.ReadBili(root);
    var r = LegacySettingsReader.ReadRecords(root);
    Check(b.DatabasePath == Path.GetFullPath(Path.Combine(records, "data", "war_records.sqlite3")), "bili database path");
    Check(b.Campaign == "本局" && b.TroopAmount == 2500 && b.GoldAmount == 2000 && b.FoodAmount == 3000, "bili values");
    Check(b.CooldownMinutes == 15 && !b.CooldownEnabled, "cooldown");
    Check(!b.Features["officer"] && b.Features["record"] && !b.Features["troops"] && b.Features["gold"], "feature defaults");
    Check(b.Overlay.Mode == "直播姬实底捕获" && b.Overlay.DurationSeconds == 45
        && b.Overlay.Width == 1024 && b.Overlay.Height == 300 && b.Overlay.Rows == 4
        && b.Overlay.Columns == 2 && b.Overlay.HeaderColor == "#ff0000", "overlay settings");
    Check(b.CityCooldowns.Count == 2 && b.CityCooldowns["troops:1"] == 123456.5, "cooldown migration data");
    Check(r.DatabasePath == Path.GetFullPath(Path.Combine(records, "data", "war_records.sqlite3")), "record database path");
    Check(r.GamePath == Path.GetFullPath("D:/Games/SAN14PK_SC.exe") && r.Campaign == "本局" && !r.CaptureHook, "record values");
    Check(File.ReadAllText(biliFile) == biliText && File.ReadAllText(recordFile) == recordText, "source unchanged");

    LegacySettingsWriter.SaveBiliCooldowns(root, new Dictionary<string, double> { ["gold:2"] = 987654.5 });
    var saved = LegacySettingsReader.ReadBili(root);
    Check(saved.CityCooldowns.Count == 1 && saved.CityCooldowns["gold:2"] == 987654.5,
        "cooldown write and reload");
    Check(saved.Features["record"] && saved.Overlay.Mode == "直播姬实底捕获"
        && File.Exists(biliFile + ".kanhai-native-backup")
        && File.ReadAllText(biliFile + ".kanhai-native-backup") == biliText,
        "other settings and prior file retained");

    LegacySettingsWriter.SaveBiliSettings(root, saved with
    {
        GoldAmount = 4321,
        Campaign = "新存档",
        Features = new Dictionary<string, bool>(saved.Features) { ["record"] = false },
        Overlay = saved.Overlay with { Mode = "桌面透明悬浮", Rows = 5 },
    });
    var edited = LegacySettingsReader.ReadBili(root);
    Check(edited.GoldAmount == 4321 && edited.Campaign == "新存档" && !edited.Features["record"]
        && edited.Overlay.Mode == "桌面透明悬浮" && edited.Overlay.Rows == 5
        && edited.CityCooldowns["gold:2"] == 987654.5, "full settings write and reload");
    using (var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(biliFile)))
        Check(document.RootElement.GetProperty("custom_future").GetInt32() == 4
            && document.RootElement.GetProperty("overlay_style").GetProperty("future").GetInt32() == 1
            && document.RootElement.GetProperty("features").GetProperty("future").GetBoolean(),
            "unknown settings preserved");

    LegacySettingsWriter.SaveRecordSettings(root, r with { Campaign = "新战绩", CaptureHook = true });
    var reread = LegacySettingsReader.ReadRecords(root);
    Check(reread.Campaign == "新战绩" && reread.CaptureHook && reread.DatabasePath == r.DatabasePath,
        "record settings write and reload");
    Check(File.ReadAllText(recordFile + ".kanhai-native-backup") == recordText,
        "record settings backup retained");

    File.WriteAllText(recordFile, "{");
    bool failed = false;
    try { LegacySettingsReader.ReadRecords(root); }
    catch (System.Text.Json.JsonException) { failed = true; }
    Check(failed, "malformed settings must surface");

    var defaults = LegacySettingsReader.DefaultBili();
    Check(defaults.Features.Count == 5 && defaults.Features.Values.All(enabled => enabled)
        && defaults.TroopAmount == 1000 && defaults.GoldAmount == 1000 && defaults.FoodAmount == 1000
        && defaults.CooldownMinutes == 10 && defaults.CooldownEnabled,
        "default bili settings match the Python defaults");
    Check(defaults.Overlay.Mode == "桌面透明悬浮" && defaults.Overlay.DurationSeconds == 30
        && defaults.Overlay.Rows == 6 && defaults.Overlay.Columns == 1
        && defaults.Overlay.Width == 920 && defaults.Overlay.Height == 260,
        "default overlay settings");
    const string legacy = """
        {"style_version":1,"overlay_mode":"其他","overlay_duration":"1分钟",
         "troop_amount":"100000","gold_amount":100001,"city_cooldown_minutes":1440,
         "overlay_style":{"header_size":20,"result_size":21,"rows":9,"line_gap":35,"columns":2},
         "city_cooldowns":{"food:51":1234,"gold:5":"5678","other":false}}
        """;
    File.WriteAllText(biliFile, legacy);
    var old = LegacySettingsReader.ReadBili(root);
    Check(old.Overlay is { Mode: "桌面透明悬浮", DurationSeconds: 60, HeaderSize: 14, ResultSize: 16,
        Rows: 6, LineGap: 8, Columns: 2 }, "legacy style fallback");
    Check(old.TroopAmount == 100000 && old.GoldAmount == 1000 && old.CooldownMinutes == 1440 &&
        old.CityCooldowns.Count == 1 && old.CityCooldowns["food:51"] == 1234 &&
        File.ReadAllText(biliFile) == legacy, "numeric boundaries and no legacy rewrite");
    Console.WriteLine("Native compatibility settings: PASS");
}
finally
{
    if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
}

static void Check(bool condition, string label)
{
    if (!condition) throw new Exception("FAILED: " + label);
}
