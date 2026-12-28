using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools;

internal sealed partial class PointStore : IQuizLedger
{
    // Extension tables are lazy. Opening this feature does not rewrite an old ledger.
    private const string QuizSchema = """
        CREATE TABLE IF NOT EXISTS quiz_rounds(id TEXT PRIMARY KEY NOT NULL);
        CREATE TABLE IF NOT EXISTS quiz_awards(round TEXT NOT NULL, uid TEXT NOT NULL,
            viewer TEXT NOT NULL, name TEXT NOT NULL, points INTEGER NOT NULL, PRIMARY KEY(round, uid));
        CREATE TABLE IF NOT EXISTS quiz_purchases(id TEXT PRIMARY KEY NOT NULL, hold INTEGER NOT NULL UNIQUE,
            cost INTEGER NOT NULL, finished INTEGER NOT NULL DEFAULT 0, outcome INTEGER);
        """;

    private static bool HasUnfinishedQuizPurchase(SqliteConnection db, string uid) =>
        Scalar(db, "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='quiz_purchases'") > 0 &&
        Scalar(db, """
            SELECT count(*) FROM quiz_purchases JOIN ledger ON hold=ledger.id
            WHERE uid=? AND finished=0
            """, uid) > 0;

    public string QuizOwner(Viewer viewer)
    {
        string key = viewer.Key;
        if (!Exists()) return key;
        using var db = new SqliteConnection(FilePath, true);
        db.Exec("PRAGMA busy_timeout=1000");
        db.Exec("BEGIN");
        return OwnerKey(db, key);
    }

    public IReadOnlyList<QuizAward> AwardQuiz(string roundId, IReadOnlyList<QuizCredit> credits)
    {
        CheckQuizId(roundId);
        if (credits.Count > 3 || credits.Any(credit => !credit.Viewer.Identified || credit.Points is <= 0 or > 9))
            throw new ArgumentException("答题奖励明细无效。", nameof(credits));
        return Write<IReadOnlyList<QuizAward>>(db =>
        {
            db.Exec(QuizSchema);
            if (Scalar(db, "SELECT count(*) FROM quiz_rounds WHERE id=?", roundId) == 0)
            {
                if (!Rules(db).Enabled) return [];
                Run(db, "INSERT INTO quiz_rounds(id) VALUES(?)", roundId);
                var owners = new HashSet<string>(StringComparer.Ordinal);
                foreach (var credit in credits)
                {
                    var viewer = credit.Viewer;
                    if (IsBlocked(db, viewer.Key) || AwaitsRegistration(db, viewer.Key)) continue;
                    string owner = OwnerKey(db, viewer.Key);
                    if (!owners.Add(owner)) continue;
                    Identify(db, viewer);
                    _ = Post(db, viewer.Key, credit.Points, $"曲海答题 {roundId}");
                    Run(db, "INSERT INTO quiz_awards(round,uid,viewer,name,points) VALUES(?,?,?,?,?)",
                        roundId, owner, viewer.Key, viewer.Name, credit.Points);
                }
            }
            using var rows = Query(db, "SELECT viewer,name,points FROM quiz_awards WHERE round=? ORDER BY rowid", roundId);
            var awards = new List<QuizAward>();
            while (rows.ReadRow())
            {
                string key = rows.ColumnText(0);
                int slash = key.IndexOf('/');
                awards.Add(new(new Viewer(key[..slash], key[(slash + 1)..], rows.ColumnText(1)),
                    checked((int)rows.ColumnInt64(2))));
            }
            return awards.AsReadOnly();
        });
    }

