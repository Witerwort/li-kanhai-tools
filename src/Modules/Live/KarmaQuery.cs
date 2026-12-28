namespace LiKanhaiTools;

internal sealed record KarmaRow(string 主将, string 主将势力, string 对方, string 对方势力, string 详情, string 状态, string 时间,
    int A, int B, bool Like, bool CanLock, bool Original = false, bool? ScoreLike = null, bool OneWay = false)
{
    public bool Matches(string term) => 主将.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        对方.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        int.TryParse(term, out int id) && id > 0 && (A == id || B == id);
}

internal static class KarmaQuery
{
    internal static string Summary(KarmaEngine g)
    {
        int like = g.Pairs.Values.Count(x => x.Active);
        int oneWay = g.LegionFollows.Values.Count(x => x.Active);
        int hate = g.Hatreds.Values.Count(x => x.Active);
        int revenge = g.Hatreds.Values.Sum(x => x.Revenge);
        var parts = new List<string>();
        if (like > 0) parts.Add($"亲爱 {like} 对");
        if (oneWay > 0) parts.Add($"单向亲爱 {oneWay} 条");
        if (hate > 0) parts.Add($"厌恶 {hate} 条");
        if (revenge > 0) parts.Add($"复仇 {revenge} 次");
        return string.Join("　", parts);
    }

    internal static string Details(KarmaEngine game, KarmaRow row)
    {
        string Label(string name, int id) => game.People.Values.Any(x => x.Name == name && x.Id != id)
            ? $"{name}({id:D4})" : name;
        return $"{Label(row.主将, row.A)}（{row.主将势力}） → {Label(row.对方, row.B)}（{row.对方势力}）" +
            $"　{row.详情}　{row.状态}　{row.时间}";
    }

    internal static string When(int month) => month < 0 ? "—" : $"{month / 12}年{month % 12 + 1}月";

    // 旧记录未区分自然消退的类型。无法确定归属时只报实际变动，不推断成亲爱或仇恨。
    private static bool? Kind(KarmaEntry e) => e.Like ?? e.Reason.Split(" · ")[0] switch
    {
        "直接配合" or "共同助攻" or "反目" => true,
        "被击破" or "被助攻" or "好友连带" or "好友代偿" or "冰释前嫌" or "击破减仇" or "助攻减仇" => false,
        _ => null
    };

    private static string Change(KarmaEntry e, bool history = false)
    {
        if (!string.IsNullOrEmpty(e.Award)) return e.Award;
        int delta = e.After - e.Before;
        if (delta == 0) return e.Reason;
        if (e.Reason is "收复故城 · 统率" or "故国雪恨 · 武力" or "大仇得报 · 智力")
            return $"{e.Reason[^2..]} +{delta} · {e.Before} → {e.After}";
        string label = Kind(e) switch { true => "亲爱值", false => "仇恨值", null => "分值" };
        string value = history ? e.After > 0 ? $" → {e.After}" : "" : $" · 当前 {e.After}";
        return $"{label} {(delta > 0 ? "+" : "−")}{Math.Abs(delta)}{value}";
    }

