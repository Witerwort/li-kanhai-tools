using LiKanhaiTools;
using LiKanhaiTools.Native.Records.Interaction;

int passed = 0;
void Check(bool ok, string id)
{
    if (!ok) throw new InvalidOperationException(id);
    passed++;
}

Check(PageCatalog.All.Count == 14 && PageCatalog.All.Select(x => x.Title).Distinct().Count() == 14, "S01 唯一入口");
Check(PageCatalog.All[0].Title == "游戏主程序" && PageCatalog.All[10].Title == "战局实时编辑" &&
    PageCatalog.All[11].Title == "模型接入" && PageCatalog.All[12].Title == "AI 解说" &&
    PageCatalog.All[13].Title == "看海助手", "S01 顺序及模型接入、AI 解说与看海助手入口");
Check(PageCatalog.All.Count(x => !x.ShowHeading) == 3, "S01 标题");
var history = new List<int>();
var rollback = new Compensation();
rollback.Add("第一步", () => history.Add(1));
rollback.Add("第二步", () => { history.Add(2); throw new IOException("模拟故障"); });
rollback.Add("第三步", () => history.Add(3));
var errors = rollback.Restore();
Check(history.SequenceEqual(new[] { 3, 2, 1 }) && errors.Single().Contains("第二步"), "S02 逆序及失败继续");
Check(rollback.Restore().Count == 0 && history.Count == 3, "S02 禁止重复补偿");
Check(MessageRules.Matches("Alice", "你好", "ALI") && MessageRules.Matches("甲", "你好", "好"), "S03 两个检索字段");
Check(!MessageRules.Matches("甲", "乙", "丙"), "S03 未命中");
Check(MessageRules.CsvCell("  =1") == "'  =1" && MessageRules.CsvCell("@x") == "'@x", "S03 公式");
Check(MessageRules.CsvCell("a,\"b\"") == "\"a,\"\"b\"\"\"" && MessageRules.CsvCell("a\nb") == "\"a\nb\"", "S03 引号换行");
var sort = new RecordViewState();
sort.Toggle(1);
Check(!sort.Descending && sort.Column == 1, "S04 首次升序");
sort.Toggle(1);
Check(sort.Descending, "S04 再次降序");
sort.Toggle(0);
Check(!sort.Descending && sort.Column == 0, "S04 换列");
sort.Reset();
Check(sort.Column is null, "S04 重置");
Check(FormationFields.Format("capture3", 0) == "" && FormationFields.Format("mobility", 50) == "30", "S05 显示");
Check(FormationFields.Normalize("capture5", " ") == "0" && FormationFields.Normalize("mobility", " ") == "", "S05 空值");
Check(FormationFields.InRange("mobility", 1) && FormationFields.InRange("mobility", 30)
      && !FormationFields.InRange("mobility", 0) && !FormationFields.InRange("mobility", 31), "S05 机动");
Check(TacticInput.Name(" 甲乙丙丁 ") == "甲乙丙丁", "S05 名称");
foreach (var name in new[] { " ", "一二三四五" })
{
    try { TacticInput.Name(name); throw new Exception("应拒绝无效名称"); }
    catch (InvalidOperationException) { passed++; }
}
Check(TacticInput.Number(2.5, 0, 3, 0) == 3 && TacticInput.Number(null, 0, 3, 1) == 1, "S05 数值");
Check(!RegionRules.Matches(1, "长安", 2, "关中", 0, "01") && RegionRules.Matches(1, "长安", 2, "关中", 2, "1"), "S06 精确编号");
Check(!RegionRules.Matches(1, "长安", 2, "关中", 3, "长") && RegionRules.Matches(1, "长安", 2, "关中", 0, "关"), "S06 都市圈");
Check(RegionRules.Scale(1, 50, true) == 1 && RegionRules.Scale(65535, null, true) == 65535, "S06 舍入及空白");
Check(RegionRules.Scale(65535, 200, true) > 65535 && RegionRules.Scale(2, 0, false) == 0, "S06 溢出");
Check(MapDiagnostics.LastError("first\n last \n") == "last" && MapDiagnostics.LastError("").Contains("Python"), "S07 错误提示");
Check(SearchTerms.Numbered(1,"甲","01") && SearchTerms.Contains("ABC","bc"), "S08 补零与大小写");
Check(SearchTerms.Officer(7, 2, 10, "赵云","成都","成") && !SearchTerms.Officer(7,1,10,"赵云","成都","成"), "S09 同时筛选");
for (int i = 1; i <= 4; i++)
    Check(SearchTerms.Officer(i + 5, i, 11, "甲", "乙", "0011"), "S09 状态 " + i);
