using System.Text.RegularExpressions;
using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture.Correlators;

/// <summary>一条已识别的游戏日志（correlate.py LOG_PATTERNS）。</summary>
internal sealed record LogParseResult(string Kind, string Subject,
    IReadOnlyDictionary<string, string> Groups, string Text);

/// <summary>
/// 日志派生：把 game_logs 的 “压制了X / 战死 / 遭到处决 / 势力灭亡 / 自称 / 继位” 等文本
/// 解析成城市归属变化、君主更替、势力称号与死亡事件；死亡归因（处决方/阵斩）优先取日志，
/// 其次取 30 秒内的单挑记录，都没有则记为自然死亡。
/// 对照 correlate.py:19-70,553-680 与 correlate_deaths:292-406。
/// </summary>
internal sealed partial class GameLogDeriver : ICaptureDeriver
{
    public string Name => "日志派生（归属/死亡/君主/称号）";

    private static readonly Regex StyleCode = new(@"\^[0-9A-Fa-f]{2}", RegexOptions.Compiled);
    private const string Final = "[。！!]?";

    // 顺序必须与 correlate.py LOG_PATTERNS 一致：先匹配者生效。
    private static readonly (string Kind, Regex Pattern)[] Patterns =
    [
        ("siege", new(@"^(?<force>.+?)军?的(?<leader>.+?)队压制了(?<city>.+?)" + Final + "$", RegexOptions.Compiled)),
        ("death_in_battle", new(@"^(?<force>.+?)军?的(?<leader>.+?)战死" + Final + "$", RegexOptions.Compiled)),
        ("executed", new(@"^(?<force>.+?)军?的(?<leader>.+?)遭到处决" + Final + "$", RegexOptions.Compiled)),
        ("death_simple", new(@"^(?<leader>.+?)战死" + Final + "$", RegexOptions.Compiled)),
        ("force_destroyed", new(@"^(?<force>.+?)军?灭亡了" + Final + "$", RegexOptions.Compiled)),
        ("force_founded", new(@"^(?<leader>.+?)自立为帝[，,]定国号为(?<country>.+?)" + Final + "$", RegexOptions.Compiled)),
        ("force_declared", new(@"^(?<force>.+?)[ 　]*自称为(?<title>.+?)" + Final + "$", RegexOptions.Compiled)),
        ("territory", new(@"^(?<force>.+?)军?获得了(?<area>.+?)的地利" + Final + "$", RegexOptions.Compiled)),
        ("succession", new(@"^(?<leader>.+?)[ 　]*就任成为(?<force>.+?)军的君主" + Final + "$", RegexOptions.Compiled)),
        ("succession", new(@"^(?<force>.+?)军的新君主是(?<leader>.+?)" + Final + "$", RegexOptions.Compiled)),
        ("succession", new(@"^(?<force>.+?)军由(?<leader>.+?)继承" + Final + "$", RegexOptions.Compiled)),
        ("executed", new(@"^(?<leader>.+?)在(?<place>.+?)遭到处决而死亡" + Final + "$", RegexOptions.Compiled)),
        ("death_plain", new(@"^(?<leader>.+?)(?:病死|病逝|死亡)" + Final + "$", RegexOptions.Compiled)),
        ("capture_gift", new(@"^(?<captor>.+?)获得了俘虏(?<target>.+?)的(?<item>.+?)" + Final + "$", RegexOptions.Compiled)),
    ];