    internal static IReadOnlyList<KarmaRow> Rows(KarmaEngine g, string page)
    {
        string Name(int id) => g.People.GetValueOrDefault(id)?.Name is { Length: > 0 } name ? name : "—";
        string Force(int id) => g.People.GetValueOrDefault(id) is { Force: > 0, Missing: false } p
            ? string.IsNullOrWhiteSpace(p.ForceName) ? $"势力{p.Force}" : p.ForceName : "—";
        KarmaRow Row(int a, int b, string detail, string status, int month, bool like, bool canLock, bool original = false, bool? scoreLike = null) =>
            new(Name(a), Force(a), Name(b), Force(b), detail, status, When(month), a, b, like, canLock, original, scoreLike);
        if (page == "关系动态")
            return g.History.AsEnumerable().Reverse().Select(e => Row(e.A, e.B,
                e.Award == null && e.Before == e.After ? e.After > 0 ? $"当时 {e.After}" : "—" : e.Reason,
                Change(e, true), e.Month, Kind(e) == true, false, scoreLike: e.Before != e.After ? Kind(e) : null) with
                {
                    主将 = e.PreviousA ?? Name(e.A), 主将势力 = e.PreviousA == null ? Force(e.A) : "—",
                    对方 = e.PreviousB ?? Name(e.B), 对方势力 = e.PreviousB == null ? Force(e.B) : "—"
                }).ToArray();

        // 同一对武将可同时有双向情义与两个方向的仇恨。新起点以前的历史不参与当前榜单。
        var latest = new Dictionary<(bool, int, int), KarmaEntry>();
        foreach (var e in g.History.AsEnumerable().Reverse())
        {
            if (e.Key == "分界") break;
            if (e.PreviousA == null && e.PreviousB == null && e.After != e.Before && Kind(e) is bool like)
                latest.TryAdd((like, e.A, e.B), e);
        }

        var rows = new List<KarmaRow>();
        void Add(KarmaLink link, string rank, List<string> details)
        {
            bool oneWay = link is KarmaFollow;
            bool like = link is KarmaPair || oneWay;
            int a = link.A, b = link.B;
            string label = like ? "亲爱" : "仇恨";
            bool present = g.Present(link);
            string source = !present ? "武将暂缺" : link.Active ? (link.Locked ? "锁定" : "动态") + (like ? "亲爱" : "厌恶")
                : link.Reason;
            if (present && !link.Active && !link.Conflict)
            {
                if (like && (g.People[a].Likes.Contains(b) || !oneWay && g.People[b].Likes.Contains(a))) source = "原有亲爱";
                if (!like && g.People[a].Dislikes.Contains(b)) source = "原有厌恶";
            }
            if (source.Length > 0) details.Add(source);
            if (rank.Length > 0) details.Insert(0, rank);
            var last = latest.GetValueOrDefault((like, a, b));
            if (link.Value == 0 && details.Count == 0 && last == null) return;
            if (!like && link.Value == 0 && last == null && !link.Active && !link.Conflict) return;
            bool changed = last != null && last.After == link.Value;
            if (changed && last!.Reason is "在野入仕" or "升任太守" or "攻城论功" or "灭国论功" or "同袍共患难" or "单挑代友" or "抓捕代友" or "代友复仇" or "战友连带" or "失城" or "灭国" or "自立为帝" or "部下自立" or "亲友被杀" or "战友被杀" or "亲友被俘" or "亲友单挑落败" or "败军归途 · 灭国方君主" or "败军归途 · 攻城主将") details.Add(last.Reason);
            string status = changed ? Change(last!)
                : link.Value > 0 ? $"{label}值 {link.Value}" : "仅记录";
            rows.Add(Row(a, b, details.Count == 0 ? "—" : string.Join(" · ", details), status,
                changed ? last!.Month : link.LastMonth, like, present && link.Active && !g.Restored,
                scoreLike: changed || link.Value > 0 ? like : null) with { OneWay = oneWay });
        }

        if (page != "宿敌榜")
            foreach (var p in g.Pairs.Values.OrderByDescending(x => x.Bond).ThenBy(x => x.A).ThenBy(x => x.B))
            {
                string rank = p.Bond switch
                {
                    < 10 => "", < 25 => "战友", < 40 => "同袍", < 60 => "挚友",
                    < 80 => "袍泽", < 100 => "生死之交", _ => "刎颈之交"
                };
                var details = new List<string>();
                if (p.Direct > 0) details.Add($"主将击破 {p.Direct}");
                if (p.Reverse > 0) details.Add($"对方击破 {p.Reverse}");
                if (p.Shared > 0) details.Add($"共同助攻 {p.Shared}");
                Add(p, rank, details);
            }
        if (page == "人物恩怨")
            foreach (var follow in g.LegionFollows.Values.OrderBy(x => x.A).ThenBy(x => x.B))
                Add(follow, "军团分家 · 单向亲爱", []);
        if (page != "搭档榜")
            foreach (var h in g.Hatreds.Values.OrderByDescending(x => x.Score).ThenBy(x => x.A).ThenBy(x => x.B))
            {
                string rank = h.Score switch
                {
                    < 15 => "", < 30 => "结怨", < 45 => "仇视", < 60 => "仇敌",
                    < 80 => "宿敌", < 100 => "死敌", _ => "不共戴天"
                };
                var details = new List<string>();
                if (h.DuelLosses > 0) details.Add($"单挑落败 {h.DuelLosses}");
                if (h.Captures > 0) details.Add($"被俘 {h.Captures}");
                if (h.Wins > 0) details.Add($"{h.Wins} 胜");
                if (h.Losses > 0) details.Add($"{h.Losses} 负");
                if (h.Helps > 0) details.Add($"助攻 {h.Helps}");
                if (h.Against > 0) details.Add($"被助攻 {h.Against}");
                if (h.MissingAssists) details.Add("助攻资料不全");
                if (h.Revenge > 0) details.Add($"雪恨 {h.Revenge}");
                if (h.AidRevenge > 0) details.Add($"协助 {h.AidRevenge}");
                Add(h, rank, details);
            }
        if (page == "人物恩怨")
        {
            foreach (var p in g.People.Values.Where(p => !p.Missing))
                foreach (bool like in new[] { true, false })
                    foreach (int id in (like ? p.Likes : p.Dislikes).Where(id => id > 0))
                    {
                        long key = like ? ((long)Math.Min(p.Id, id) << 32) | (uint)Math.Max(p.Id, id)
                            : ((long)p.Id << 32) | (uint)id;
                        if (like ? g.Pairs.GetValueOrDefault(key)?.Active == true ||
                            g.LegionFollows.GetValueOrDefault(((long)p.Id << 32) | (uint)id)?.Active == true : g.Hatreds.GetValueOrDefault(key)?.Active == true)
                            continue;
                        rows.Add(Row(p.Id, id, like ? "原有亲爱" : "原有厌恶", "受保护", -1, like, false, true));
                    }
        }
        return rows;
    }
}