RegionIncome Region(int id, int gold) => new()
{
    Id = id, CityId = 1, Center = 0, Name = "测试", OriginalGold = gold,
    OriginalFood = 20, OriginalTroops = 30, Gold = gold, Food = 20, Troops = 30
};
var first = Region(1, 1);
var last = Region(2, 65535);
Check(RegionBatch.Plan([first,last], [200,null,null], true) is null && first.Gold == 1, "S06 后项溢出整批无修改");
var batch = RegionBatch.Plan([first,last], [0,null,5], false)!;
Check(first.Gold == 1 && last.Gold == 65535, "S06 计划只读");
foreach (var edit in batch) edit.Apply();
Check(last.Gold == 0 && last.Food == 20 && first.Troops == 5, "S06 计划执行");
var table = new RecordTable(["姓名"], [new RecordFilterSpec(0,RecordFilterKind.Text,"姓名")],
    [new RecordRow { Texts = ["B"] }, new RecordRow { Texts = ["A"] }, new RecordRow { Texts = ["—"] }]);
var filters = new RecordFilterState();
sort.Toggle(0);
Check(sort.Visible(table, filters).SequenceEqual(new[] {1,0,2}), "S04 正序空值末尾");
sort.Toggle(0);
Check(sort.Visible(table, filters).SequenceEqual(new[] {0,1,2}), "S04 降序空值末尾");
filters.SetText(0, "A，C");
Check(sort.Visible(table, filters).SequenceEqual(new[] {1}), "S04 先筛选后排序");
var folder = Directory.CreateTempSubdirectory("kanhai-settings-");
try
{
    var store = new ShellSettings(folder.FullName);
    Check(store.ReadExe() == "", "S10 首次启动");
    store.Save("root", "test.exe");
    Check(store.ReadExe() == "test.exe" && !Directory.Exists(Path.Combine(folder.FullName,"features")), "S10 不创建旧目录");
    string primary = Path.Combine(folder.FullName, "kanhai-config.json");
    File.WriteAllText(primary, """{"extra":{"id":42}}""");
    store.Save("root", "changed.exe");
    Check(System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(primary))!["extra"]?["id"]?.GetValue<int>() == 42, "B07 主配置保留未知字段");
    foreach (string badRoot in new[] { "null", "[]", "{broken" })
    {
        File.WriteAllText(primary, badRoot);
        try { store.Save("y", "y.exe"); throw new Exception("无效配置被重写"); }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException) { }
        Check(File.ReadAllText(primary) == badRoot, "B07 保留无效主配置");
    }
    string legacy = Path.Combine(folder.FullName,"features","records","config.json");
    Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
    File.WriteAllText(legacy, """{"db":"my.db","campaign":"甲","extra":42,"capture_hook":false}""");
    var warning = store.SyncLegacy("x.exe");
    Check(warning is null, $"S10 SyncLegacy 同步旧配置失败：{warning}");
    var config = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(legacy)) as System.Text.Json.Nodes.JsonObject;
    Check(config?["exe"]?.GetValue<string>() == "x.exe", "S10 旧配置缺少 exe 或路径错误");
    Check(config?["db"]?.GetValue<string>() == "my.db", "S10 保留 db");
    Check(config?["campaign"]?.GetValue<string>() == "甲", "S10 保留 campaign");
    Check(config?["extra"]?.GetValue<int>() == 42, "S10 保留未知字段 extra");
    Check(config?["capture_hook"]?.GetValue<bool>() == false, "S10 保留 capture_hook 关闭状态");
    var originalLegacy = File.ReadAllBytes(legacy);
    using (File.Open(legacy, FileMode.Open, FileAccess.Read, FileShare.None))
        Check(!string.IsNullOrWhiteSpace(store.SyncLegacy("locked.exe")), "S10 旧配置独占时须报告同步失败");
    Check(File.ReadAllBytes(legacy).SequenceEqual(originalLegacy), "S10 旧配置独占后原文件字节不变");
    File.WriteAllText(legacy,"broken");
    Check(store.SyncLegacy("y.exe") is not null && File.ReadAllText(legacy) == "broken", "S10 无效配置不覆盖");
}
finally { folder.Delete(true); }
Check(TacticCatalog.IsStatusEffect(17) && TacticCatalog.RequiresDuration(17)
    && !TacticCatalog.HasEffectAmount(17), "B09 着火期间与效果量");