    public static LogParseResult? Parse(string raw)
    {
        if (SiegeLogAttribution.IsArrival(raw)) return null;
        string text = StyleCode.Replace(raw ?? "", "").Trim();
        if (text.Length == 0) return null;
        foreach (var (kind, pattern) in Patterns)
        {
            var match = pattern.Match(text);
            if (!match.Success) continue;
            var groups = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string group in pattern.GetGroupNames())
                if (!int.TryParse(group, out _)) groups[group] = match.Groups[group].Value;
            string subject = LogSubject(groups);
            return new LogParseResult(kind, subject, groups, text);
        }
        return null;
    }

    private static string LogSubject(Dictionary<string, string> groups)
    {
        string subject = groups.GetValueOrDefault("leader") ?? "";
        if (subject.Length == 0) subject = groups.GetValueOrDefault("city") ?? "";
        if (subject.Length == 0) subject = groups.GetValueOrDefault("area") ?? "";
        if (subject.Length == 0) subject = groups.GetValueOrDefault("title") ?? "";
        if (subject.Length == 0) subject = groups.GetValueOrDefault("target") ?? "";
        return subject;
    }

    /// <summary>“被^05X军^00处决”类日志里的处决方势力名（correlate.py:275-289）。</summary>
    internal static string KillerForceFromLog(string firstText, string secondText, params string[] excludeNames)
    {
        foreach (string text in new[] { secondText, firstText })
        {
            foreach (string line in (text ?? "").Split('\n'))
            {
                if (SiegeLogAttribution.IsArrival(line)) continue;
                if (!(line.Contains("处决") || line.Contains("斩") || line.Contains("讨取"))) continue;
                var name = KillerName(line, excludeNames);
                if (name.Length > 0) return name;
            }
        }
        return "";
    }

    private static string KillerName(string line, string[] excludeNames)
    {
        foreach (string part in line.Split("^05").Skip(1))
        {
            string name = part.Split("^00")[0];
            foreach (string suffix in new[] { "军", "势力" })
                if (name.EndsWith(suffix, StringComparison.Ordinal))
                    name = name[..^suffix.Length];
            name = name.Trim();
            if (name.Length > 0 && !excludeNames.Contains(name)) return name;
        }
        return "";
    }

    public DerivationResult Derive(DerivationContext context)
    {
        var events = new List<DerivedEvent>();
        var notes = new List<string>();
        var warnings = new List<string>();
        var cityNames = EvidenceLookup.CityNames(context);
        var personNames = EvidenceLookup.PersonNames(context);
        var personIdsByName = EvidenceLookup.PersonIdsByName(context);
        var forceIdsByName = EvidenceLookup.ForceIdsByName(context);

        // —— 城陷“压制了X”日志 → city_owner_changed（correlate.py:251-271）——
        var parsedLogs = new List<(GameLogEvidence Log, LogParseResult Parsed)>();
        foreach (var log in context.GameLogs.OrderBy(x => x.Id))
        {
            var parsed = Parse(log.FirstText);
            if (parsed is null) continue;
            parsedLogs.Add((log, parsed));
        }
        RegisterCountries(context, parsedLogs, personIdsByName, forceIdsByName);
        int ownerChanges = AddOwnerChanges(context, parsedLogs, cityNames, forceIdsByName, events);
        var (successions, titles) = AddForceChanges(context, parsedLogs, personIdsByName, events);
        var (pendingDeaths, deaths) = AddStatusDeaths(context, personNames, forceIdsByName, personIdsByName, events);
        int logDeaths = AddLogDeaths(context, parsedLogs, personIdsByName, pendingDeaths, events);

        notes.Add($"日志派生：{parsedLogs.Count} 条可识别日志；归属变化 {ownerChanges}；君主更替 {successions}；" +
                  $"称号 {titles}；状态死亡 {deaths}；日志死亡 {logDeaths}");
        if (context.GameLogs.Count == 0) notes.Add("日志派生降级：本批无 game_logs，跳过归属/死亡/君主派生");
        return new DerivationResult(events, notes, warnings);
    }

    private static void RegisterCountries(DerivationContext context, List<(GameLogEvidence Log, LogParseResult Parsed)> parsedLogs,
        Dictionary<string, IReadOnlyList<int>> personIdsByName, Dictionary<string, int> forceIdsByName)
    {
        // 国号日志后的同一批游戏日志已改用“蔡的…”而非“熊旅军的…”。
        // 先建本批别名，随后将国号持久写入 forces，超过日志回看窗口仍可关联。
        foreach (var (_, parsed) in parsedLogs.Where(x => x.Parsed.Kind == "force_founded"))
        {
            string leader = parsed.Groups.GetValueOrDefault("leader", "");
            string country = parsed.Groups.GetValueOrDefault("country", "").Trim();
            int? foundedForce = ResolveForceByFounder(context, leader, personIdsByName);
            if (foundedForce is not null && country.Length > 0)
                forceIdsByName.TryAdd(country, foundedForce.Value);
        }
    }

    private static int AddOwnerChanges(DerivationContext context, List<(GameLogEvidence Log, LogParseResult Parsed)> parsedLogs,
        Dictionary<int, string> cityNames, Dictionary<string, int> forceIdsByName, List<DerivedEvent> events)
    {
        var cityIdsByName = new Dictionary<string, int>();
        foreach (var (cityId, name) in cityNames)
            cityIdsByName.TryAdd(name, cityId);

        int ownerChanges = 0;
        var previousOwner = context.PreviousCitySnapshots.GroupBy(x => x.CityId)
            .ToDictionary(g => g.Key, g => (int?)g.Last().ForceId);
        foreach (var fall in context.CityOwnerEvents.OrderBy(x => x.ObservedAt))
            previousOwner[fall.CityId] = fall.NewForceId;
        foreach (var (log, parsed) in parsedLogs.Where(x => x.Parsed.Kind == "siege"))
        {
            if (!parsed.Groups.TryGetValue("city", out string? cityName) ||
                !cityIdsByName.TryGetValue(cityName, out int cityId)) continue;
            string forceName = parsed.Groups.GetValueOrDefault("force", "").Replace("势力", "").Trim();
            int? forceId = forceIdsByName.TryGetValue(forceName, out int found) ? found : null;
            if (forceId is null) continue;
            if (context.CityOwnerEvents.Any(x => x.SessionId == log.SessionId &&
                x.CityId == cityId && x.NewForceId == forceId &&
                Math.Abs((x.ObservedAt - log.ObservedAt).TotalSeconds) <= 3)) continue;
            int? oldForce = previousOwner.TryGetValue(cityId, out int? old) ? old : null;
            events.Add(new DerivedEvent(DerivedEventKind.CityOwnerChanged)
            {
                CityId = cityId,
                OldForceId = oldForce,
                NewForceId = forceId,
                ObservedAt = log.ObservedAt,
                SessionId = log.SessionId,
                Certainty = "event_hook",
                SourceKey = $"logowner:{context.CampaignId}:{log.Id}",
                DetailsJson = "{}",
                SourceLogId = log.Id,
            });
            previousOwner[cityId] = forceId;
            ownerChanges++;
        }
        return ownerChanges;
    }

    private static (int Successions, int Titles) AddForceChanges(DerivationContext context,
        List<(GameLogEvidence Log, LogParseResult Parsed)> parsedLogs,
        Dictionary<string, IReadOnlyList<int>> personIdsByName, List<DerivedEvent> events)
    {
        // —— 继位/称号（correlate.py:616-647）——
        int successions = 0, titles = 0;
        var existingForceById = context.Forces.GroupBy(x => x.ForceId)
            .ToDictionary(g => g.Key, g => g.Last());
        foreach (var (log, parsed) in parsedLogs)
        {
            switch (parsed.Kind)
            {
                case "succession":
                    if (AddSuccession(context, log, parsed, personIdsByName, existingForceById, events)) successions++;
                    break;
                case "force_declared":
                    if (AddTitle(context, log, parsed, events)) titles++;
                    break;
                case "force_founded":
                    if (AddCountry(context, log, parsed, personIdsByName, events)) titles++;
                    break;
            }
        }
        return (successions, titles);
    }

    private static bool AddSuccession(DerivationContext context, GameLogEvidence log, LogParseResult parsed,
        Dictionary<string, IReadOnlyList<int>> personIdsByName, Dictionary<int, ForceRecord> existingForceById,
        List<DerivedEvent> events)
    {
        string forceName = parsed.Groups.GetValueOrDefault("force", "");
        string leaderName = parsed.Groups.GetValueOrDefault("leader", "");
        int? forceId = ResolveForceByName(context, forceName);
        int? personId = ResolvePersonByName(personIdsByName, leaderName);
        if (forceId is null || personId is null) return false;
        existingForceById.TryGetValue(forceId.Value, out var force);
        int? oldRuler = force?.RulerId;
        if (oldRuler == personId) return false;
        events.Add(new DerivedEvent(DerivedEventKind.ForceRulerChange, DerivedAction.Upsert)
        {
            ForceId = forceId,
            RulerId = personId,
            RulerName = leaderName,
            OldRulerId = oldRuler,
            OldRulerName = force?.RulerName,
            ObservedAt = context.Now,
            SourceKey = $"log:{context.CampaignId}:{log.Id}",
            SourceLogId = log.Id,
        });
        return true;
    }

    private static bool AddTitle(DerivationContext context, GameLogEvidence log, LogParseResult parsed,
        List<DerivedEvent> events)
    {
        string forceName = parsed.Groups.GetValueOrDefault("force", "");
        string title = parsed.Groups.GetValueOrDefault("title", "").Trim();
        int? forceId = ResolveForceByName(context, forceName);
        if (forceId is null || title.Length == 0) return false;
        // 已立国的势力不得被仍在最近 400 条里的旧“自称为王”日志降回旧称号。
        if (context.Forces.Any(x => x.ForceId == forceId &&
            !string.IsNullOrWhiteSpace(x.CountryName))) return false;
        events.Add(new DerivedEvent(DerivedEventKind.ForceTitle, DerivedAction.Upsert)
        {
            ForceId = forceId,
            TitleName = title,
            ObservedAt = context.Now,
            SourceLogId = log.Id,
        });
        return true;
    }

    private static bool AddCountry(DerivationContext context, GameLogEvidence log, LogParseResult parsed,
        Dictionary<string, IReadOnlyList<int>> personIdsByName, List<DerivedEvent> events)
    {
        string leader = parsed.Groups.GetValueOrDefault("leader", "");
        string country = parsed.Groups.GetValueOrDefault("country", "").Trim();
        int? forceId = ResolveForceByFounder(context, leader, personIdsByName);
        if (forceId is null || country.Length == 0) return false;
        var existing = context.Forces.FirstOrDefault(x => x.ForceId == forceId);
        if (existing?.Title == "皇帝" && existing.CountryName == country) return false;
        events.Add(new DerivedEvent(DerivedEventKind.ForceTitle, DerivedAction.Upsert)
        {
            ForceId = forceId,
            TitleName = "皇帝",
            CountryName = country,
            ObservedAt = log.ObservedAt,
            SourceLogId = log.Id,
        });
        return true;
    }

    private static int? ResolvePersonByName(Dictionary<string, IReadOnlyList<int>> personIdsByName, string name)
    {
        if (string.IsNullOrEmpty(name) || !personIdsByName.TryGetValue(name, out var ids)) return null;
        var valid = ids.Where(EvidenceLookup.IsValidPersonId).Distinct().ToList();
        return valid.Count == 1 ? valid[0] : null;
    }

    private static int? ResolveForceByFounder(DerivationContext context, string leader,
        Dictionary<string, IReadOnlyList<int>> personIdsByName)
    {
        int? personId = ResolvePersonByName(personIdsByName, leader);
        var candidates = context.Forces
            .Where(x => x.RulerName == leader || (personId is not null && x.RulerId == personId))
            .Select(x => x.ForceId)
            .Concat(context.ForceRoster
                .Where(x => x.RulerName == leader || (personId is not null && x.RulerId == personId))
                .Select(x => x.ForceId))
            .Distinct().ToList();
        if (candidates.Count == 0)
        {
            int? byName = ResolveForceByName(context, leader);
            if (byName is not null) candidates.Add(byName.Value);
        }
        return candidates.Count == 1 ? candidates[0] : null;
    }

    /// <summary>forces.name 精确或前缀匹配（correlate.py:_force_by_name 的 LIKE name||'%'）。</summary>
    private static int? ResolveForceByName(DerivationContext context, string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) return null;
        var exact = context.Forces.FirstOrDefault(x => x.Name == name ||
            x.Name.Replace("势力", "").Trim() == name ||
            (x.Destroyed != true && x.CountryName == name));
        if (exact is not null) return exact.ForceId;
        var prefix = context.Forces.OrderBy(x => x.ForceId)
            .FirstOrDefault(x => x.Name.StartsWith(name, StringComparison.Ordinal) ||
                                 x.Name.Replace("势力", "").Trim().StartsWith(name, StringComparison.Ordinal));
        return prefix?.ForceId;
    }
}

