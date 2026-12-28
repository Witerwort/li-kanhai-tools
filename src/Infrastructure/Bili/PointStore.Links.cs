using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools;

internal sealed partial class PointStore
{
    private const string LinkSchema = """
        CREATE TABLE account_links(main TEXT PRIMARY KEY,secondary TEXT NOT NULL UNIQUE,CHECK(main<>secondary));
        PRAGMA user_version=4;
        """;

    private static bool HasLinks(SqliteConnection db) => db.ScalarLong("PRAGMA user_version") >= 4;

    // Resolve inside the caller's transaction. Gift deduplication and raw currency remain
    // attached to the incoming platform identity, only the resulting credit is shared.
    private static string OwnerKey(SqliteConnection db, string uid)
    {
        if (!HasLinks(db)) return uid;
        using var row = Query(db, "SELECT main FROM account_links WHERE secondary=?", uid);
        return row.ReadRow() ? row.ColumnText(0) : uid;
    }

    private static void CheckSelection(SqliteConnection db, Viewer viewer, PointAccount? expected, bool officer)
    {
        if (IsBlocked(db, viewer.Key))
            throw new InvalidOperationException("该账号已在积分黑名单中。");
        if (expected == null) return;
        var latest = Accounts(db).SingleOrDefault(row => row.Viewer.Key == viewer.Key);
        if (latest == null || latest.Viewer != expected.Viewer || latest.Partner != expected.Partner ||
            latest.IsSecondary != expected.IsSecondary || officer && (latest.BindingSource != expected.BindingSource ||
            latest.Officer != expected.Officer))
            throw new InvalidOperationException("水友、关联或绑定已变化，请刷新名单再操作。");
    }

    private static Viewer ReadViewer(string key, string nick)
    {
        var parts = key.Split('/');
        if (parts.Length != 2 || new Viewer(parts[0], parts[1], nick) is not { Identified: true } viewer)
            throw new InvalidOperationException("积分账号数据损坏。");
        return viewer;
    }

    private static IReadOnlyList<PointAccount> Accounts(SqliteConnection db)
    {
        long version = db.ScalarLong("PRAGMA user_version");
        string remainders = version >= 2
            ? "gift_remainders" : "(SELECT NULL AS uid,0 AS amount WHERE 0)";
        string links = version >= 4
            ? "account_links" : "(SELECT NULL AS main,NULL AS secondary WHERE 0)";
        string activeActor = version == 5 ? "a.actor" : "0";
        string activeJoin = version == 5
            ? "LEFT JOIN permanent_progress a ON b.manual=2 AND a.uid=b.uid AND a.source=b.source"
            : "";
        string visibleScope = HasBlockedUsers(db) ? "WHERE u.uid NOT IN (SELECT uid FROM blocked_users)" : "";
        using var q = db.Prepare($"""
            WITH totals AS (
                SELECT uid,sum(delta) AS balance,max(id) AS last_id,max(pending) AS pending FROM ledger GROUP BY uid
            )
            SELECT u.uid,u.nick,coalesce(t.balance,0),b.name,b.officer,b.manual,b.remainder,coalesce(r.amount,0),
                b.cursor,p.uid,p.nick,l.secondary=u.uid,b.source,t.last_id,t.pending,{activeActor}
            FROM users u LEFT JOIN {remainders} r ON r.uid=u.uid
            LEFT JOIN {links} l ON l.main=u.uid OR l.secondary=u.uid
            LEFT JOIN users p ON p.uid=CASE WHEN l.main=u.uid THEN l.secondary ELSE l.main END
            LEFT JOIN totals t ON t.uid=coalesce(l.main,u.uid)
            LEFT JOIN bindings b ON b.uid=coalesce(l.main,u.uid)
            {activeJoin}
            {visibleScope}
            ORDER BY 3 DESC,u.nick,u.uid
            """);
        List<PointAccount> result = [];
        while (q.ReadRow())
        {
            var viewer = ReadViewer(q.ColumnText(0), q.ColumnText(1));
            Viewer? partner = q.ColumnText(9) == "" ? null : ReadViewer(q.ColumnText(9), q.ColumnText(10));
            string mode = q.ColumnInt64(5) switch
            {
                2 when q.ColumnInt64(8) < 0 => "长期暂停",
                2 => "长期",
                1 => "手动",
                _ => "自动"
            };
            bool bound = q.ColumnInt64(4) > 0;
            long actor = q.ColumnInt64(15);
            string current = actor > 0 && q.ColumnInt64(8) >= 0 ? $" · 本局 #{actor}" : "";
            string officer = bound ? $"{mode} · {q.ColumnText(3)} #{q.ColumnInt64(4)}{current} · 余 {q.ColumnInt64(6)} 兵" : "未绑定";
            result.Add(new(viewer, q.ColumnInt64(2), officer, q.ColumnInt64(7), partner, q.ColumnInt64(11) == 1)
            {
                Bound = bound, BindingSource = q.ColumnText(12), LastEntry = q.ColumnInt64(13), Pending = q.ColumnInt64(14) != 0
            });
        }
        return result;
    }