Check(TacticCatalog.RequiresDuration(5) && TacticCatalog.HasEffectAmount(5)
    && !TacticCatalog.RequiresDuration(1), "B09 属性与普通效果");
var undo = new RegionHistory();
var example = Region(7, 0);
for (int i = 0; i < 129; i++)
{
    undo.Remember([example]);
    example.Gold++;
}
Check(undo.Count == 128 && undo.Restore() && example.Gold == 128, "B08 撤销限制和单府恢复");
while (undo.Restore()) { }
Check(example.Gold == 1, "B08 最早记录已淘汰");
undo.Remember([example]);
undo.Clear();
Check(!undo.Restore(), "B08 换档清空历史");
var link = new ConnectionState();
var clock = DateTimeOffset.UnixEpoch;
link.Begin();
Check(link.Status("已连接直播间 1", clock) == "已连接，正在接收弹幕", "B02 连接");
Check(!link.Warn(true, clock.AddSeconds(70)) && link.Warn(true, clock.AddSeconds(71))
    && !link.Warn(true, clock.AddSeconds(72)), "B02 心跳限频");
Check(link.Heartbeat(clock) && !link.Heartbeat(clock) && link.Warn(true, clock.AddMinutes(2)), "B02 恢复");
link.LastError = "断网";
Check(link.Status("已断开", clock) == "连接失败：断网" && !link.Warn(true, clock.AddHours(1)), "B02 断开");

var reads = new RecordRefresh();
var firstRead = reads.Begin("A");
Check(!reads.ShouldPoll(true, true) && reads.Current(firstRead), "B03 禁止并行轮询");
reads.Invalidate();
Check(!reads.Current(firstRead) && !reads.CanModify("B", "甲"), "B03 切库使旧任务失效");
var nextRead = reads.Begin("B");
reads.Complete(firstRead, "甲");
Check(!reads.ShouldPoll(true, true) && !reads.CanModify("A", "甲"), "B03 迟到结果");
reads.Complete(nextRead, "乙");
Check(reads.CanModify("B", "乙") && !reads.CanModify("B", "甲")
    && !reads.ShouldPoll(false, true) && reads.ShouldPoll(true, true), "B03 写操作限定来源");