    public QuizPurchase ReserveQuiz(Viewer viewer, string operationId, string owner, int cost, string description)
    {
        CheckQuizId(operationId);
        if (!viewer.Identified || cost is not (5 or 10) || description.Length is < 1 or > 160)
            throw new ArgumentException("问答兑换资料无效。");
        return Write(db =>
        {
            db.Exec(QuizSchema);
            if (!Rules(db).Enabled || IsBlocked(db, viewer.Key) || AwaitsRegistration(db, viewer.Key) ||
                OwnerKey(db, viewer.Key) != owner)
                throw new InvalidOperationException("积分规则或账号关联已变化。");
            long available = Funds(db, viewer.Key);
            if (Scalar(db, "SELECT count(*) FROM quiz_purchases WHERE id=?", operationId) != 0)
                return new QuizPurchase(0, available, Duplicate: true);
            if (available < cost) return new QuizPurchase(0, available);
            if (Scalar(db, "SELECT count(*) FROM ledger WHERE uid=? AND pending=1", owner) != 0)
                throw new InvalidOperationException("此账号已有积分预留待结算。");
            Identify(db, viewer);
            long balance = Post(db, viewer.Key, -cost, $"曲海互动 {description} · {operationId}", true);
            long id = db.ScalarLong("SELECT last_insert_rowid()");
            Run(db, "INSERT INTO quiz_purchases(id,hold,cost) VALUES(?,?,?)", operationId, id, cost);
            return new QuizPurchase(id, balance);
        });
    }

    public long FinishQuiz(long holdId, bool completed, int refund = 0) => Write(db =>
    {
        string owner;
        int cost;
        bool finished;
        int outcome;
        using (var row = Query(db, """
            SELECT uid,cost,finished,coalesce(outcome,-1) FROM quiz_purchases JOIN ledger ON hold=ledger.id WHERE hold=?
            """, holdId))
        {
            if (!row.ReadRow()) throw new InvalidOperationException("找不到问答积分预留。");
            owner = row.ColumnText(0);
            cost = (int)row.ColumnInt64(1);
            finished = row.ColumnInt64(2) == 1;
            outcome = (int)row.ColumnInt64(3);
        }
        if (refund < 0 || refund > cost || !completed && refund != 0)
            throw new ArgumentException("问答退款金额无效。", nameof(refund));
        int charged = completed ? cost - refund : 0;
        if (finished)
        {
            if (outcome != charged) throw new InvalidOperationException("预留已按不同结果结算。");
            return Funds(db, owner);
        }
        string note = !completed ? "（未扣分）" : refund > 0 ? $"（返还 {refund} 分）" : "";
        Run(db, "UPDATE ledger SET pending=0,delta=?,reason=reason||? WHERE id=? AND pending=1",
            -charged, note, holdId);
        Run(db, "UPDATE quiz_purchases SET finished=1,outcome=? WHERE hold=?", charged, holdId);
        return Funds(db, owner);
    });

    public long CancelQuiz(long holdId) => Write(db =>
    {
        string owner;
        int outcome;
        bool finished;
        using (var row = Query(db, """
            SELECT uid,finished,coalesce(outcome,-1) FROM quiz_purchases JOIN ledger ON hold=ledger.id WHERE hold=?
            """, holdId))
        {
            if (!row.ReadRow()) throw new InvalidOperationException("找不到问答积分预留。");
            owner = row.ColumnText(0);
            finished = row.ColumnInt64(1) == 1;
            outcome = (int)row.ColumnInt64(2);
        }
        if (!finished)
            Run(db, "UPDATE ledger SET pending=0,delta=0,reason=reason||'（未扣分）' WHERE id=? AND pending=1", holdId);
        else if (outcome > 0)
        {
            if (Scalar(db, "SELECT count(*) FROM ledger WHERE uid=? AND id>? AND reason IN (?,?)",
                owner, holdId, DeleteUserReason, BlockUserReason) == 0)
                Post(db, owner, outcome, $"曲海互动 #{holdId} 未生效退回");
            else
                Run(db, "INSERT INTO ledger(uid,delta,reason,stamp) VALUES(?,0,?,?)", owner,
                    $"曲海互动 #{holdId} 未生效（账号删除前的退款未恢复余额）", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        }
        Run(db, "UPDATE quiz_purchases SET finished=1,outcome=0 WHERE hold=?", holdId);
        return Funds(db, owner);
    });

    private static void CheckQuizId(string id)
    {
        if (id.Length is < 1 or > 95 || id.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
            throw new ArgumentException("问答操作编号无效。", nameof(id));
    }
}