    public PointLink PreviewLink(Viewer selected, Viewer other) => Preview(selected, other, 0);
    public PointLink PreviewUnlink(Viewer selected, long share = 0) => Preview(selected, null, share);

    private PointLink Preview(Viewer selected, Viewer? other, long share)
    {
        if (!Exists()) throw new InvalidOperationException("请先保存积分规则。");
        using var db = new SqliteConnection(FilePath, true);
        db.Exec("PRAGMA busy_timeout=1000; BEGIN");
        _ = Rules(db);
        return Plan(db, selected, other, share);
    }

    private static PointLink Plan(SqliteConnection db, Viewer selected, Viewer? other, long share)
    {
        if (db.ScalarLong("PRAGMA user_version") == 1)
            throw new InvalidOperationException("请先保存一次积分规则，再使用账号关联。");
        var accounts = Accounts(db);
        PointAccount Find(Viewer viewer) => accounts.SingleOrDefault(a => a.Viewer == viewer)
            ?? throw new InvalidOperationException("账号未登记或昵称变化，请刷新名单后重新选择。");
        var first = Find(selected);
        bool unlink = other == null;
        var second = Find(other ?? first.Partner ?? throw new InvalidOperationException("该账号尚未关联。"));
        if (first.Viewer.Platform == second.Viewer.Platform)
            throw new InvalidOperationException("请各选一个 B站和抖音账号。");
        if (first.Pending || second.Pending)
            throw new InvalidOperationException("有积分预留待结算，暂时不能更改关联。");
        if (unlink)
        {
            if (first.Partner != second.Viewer || second.Partner != first.Viewer ||
                first.IsSecondary == second.IsSecondary || first.Balance != second.Balance)
                throw new InvalidOperationException("关联信息不一致，未更改。");
            if (share < 0 || share > first.Balance)
                throw new InvalidOperationException($"副账号分得积分应为 0 至 {first.Balance} 的整数。");
            return first.IsSecondary ? new(second, first, first.Balance, share, true)
                : new(first, second, first.Balance, share, true);
        }
        if (first.Partner != null || second.Partner != null)
            throw new InvalidOperationException("已有账号关联，请先解除原关联。");
        if (first.Bound && second.Bound)
            throw new InvalidOperationException("两个账号都已绑定武将，请先核对并解除其中一个武将绑定。");
        if (first.Balance < 0 || second.Balance < 0 || first.Balance > long.MaxValue - second.Balance)
            throw new InvalidOperationException("账号余额异常或合并后超出范围。");
        long total = first.Balance + second.Balance;
        return second.Bound ? new(second, first, total, 0, false) : new(first, second, total, 0, false);
    }

    // A preview never holds a lock while the dialog is visible. Reconstruct it under
    // BEGIN IMMEDIATE so another instance cannot race a link, a hold or a binding.
    private static void Verify(SqliteConnection db, PointLink plan, bool unlink)
    {
        if (plan.Unlinking != unlink ||
            plan != Plan(db, plan.Main.Viewer, unlink ? null : plan.Secondary.Viewer, plan.Share))
            throw new InvalidOperationException("账号、余额或绑定已变化，请刷新名单重新确认。");
    }

    public void Link(PointLink plan) => Write(db =>
    {
        Verify(db, plan, false);
        long version = db.ScalarLong("PRAGMA user_version");
        if (version == 2) db.Exec(PermanentSchema);
        if (version < 4) db.Exec(LinkSchema);
        string main = plan.Main.Viewer.Key, secondary = plan.Secondary.Viewer.Key;
        Post(db, secondary, -plan.Secondary.Balance, "关联 · 转至主账号");
        Post(db, main, plan.Secondary.Balance, "关联 · 收到副账号余额");
        // Preserve an already confirmed automatic pairing even if either nickname changes.
        Run(db, "UPDATE bindings SET manual=1 WHERE uid=? AND manual=0", main);
        Run(db, "INSERT INTO account_links(main,secondary) VALUES(?,?)", main, secondary);
        if (Funds(db, main) != plan.Total || Funds(db, secondary) != plan.Total)
            throw new InvalidOperationException("合并后余额核对失败。");
        return true;
    });

    public void Unlink(PointLink plan) => Write(db =>
    {
        Verify(db, plan, true);
        string main = plan.Main.Viewer.Key, secondary = plan.Secondary.Viewer.Key;
        Run(db, "DELETE FROM account_links WHERE main=? AND secondary=?", main, secondary);
        Run(db, "INSERT OR IGNORE INTO exclusions VALUES(?)", secondary);
        // A pairing acquired while linked must survive a same-name secondary rejoining the roster.
        Run(db, "UPDATE bindings SET manual=1 WHERE uid=? AND manual=0", main);
        Post(db, main, -plan.Share, "解除关联 · 分给副账号");
        Post(db, secondary, plan.Share, "解除关联 · 分得余额");
        if (Funds(db, main) != plan.Total - plan.Share || Funds(db, secondary) != plan.Share)
            throw new InvalidOperationException("解除关联后余额核对失败。");
        return true;
    });
}