using (var locked = reads.TryReserve("B", "乙")!)
{
    Check(locked.Matches("B", "乙") && !locked.Matches("B", "甲") && !locked.Matches("A", "乙"),
        "B03 recheck current controls");
    Check(!reads.ShouldPoll(true, true) && reads.TryReserve("B", "乙") is null, "B03 block double confirmation");
    reads.Invalidate();
    var reloaded = reads.Begin("B");
    reads.Complete(reloaded, "乙");
    Check(!locked.Matches("B", "乙"), "B03 same name after reload must not reuse confirmation");
}
Check(reads.CanModify("B", "乙") && reads.ShouldPoll(true, true), "B03 release after cancellation");
var canceledEdit = reads.TryReserve("B", "乙")!;
canceledEdit.Dispose();
using (var nextEdit = reads.TryReserve("B", "乙")!)
{
    canceledEdit.Dispose();
    Check(nextEdit.Matches("B", "乙"), "B03 old release cannot unlock new edit");
}
var preview = new LatestRequest();
var stale = preview.Begin();
preview.Invalidate();
Check(!preview.Current(stale), "B04 导入使等待字体的旧请求失效");
var older = preview.Begin();
var newer = preview.Begin();
Check(preview.Current(newer) && !preview.Current(older), "B04 仅最后一次可显示");
var originalTrait = Enumerable.Repeat((byte)7, 65).ToArray();
var draft = new TraitDraft();
draft.Reset(originalTrait);
try { draft.Create(1, 512); throw new Exception("非法编号"); } catch (ArgumentOutOfRangeException) { }
try { draft.Create(3, 257); throw new Exception("越界"); } catch (ArgumentOutOfRangeException) { }
Check(!draft.Changed(originalTrait), "B05 无局部修改");
draft.Create(1, 257);
Check(draft.Changed(originalTrait) && draft.Buffer[1] == 7 && draft.Buffer[2] == 1
    && draft.Buffer[3] == 1 && draft.Buffer[63] == 0 && draft.Buffer[64] == 7
    && originalTrait.All(x => x == 7), "B05 精确范围和独立副本");
draft.Reset(originalTrait);
Check(!draft.Changed(originalTrait), "B05 还原");
var channel = new MapChannel(new Uri("http://127.0.0.1:9911/"));
Check(!channel.Accepts("http://127.0.0.1:9912/") && !channel.Accepts("https://127.0.0.1:9911/")
    && channel.Accepts("http://127.0.0.1:9911/map"), "B06 同源");
channel.Receive("MAP_SAVE_BEGIN");
Check(channel.Saving, "B06 保存开始");
channel.Stop();
channel.Receive("MAP_SAVE_BEGIN");
Check(!channel.Saving && !channel.Accepts("http://127.0.0.1:9911/"), "B06 旧视图失效");

// TC-01: ThemePreference 纯规则契约（ui-theme-redesign）
Check(Enum.GetValues<ThemeMode>().SequenceEqual([ThemeMode.System, ThemeMode.Light, ThemeMode.Dark])
    || (Enum.IsDefined(ThemeMode.System) && Enum.IsDefined(ThemeMode.Light) && Enum.IsDefined(ThemeMode.Dark)),
    "TC-01 ThemeMode 枚举定义");
Check(Enum.IsDefined(EffectiveTheme.Light) && Enum.IsDefined(EffectiveTheme.Dark),
    "TC-01 EffectiveTheme 枚举定义");
foreach (string? fallbackInput in new string?[] { null, "", "   ", "\t\r\n", "unknown", "auto", "sepia" })
    Check(ThemePreference.Parse(fallbackInput) == ThemeMode.System, $"TC-01 Parse 回退 System ({fallbackInput ?? "null"})");
Check(ThemePreference.Parse("system") == ThemeMode.System
    && ThemePreference.Parse("SYSTEM") == ThemeMode.System
    && ThemePreference.Parse("SyStEm") == ThemeMode.System, "TC-01 Parse system 大小写不敏感");
Check(ThemePreference.Parse("light") == ThemeMode.Light
    && ThemePreference.Parse("Light") == ThemeMode.Light
    && ThemePreference.Parse("LIGHT") == ThemeMode.Light, "TC-01 Parse light 大小写不敏感");
Check(ThemePreference.Parse("dark") == ThemeMode.Dark
    && ThemePreference.Parse("Dark") == ThemeMode.Dark
    && ThemePreference.Parse("DARK") == ThemeMode.Dark, "TC-01 Parse dark 大小写不敏感");
Check(ThemePreference.Serialize(ThemeMode.System) == "system"
    && ThemePreference.Serialize(ThemeMode.Light) == "light"
    && ThemePreference.Serialize(ThemeMode.Dark) == "dark", "TC-01 Serialize 规范小写");
Check(ThemePreference.Resolve(ThemeMode.System, true) == EffectiveTheme.Dark
    && ThemePreference.Resolve(ThemeMode.System, false) == EffectiveTheme.Light, "TC-01 Resolve 跟随系统");
Check(ThemePreference.Resolve(ThemeMode.Light, true) == EffectiveTheme.Light
    && ThemePreference.Resolve(ThemeMode.Light, false) == EffectiveTheme.Light, "TC-01 Resolve 显式浅色忽略系统");
Check(ThemePreference.Resolve(ThemeMode.Dark, true) == EffectiveTheme.Dark
    && ThemePreference.Resolve(ThemeMode.Dark, false) == EffectiveTheme.Dark, "TC-01 Resolve 显式深色忽略系统");
Check(ThemePreference.Next(ThemeMode.System) == ThemeMode.Dark
    && ThemePreference.Next(ThemeMode.Dark) == ThemeMode.Light
    && ThemePreference.Next(ThemeMode.Light) == ThemeMode.System, "TC-01 Next 循环顺序");
Check(ThemePreference.Label(ThemeMode.System) == "跟随系统"
    && ThemePreference.Label(ThemeMode.Light) == "暖昼宣纸"
    && ThemePreference.Label(ThemeMode.Dark) == "墨夜深色", "TC-01 Label 中文标签");

// TC-02: ShellSettings 主题持久化契约（ui-theme-redesign）
var themeFolder = Directory.CreateTempSubdirectory("kanhai-theme-settings-");
try
{
    var themeStore = new ShellSettings(themeFolder.FullName);
    string themeConfigPath = Path.Combine(themeFolder.FullName, "kanhai-config.json");
    Check(themeStore.ReadThemeMode() == ThemeMode.System, "TC-02 首次缺失配置返回 System");

    File.WriteAllText(themeConfigPath, """{"Root":"D:\\game","Exe":"game.exe","extra":{"id":7,"flag":true}}""");
    foreach (var mode in new[] { ThemeMode.Dark, ThemeMode.Light, ThemeMode.System })
    {
        themeStore.SaveThemeMode(mode);
        Check(themeStore.ReadThemeMode() == mode, $"TC-02 保存并回读 {mode}");
        var doc = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(themeConfigPath)) as System.Text.Json.Nodes.JsonObject;
        Check(doc?["ThemeMode"]?.GetValue<string>() == ThemePreference.Serialize(mode), $"TC-02 持久化规范值 {mode}");
        Check(doc?["Exe"]?.GetValue<string>() == "game.exe"
            && doc?["Root"]?.GetValue<string>() == "D:\\game"
            && doc?["extra"]?["id"]?.GetValue<int>() == 7
            && doc?["extra"]?["flag"]?.GetValue<bool>() == true, $"TC-02 保存 {mode} 保留未知字段与 Exe");
    }

    foreach (string invalidValueJson in new[]
    {
        """{"ThemeMode":123}""",
        """{"ThemeMode":true}""",
        """{"ThemeMode":{}}""",
        """{"ThemeMode":[]}""",
        """{"ThemeMode":null}""",
        """{"ThemeMode":"invalid"}"""
    })
    {
        File.WriteAllText(themeConfigPath, invalidValueJson);
        Check(themeStore.ReadThemeMode() == ThemeMode.System, $"TC-02 非法 ThemeMode 字段回退 System ({invalidValueJson})");
    }

    foreach (string badRoot in new[] { "null", "[]", "{broken" })
    {
        File.WriteAllText(themeConfigPath, badRoot);
        var originalBytes = File.ReadAllBytes(themeConfigPath);
        Check(themeStore.ReadThemeMode() == ThemeMode.System, $"TC-02 损坏根节点读取回退 System ({badRoot})");
        try
        {
            themeStore.SaveThemeMode(ThemeMode.Dark);
            throw new Exception($"TC-02 损坏根节点不应静默覆盖 ({badRoot})");
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
        {
            passed++;
        }
        Check(File.ReadAllBytes(themeConfigPath).SequenceEqual(originalBytes), $"TC-02 损坏根节点原文件字节不变 ({badRoot})");
    }
}
finally { themeFolder.Delete(true); }

Console.WriteLine($"PASS {passed} checks");
