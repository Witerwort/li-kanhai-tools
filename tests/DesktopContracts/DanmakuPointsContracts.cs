using System.Collections.Concurrent;
using System.Buffers.Binary;
using System.Text;
using LiKanhaiTools;
using LiKanhaiTools.Native.Bili;
using LiKanhaiTools.Native.Commands;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records.Capture;

public static class DanmakuPointsContracts
{
    private static readonly Viewer Owner = new("bili", "123", "甲");
    private static readonly Viewer Other = new("bili", "456", "甲");
    private static readonly Viewer Douyin = new("douyin", "123", "甲");
    private static readonly PointRules Prices = new()
    {
        Enabled = true, Troops = 17, Gold = 9, Food = 4, Gift = 3, Soldiers = 1000, Award = 3,
        ByValue = false
    };

    public sealed class DouyinVisibilityFixture
    {
        public List<string> Received { get; } = [];
        public Delegate Receiver => (Action<BiliDanmakuMessage>)(message => Received.Add(message.Text));

        public object History() => Message("历史") with { FromPage = true, UnconfirmedHistory = true };
        public object Reconciled() => Message("旧网页行补身份") with { LateIdentity = true, HistoryAlreadyDisplayed = true };
        public object Identity() => Message("补身份") with { IdentityOnly = true };
        public object BalanceIdentity(string? id) => Message("查询积分") with
            { IdentityOnly = true, UserId = id, MessageId = "123-1" };
        public object Gift() => Message("合成礼物") with { GiftId = "gift", GiftCount = 1, SentAt = DateTimeOffset.Now };
        public object Page(string text) => Message(text) with { FromPage = true };
        public object Push(string text) => Message(text) with { SentAt = DateTimeOffset.Now };
        public object TimestamplessPush(string text, string? id = "101", string messageId = "456-99") =>
            Message(text) with { FromPage = false, SentAt = null, IdentityOnly = false, UserId = id, MessageId = messageId };

        private static BiliDanmakuMessage Message(string text) => new(DateTimeOffset.Now, "合成水友", text);
    }

    public sealed class QuizCityFixture
    {
        private readonly PointStore _store;
        private readonly CityReader _reader = new();

        public QuizCityFixture(string directory)
        {
            var path = new DirectoryInfo(directory);
            var fixtures = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures"));
            if (!path.FullName.StartsWith(fixtures + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || path.Name != "bili" || path.Parent?.Name != "features")
                throw new ArgumentException("Quiz city fixture requires an isolated features/bili directory.");
            for (DirectoryInfo? node = path; node is not null; node = node.Parent)
                if (!node.Exists || node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("Missing or linked quiz city fixture.");
            _store = new PointStore(path.FullName);
            _store.Save(Prices);
            _store.Adjust(Owner, 30, "合成转盘余额");
            Wheel = new QuizGameWheel(new CityCooldown(), (pid, _) =>
                pid == ProcessId ? _reader : throw new InvalidOperationException("Unexpected fixture process"));
        }

        public static int ProcessId => 91321;
        public object Wheel { get; }
        public object Message(string id, bool unconfirmedHistory = false, bool lateIdentity = false) =>
            new BiliDanmakuMessage(DateTimeOffset.Now, Owner.Name, "转盘 成都")
            {
                UserId = Owner.UserId, MessageId = id, UnconfirmedHistory = unconfirmedHistory,
                LateIdentity = lateIdentity, HistoryAlreadyDisplayed = lateIdentity,
            };
        public long Balance => _store.Balance(Owner);
        public (string Resource, int Amount)[] Preflight => _reader.Preflight.ToArray();
        public int Writes => Volatile.Read(ref _reader.Writes);
        public (string Resource, int Amount)? LastWrite => _reader.LastWrite;
        public bool DenyFood { set => _reader.DenyFood = value; }

        private sealed class CityReader : IQuizGameReader
        {
            private static readonly QuizCityTarget Target = new(
                new NativeGameReader.LiveBattle(ProcessId, 11, 220, 330, 440, 550, 200), 19, "成都", 660, 2, 3);
            public ConcurrentQueue<(string Resource, int Amount)> Preflight { get; } = new();
            public int Writes;
            public (string Resource, int Amount)? LastWrite { get; private set; }
            public bool DenyFood { get; set; }
            public QuizCityTarget City(string name) =>
                name == Target.Name ? Target : throw new InvalidOperationException("Wrong quiz city");
            public int ResolveCityId(string name) => City(name).CityId;
            public void CheckResource(QuizCityTarget city, int amount, string resource)
            {
                if (city != Target) throw new InvalidOperationException("Wrong preflight fixture");
                Preflight.Enqueue((resource, amount));
                if (DenyFood && resource == "food") throw new InvalidOperationException("Synthetic food capacity rejection");
            }
            public ResourceChange AddGuarded(string city, int amount, string resource, Action<long> guard)
            {
                var target = City(city);
                guard(target.Address);
                LastWrite = (resource, amount);
                Interlocked.Increment(ref Writes);
                return new(target.CityId, 100u, checked(100u + (uint)amount));
            }
            public string FindOfficer(string name) => throw new NotSupportedException();
            public string FindOfficerStats(string name) => throw new NotSupportedException();
            public string FindOfficerRelations(string name) => throw new NotSupportedException();
            public ResourceChange AddCityResource(string cityName, int amount, string resource) =>
                throw new InvalidOperationException("Fixture must use the guarded game write.");
            public void Dispose() { }
        }
    }

    public sealed class DouyinQueryFixture
    {
        private const long UserId = 9007199254740993;
        private static readonly Viewer BiliAccount = new("bili", "9007199254740993", "甲");
        private static readonly Viewer DouyinAccount = new("douyin", "9007199254740993", "甲");
        private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;
        private readonly DouyinChatFeed _feed = new();
        private readonly DouyinPacketCodec _codec;
        private readonly string _directory;

        public DouyinQueryFixture(string root)
        {
            var path = new DirectoryInfo(root);
            var fixtures = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures"));
            if (!path.FullName.StartsWith(fixtures + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                !fixtures.EndsWith(@"\outputs\dev\栗子看海工具\2.0.5\checks\fixtures", StringComparison.OrdinalIgnoreCase) ||
                path.Name is not ("bili-web-ui-current" or "bili-open-live") || Directory.EnumerateFileSystemEntries(path.FullName).Any())
                throw new IOException("Expected an empty, isolated Bili route fixture.");
            for (DirectoryInfo? node = path; node is not null; node = node.Parent)
                if (!node.Exists || node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("Missing or linked Bili route fixture.");
            _codec = new DouyinPacketCodec(42, _now.AddSeconds(-2));
            _directory = Path.Combine(path.FullName, "features", "bili");
            var store = new PointStore(_directory);
            store.Save(Prices);
            store.Adjust(BiliAccount, 23, "合成 B 站旧账");
        }

        public object AnonymousMessage()
        {
            _feed.Page("""[[1,"甲","历史"]]""", _now);
            _feed.Page("""[[2,"甲","查询积分"]]""", _now.AddSeconds(1));
            return _feed.Page("[]", _now.AddSeconds(4)).Single();
        }

        public object IdentifiedMessage()
        {
            var message = DecodeTimestampless(10, "查询积分");
            return _feed.Push(message with { ReceivedAt = _now.AddSeconds(5) }, out var identified)
                && identified.LateIdentity && !identified.IdentityOnly && identified.SentAt is null
                && identified.UserId == DouyinAccount.UserId
                ? identified : throw new InvalidOperationException("Missing exact numeric Douyin UID after DOM fallback.");
        }

        public object TimestamplessCommand(int id, string text) => DecodeTimestampless(id, text);

        public object PairedRecordQuery(int id, bool nativeFirst, Func<object, object, object> merge)
        {
            var feed = new DouyinChatFeed();
            var now = DateTimeOffset.Now;
            const string dom = """[[2,"甲","查询名次"]]""";
            feed.Page("""[[1,"甲","历史"]]""", now);
            if (!nativeFirst) feed.Page(dom, now.AddSeconds(1));
            var native = _codec.Parse(Frame(null, id, 0, uid: UserId + 1, chatText: "查询名次")).Single();
            var merged = (BiliDanmakuMessage)merge(feed, native with { ReceivedAt = now.AddSeconds(2) });
            if (nativeFirst)
            {
                if (feed.Page(dom, now.AddSeconds(3)).Count != 0)
                    throw new InvalidOperationException("Native-first timestampless push allowed immediate DOM duplicate.");
            }
            if (feed.Page(dom, now.AddSeconds(6)).Count != 0)
                throw new InvalidOperationException("Paired DOM row replayed a timestampless native query.");
            if (merged.IdentityOnly || merged.LateIdentity || merged.SentAt is not null ||
                merged.UserId != (UserId + 1).ToString())
                throw new InvalidOperationException("Paired timestampless query lost full live delivery or UID.");
            return merged;
        }

        public object PairedResourceCommand(int id, string text, Func<object, object, object> merge)
        {
            var feed = new DouyinChatFeed();
            var now = DateTimeOffset.Now;
            string dom = $$"""[[2,"甲","{{text}}"]]""";
            feed.Page("""[[1,"甲","历史"]]""", now);
            var native = DecodeTimestampless(id, text);
            var merged = (BiliDanmakuMessage)merge(feed, native with { ReceivedAt = now.AddSeconds(1) });
            if (feed.Page(dom, now.AddSeconds(2)).Count != 0 || feed.Page(dom, now.AddSeconds(5)).Count != 0)
                throw new InvalidOperationException("DOM mirror replayed a native-first paid resource command.");
            if (merged.IdentityOnly || merged.LateIdentity || merged.SentAt is not null ||
                merged.UserId != DouyinAccount.UserId)
                throw new InvalidOperationException("Paired timestampless resource command lost live delivery or UID.");
            return merged;
        }

        public (object Page, object Late) LateResourceAfterDom(int id, string text, Func<object, object, object> merge)
        {
            var feed = new DouyinChatFeed();
            var now = DateTimeOffset.Now;
            string dom = $$"""[[2,"甲","{{text}}"]]""";
            feed.Page("""[[1,"甲","历史"]]""", now);
            feed.Page(dom, now.AddSeconds(1));
            var page = feed.Page(dom, now.AddSeconds(4)).Single();
            if (!page.FromPage || page.UserId is not null)
                throw new InvalidOperationException("DOM fallback row unexpectedly carried a platform UID.");
            var native = DecodeTimestampless(id, text);
            var late = (BiliDanmakuMessage)merge(feed, native with { ReceivedAt = now.AddSeconds(5) });
            if (late.IdentityOnly || !late.LateIdentity || late.SentAt is not null ||
                late.UserId != DouyinAccount.UserId)
                throw new InvalidOperationException("Late timestampless push failed to carry verified UID after DOM fallback.");
            return (page, late);
        }

        public bool RegisteredChatViewer()
        {
            var store = new PointStore(_directory);
            return store.Accounts().Any(account => account.Viewer.Key == "douyin/9007199254740994" &&
                account.Viewer.Name == "甲" && account.Balance == 0) &&
                store.History(new Viewer("douyin", "9007199254740994", "甲")).Count == 0;
        }

        public object NicknameObservation(int id, string name, bool timed) =>
            _codec.Parse(Frame(timed ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : null,
                id, 0, uid: UserId, chatText: "普通弹幕", name: name)).Single();

        public bool HasDouyinName(string name)
        {
            var store = new PointStore(_directory);
            return store.Accounts().Any(account => account.Viewer.Key == DouyinAccount.Key && account.Viewer.Name == name &&
                account.Balance == 0) && store.History(DouyinAccount).Count == 0;
        }

        public void SeedKnownBalance() => new PointStore(_directory)
            .Adjust(DouyinAccount with { Name = "已确认新昵称" }, 19, "合成积分余额");

        public void SeedExtraBalance(int delta) => new PointStore(_directory)
            .Adjust(DouyinAccount with { Name = "已确认新昵称" }, delta, "合成资源积分补充");

        public long DouyinBalance() => new PointStore(_directory).Balance(DouyinAccount);

        public bool HasOnlySeedTransactions()
        {
            var store = new PointStore(_directory);
            return store.Balance(DouyinAccount) == 19 && store.History(DouyinAccount).Count == 1 &&
                store.Balance(BiliAccount) == 23 && store.History(BiliAccount).Count == 1;
        }

        public object TimedCommand(int id, string text) =>
            _codec.Parse(Frame(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), id, 0, uid: UserId, chatText: text)).Single();

        public object[] RepeatedTimedMessage(int id, string text, long timestamp, bool identified) =>
            _codec.Parse(Frame(timestamp, id, 0, uid: identified ? UserId : 0, chatText: text))
                .Cast<object>().ToArray();

        public object OpenQuizRound() => new QuizRound(
            new QuizQuestion("test", "2.8", "武将", "合成测试", "赵云", "", "", ["赵云", "张飞", "关羽", "刘备"], "合成"),
            DateTimeOffset.UtcNow.AddSeconds(-1), true);

        private BiliDanmakuMessage DecodeTimestampless(int id, string text)
        {
            var decoded = _codec.Parse(Frame(null, id, 0, uid: UserId, chatText: text)).Single();
            if (decoded.IdentityOnly || decoded.SentAt is not null || decoded.UserId != DouyinAccount.UserId)
                throw new InvalidOperationException("Timestampless Douyin chat did not decode as identified live chat.");
            return decoded;
        }

        public bool HasOnlyExistingBiliAccount()
        {
            var store = new PointStore(_directory);
            return store.Accounts().Select(account => account.Viewer.Key).SequenceEqual([BiliAccount.Key])
                && store.Balance(BiliAccount) == 23;
        }

        public bool HasSeparateDouyinAccount()
        {
            var store = new PointStore(_directory);
            var accounts = store.Accounts();
            return accounts.Count == 2 &&
                accounts.Any(account => account.Viewer.Key == "douyin/9007199254740993" && account.Viewer.Name == "甲") &&
                store.Balance(DouyinAccount) == 0 && store.History(DouyinAccount).Count == 0 &&
                store.Balance(BiliAccount) == 23 && store.History(BiliAccount).Count == 1;
        }
    }

    public sealed class PageFixture(string folder) : IDisposable
    {
        private string? _created;

        public Func<long> Initialize()
        {
            var directory = CheckPageFolder(folder);
            var store = new PointStore(directory);
            _created = directory;
            var records = Path.Combine(directory, "records", "data", "war_records.sqlite3");
            using (var battle = new RecordDatabase(records)) battle.EnsureCampaign("合成演示");
            using (var db = new SqliteConnection(records))
                db.Exec("INSERT INTO entities VALUES(1,'person',3001,'山海')");
            return () => store.Balance(Owner);
        }

        public void AddConfirmedSlay()
        {
            string records = Path.Combine(_created!, "records", "data", "war_records.sqlite3");
            using var battle = new SqliteConnection(records);
            battle.Exec("INSERT INTO entities VALUES(1,'person',70,'合成武将')");
            BattlePair(battle, 70, actor: 3001);
        }

        public void Dispose()
        {
            if (_created == null || !Directory.Exists(_created)) return;
            for (DirectoryInfo? node = new(_created); node != null; node = node.Parent)
                if (!node.Exists || node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("Page fixture path changed.");
            void RemoveSample(string path)
            {
                var file = new FileInfo(path);
                if (!file.Exists) return;
                if (file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("Linked points file.");
                DeleteClosedSample(file);
            }
            RemoveSample(Path.Combine(_created, "danmaku-points.sqlite3"));
            var records = new DirectoryInfo(Path.Combine(_created, "records"));
            var data = new DirectoryInfo(Path.Combine(records.FullName, "data"));
            if (records.Exists && records.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                data.Exists && data.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Linked record fixture.");
            if (data.Exists)
            {
                RemoveSample(Path.Combine(data.FullName, "war_records.sqlite3"));
                data.Delete();
            }
            if (records.Exists) records.Delete();
            Directory.Delete(_created);
            Directory.Delete(Path.GetDirectoryName(_created)!);
        }
    }

    private static void DeleteClosedSample(FileInfo file)
    {
        for (int attempt = 0; ; attempt++)
        {
            for (DirectoryInfo? node = file.Directory; node != null; node = node.Parent)
                if (!node.Exists || node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("Fixture parent changed.");
            file.Refresh();
            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Fixture file changed.");
            try
            {
                using (file.Open(FileMode.Open, FileAccess.Read, FileShare.None)) { }
                file.Delete();
                return;
            }
            catch (IOException ex) when (attempt < 20 && (ex.HResult & 0xffff) is 32 or 33)
            {
                Thread.Sleep(100);
            }
        }
    }

    private static string CheckPageFolder(string folder)
    {
        string expected = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../fixtures/dual-live/fixtures/B-E2E-14-douyin"));
        if (!expected.EndsWith(@"\outputs\dev\栗子看海工具\2.0.5\checks\fixtures\dual-live\fixtures\B-E2E-14-douyin",
                StringComparison.OrdinalIgnoreCase) || !expected.Equals(folder, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected isolated B-E2E-14 fixture.");
        for (DirectoryInfo? node = new(folder); node != null; node = node.Parent)
            if (!node.Exists || node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Missing or linked fixture parent.");
        if (Directory.EnumerateFileSystemEntries(folder, "features").Any())
            throw new IOException("Refusing existing page fixture data.");
        return Path.Combine(folder, "features", "bili");
    }

    internal static async Task RunAsync(string path, Action<bool, string> check)
    {
        var fixtures = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures"));
        if (!fixtures.EndsWith(@"\outputs\dev\栗子看海工具\2.0.5\checks\fixtures", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(path, Path.Combine(fixtures, "danmaku-points"), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected checks/fixtures/danmaku-points.");
        for (DirectoryInfo? node = new(fixtures); node != null; node = node.Parent)
            if (!node.Exists || node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Missing or linked fixture parent.");
        if (Directory.EnumerateFileSystemEntries(fixtures, Path.GetFileName(path)).Any())
            throw new IOException("Existing points fixture. Inspect before retry.");
        var root = Directory.CreateDirectory(path);
        if (root.Attributes.HasFlag(FileAttributes.ReparsePoint) || root.EnumerateFileSystemInfos().Any())
            throw new IOException("Unsafe points fixture.");
        try
        {
            var store = new PointStore(path);
            check(!store.Settings().Enabled && store.Settings().GiftEnabled && new PointRules().GiftEnabled,
                "master defaults off, gifts default on");
            check(store.Settings() is { ByValue: true, DouyinCoins: 10, BiliCoins: 10, DouyinAward: 1, BiliAward: 1 },
                "new ledger defaults to 10 coins per point on either platform");
            LegacyLedger(path, store, check);
            GiftSwitch(path, store, check);
            store.Save(Prices);
            check(PointRules.Number(" 1000000 ") == 1000000 && PointRules.Number("0") == 0,
                "price endpoints");
            foreach (var invalid in new[] { "", "1.2", "-1", "+2", "1000001", "1e5", "2147483648" })
                check(Rejected(() => PointRules.Number(invalid)), "invalid price " + invalid);
            check(new PointStore(path).Settings() == Prices, "all configured prices persist");
            check(Rejected(() => store.Save(Prices with { Gold = -1 })) && store.Settings() == Prices,
                "reject negative price, keep prior settings");
            check(PointService.IsQuery("我的积分") && PointService.IsQuery("查询积分")
                && !PointService.IsQuery("增加粮草：成都"), "points query commands");
            check(store.Adjust(Owner, 21, "测试加分") == 21 && store.Adjust(Owner, -6, "更正") == 15,
                "manual credit and debit");
            check(Rejected(() => store.Adjust(Owner, -16, "透支")) && store.Balance(Owner) == 15,
                "manual overdraft rejected");
            check(store.History(Owner).Count == 2 && store.History(Other).Count == 0,
                "only committed changes in per-account history");
            check(new PointStore(path).Balance(new Viewer("bili", "123", "乙")) == 15 &&
                store.Balance(Other) == 0 && store.Balance(Douyin) == 0, "UID survives rename, scoped by platform");
            Gifts(path, store, check);
            ValueGifts(path, store, check);
            Battles(path, store, check);
            PermanentBindings(path, store, check);
            LegacyRenumber(path, check);
            CustomFileBindings(path, check);
            await LinkedAccountsAsync(path, store, check);
            SlayAwards(path, store, check);
            RememberQrViewer(path, store, check);
            await SpendAsync(store, check);
            await DamageProtectionAsync(path, store, check);
            ClearBalances(path, check);
            DeleteUser(path, check);
        }
        finally
        {
            root.Refresh();
            if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Points fixture path changed.");
            foreach (var file in root.EnumerateFiles())
            {
                if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    file.Name is not ("battle.db" or "alternate.db" or "danmaku-points.sqlite3"))
                    throw new IOException("Unexpected or linked points file.");
                DeleteClosedSample(file);
            }
            root.Delete();
        }
    }

    private static void DeleteUser(string fixture, Action<bool, string> check)
    {
        var deleteMethod = typeof(IPointStore).GetMethod("DeleteUser", [typeof(Viewer), typeof(PointAccount)]);
        check(deleteMethod?.ReturnType == typeof(void), "confirmed account deletion contract exists");
        if (deleteMethod is null) return;

        string path = Path.Combine(fixture, "points-delete-user");
        if (Directory.Exists(path)) throw new IOException("Unexpected points delete fixture directory.");
        var folder = Directory.CreateDirectory(path);
        try
        {
            string battle = Path.Combine(path, "battle.db");
            var store = new PointStore(path);
            var delete = deleteMethod.CreateDelegate<Action<Viewer, PointAccount>>(store);
            var viewer = Owner with { Name = "待删武将" };
            var peer = Douyin with { Name = viewer.Name };
            PointAccount Row(Viewer target) => store.Accounts().Single(account => account.Viewer.Key == target.Key);
            store.Save(Prices with { ByValue = true, BiliCoins = 10, BiliAward = 1 });
            store.Adjust(viewer, 30, "删除前流水");
            store.Adjust(peer, 25, "旁人积分钱包");
            store.Reward(viewer, "seen-before-delete", 1, false, 600);
            using (var records = new RecordDatabase(battle))
                records.EnsureCampaign("删除积分用户");
            using (var records = new SqliteConnection(battle))
                records.Exec("INSERT INTO entities(campaign_id,kind,entity_id,name) VALUES(1,'person',3001,'待删武将')");
            store.BindPermanent(viewer, battle, "删除积分用户", store.Officers(battle, "删除积分用户").Single());
            using (var records = new SqliteConnection(battle))
                records.Exec("""
                    INSERT INTO siege_damage_observations(campaign_id,session_id,observed_at,kind,city_id,
                        leader_id,leader_force_id,attacker_id,attacker_force_id,damage,source_key)
                    VALUES(1,1,CURRENT_TIMESTAMP,'unit',0,13,1,3001,2,600,'points-delete-hit')
                    """);
            store.Poll(battle, "删除积分用户");
            check(Row(viewer).GiftRemainder == 600 && Row(viewer).Officer.Contains("余 600 兵"),
                "delete fixture has distinct gift and kill remainders");
            var snapshot = Row(viewer);
            check(Rejected(() => delete(peer, snapshot)) && store.Balance(peer) == 25,
                "delete refuses an account snapshot from the other platform");
            store.Adjust(viewer, 1, "确认后变更");
            store.Adjust(viewer, -1, "恢复余额");
            check(Rejected(() => delete(viewer, snapshot)) && store.Balance(viewer) == 30,
                "delete rejects a stale last-entry snapshot even if the balance matches");
            var hold = store.Reserve(viewer, "gold");
            check(hold.Id > 0 && Rejected(() => delete(viewer, Row(viewer))) && Row(viewer).Bound,
                "unsettled resource hold prevents deletion and leaves binding");
            store.Finish(hold.Id, false);
            check(store.Balance(viewer) == 30, "canceled spending returns to the right wallet");
            var quizHold = store.ReserveQuiz(viewer, "delete-pending-quiz", store.QuizOwner(viewer), 5, "问答预留");
            check(quizHold.HoldId > 0 && Rejected(() => delete(viewer, Row(viewer))),
                "unsettled quiz purchase protects its refundable reservation");
            store.CancelQuiz(quizHold.HoldId);
            store.AwardQuiz("award-before-account-delete", [new(viewer, 3)]);
            var ready = Row(viewer);
            delete(viewer, ready);
            var reopened = new PointStore(path);
            check(reopened.Accounts().All(account => account.Viewer.Key != viewer.Key) && reopened.Balance(viewer) == 0 &&
                reopened.Balance(peer) == 25 && Row(peer).Viewer.Key == peer.Key, "delete survives reopening and isolates the same UID across platforms");
            check(reopened.History(viewer).Any(line => line.Contains("删除前流水")) &&
                reopened.History(viewer).Any(line => line.Contains("删除用户")), "old ledger and a deletion audit survive deletion");
            using (var db = new SqliteConnection(Path.Combine(path, "danmaku-points.sqlite3"), true))
                check(db.ScalarLong("SELECT count(*) FROM bindings WHERE uid='bili/123'") == 0 &&
                    db.ScalarLong("SELECT count(*) FROM permanent_progress WHERE uid='bili/123'") == 0,
                    "delete clears stored weapon linkage and every campaign remainder");
            check(reopened.Reward(viewer, "seen-before-delete", 1, false, 600) == 0 &&
                reopened.Accounts().All(account => account.Viewer.Key != viewer.Key), "duplicate gift stays deduplicated without re-registering");
            check(reopened.Reward(viewer, "new-gift-before-chat-after-delete", 2, true, 2000) == 0 &&
                reopened.AwardQuiz("late-quiz-before-chat-after-delete", [new(viewer, 3)]).Count == 0 &&
                reopened.Accounts().All(account => account.Viewer.Key != viewer.Key),
                "new gift and delayed quiz cannot re-register a deleted account after reopen");
            check(reopened.Remember(viewer), "fresh message can re-register the deleted account");
            reopened.AwardQuiz("award-before-account-delete", [new(viewer, 3)]);
            reopened.Poll(battle, "删除积分用户");
            var registered = reopened.Accounts().Single(account => account.Viewer.Key == viewer.Key);
            check(registered.Balance == 0 && !registered.Bound && registered.GiftRemainder == 0 &&
                Rejected(() => delete(viewer, ready)), "re-registered account starts unbound at zero and old approval remains stale");

            store.Adjust(viewer, 30, "重新发放积分");
            store.Reward(peer, "survivor-gift-before-delete", 1, false, 4);
            store.BindPermanent(viewer, battle, "删除积分用户", store.Officers(battle, "删除积分用户").Single());
            using (var records = new SqliteConnection(battle))
                records.Exec("""
                    INSERT INTO siege_damage_observations(campaign_id,session_id,observed_at,kind,city_id,
                        leader_id,leader_force_id,attacker_id,attacker_force_id,damage,source_key)
                    VALUES(1,1,CURRENT_TIMESTAMP,'unit',0,13,1,3001,2,700,'points-delete-later-hit')
                    """);
            store.Poll(battle, "删除积分用户");
            store.Link(store.PreviewLink(viewer, peer));
            var shared = Row(viewer);
            check(!shared.IsSecondary && Row(peer).IsSecondary && shared.Balance == 55 &&
                shared.Officer.Contains("余 700 兵"), "delete fixture now has a bound shared wallet");
            delete(peer, Row(peer));
            check(Row(viewer).Partner is null && Row(viewer).Balance == 55 && Row(viewer).Officer == shared.Officer &&
                store.Accounts().All(account => account.Viewer.Key != peer.Key), "deleting secondary preserves main wallet and battle progress");
            store.Remember(peer);
            store.Reward(peer, "survivor-gift-after-register", 1, false, 5);
            store.Link(store.PreviewLink(viewer, peer));
            delete(viewer, Row(viewer));
            var survivor = Row(peer);
            check(survivor.Partner is null && survivor.Balance == 55 && survivor.Officer == shared.Officer &&
                survivor.GiftRemainder == 5 && store.Accounts().All(account => account.Viewer.Key != viewer.Key) &&
                store.Poll(battle, "删除积分用户") == 0 && store.Balance(peer) == 55,
                "deleting main transfers shared wallet and binding to secondary without replaying damage or changing the survivor carry");

            var blockMethod = typeof(IPointStore).GetMethod("BlockUser", [typeof(Viewer), typeof(PointAccount)]);
            var unblockMethod = typeof(IPointStore).GetMethod("UnblockUser", [typeof(Viewer)]);
            var blockedMethod = typeof(IPointStore).GetMethod("BlockedUsers", Type.EmptyTypes);
            var isBlockedMethod = typeof(IPointStore).GetMethod("IsBlocked", [typeof(Viewer)]);
            check(blockMethod is not null && unblockMethod is not null && blockedMethod is not null &&
                isBlockedMethod is not null, "blacklist operations are exposed on the point store");
            var block = blockMethod!.CreateDelegate<Action<Viewer, PointAccount>>(store);
            var unblock = unblockMethod!.CreateDelegate<Action<Viewer>>(store);
            var blocked = blockedMethod!.CreateDelegate<Func<IReadOnlyList<Viewer>>>(store);
            var isBlocked = isBlockedMethod!.CreateDelegate<Func<Viewer, bool>>(store);
            store.Remember(viewer);
            store.Link(store.PreviewLink(peer, viewer));
            block(viewer, Row(viewer));
            check(isBlocked(viewer) && !isBlocked(peer) && blocked().Single().Key == viewer.Key &&
                Row(peer).Balance == 55 && Row(peer).Partner is null && Row(peer).Officer == survivor.Officer,
                "blocking a linked secondary leaves the surviving wallet and binding intact");
            var restarted = new PointStore(path);
            var persistedBlock = isBlockedMethod.CreateDelegate<Func<Viewer, bool>>(restarted);
            check(persistedBlock(viewer) && !restarted.Remember(viewer) &&
                restarted.Accounts().All(account => account.Viewer.Key != viewer.Key),
                "blacklist survives reopening and ordinary chat cannot re-register the blocked account");
            _ = Rejected(() => restarted.Reward(viewer, "blocked-gift", 1, false, 2000));
            _ = Rejected(() => restarted.Reserve(viewer, "gold"));
            _ = Rejected(() => restarted.AwardQuiz("blocked-quiz-award", [new(viewer, 3)]));
            check(restarted.Accounts().All(account => account.Viewer.Key != viewer.Key),
                "blocked gift, spending and quiz cannot restore an account");
            unblock(viewer);
            check(!isBlocked(viewer) && store.Remember(viewer) && Row(viewer).Balance == 0 && !Row(viewer).Bound,
                "removal from blacklist permits a new registration without the survivor's shared assets");
            store.Adjust(viewer, 14, "独立拉黑资产");
            store.Reward(viewer, "blacklist-own-carry", 1, false, 600);
            using (var records = new SqliteConnection(battle))
                records.Exec("INSERT INTO entities(campaign_id,kind,entity_id,name) VALUES(1,'person',3002,'独立拉黑武将')");
            store.BindPermanent(viewer, battle, "删除积分用户", store.Officers(battle, "删除积分用户").Single(x => x.Id == 3002));
            block(viewer, Row(viewer));
            PointHold? blockedSpending = null;
            var rejected = Rejected(() => blockedSpending = store.Reserve(viewer, "gold"));
            check(rejected || blockedSpending is { Id: 0 }, "blocked independent wallet cannot spend retained points");
            unblock(viewer);
            var afterUnblock = new PointStore(path);
            check(afterUnblock.Reward(viewer, "new-combo-before-unblocked-chat", 2, true, 2000) == 0 &&
                afterUnblock.AwardQuiz("late-quiz-before-unblocked-chat", [new(viewer, 3)]).Count == 0 &&
                afterUnblock.Accounts().All(account => account.Viewer.Key != viewer.Key),
                "unblocking and opening the ledger again still requires a fresh chat before gift and quiz scoring");
            store.Remember(viewer);
            check(Row(viewer).Balance == 0 && Row(viewer).GiftRemainder == 0 && !Row(viewer).Bound &&
                Row(peer).Balance == 55 && Row(peer).Officer == survivor.Officer,
                "independent blacklist clears balance, binding and remainder before fresh re-registration");
            check(afterUnblock.Reward(viewer, "new-combo-before-unblocked-chat", 3, true, 3000) == 1 &&
                Row(viewer).GiftRemainder == 0,
                "a gift combo following fresh chat rewards only newly added gifts");
            var firstGift = new Viewer("bili", "901837", "第一次送礼");
            check(afterUnblock.Reward(firstGift, "first-gift-can-register", 1, false, 1000) == 1 &&
                Row(firstGift).Balance == 1, "a first gift still registers a viewer who was never removed");
        }
        finally { CleanCustomFixture(folder); }
    }

    private static void ClearBalances(string fixture, Action<bool, string> check)
    {
        // Reflection lets the same executable report a missing contract against the pre-change build.
        var personalMethod = typeof(IPointStore).GetMethod("ClearBalance", [typeof(Viewer), typeof(PointAccount)]);
        var allMethod = typeof(IPointStore).GetMethod("ClearAllBalances", Type.EmptyTypes);
        bool available = personalMethod?.ReturnType == typeof(void) && allMethod?.ReturnType == typeof(int);
        check(available, "single and global confirmed balance clear contracts exist");
        if (!available) return;

        string path = Path.Combine(fixture, "points-clear");
        if (Directory.Exists(path)) throw new IOException("Unexpected points clear fixture directory.");
        var folder = Directory.CreateDirectory(path);
        string ledger = Path.Combine(path, "danmaku-points.sqlite3");
        string battle = Path.Combine(path, "battle.db");
        var store = new PointStore(path);
        try
        {
            var clear = personalMethod!.CreateDelegate<Action<Viewer, PointAccount>>(store);
            var clearAll = allMethod!.CreateDelegate<Func<int>>(store);
            var zero = new Viewer("bili", "700", "空余额");
            var rules = Prices with { ByValue = true, BiliCoins = 10, BiliAward = 1 };
            store.Save(rules);
            store.Remember(zero);
            store.Remember(Douyin);
            store.Adjust(Owner, 1000000, "清零前历史");
            store.Adjust(Owner, 1000000, "清零前历史");
            store.Adjust(Other, 27, "独立账户");
            store.Reward(Owner, "receipt-before-clear", 1, false, 600);
            using (var records = new RecordDatabase(battle))
                records.EnsureCampaign("积分清零");
            using (var records = new SqliteConnection(battle))
                records.Exec("INSERT INTO entities(campaign_id,kind,entity_id,name) VALUES(1,'person',3001,'绑定武将')");
            store.BindPermanent(Owner, battle, "积分清零", store.Officers(battle, "积分清零").Single());
            using (var records = new SqliteConnection(battle))
                records.Exec("""
                    INSERT INTO siege_damage_observations(campaign_id,session_id,observed_at,kind,city_id,
                        leader_id,leader_force_id,attacker_id,attacker_force_id,damage,source_key)
                    VALUES(1,1,CURRENT_TIMESTAMP,'unit',0,13,1,3001,2,600,'points-clear-hit')
                    """);
            store.Poll(battle, "积分清零");
            store.Link(store.PreviewLink(Owner, Douyin));
            PointAccount Row(Viewer viewer) => store.Accounts().Single(row => row.Viewer.Key == viewer.Key);
            var selection = Row(Douyin);
            check(selection.IsSecondary && selection.Balance == 2000000 && selection.Officer.Contains("余 600 兵"),
                "points clear fixture has shared high balance and actual battle progress");
            store.Adjust(Owner, 1, "确认前余额变化");
            store.Adjust(Owner, -1, "确认前余额还原");
            check(Rejected(() => clear(Douyin, selection)) && store.Balance(Owner) == 2000000,
                "personal clear rejects stale ledger snapshot even when the balance returned to its old amount");
            check(Rejected(() => clear(Other, Row(Douyin))) && store.Balance(Other) == 27,
                "personal clear rejects a mismatched viewer and leaves the same-nickname wallet intact");

            var hold = store.Reserve(Owner, "gold");
            check(hold.Id > 0 && Rejected(() => clear(Douyin, Row(Douyin))) &&
                Rejected(() => clearAll()) && store.Balance(Other) == 27 &&
                store.Balance(Owner) == 2000000 - rules.Gold, "pending debit blocks affected personal and all-wallet clears atomically");
            store.Finish(hold.Id, false);
            int priorHistory = store.History(Owner).Count;
            clear(Douyin, Row(Douyin));
            check(store.Balance(Owner) == 0 && store.Balance(Douyin) == 0 && store.Balance(Other) == 27 &&
                Row(Owner).GiftRemainder == 600 && Row(Owner).Officer == selection.Officer &&
                Row(Douyin).Partner?.Key == Owner.Key && store.Settings() == rules,
                "personal clear zeroes only the shared wallet and preserves both sorts of remainder, link, binding and rules");
            check(store.History(Owner).Count == priorHistory + 1 && store.History(Owner)[0].Contains("清除") &&
                store.History(Owner).Any(line => line.Contains("清零前历史")), "personal clear posts one auditable debit and preserves prior history");
            clear(Douyin, Row(Douyin));
            check(store.History(Owner).Count == priorHistory + 1, "repeating personal clear skips a zero balance");
            check(store.Reward(Owner, "receipt-before-clear", 1, false, 600) == 0 &&
                store.Reward(Owner, "receipt-after-clear", 1, false, 400) == 1,
                "gift receipt remains deduplicated and the next gift can earn points");
            using (var records = new SqliteConnection(battle))
                records.Exec("""
                    INSERT INTO siege_damage_observations(campaign_id,session_id,observed_at,kind,city_id,
                        leader_id,leader_force_id,attacker_id,attacker_force_id,damage,source_key)
                    VALUES(1,1,CURRENT_TIMESTAMP,'unit',0,13,1,3001,2,400,'points-clear-next-hit')
                    """);
            check(store.Poll(battle, "积分清零") == 1 && store.Balance(Douyin) == 4,
                "new battle damage converts the retained remainder once after clear");

            store.Reward(Owner, "bili-round-carry", 1, false, 600);
            store.Reward(Douyin, "douyin-round-carry", 1, false, 4);
            using (var db = new SqliteConnection(ledger))
                db.Exec("""
                    UPDATE bindings SET remainder=700 WHERE uid='bili/123';
                    UPDATE permanent_progress SET remainder=700 WHERE uid='bili/123';
                    INSERT INTO permanent_progress(uid,source,cursor,remainder,paused)
                        VALUES('bili/123','synthetic-paused-campaign',88,725,1);
                    """);
            using (var db = new SqliteConnection(ledger))
            {
                long priorId = db.ScalarLong("SELECT max(id) FROM ledger");
                db.Exec($"""
                    CREATE TRIGGER reject_points_clear_test BEFORE INSERT ON ledger
                    WHEN EXISTS(SELECT 1 FROM ledger WHERE id>{priorId})
                    BEGIN SELECT RAISE(ABORT,'synthetic insert failure'); END
                    """);
            }
            bool blocked = false;
            try { clearAll(); }
            catch (InvalidOperationException error) when (error.Message.Contains("synthetic insert failure")) { blocked = true; }
            check(blocked && store.Balance(Owner) == 4 && store.Balance(Other) == 27 &&
                Row(Owner).GiftRemainder == 600 && Row(Douyin).GiftRemainder == 4 &&
                Row(Owner).Officer.Contains("余 700 兵"),
                "global clear rolls back all wallets and remainders if any debit fails");
            using (var db = new SqliteConnection(ledger))
                db.Exec("DROP TRIGGER reject_points_clear_test");
            int oldOwnerHistory = store.History(Owner).Count;
            int oldOtherHistory = store.History(Other).Count;
            check(clearAll() == 2 && new PointStore(path).Accounts().All(row => row.Balance == 0) &&
                store.History(Owner).Count == oldOwnerHistory + 1 &&
                store.History(Other).Count == oldOtherHistory + 1 && store.History(zero).Count == 0,
                "global clear records one debit per positive wallet including linked pair and skips the zero wallet");
            check(Row(Owner).GiftRemainder == 0 && Row(Douyin).GiftRemainder == 0,
                "global round reset clears Bili and Douyin gift remainders");
            using (var db = new SqliteConnection(ledger))
                check(db.ScalarLong("SELECT sum(remainder) FROM bindings") == 0 &&
                    db.ScalarLong("SELECT sum(remainder) FROM permanent_progress") == 0 &&
                    db.ScalarLong("""
                        SELECT count(*) FROM permanent_progress
                        WHERE source='synthetic-paused-campaign' AND cursor=88 AND paused=1
                        """) == 1,
                    "global round reset clears active and paused campaign kill remainders and keeps their identity and cursors");
            check(Row(Douyin).IsSecondary && Row(Douyin).Partner?.Key == Owner.Key &&
                Row(Owner).Officer.Contains("绑定武将") && store.Settings() == rules,
                "round reset leaves platform linkage, officer identity and point rules intact");
            check(store.Reward(Douyin, "douyin-round-carry", 1, false, 4) == 0 && Row(Douyin).GiftRemainder == 0,
                "round reset cannot replay a previously seen gift");
            store.Reward(Douyin, "fresh-round-gift", 1, false, 6);
            using (var records = new SqliteConnection(battle))
                records.Exec("""
                    INSERT INTO siege_damage_observations(campaign_id,session_id,observed_at,kind,city_id,
                        leader_id,leader_force_id,attacker_id,attacker_force_id,damage,source_key)
                    VALUES(1,1,CURRENT_TIMESTAMP,'unit',0,13,1,3001,2,300,'fresh-round-hit')
                    """);
            store.Poll(battle, "积分清零");
            check(store.Balance(Owner) == 0 && Row(Douyin).GiftRemainder == 6 &&
                Row(Owner).Officer.Contains("余 300 兵"),
                "fresh gift and battle damage accumulate from zero without replaying settled observations");
            check(clearAll() == 0 && Row(Douyin).GiftRemainder == 0 && Row(Owner).Officer.Contains("余 0 兵") &&
                store.History(Owner).Count == oldOwnerHistory + 1 && store.History(Other).Count == oldOtherHistory + 1,
                "reset clears both remainders even when no wallet has a balance to debit");
        }
        finally
        {
            CleanCustomFixture(folder);
        }

        var legacyPath = Path.Combine(fixture, "points-reset-legacy");
        if (Directory.Exists(legacyPath)) throw new IOException("Unexpected legacy round reset fixture directory.");
        var legacy = Directory.CreateDirectory(legacyPath);
        try
        {
            LegacyLedger(legacyPath, new PointStore(legacyPath), check, resetRound: true);
        }
        finally
        {
            CleanCustomFixture(legacy);
        }
    }

    private static void CustomFileBindings(string fixture, Action<bool, string> check)
    {
        string path = Path.Combine(fixture, "custom-officers");
        if (Directory.Exists(path)) throw new IOException("Unexpected custom officer fixture directory.");
        var folder = Directory.CreateDirectory(path);
        string roster = Path.Combine(path, "editdataexSC.s14");
        string battle = Path.Combine(path, "battle.db");
        const int recordSize = 1153;
        const int officerId = 3028, runtimeId = 3057;
        const string officerName = "栗子";
        int officerOffset = (officerId - 3001) * recordSize;
        var nativeRoster = new byte[150 * recordSize];
        for (int slot = 0; slot < 150; slot++) nativeRoster[slot * recordSize + 2] = 4;
        BinaryPrimitives.WriteUInt16LittleEndian(nativeRoster.AsSpan(officerOffset), officerId);
        Encoding.Unicode.GetBytes("栗").CopyTo(nativeRoster, officerOffset + 4);
        Encoding.Unicode.GetBytes("子").CopyTo(nativeRoster, officerOffset + 22);

        try
        {
            var store = new PointStore(path);
            var owner = new Viewer("bili", "810", "名册主账号");
            var peer = new Viewer("douyin", "811", "名册副账号");
            var rival = new Viewer("douyin", "812", "另一个账号");
            store.Save(Prices);
            store.Remember(owner);
            store.Remember(peer);
            store.Remember(rival);
            store.Adjust(owner, 4, "合成起始余额");
            store.Link(store.PreviewLink(owner, peer));
            int initialHistory = store.History(owner).Count;

            File.WriteAllBytes(roster, [4, 0, 0, 0]);
            bool malformedRejected = false;
            try { _ = store.CustomOfficers(roster); }
            catch (InvalidDataException) { malformedRejected = true; }
            check(malformedRejected, "truncated native roster rejected as malformed");
            File.WriteAllBytes(roster, nativeRoster);
            var officer = store.CustomOfficers(roster).Single();
            check(officer.Id == officerId && officer.Name == officerName && officer.Custom && officer.CustomFile != null,
                "native editdataexSC.s14 gives one named custom slot without a battle DB");
            var renamed = (byte[])nativeRoster.Clone();
            Encoding.Unicode.GetBytes("河").CopyTo(renamed, officerOffset + 22);
            File.WriteAllBytes(roster, renamed);
            check(Rejected(() => store.BindCustomPermanent(owner, officer)),
                "changed native name rejects a stale file selection");
            File.WriteAllBytes(roster, nativeRoster);

            store.BindCustomPermanent(owner, officer);
            check(!File.Exists(battle) && store.Settings() == Prices && store.Balance(owner) == 4 && store.Balance(peer) == 4 &&
                store.Accounts().Where(a => a.Viewer.Key == owner.Key || a.Viewer.Key == peer.Key)
                    .All(a => a.Bound && a.Officer.Contains(officerName, StringComparison.Ordinal) && a.Partner != null),
                "native binding persists and shares identity without campaign, changing no prices, balance or links");
            check(Rejected(() => store.BindCustomPermanent(rival, officer)),
                "native permanent identity cannot be reserved by another viewer");

            using (var created = new RecordDatabase(battle))
            {
                created.EnsureCampaign("合成首局");
                created.EnsureCampaign("合成次局");
            }
            using var records = new SqliteConnection(battle);
            int eventNumber = 0;
            void AddDamage(int actor, int amount = 1000, int campaign = 1) => records.Exec($"""
                INSERT INTO siege_damage_observations
                (campaign_id,session_id,observed_at,kind,city_id,leader_id,leader_force_id,
                    attacker_id,attacker_force_id,damage,source_key)
                VALUES({campaign},1,CURRENT_TIMESTAMP,'unit',0,13,1,{actor},2,{amount},'filebind{++eventNumber}');
                """);
            var restarted = new PointStore(path);
            var oldOwner = new Viewer("bili", "813", "旧战绩绑定账号");
            records.Exec("INSERT INTO entities VALUES(1,'person',3031,'青禾'),(2,'person',3031,'同号他人')," +
                "(2,'person',3080,'青禾')");
            restarted.BindPermanent(oldOwner, battle, "合成首局",
                restarted.Officers(battle, "合成首局").Single(o => o.Id == 3031));
            using (var oldLedger = new SqliteConnection(Path.Combine(path, "danmaku-points.sqlite3")))
                check(oldLedger.ScalarLong("PRAGMA user_version") == 4,
                    "both pending file binding and existing battle binding start in the legacy ledger");
            AddDamage(3031, 400);
            records.Exec($"INSERT INTO entities VALUES(1,'person',41,'栗子'),(1,'person',{officerId},'另一个人')");
            records.Exec("INSERT INTO entities VALUES(1,'person',71,'甲目标'),(1,'person',72,'乙目标')," +
                "(1,'person',73,'丙目标'),(1,'person',74,'丁目标'),(1,'person',75,'戊目标')," +
                "(1,'person',76,'己目标'),(1,'person',77,'庚目标')");
            AddDamage(41);
            BattlePair(records, 71, actor: 41);
            check(restarted.Poll(battle, "合成首局") == 0 && restarted.Balance(owner) == 4,
                "same name belonging to an ordinary officer cannot activate native binding");
            records.Exec($"DELETE FROM entities WHERE entity_id=41; " +
                $"INSERT INTO entities VALUES(1,'person',{runtimeId},'栗子'),(1,'person',3099,'栗子')");
            AddDamage(runtimeId);
            BattlePair(records, 72, actor: runtimeId);
            check(restarted.Poll(battle, "合成首局") == 0 && restarted.Balance(peer) == 4,
                "two custom officers sharing the name cannot activate native binding");
            restarted.Bind(rival, battle, "合成首局", runtimeId);
            records.Exec("DELETE FROM entities WHERE entity_id=3099");
            AddDamage(runtimeId);
            check(restarted.Poll(battle, "合成首局") == 1 &&
                restarted.Balance(rival) == Prices.Award, "explicit local binding retains its normal reward during conflict");
            check(restarted.Accounts().Single(a => a.Viewer.Key == rival.Key).Officer.Contains(officerName, StringComparison.Ordinal) &&
                restarted.Balance(owner) == 4, "pre-existing explicit local binding is not stolen by runtime renumber");
            restarted.Bind(rival, battle, "合成首局", 0);
            var autoRival = new Viewer("bili", "814", officerName);
            restarted.Remember(autoRival);
            AddDamage(runtimeId);
            BattlePair(records, 73, actor: runtimeId);
            check(restarted.Poll(battle, "合成首局") == 0 && restarted.Balance(owner) == 4 &&
                !restarted.Accounts().Single(a => a.Viewer.Key == autoRival.Key).Bound,
                "first verified renumber skips historical damage and slays and reserves the runtime actor against new automatic matches");
            AddDamage(officerId);
            AddDamage(runtimeId);
            BattlePair(records, 74, actor: runtimeId);
            restarted.Poll(battle, "合成首局");
            long expected = 4 + Prices.Award + Prices.Slay;
            check(restarted.Balance(owner) == expected && restarted.Balance(peer) == expected &&
                restarted.History(owner).Count == initialHistory + 2 &&
                restarted.Poll(battle, "合成首局") == 0 && File.ReadAllBytes(roster).SequenceEqual(nativeRoster),
                "file ID 3028 follows runtime 3057, credits shared balance once, and keeps the roster byte-identical");
            string label = restarted.Accounts().Single(a => a.Viewer.Key == owner.Key).Officer;
            check(label.Contains("#3028", StringComparison.Ordinal) && label.Contains("本局 #3057", StringComparison.Ordinal),
                "account label exposes the stored number and the distinct effective current number");
            check(Rejected(() => restarted.Bind(rival, battle, "合成首局", runtimeId)) &&
                Rejected(() => restarted.BindPermanent(rival, battle, "合成首局",
                    restarted.Officers(battle, "合成首局").Single(o => o.Id == runtimeId))),
                "a recognized runtime actor cannot be assigned to a second viewer");
            using (var upgradedLedger = new SqliteConnection(Path.Combine(path, "danmaku-points.sqlite3")))
                check(upgradedLedger.ScalarLong("SELECT officer FROM bindings WHERE uid='bili/810'") == officerId,
                    "migration and polling preserve the original stored file number");
            AddDamage(runtimeId, 400);
            check(restarted.Poll(battle, "合成首局") == 0, "partial damage is earned under the first runtime number");
            records.Exec($"UPDATE entities SET name='换名' WHERE entity_id={runtimeId}; " +
                "INSERT INTO entities VALUES(1,'person',3100,'栗子')");
            AddDamage(runtimeId);
            AddDamage(3100);
            BattlePair(records, 75, actor: 3100);
            var preRemapDuel = DateTimeOffset.Now.AddSeconds(-90);
            records.Exec($"""
                INSERT INTO battle_events(campaign_id,session_id,observed_at,kind,actor_id,target_id,evidence)
                VALUES(1,2,'{preRemapDuel:O}','duel',3100,76,'duel_result_flags_and_hp_hook');
                """);
            check(restarted.Poll(battle, "合成首局") == 0 && restarted.Balance(owner) == expected,
                "changed runtime ID ignores the wrong-name actor and baselines the new exact-name candidate");
            restarted = new PointStore(path);
            AddDamage(runtimeId);
            AddDamage(3100, 600);
            records.Exec($"""
                INSERT INTO battle_events(campaign_id,session_id,observed_at,kind,actor_id,target_id,old_force_id,new_force_id,evidence)
                VALUES(1,2,'{preRemapDuel.AddSeconds(2):O}','death',3100,76,1,2,'status_9_changed_to_dead:76;duel_slain;killer_officer=3100');
                """);
            BattlePair(records, 74, actor: 3100, session: 2);
            BattlePair(records, 77, actor: 3100, session: 2);
            check(restarted.Poll(battle, "合成首局") == 1 &&
                restarted.Balance(owner) == expected + Prices.Award + Prices.Slay &&
                restarted.Poll(battle, "合成首局") == 0,
                "same-campaign remap keeps earned partial damage, excludes a pre-remap duel and previously paid victim, and credits fresh events once");
            AddDamage(3080, 1000, campaign: 2);
            check(restarted.Poll(battle, "合成次局") == 0 && restarted.Balance(oldOwner) == 0,
                "existing permanent binding first resolves its new runtime number without backfill");
            AddDamage(3080, 600, campaign: 2);
            check(restarted.Poll(battle, "合成次局") == 0 && restarted.Balance(oldOwner) == 0,
                "partial progress from the first campaign is separate from partial progress in the renamed number campaign");
            restarted = new PointStore(path);
            AddDamage(3031, 600);
            check(restarted.Poll(battle, "合成首局") == 1 && restarted.Balance(oldOwner) == Prices.Award,
                "switch back after restart retains the earlier campaign's earned progress");
            AddDamage(3031, 1000, campaign: 2);
            AddDamage(3080, 400, campaign: 2);
            check(restarted.Poll(battle, "合成次局") == 1 && restarted.Balance(oldOwner) == 2 * Prices.Award &&
                restarted.Poll(battle, "合成次局") == 0,
                "renumbered campaign retains its own progress and ignores the reused old number");
        }
        finally
        {
            CleanCustomFixture(folder);
        }
    }

    private static void LegacyRenumber(string fixture, Action<bool, string> check)
    {
        string path = Path.Combine(fixture, "custom-officers");
        if (Directory.Exists(path)) throw new IOException("Unexpected custom officer fixture directory.");
        var folder = Directory.CreateDirectory(path);
        string battle = Path.Combine(path, "battle.db");
        string ledger = Path.Combine(path, "danmaku-points.sqlite3");
        var owner = new Viewer("bili", "823", "旧账本账号");
        try
        {
            var store = new PointStore(path);
            store.Save(Prices);
            store.Adjust(owner, 17, "旧账本积分");
            using (var created = new RecordDatabase(battle))
            {
                created.EnsureCampaign("旧账本战局");
                created.EnsureCampaign("编号变化局");
            }
            using var records = new SqliteConnection(battle);
            records.Exec("INSERT INTO entities VALUES(1,'person',3028,'栗子')");
            store.BindPermanent(owner, battle, "旧账本战局", store.Officers(battle, "旧账本战局").Single());
            var incumbent = new Viewer("bili", "824", "青岚");
            var newPermanent = new Viewer("bili", "825", "合成长期");
            records.Exec("INSERT INTO entities VALUES(1,'person',3032,'青岚'),(2,'person',3058,'青岚')," +
                "(1,'person',3033,'重名人物'),(1,'person',3034,'重名人物'),(2,'person',3088,'重名人物')");
            var originalOfficers = store.Officers(battle, "旧账本战局");
            // The old exact-ID workflow permitted two permanent owners with the same name at different IDs.
            var firstNamesake = new Viewer("bili", "826", "合成重名甲");
            var secondNamesake = new Viewer("bili", "827", "合成重名乙");
            store.BindPermanent(firstNamesake, battle, "旧账本战局", originalOfficers.Single(o => o.Id == 3033));
            store.BindPermanent(secondNamesake, battle, "旧账本战局", originalOfficers.Single(o => o.Id == 3034));
            using (var original = new SqliteConnection(ledger))
                check(original.ScalarLong("PRAGMA user_version") == 3 &&
                    original.ScalarLong("SELECT count(*) FROM sqlite_master WHERE name='account_links'") == 0,
                    "old v3 ledger has a permanent assignment and no account-links table");
            records.Exec("UPDATE entities SET name='同号他人' WHERE entity_id=3028; " +
                "INSERT INTO entities VALUES(1,'person',3057,'栗子')");
            store = new PointStore(path);
            check(store.Poll(battle, "旧账本战局") == 0 && store.Balance(owner) == 17 &&
                store.History(owner).Count == 1, "legacy v3 binding renumber leaves old balance and history intact");
            using (var migrated = new SqliteConnection(ledger))
                check(migrated.ScalarLong("PRAGMA user_version") == 5 &&
                    migrated.ScalarLong("SELECT count(*) FROM account_links") == 0 &&
                    migrated.ScalarLong("SELECT actor FROM permanent_progress WHERE uid='bili/823'") == 3057 &&
                    migrated.ScalarLong("SELECT officer FROM bindings WHERE uid='bili/823'") == 3028,
                    "v3 migration creates empty links and persists the effective actor separately from the assigned officer");
            records.Exec("""
                INSERT INTO siege_damage_observations
                (campaign_id,session_id,observed_at,kind,city_id,leader_id,leader_force_id,
                    attacker_id,attacker_force_id,damage,source_key)
                VALUES(1,1,CURRENT_TIMESTAMP,'unit',0,13,1,3057,2,1000,'legacy-renumber');
                """);
            check(store.Poll(battle, "旧账本战局") == 1 && store.Balance(owner) == 17 + Prices.Award &&
                store.Poll(battle, "旧账本战局") == 0, "legacy v3 remap is effective for the next new event exactly once");
            store.Remember(incumbent);
            store.Poll(battle, "编号变化局");
            check(store.Accounts().Single(a => a.Viewer.Key == incumbent.Key).Officer.Contains("自动", StringComparison.Ordinal),
                "fixture observes the valid automatic owner before the competing permanent assignment exists");
            store.BindPermanent(newPermanent, battle, "旧账本战局", originalOfficers.Single(o => o.Id == 3032));
            var disputedAuto = new Viewer("bili", "828", "重名人物");
            store.Remember(disputedAuto);
            records.Exec("""
                INSERT INTO siege_damage_observations
                (campaign_id,session_id,observed_at,kind,city_id,leader_id,leader_force_id,
                    attacker_id,attacker_force_id,damage,source_key)
                VALUES(2,1,CURRENT_TIMESTAMP,'unit',0,13,1,3058,2,1000,'incumbent-auto'),
                      (2,1,CURRENT_TIMESTAMP,'unit',0,13,1,3088,2,1000,'competing-permanent');
                """);
            check(store.Poll(battle, "编号变化局") == 1 && store.Balance(incumbent) == Prices.Award &&
                store.Balance(newPermanent) == 0, "valid incumbent auto keeps its award and blocks permanent takeover");
            var accounts = store.Accounts();
            check(accounts.Where(a => a.Viewer.Key == firstNamesake.Key || a.Viewer.Key == secondNamesake.Key)
                .All(a => a.Officer.Contains("暂停", StringComparison.Ordinal) && a.Balance == 0) &&
                !accounts.Single(a => a.Viewer.Key == disputedAuto.Key).Bound,
                "two permanent owners competing for one unique current name both pause without yielding to a new auto match");
            store.Remember(incumbent with { Name = "已改昵称" });
            check(store.Poll(battle, "编号变化局") == 0 &&
                !store.Accounts().Single(a => a.Viewer.Key == incumbent.Key).Bound &&
                store.Balance(newPermanent) == 0,
                "stale auto expires through normal nickname checks and historical damage remains excluded");
            records.Exec("""
                INSERT INTO siege_damage_observations
                (campaign_id,session_id,observed_at,kind,city_id,leader_id,leader_force_id,
                    attacker_id,attacker_force_id,damage,source_key)
                VALUES(2,1,CURRENT_TIMESTAMP,'unit',0,13,1,3058,2,1000,'after-auto-expired');
                """);
            check(store.Poll(battle, "编号变化局") == 1 && store.Balance(newPermanent) == Prices.Award &&
                store.Balance(incumbent) == Prices.Award && store.Poll(battle, "编号变化局") == 0,
                "fresh event credits permanent owner after stale auto ends and never debits old owner");
        }
        finally
        {
            CleanCustomFixture(folder);
        }
    }

    private static void CleanCustomFixture(DirectoryInfo folder)
    {
        folder.Refresh();
        if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Custom officer fixture directory changed.");
        foreach (var file in folder.EnumerateFiles())
        {
            if (file.Name is not ("editdataexSC.s14" or "battle.db" or "danmaku-points.sqlite3"))
                throw new IOException("Unexpected custom officer fixture file.");
            DeleteClosedSample(file);
        }
        folder.Delete();
    }

    private static void RememberQrViewer(string path, PointStore store, Action<bool, string> check)
    {
        const long room = 314159;
        const long uid = 9007199254740993;
        const string page = "https://live.bilibili.com/314159";
        const string request = "fixture-qr";
        var now = new DateTimeOffset(2026, 12, 25, 1, 2, 3, TimeSpan.Zero);
        using var session = new BiliWebSession(room);
        session.Navigate(page);
        check(session.ApplyLoginCheck(page, true, now) && !session.IsReceiving,
            "QR fixture requires a new room document after the first confirmed login");
        session.Navigate(page, afterLoginReload: true);
        session.SocketCreated(page, request, "wss://broadcastlv.chat.bilibili.com/sub");
        session.Receive(page, request, BiliPacketCodec.Encode(8, "{\"code\":0}"u8), now);
        check(!session.ApplyLoginCheck(page, true, now) && session.IsReceiving,
            "QR fixture starts automatically after current room login and a fresh same-room handshake");

        byte[] Chat(long sender, string id)
        {
            var metadata = new object?[16];
            metadata[4] = now.AddSeconds(1).ToUnixTimeMilliseconds();
            metadata[15] = new { extra = System.Text.Json.JsonSerializer.Serialize(new { id_str = id }) };
            return BiliPacketCodec.Encode(5, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
            {
                cmd = "DANMU_MSG",
                dm_v2 = "",
                info = new object[] { metadata, "我的积分", new object[] { sender, Owner.Name } }
            }));
        }
        var anonymous = session.Receive(page, request, Chat(0, "anonymous"), now.AddSeconds(2)).Single();
        var anonymousViewer = new Viewer("bili", anonymous.UserId ?? "", anonymous.UserName);
        int before = store.Accounts().Count;
        check(!anonymousViewer.Identified && anonymousViewer.Name == Owner.Name,
            "same display name does not turn a zero sender UID into an identifiable viewer");
        check(!BiliInput.CurrentWebResources(anonymousViewer.Identified, now, anonymous.SentAt),
            "fresh anonymous QR viewer cannot request resource writes");

        var packet = Chat(uid, "new-viewer");
        var message = session.Receive(page, request, packet, now.AddSeconds(2)).Single();
        var viewer = new Viewer("bili", message.UserId ?? "", message.UserName);
        check(PointService.IsQuery(message.Text) && viewer.Identified && viewer.Key == "bili/9007199254740993" &&
            !viewer.IsOpenLive && store.Remember(viewer), "QR query keeps the standard exact numeric Bili account");
        check(BiliInput.CurrentWebResources(viewer.Identified, now, message.SentAt) &&
            !BiliInput.CurrentWebResources(viewer.Identified, now.AddSeconds(2), message.SentAt) &&
            !BiliInput.CurrentWebResources(viewer.Identified, now, null),
            "QR resource gate requires a known identity and event time within the current game context");
        check(session.Receive(page, request, packet, now.AddSeconds(2)).Count == 0, "QR query replay is dropped before storage");
        var another = session.Receive(page, request, Chat(uid, "second-query"), now.AddSeconds(2)).Single();
        check(store.Remember(new Viewer("bili", another.UserId ?? "", another.UserName)), "valid repeat viewer stays usable");

        var reopened = new PointStore(path);
        check(reopened.Accounts().Count == before + 1 && reopened.Accounts().Count(a => a.Viewer.Key == viewer.Key) == 1 &&
            reopened.Balance(viewer) == 0 && reopened.History(viewer).Count == 0,
            "reopened ledger has one numeric Bili account, free queries create no transactions");
    }

    private static void GiftSwitch(string path, PointStore store, Action<bool, string> check)
    {
        var disabled = System.Text.Json.JsonSerializer.Deserialize<PointRules>(
            """{"Enabled":true,"GiftEnabled":false,"ByValue":false,"Gift":3}""")!;
        var viewer = new Viewer("bili", "9801", "开关验证");
        store.Save(disabled);
        var reopened = new PointStore(path);
        var balance = reopened.Reward(viewer, "gift-off", 2, false, 500);
        check(balance == 0 && reopened.History(viewer).Count == 0,
            $"disabled gifts must be ignored, balance={balance} ledger={reopened.History(viewer).Count}");
        check(!reopened.Settings().GiftEnabled && reopened.Settings().Enabled, "gift switch persists independently");
        store.Save(Prices);
        check(store.Reward(viewer, "gift-off", 2, false, 500) == 0, "same fixed gift not repaid on restart");
        foreach (string platform in new[] { "bili", "douyin" })
        foreach (bool value in new[] { false, true })
        {
            var who = new Viewer(platform, value ? "9802" : "9803", "礼物模式");
            string label = $"{platform} byValue={value}";
            long scale = platform == "bili" ? 100 : 1;
            var on = Prices with { ByValue = value };
            long Pay(int count) => new PointStore(path).Reward(who, "combo", count, true, 6 * scale * count);
            long Remainder() => new PointStore(path).Accounts().Single(row => row.Viewer.Key == who.Key).GiftRemainder;
            store.Save(on);
            long original = store.Adjust(who, 13, "已有余额") + (value ? 0 : Prices.Gift);
            long remainder = value ? 6 * scale : 0;
            check(Pay(1) == original && Remainder() == remainder, "seed gift progress " + label);
            var history = store.History(who).ToArray();
            store.Save(on with { GiftEnabled = false });
            check(Pay(4) == original && Pay(3) == original &&
                store.Reward(who, "single-off", 2, false, 30 * scale) == original &&
                Remainder() == remainder && store.History(who).SequenceEqual(history),
                "off retained funds, history and remainder " + label);
            var hold = store.Reserve(who, "food");
            check(hold.Cost == Prices.Food && hold.Id > 0 && store.Finish(hold.Id, true) == original - Prices.Food &&
                store.Adjust(who, Prices.Food, "补贴") == original, "non-gift operations preserved " + label);
            store.Save(on);
            check(Pay(4) == original && store.Reward(who, "single-off", 2, false, 30 * scale) == original &&
                Remainder() == remainder, "disabled interval cannot repay " + label);
            long expected = original + (value ? 1 : Prices.Gift);
            check(Pay(5) == expected && Pay(5) == expected && Remainder() == (value ? 2 * scale : 0) &&
                store.History(who).Count == history.Length + 3, "new increment paid once " + label);
            store.Save(on with { Enabled = false });
            check(store.Reward(who, "master-off", 2, false, 30 * scale) == expected &&
                store.History(who).Count == history.Length + 3, "master has priority " + label);
        }
        Console.WriteLine("PASS independent gift switch, both platforms and both modes");
    }

    private static bool Rejected(Action attempt)
    {
        try { attempt(); }
        catch (InvalidOperationException) { return true; }
        return false;
    }

    private static void LegacyLedger(string path, PointStore store, Action<bool, string> check, bool resetRound = false)
    {
        string file = Path.Combine(path, "danmaku-points.sqlite3");
        var old = new Viewer("bili", "701", "旧水友");
        using (var db = new SqliteConnection(file))
            db.Exec("""
                PRAGMA user_version=1;
                CREATE TABLE rules(id INTEGER PRIMARY KEY,enabled INTEGER,troops INTEGER,gold INTEGER,
                    food INTEGER,gift INTEGER,soldiers INTEGER,award INTEGER);
                CREATE TABLE users(uid TEXT PRIMARY KEY,nick TEXT);
                CREATE TABLE ledger(id INTEGER PRIMARY KEY,uid TEXT,delta INTEGER,reason TEXT,pending INTEGER,stamp TEXT);
                CREATE TABLE gifts(uid TEXT,event TEXT,quantity INTEGER,PRIMARY KEY(uid,event));
                CREATE TABLE bindings(uid TEXT PRIMARY KEY,source TEXT,officer INTEGER,name TEXT,
                    cursor INTEGER,manual INTEGER,remainder INTEGER,UNIQUE(source,officer));
                CREATE TABLE exclusions(uid TEXT PRIMARY KEY);
                INSERT INTO rules VALUES(1,1,17,9,4,3,1000,3);
                INSERT INTO users VALUES('bili/701','旧水友');
                INSERT INTO ledger VALUES(1,'bili/701',6,'历史礼物',0,'2026-12-01 00:00:00');
                INSERT INTO gifts VALUES('bili/701','paid',2);
                INSERT INTO bindings VALUES('bili/701','旧局',61,'旧武将',88,1,276);
                """);
        var before = File.ReadAllBytes(file);
        check(store.Settings().GiftEnabled && store.Settings() == Prices && store.Balance(old) == 6 &&
            store.History(old).Single().Contains("历史礼物") && File.ReadAllBytes(file).SequenceEqual(before),
            "opening legacy ledger is read-only and preserves per-item semantics");
        check(store.Reward(old, "paid", 2, false) == 6 && store.Reward(old, "new", 1, false) == 9,
            "legacy deduplication and per-item income before migration");
        using (var db = new SqliteConnection(file))
            db.Exec("CREATE TABLE gift_remainders(legacy TEXT); INSERT INTO gift_remainders VALUES('preserved');");
        check(Rejected(() => store.Save(Prices with { ByValue = true, Gold = 99 })),
            "conflicting second migration table rejects save");
        using (var db = new SqliteConnection(file))
        {
            check(store.Settings() == Prices && db.ScalarLong("PRAGMA user_version") == 1 &&
                db.ScalarLong("SELECT count(*) FROM sqlite_master WHERE name='gift_rules'") == 0 &&
                db.ScalarText("SELECT legacy FROM gift_remainders") == "preserved",
                "failed migration rolls back rules, new tables and version");
            db.Exec("DROP TABLE gift_remainders");
            db.Exec("CREATE TABLE slay_victims(legacy TEXT); INSERT INTO slay_victims VALUES('preserved')");
        }
        check(Rejected(() => store.Save(Prices with { Slay = 17 })), "slay table collision refuses upgrade");
        using (var db = new SqliteConnection(file))
        {
            check(db.ScalarLong("PRAGMA user_version") == 1 &&
                db.ScalarLong("SELECT count(*) FROM sqlite_master WHERE name IN ('gift_rules','slay_rules')") == 0 &&
                db.ScalarText("SELECT legacy FROM slay_victims") == "preserved",
                "failed slay upgrade retains v1 tables and preserves unknown data");
            db.Exec("DROP TABLE slay_victims");
        }
        if (resetRound)
        {
            check(store.ClearAllBalances() == 1 && store.Balance(old) == 0 && store.History(old).Count == 3,
                "round reset clears the balance on a v1 ledger");
            using (var db = new SqliteConnection(file, true))
                check(db.ScalarLong("PRAGMA user_version") == 1 &&
                    db.ScalarLong("SELECT count(*) FROM bindings WHERE cursor=88 AND officer=61 AND remainder=0") == 1 &&
                    db.ScalarLong("SELECT count(*) FROM sqlite_master WHERE name IN ('gift_remainders','permanent_progress')") == 0,
                    "round reset clears the legacy kill remainder without a schema upgrade");
            return;
        }
        store.Save(Prices with { ByValue = true });
        var upgraded = new PointStore(path);
        check(upgraded.Settings().ByValue && upgraded.Reward(old, "paid", 2, false, 3000) == 9 &&
            upgraded.History(old).Count == 2, "migration cannot repay a previously credited event");
        using var ledger = new SqliteConnection(file, true);
        check(ledger.ScalarLong("SELECT count(*) FROM bindings WHERE uid='bili/701' AND officer=61 " +
            "AND cursor=88 AND manual=1 AND remainder=276") == 1, "existing binding and progress preserved");
    }

    private static void ValueGifts(string path, PointStore store, Action<bool, string> check)
    {
        var defaults = Prices with { ByValue = true };
        store.Save(defaults);
        foreach (var invalid in new[] { defaults with { BiliCoins = 0 }, defaults with { DouyinCoins = -1 },
            defaults with { DouyinAward = -1 }, defaults with { BiliAward = 1000001 } })
            check(Rejected(() => store.Save(invalid)) && store.Settings() == defaults, "invalid conversion rejected");
        var bili = new Viewer("bili", "902", "价值");
        var dy = new Viewer("douyin", "902", "价值");
        long Remainder(Viewer viewer) =>
            new PointStore(path).Accounts().Single(a => a.Viewer.Key == viewer.Key).GiftRemainder;
        long Pay(Viewer viewer, BiliDanmakuMessage gift) => new PointStore(path).Reward(viewer, gift.GiftId!,
            gift.GiftCount, gift.Cumulative, gift.GiftValue);

        var codec = new BiliPacketCodec();
        var rows = new List<BiliDanmakuMessage>();
        codec.Danmaku += rows.Add;
        void Send(string json) => codec.Parse(BiliPacketCodec.Encode(5, Encoding.UTF8.GetBytes(json)));
        Send("""{"cmd":"SEND_GIFT","data":{"uid":902,"uname":"价值","tid":"m1","coin_type":"gold","num":3,"price":300,"total_coin":850}}""");
        Send("""{"cmd":"SEND_GIFT","data":{"uid":902,"uname":"价值","tid":"m2","coin_type":"gold","num":3,"price":50}}""");
        check(rows.Count == 2 && rows[0].GiftValue == 850 && rows[1].GiftValue == 150,
            "B站 total overrides nominal price, missing total uses unit price times count");
        check(Pay(bili, rows[0]) == 0 && Remainder(bili) == 850 && Pay(bili, rows[0]) == 0 &&
            Remainder(bili) == 850, "B站 sub-battery amount persisted and deduplicated");
        check(Pay(bili, rows[1]) == 1 && Remainder(bili) == 0, "850 + 150 gold = 10 batteries, one point");
        rows.Clear();
        Send("""{"cmd":"SEND_GIFT","data":{"uid":902,"uname":"价值","tid":"free","coin_type":"silver","num":2,"total_coin":2000}}""");
        Send("""{"cmd":"SEND_GIFT","data":{"uid":902,"uname":"价值","tid":"zero","coin_type":"gold","num":1,"price":2000,"total_coin":0}}""");
        Send("""{"cmd":"SEND_GIFT","data":{"uid":902,"uname":"价值","tid":"unknown","num":1,"total_coin":2000}}""");
        Send("""{"cmd":"SEND_GIFT","data":{"uid":902,"uname":"价值","tid":"bad","coin_type":"gold","num":1,"price":2000,"total_coin":-5}}""");
        check(rows.All(g => g.GiftValue == 0 && Pay(bili, g) == 1) && Remainder(bili) == 0,
            "silver, explicit zero, missing currency and negative totals do not pay");
        rows.Clear();
        Send("""{"cmd":"SEND_GIFT","data":{"uid":902,"uname":"价值","tid":"m3","coin_type":"gold","num":2,"price":500,"total_coin":3000,"combo_total_coin":10000}}""");
        check(rows.Single().GiftValue == 1000, "B站 transaction cannot exceed price times count");

        var now = DateTimeOffset.UtcNow;
        var douyin = new DouyinPacketCodec(42, now.AddSeconds(-10));
        BiliDanmakuMessage Gift(int id, int count, int? price, int group = 1) =>
            douyin.Parse(Frame(now.ToUnixTimeMilliseconds(), id, count, uid: 902, diamonds: price, group: group)).Single();
        var g1 = Gift(81, 2, 4);
        var g2 = Gift(82, 3, 4);
        check(g1.GiftValue == 8 && g2.GiftValue == 12 && g1.GiftId == g2.GiftId,
            "抖音 nested diamondCount multiplied by cumulative quantity");
        check(Pay(dy, g1) == 0 && Remainder(dy) == 8 && Remainder(bili) == 0,
            "抖音 remainder isolated from same UID on B站");
        check(Pay(dy, g2) == 1 && Remainder(dy) == 2 && Pay(dy, g2) == 1 &&
            Pay(dy, g1) == 1 && Remainder(dy) == 2, "combo delta, duplicate and stale replay");
        check(Pay(dy, Gift(83, 1, 0, 2)) == 1 && Pay(dy, Gift(84, 1, null, 3)) == 1 &&
            Remainder(dy) == 2, "free and unknown gifts add no value");
        check(Pay(dy, Gift(86, 2000, int.MaxValue, 5)) == 1 && Remainder(dy) == 2,
            "oversized gift value cannot overflow or credit account");

        var custom = defaults with { DouyinCoins = 7, DouyinAward = 3, BiliCoins = 5, BiliAward = 2 };
        store.Save(custom);
        check(new PointStore(path).Settings() == custom && Remainder(dy) == 2, "custom rates and previous remainder retained");
        check(Pay(dy, Gift(85, 1, 12, 4)) == 7 && Remainder(dy) == 0, "2 + 12 diamonds at 7 for 3");
        check(store.Reward(bili, "custom", 1, false, 1050) == 5 && Remainder(bili) == 50,
            "1050 gold at 5 batteries for 2");
        store.Save(Prices);
        check(store.Reward(bili, "bycount", 2, false, 20000) == 11 && Remainder(bili) == 50,
            "back to per-item, no double reward or remainder loss");
    }

    private static void Gifts(string path, PointStore store, Action<bool, string> check)
    {
        var codec = new BiliPacketCodec();
        var rows = new List<BiliDanmakuMessage>();
        codec.Danmaku += rows.Add;
        void Send(string json) => codec.Parse(BiliPacketCodec.Encode(5, Encoding.UTF8.GetBytes(json)));
        Send("""{"cmd":"DANMU_MSG","info":[[],"送出礼物 ×99",[123,"甲"]]}""");
        check(rows.Single().UserId == "123" && rows[0].GiftId == null, "B站 chat has UID, no gift from text");
        Send("""{"cmd":"SEND_GIFT","data":{"uid":123,"uname":"甲","tid":"45671","num":2}}""");
        var bili = rows[1];
        check(bili.UserId == "123" && !string.IsNullOrWhiteSpace(bili.GiftId) &&
            bili.GiftCount == 2 && !bili.Cumulative, "B站 gift parses");
        check(store.Reward(Owner, bili.GiftId!, bili.GiftCount, bili.Cumulative) == 21, "B站 two gifts");
        check(new PointStore(path).Reward(Owner, bili.GiftId!, 2, false) == 21, "B站 reconnect duplicate");
        Send("""{"cmd":"SEND_GIFT","data":{"uid":0,"uname":"甲","tid":"45672","num":2}}""");
        Send("""{"cmd":"SEND_GIFT","data":{"uid":123,"uname":"甲","num":2}}""");
        Send("""{"cmd":"SEND_GIFT","data":{"uid":123,"uname":"甲","tid":"45673","num":-1}}""");
        Send("""{"cmd":"COMBO_SEND","data":{"uid":123,"uname":"甲","tid":"45674","num":2}}""");
        check(rows.Count == 2, "reject anonymous, keyless and negative B站 gifts");

        var now = DateTimeOffset.UtcNow;
        var douyin = new DouyinPacketCodec(42, now.AddSeconds(-10));
        var time = now.ToUnixTimeMilliseconds();
        var chat = douyin.Parse(Frame(time, 10, 0)).Single();
        check(chat.UserId == "123" && chat.GiftId == null && chat.Text == "我的积分", "抖音 chat UID");
        check(douyin.Parse(Frame(time - 60000, 11, 1)).Count == 0 &&
            douyin.Parse(Frame(time, 12, 1, room: 43)).Count == 0 &&
            douyin.Parse(Frame(time, 13, 1, uid: 0)).Count == 0, "reject old, foreign and anonymous 抖音 gift");
        var feed = new DouyinChatFeed();
        feed.Page("""[[1,"甲","其他"]]""", now);
        feed.Page("""[[2,"甲","我的积分"]]""", now.AddSeconds(1));
        var page = feed.Page("[]", now.AddSeconds(4)).Single();
        check(page.FromPage && page.UserId == null && feed.Push(chat with { ReceivedAt = now.AddSeconds(5) },
            out var late) && late.LateIdentity && late.UserId == "123", "late native identity after DOM-only query");
        var beforeCount = store.Accounts().Count;
        var identity = douyin.Parse(Frame(null, 16, 0, uid: 9007199254740993, chatText: "查询积分")).Single();
        check(identity is { IdentityOnly: false, SentAt: null, UserId: "9007199254740993", Text: "查询积分" } &&
            identity.MessageId == "42-16", "抖音 timestampless chat decodes as live message with exact UID and stable same-room key");
        check(douyin.Parse(Frame(null, 17, 1, uid: 9007199254740993)).Count == 0 &&
            store.Accounts().Count == beforeCount, "抖音 timestampless gift is rejected without credit or account mutation");

        var paidViewer = new Viewer("douyin", "9007199254740993", "甲");
        store.Adjust(paidViewer, 30, "合成抖音积分余额");
        var service = new PointService(store);
        var nativeTroops = douyin.Parse(Frame(null, 18, 0, uid: 9007199254740993, chatText: "增加兵力：北平")).Single();
        check(nativeTroops is { IdentityOnly: false, SentAt: null, UserId: "9007199254740993", Text: "增加兵力：北平" },
            "抖音 timestampless paid troops command decodes with verified UID");
        var troopsOutcome = service.SpendAsync(new Viewer("douyin", nativeTroops.UserId!, nativeTroops.UserName),
            "troops", () => Task.FromResult(("北平 +1000 兵", true)), () => true).GetAwaiter().GetResult();
        check(troopsOutcome.Written && !troopsOutcome.Text.Contains("未收到平台账号", StringComparison.Ordinal) &&
            store.Balance(paidViewer) == 13,
            "抖音 timestampless native-first paid troops command succeeds and deducts points");

        var goldFeed = new DouyinChatFeed();
        goldFeed.Page("""[[1,"甲","历史"]]""", now);
        goldFeed.Page("""[[2,"甲","增加金钱：福州"]]""", now.AddSeconds(1));
        var domGold = goldFeed.Page("[]", now.AddSeconds(4)).Single();
        var domOutcome = service.SpendAsync(new Viewer("douyin", domGold.UserId ?? "", domGold.UserName),
            "gold", () => Task.FromResult(("意外写入", true)), () => true).GetAwaiter().GetResult();
        check(!domOutcome.Written && domOutcome.Text == "未收到平台账号，无法核实积分，未执行。",
            "DOM-only anonymous gold command is still rejected before UID arrives");
        var lateGoldRaw = douyin.Parse(Frame(null, 19, 0, uid: 9007199254740993, chatText: "增加金钱：福州")).Single();
        check(goldFeed.Push(lateGoldRaw with { ReceivedAt = now.AddSeconds(5) }, out var lateGold) &&
            lateGold is { IdentityOnly: false, SentAt: null, LateIdentity: true, UserId: "9007199254740993" },
            "抖音 timestampless gold command pairs as late identity after DOM fallback");
        var goldOutcome = service.SpendAsync(new Viewer("douyin", lateGold.UserId!, lateGold.UserName),
            "gold", () => Task.FromResult(("福州 +1000 金", true)), () => true).GetAwaiter().GetResult();
        check(goldOutcome.Written && !goldOutcome.Text.Contains("未收到平台账号", StringComparison.Ordinal) &&
            store.Balance(paidViewer) == 4,
            "抖音 timestampless late-identity paid gold command succeeds and deducts points");
        var first = douyin.Parse(Frame(time, 14, 1)).Single();
        check(first.UserId == "123" && !string.IsNullOrWhiteSpace(first.GiftId)
            && first.Cumulative && first.GiftCount == 1, "抖音 combo identity");
        check(douyin.Parse(Frame(time, 14, 1)).Count == 0, "抖音 repeated packet");
        var next = douyin.Parse(Frame(time, 15, 4)).Single();
        check(next.GiftId == first.GiftId && next.Cumulative && next.GiftCount == 4, "抖音 grouped gift");
        check(store.Reward(Douyin, first.GiftId!, first.GiftCount, first.Cumulative) == 3 &&
            store.Reward(Douyin, next.GiftId!, next.GiftCount, next.Cumulative) == 12, "combo incremental, not 1 + 4");
        check(new PointStore(path).Reward(Douyin, next.GiftId!, 4, true) == 12 &&
            store.Reward(Douyin, next.GiftId!, 2, true) == 12 &&
            store.Reward(Douyin, next.GiftId!, 5, true) == 15, "replay and stale count cannot roll back combo");
    }

    private static byte[] Frame(long? time, int id, int count, long uid = 123, int room = 42,
        int? diamonds = null, int group = 12345, string chatText = "我的积分", string name = "甲")
    {
        byte[] timeField = time.HasValue ? Number(4, time.Value) : [];
        byte[] header = [.. Number(2, id), .. Number(3, room), .. timeField];
        byte[] user = [.. Number(1, uid), .. Text(3, name)];
        bool chat = count == 0;
        byte[] message = chat
            ? [.. Blob(1, header), .. Blob(2, user), .. Text(3, chatText)]
            : [.. Blob(1, header), .. Number(2, 66), .. Number(5, count), .. Number(6, count),
               .. Blob(7, user), .. Number(11, group)];
        if (diamonds is { } amount) message = [.. message, .. Blob(15, Number(12, amount))];
        byte[] envelope = [.. Text(1, chat ? "WebcastChatMessage" : "WebcastGiftMessage"),
            .. Blob(2, message), .. Number(3, id)];
        return [.. Text(7, "msg"), .. Blob(8, Blob(1, envelope))];
    }

    private static byte[] Text(int field, string text) => Blob(field, Encoding.UTF8.GetBytes(text));
    private static byte[] Blob(int field, byte[] data) => [.. Varint(field * 8 + 2), .. Varint(data.Length), .. data];
    private static byte[] Number(int field, long value) => [.. Varint(field * 8), .. Varint(value)];

    private static IEnumerable<byte> Varint(long value)
    {
        while (value >= 128)
        {
            yield return (byte)((value & 127) | 128);
            value >>= 7;
        }
        yield return (byte)value;
    }

    private static void Battles(string path, PointStore store, Action<bool, string> check)
    {
        string source = Path.Combine(path, "battle.db");
        using (var records = new RecordDatabase(source))
        {
            records.EnsureCampaign("甲局");
            records.EnsureCampaign("乙局");
        }
        using var db = new SqliteConnection(source);
        db.Exec("""
            INSERT INTO entities(campaign_id,kind,entity_id,name) VALUES
                (1,'person',9,'同名'),(1,'person',10,'同名'),(2,'person',9,'同名'),
                (1,'person',11,'赵云'),(2,'person',11,'赵云'),(1,'person',12,'甲'),
                (1,'person',13,'目标'),(2,'person',13,'目标'),(1,'person',14,'某***');
            """);
        var unique = new Viewer("bili", "811", "赵云");
        var duplicate = new Viewer("douyin", "812", "同名");
        var masked = new Viewer("bili", "813", "某***");
        store.Remember(unique);
        store.Remember(duplicate);
        store.Remember(masked);
        store.Remember(Other);
        int index = 0;
        void Damage(int attacker, int amount, string kind = "unit", int campaign = 1, int force = 2)
        {
            db.Exec($"""
                INSERT INTO siege_damage_observations
                (campaign_id,session_id,observed_at,kind,city_id,leader_id,leader_force_id,
                    attacker_id,attacker_force_id,damage,source_key)
                VALUES({campaign},1,CURRENT_TIMESTAMP,'{kind}',0,13,1,{attacker},{force},{amount},'test{++index}');
                """);
        }
        Damage(11, 5000);
        store.Poll(source, "甲局");
        check(store.Balance(unique) == 0, "automatic binding excludes history");
        Damage(14, 5000);
        store.Poll(source, "甲局");
        check(store.Accounts().Single(a => a.Viewer.Key == masked.Key).Officer == "未绑定" &&
            store.Balance(masked) == 0, "masked nickname never auto-binds even when an officer name matches");
        Damage(11, 999);
        Damage(11, 1000, "durability");
        Damage(11, 1000, "soldier");
        Damage(11, 1000, campaign: 2);
        Damage(11, 1000, force: 1);
        Damage(9, 1000);
        Damage(10, 1000);
        Damage(12, 1000);
        store.Poll(source, "甲局");
        check(store.Balance(unique) == 0, "sub-threshold, city, ally and foreign campaign excluded");
        check(store.Balance(duplicate) == 0 && store.Balance(Owner) == 21 && store.Balance(Other) == 0 &&
            store.Balance(Douyin) == 15, "ambiguous officer or viewer name cannot receive automatic award");
        store.Bind(duplicate, source, "甲局", 9);
        Damage(11, 2101);
        Damage(9, 1000);
        Damage(10, 2000);
        byte[] Snapshot()
        {
            using var file = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var data = new byte[checked((int)file.Length)];
            file.ReadExactly(data);
            return data;
        }
        var before = Snapshot();
        store.Poll(source, "甲局");
        check(store.Balance(unique) == 9, "999 + 2101 pays three batches, retains 100");
        check(store.Balance(duplicate) == 3, "manual selection by id ignores namesake and history");
        var restarted = new PointStore(path);
        restarted.Poll(source, "甲局");
        check(restarted.Balance(unique) == 9 && restarted.Balance(duplicate) == 3 &&
            Snapshot().SequenceEqual(before), "restart no replay, records read only");
        restarted.Bind(duplicate, source, "甲局", 0);
        Damage(11, 900);
        Damage(9, 1000);
        restarted.Poll(source, "甲局");
        check(restarted.Balance(unique) == 12 && restarted.Balance(duplicate) == 3, "saved remainder and unbind");
        restarted.Poll(source, "乙局");
        check(restarted.Balance(unique) == 12, "new campaign excludes prior kills");
        restarted.Save(new PointRules { Enabled = true });
        Damage(11, 800, campaign: 2);
        restarted.Poll(source, "乙局");
        check(restarted.Balance(unique) == 12, "default 800 below 1000");
        Damage(11, 500, campaign: 2);
        restarted.Poll(source, "乙局");
        check(restarted.Balance(unique) == 13, "default 800 + 500 pays one, leaves 300");
        Damage(11, 700, campaign: 2);
        restarted.Poll(source, "乙局");
        check(restarted.Balance(unique) == 14, "default next 700 pays another");
        restarted.Remember(new Viewer("douyin", "899", "赵云"));
        Damage(11, 1000, campaign: 2);
        restarted.Poll(source, "乙局");
        check(restarted.Balance(unique) == 14, "new namesake suspends automatic award");
        restarted.Remember(unique with { Name = "子龙" });
        restarted.Adjust(unique, 1, "旧名单");
        check(restarted.Accounts().Single(a => a.Viewer.Key == unique.Key).Viewer.Name == "子龙",
            "adjusting from stale selection cannot restore old nickname");
        restarted.Save(Prices);
    }

    private static void PermanentBindings(string path, PointStore store, Action<bool, string> check)
    {
        string first = Path.Combine(path, "battle.db"), second = Path.Combine(path, "alternate.db");
        using (var other = new RecordDatabase(second)) other.EnsureCampaign("甲局");
        using var a = new SqliteConnection(first);
        using var b = new SqliteConnection(second);
        const string roster = """
            INSERT INTO entities VALUES(1,'person',3000,'越界甲'),(1,'person',3001,'山海'),
                (1,'person',3002,'原名'),(1,'person',3150,'轻舟'),(1,'person',3151,'越界乙');
            """;
        a.Exec(roster);
        a.Exec("INSERT INTO entities VALUES(2,'person',3001,'山海'),(2,'person',3150,'轻舟')");
        b.Exec(roster);
        b.Exec("INSERT INTO entities VALUES(1,'person',13,'目标')");
        var manual = new Viewer("bili", "530", "手选者");
        var automatic = new Viewer("douyin", "531", "轻舟");
        var rival = new Viewer("douyin", "530", "同号");
        var entry = new Viewer("bili", "532", "待选者");
        var lineup = store.Officers(first, "甲局");
        PointOfficer Officer(int id) => lineup.Single(x => x.Id == id);
        int index = 0;
        void Damage(SqliteConnection db, int campaign, int officer, int damage) =>
            db.Exec($"""
                INSERT INTO siege_damage_observations
                (campaign_id,session_id,observed_at,kind,city_id,leader_id,leader_force_id,
                    attacker_id,attacker_force_id,damage,source_key)
                VALUES({campaign},1,CURRENT_TIMESTAMP,'unit',0,13,1,{officer},2,{damage},'permanent{++index}');
                """);
        string Label(Viewer who) => store.Accounts().Single(x => x.Viewer.Key == who.Key).Officer;
        store.Save(new PointRules { Enabled = true });
        store.Remember(manual);
        store.Remember(automatic);
        store.Remember(rival);
        store.Remember(entry);
        foreach (var id in new[] { 3000, 3151 })
            check(Rejected(() => store.BindPermanent(entry, first, "甲局", Officer(id))),
                "outside custom officer range " + id);
        check(Rejected(() => store.BindPermanent(entry, first, "乙局", Officer(3001))) &&
            Rejected(() => store.BindPermanent(entry, second, "甲局", Officer(3001))), "stale selection from other source");
        a.Exec("UPDATE entities SET name='改名' WHERE campaign_id=1 AND entity_id=3002");
        check(Rejected(() => store.BindPermanent(entry, first, "甲局", Officer(3002))) &&
            Label(entry) == "未绑定", "name changed after selection, no assignment");

        Damage(a, 1, 3001, 9000);
        Damage(a, 1, 3150, 5000);
        store.Bind(manual, first, "甲局", 3001);
        store.Poll(first, "甲局");
        Damage(a, 1, 3001, 600);
        Damage(a, 1, 3150, 850);
        store.Poll(first, "甲局");
        check(store.Balance(manual) == 0 && store.Balance(automatic) == 0 &&
            Label(automatic).Contains("自动"), "original ordinary and auto bindings ignore old damage");
        check(Rejected(() => store.BindPermanent(rival, first, "甲局", Officer(3001))),
            "cannot take another viewer's ordinary assignment");
        string ledger = Path.Combine(path, "danmaku-points.sqlite3");
        using (var db = new SqliteConnection(ledger))
            db.Exec("CREATE TABLE permanent_progress(original TEXT); INSERT INTO permanent_progress VALUES('keep')");
        check(Rejected(() => store.BindPermanent(manual, first, "甲局", Officer(3001))) &&
            !Label(manual).Contains("长期"), "permanent schema conflict leaves ordinary binding unchanged");
        using (var db = new SqliteConnection(ledger))
        {
            check(db.ScalarLong("PRAGMA user_version") == 2 && db.ScalarText("SELECT original FROM permanent_progress") == "keep",
                "failed permanent upgrade rolls back version, keeps unknown data");
            db.Exec("DROP TABLE permanent_progress");
        }
        store.BindPermanent(manual, first, "甲局", Officer(3001));
        store.BindPermanent(automatic, first, "甲局", Officer(3150));
        check(Label(manual).Contains("长期") && Label(automatic).Contains("长期"),
            "both endpoints convert current assignments to permanent");
        check(Rejected(() => store.BindPermanent(rival, first, "甲局", Officer(3001))) &&
            Rejected(() => store.BindPermanent(manual, first, "甲局", Officer(3150))),
            "one-to-one assignments across viewers and platforms");
        store = new PointStore(path);
        store.Remember(manual with { Name = "改过昵称" });
        store.Remember(automatic with { Name = "改过昵称" });
        Damage(a, 1, 3001, 400);
        Damage(a, 1, 3150, 150);
        check(Rejected(() => store.BindPermanent(manual, first, "甲局", Officer(3001))),
            "duplicate permanent command cannot advance pending cursor");
        store.Poll(first, "甲局");
        store.Poll(first, "甲局");
        check(store.Balance(manual) == 1 && store.Balance(automatic) == 1 && store.Balance(rival) == 0,
            "upgrade retained both remainders, restart, new nicknames and replay");
        check(store.Settings().ByValue && store.Accounts().Single(x => x.Viewer.Key == "bili/902").GiftRemainder == 50 &&
            store.Balance(Owner) == 21 && store.Balance(new Viewer("bili", "701", "旧水友")) == 9,
            "v1 through v2 kept previous balances, conversion mode and value remainder");
        Damage(a, 1, 3001, 250);
        store.Poll(first, "甲局");
        Damage(a, 2, 3001, 5000);
        check(Rejected(() => store.Bind(rival, first, "乙局", 3001)),
            "reserved permanent identity cannot be assigned manually in another campaign");
        store.Poll(first, "乙局");
        check(store.Balance(manual) == 1, "new campaign history excluded");
        Damage(a, 2, 3001, 750);
        store.Poll(first, "乙局");
        check(store.Balance(manual) == 1, "campaign remainder isolated");
        Damage(a, 2, 3001, 250);
        store.Poll(first, "乙局");
        check(store.Balance(manual) == 2, "new campaign resumes same officer");
        Damage(b, 1, 3001, 9000);
        store.Poll(second, "甲局");
        check(store.Balance(manual) == 2, "identical campaign name in a new database never imports history");
        Damage(b, 1, 3001, 1000);
        store.Poll(second, "甲局");
        check(store.Balance(manual) == 3, "same custom officer in another database");
        store = new PointStore(path);
        store.Poll(first, "甲局");
        Damage(a, 1, 3001, 750);
        store.Poll(first, "甲局");
        check(store.Balance(manual) == 4, "switch back resumes previous source progress");
        a.Exec("UPDATE entities SET name='另一个人' WHERE campaign_id=1 AND entity_id=3001");
        a.Exec("INSERT INTO entities VALUES(1,'person',3003,'山海')");
        a.Exec("INSERT INTO entities VALUES(1,'person',3004,'山海')");
        Damage(a, 1, 3001, 1000);
        Damage(a, 1, 3003, 1000);
        store.Poll(first, "甲局");
        check(store.Balance(manual) == 4 && Label(manual).Contains("暂停"),
            "wrong name at original ID and two customs with the saved name keep the mapping paused");
        a.Exec("DELETE FROM entities WHERE campaign_id=1 AND entity_id=3001");
        Damage(a, 1, 3001, 1000);
        store.Poll(first, "甲局");
        check(Label(manual).Contains("暂停"), "missing officer remains reserved");
        a.Exec("DELETE FROM entities WHERE campaign_id=1 AND entity_id IN (3003,3004)");
        a.Exec("INSERT INTO entities VALUES(1,'person',3001,'山海')");
        Damage(a, 1, 3001, 2000);
        store.Poll(first, "甲局");
        check(store.Balance(manual) == 4 && !Label(manual).Contains("暂停"), "recovery excludes unverified interval");
        Damage(a, 1, 3001, 1000);
        store.Poll(first, "甲局");
        check(store.Balance(manual) == 5, "confirmed identity pays future damage");
        store.Bind(automatic, first, "甲局", 0);
        store.Remember(automatic);
        store.Poll(first, "甲局");
        Damage(a, 1, 3150, 1000);
        store.Poll(first, "甲局");
        check(Label(automatic) == "未绑定" && store.Balance(automatic) == 1, "unbind blocks automatic reacquisition");
        store.Save(Prices);
    }

    private static async Task LinkedAccountsAsync(string path, PointStore store, Action<bool, string> check)
    {
        string ledger = Path.Combine(path, "danmaku-points.sqlite3");
        string source = Path.Combine(path, "battle.db");
        using var battle = new SqliteConnection(source);
        int sequence = 0;
        void Damage(int id, int amount, int campaign = 1) =>
            battle.Exec($"""
                INSERT INTO siege_damage_observations
                (campaign_id,session_id,observed_at,kind,city_id,leader_id,leader_force_id,
                    attacker_id,attacker_force_id,damage,source_key)
                VALUES({campaign},1,CURRENT_TIMESTAMP,'unit',0,13,1,{id},2,{amount},'link{++sequence}');
                """);
        var main = new Viewer("bili", "530", "改过昵称");
        var secondary = new Viewer("douyin", "530", "改过昵称");
        var other = new Viewer("bili", "550", "改过昵称");
        var unbound = new Viewer("douyin", "551", "次账号");
        PointAccount Row(Viewer viewer) => store.Accounts().Single(row => row.Viewer.Key == viewer.Key);
        void Shared(long expected, string label) =>
            check(store.Balance(main) == expected && store.Balance(secondary) == expected, label);
        store.Save(new PointRules { Enabled = true, Food = 7, Gold = 4 });
        store.Remember(secondary);
        store.Remember(other);
        store.Remember(unbound);
        store.Adjust(secondary, 6, "关联前");
        check(store.Balance(main) == 5 && store.Balance(secondary) == 6 && Row(secondary).Partner == null,
            "same UID and nickname are separate without confirmation");
        check(Rejected(() => store.PreviewLink(main, other)) &&
            Rejected(() => store.PreviewLink(main, new Viewer("douyin", "999991", "未登记"))),
            "same platform or unregistered pair cannot link");
        store.Bind(unbound, source, "甲局", 3150);
        check(Rejected(() => store.PreviewLink(main, unbound)), "two existing officers block merge");
        store.Bind(unbound, source, "甲局", 0);
        var stale = store.PreviewLink(secondary, main);
        store.Adjust(secondary, 1, "确认前变化");
        check(Rejected(() => store.Link(stale)) && Row(main).Partner == null && store.Balance(secondary) == 7,
            "changed balance invalidates confirmation");
        var reserved = store.Reserve(main, "gold");
        check(reserved.Id > 0 && Rejected(() => store.PreviewLink(secondary, main)), "reserve blocks linking");
        store.Finish(reserved.Id, false);
        Damage(3001, 600);
        store.Poll(source, "甲局");
        var plan = store.PreviewLink(secondary, main);
        check(plan.Main.Viewer.Key == main.Key && plan.Secondary.Viewer.Key == secondary.Key && plan.Total == 12 &&
            Row(main).Partner == null, "bound account takes priority, preview is nonmutating");
        using (var db = new SqliteConnection(ledger))
            db.Exec("CREATE TABLE account_links(old_data TEXT); INSERT INTO account_links VALUES('keep')");
        check(Rejected(() => store.Link(plan)), "v3 conflict rejects migration");
        using (var db = new SqliteConnection(ledger))
        {
            check(db.ScalarLong("PRAGMA user_version") == 3 &&
                db.ScalarText("SELECT old_data FROM account_links") == "keep" &&
                db.ScalarLong("SELECT count(*) FROM permanent_progress WHERE uid='bili/530' AND remainder=600") == 1,
                "failed account upgrade preserves version, unknown table and progress");
            db.Exec("DROP TABLE account_links");
        }
        store.Link(store.PreviewLink(secondary, main));
        store = new PointStore(path);
        Shared(12, "shared funds survive restart");
        check(Row(main).Partner?.Key == secondary.Key && Row(secondary).Partner?.Key == main.Key &&
            Row(secondary).IsSecondary && !Row(main).IsSecondary && Row(main).Officer == Row(secondary).Officer,
            "two linked account rows share one assignment");
        check(Rejected(() => store.PreviewLink(main, secondary)) &&
            Rejected(() => store.PreviewLink(other, secondary)) && Rejected(() => store.PreviewLink(main, unbound)),
            "no double merge or chain");
        Damage(3001, 400);
        store.Poll(source, "甲局");
        store.Poll(source, "甲局");
        Shared(13, "prior 600 and new 400 credit exactly once");
        Damage(3001, 1000, 2);
        store.Poll(source, "乙局");
        store.Poll(source, "甲局");
        store.Poll(source, "乙局");
        Shared(14, "two account campaign switches retain the original cursors");
        battle.Exec("UPDATE entities SET name='同号他人' WHERE campaign_id=2 AND entity_id=3001");
        Damage(3001, 1000, 2);
        store.Poll(source, "乙局");
        check(Row(main).Officer.Contains("暂停") && Row(secondary).Officer == Row(main).Officer,
            "both linked accounts suspend together on a changed identity");
        battle.Exec("UPDATE entities SET name='山海' WHERE campaign_id=2 AND entity_id=3001");
        Damage(3001, 1000, 2);
        store.Poll(source, "乙局");
        Shared(14, "linked officer recovery never backfills unverified damage");
        store.Reward(main, "same", 1, false, 1650);
        store.Reward(secondary, "same", 1, true, 14);
        store.Reward(main, "same", 1, false, 1650);
        store.Reward(secondary, "same", 1, true, 14);
        Shared(16, "same gift ID deduplicated only within the sending account");
        check(Row(main).GiftRemainder == 650 && Row(secondary).GiftRemainder == 4, "platform value remainders isolated");
        store.Adjust(secondary, -4, "共享手调");
        Shared(12, "secondary account can decrease shared funds");
        check(store.History(main).SequenceEqual(store.History(secondary)) &&
            store.History(main).First().Contains("共享手调"), "both views show the same adjustment");
        var nickPlan = store.PreviewUnlink(secondary);
        secondary = new Viewer("douyin", "530", "副号新昵称");
        store.Remember(secondary);
        check(Rejected(() => store.Unlink(nickPlan)) && Row(main).Partner == secondary &&
            store.Balance(secondary) == 12, "identity survives rename but confirmation must be refreshed");
        var staleUnlink = store.PreviewUnlink(main, 4);
        store.Adjust(main, 1, "确认时到账");
        check(Rejected(() => store.Unlink(staleUnlink)), "stale unlink plan refused");
        Shared(13, "failed unlink preserves both views");
        var hold = store.Reserve(secondary, "food");
        check(hold.Id > 0 && Rejected(() => store.PreviewUnlink(main)) &&
            Rejected(() => store.Adjust(main, -7, "超支")), "reserve cannot be bypassed via partner");
        Shared(6, "partner sees pending reserve");
        store.Finish(hold.Id, false);
        var service = new PointService(store);
        int writes = 0;
        var purchases = await Task.WhenAll(new[] { main, secondary }.Select(v =>
            service.SpendAsync(v, "food", async () =>
            {
                Interlocked.Increment(ref writes);
                await Task.Yield();
                return ("已回读", true);
            }, () => true)));
        check(writes == 1 && purchases.Count(x => x.Written) == 1, "simultaneous requests share one spending limit");
        Shared(6, "one verified charge across both platforms");
        check(Rejected(() => store.PreviewUnlink(main, -1)) && Rejected(() => store.PreviewUnlink(main, 7)),
            "invalid split amount rejected");
        var linkedSelection = Row(secondary);
        store.Unlink(store.PreviewUnlink(secondary, 2));
        check(Rejected(() => store.Adjust(secondary, 1, "旧名单", linkedSelection)) &&
            Rejected(() => store.Bind(secondary, source, "甲局", 0, null, linkedSelection)),
            "an obsolete linked selection cannot adjust or unbind after splitting");
        check(store.Balance(main) == 4 && store.Balance(secondary) == 2 && Row(main).Partner == null &&
            Row(secondary).Partner == null && Row(main).Officer.Contains("长期") && Row(secondary).Officer == "未绑定",
            "split conserves funds and original assignment");
        store.Reward(secondary, "same", 1, true, 14);
        check(store.Balance(secondary) == 2 && Row(secondary).GiftRemainder == 4,
            "split cannot replay previous gifts");
        for (int i = 0; i < 2; i++)
        {
            store.Link(store.PreviewLink(main, secondary));
            Shared(6, "relink conserved balance");
            store.Unlink(store.PreviewUnlink(main));
            check(store.Balance(main) == 6 && store.Balance(secondary) == 0, "default split cannot mint funds");
        }
        var beforeBind = store.PreviewLink(other, unbound);
        store.Bind(other, source, "甲局", 3150);
        check(Rejected(() => store.Link(beforeBind)), "officer assigned after preview rejects merge");
        store.Bind(other, source, "甲局", 0);
        store.Link(store.PreviewLink(other, unbound));
        var officer = store.Officers(source, "甲局").Single(x => x.Id == 3150);
        store.BindPermanent(unbound, source, "甲局", officer);
        Damage(3150, 1000);
        store.Poll(source, "甲局");
        check(store.Balance(other) == 1 && store.Balance(unbound) == 1 &&
            Row(other).Officer == Row(unbound).Officer && Row(other).Officer.Contains("3150"),
            "two previously unbound accounts can share a new permanent officer");
        store.Unlink(store.PreviewUnlink(other));
        check(store.Balance(other) == 1 && store.Balance(unbound) == 0 &&
            Row(other).Officer.Contains("3150") && Row(unbound).Officer == "未绑定",
            "new shared officer stays with the selected main account");
        var auto = new Viewer("douyin", "560", "秋水");
        var peer = new Viewer("bili", "561", "冬阳");
        battle.Exec("INSERT INTO entities VALUES(1,'person',3004,'秋水')");
        store.Remember(auto);
        store.Remember(peer);
        store.Poll(source, "甲局");
        Damage(3004, 750);
        store.Poll(source, "甲局");
        check(Row(auto).Officer.Contains("自动"), "auto binding before explicit account confirmation");
        store.Link(store.PreviewLink(peer, auto));
        battle.Exec("INSERT INTO entities VALUES(1,'person',3005,'冬阳')");
        auto = auto with { Name = "改昵称后" };
        store.Remember(auto);
        store.Poll(source, "甲局");
        Damage(3004, 250);
        Damage(3005, 1000);
        store.Poll(source, "甲局");
        check(Row(auto).Officer.Contains("手动") && Row(peer).Officer.Contains("3004") &&
            store.Balance(auto) == 1 && store.Balance(peer) == 1, "manual promotion retains remainder and excludes second match");
        store.Unlink(store.PreviewUnlink(peer));
        store.Poll(source, "甲局");
        Damage(3005, 1000);
        store.Poll(source, "甲局");
        check(Row(peer).Officer == "未绑定" && store.Balance(peer) == 0 && store.Balance(auto) == 1,
            "unlinked secondary cannot immediately auto-bind a namesake");
        var namesake = new Viewer("bili", "562", "海月");
        var mirror = new Viewer("douyin", "562", "海月");
        battle.Exec("INSERT INTO entities VALUES(1,'person',3006,'海月')");
        store.Remember(namesake);
        store.Remember(mirror);
        store.Poll(source, "甲局");
        check(!Row(namesake).Bound && !Row(mirror).Bound, "two namesakes cannot auto-claim an officer");
        store.Link(store.PreviewLink(namesake, mirror));
        store.Poll(source, "甲局");
        Damage(3006, 800);
        store.Poll(source, "甲局");
        check(Row(namesake).Officer.Contains("自动") && Row(mirror).Officer.Contains("3006"),
            "linked namesakes can match one shared officer");
        store.Unlink(store.PreviewUnlink(mirror));
        store.Poll(source, "甲局");
        Damage(3006, 200);
        store.Poll(source, "甲局");
        check(Row(namesake).Officer.Contains("3006") && !Row(mirror).Bound &&
            store.Balance(namesake) == 1 && store.Balance(mirror) == 0,
            "restored namesake roster preserves main assignment and pre-split progress");
        var guest = new Viewer("bili", "4701", "开放同名");
        var verified = new Viewer("bili", "open:1001:NDcwMQ", guest.Name);
        var otherApp = new Viewer("bili", "open:1002:NDcwMQ", guest.Name);
        var onlyOpen = new Viewer("bili", "open:1001:b25seS1vcGVu", "只有开放用户");
        battle.Exec("INSERT INTO entities VALUES(1,'person',3141,'开放同名'),(1,'person',3142,'只有开放用户')");
        store.Remember(guest);
        store.Poll(source, "甲局");
        check(Row(guest).Officer.Contains("自动") && Row(guest).Officer.Contains("3141"),
            "legacy account auto-binds before adding the open account namesake");
        store.Remember(verified);
        store.Remember(onlyOpen);
        store.Poll(source, "甲局");
        check(Row(guest).Officer.Contains("自动") && !Row(verified).Bound && !Row(onlyOpen).Bound,
            "open accounts neither claim officers by name nor disqualify legacy candidates");
        var observed = new PointStore(path);
        check(guest.Key != verified.Key && verified.Key != otherApp.Key &&
            observed.Adjust(verified, 7, "合成授权账号") == 7 &&
            observed.Balance(verified with { Name = "变更昵称" }) == 7 &&
            observed.Balance(guest) == 0 && observed.Balance(otherApp) == 0 &&
            observed.History(verified).Count == 1 && observed.History(guest).Count == 0,
            "open account balance and history survive reopen and rename, isolated from numeric UID and other app");
        observed.Bind(onlyOpen, source, "甲局", 3142);
        check(observed.Accounts().Single(row => row.Viewer.Key == onlyOpen.Key).Officer.Contains("手动"),
            "operator can explicitly bind an identified open account");
        var crossPlatform = new Viewer("douyin", "4701", "开放同名");
        observed.Remember(crossPlatform);
        observed.Link(observed.PreviewLink(verified, crossPlatform));
        var linkedHistory = observed.History(verified).ToArray();
        observed.Save(Prices with { ByValue = true, BiliCoins = 2 });
        check(observed.Reward(verified, "open:1001:actual-paid-gift", 1, false, 250) == 8 &&
            observed.Reward(verified, "open:1001:actual-paid-gift", 1, false, 250) == 8 &&
            observed.Balance(crossPlatform) == 8 && observed.Balance(guest) == 0,
            "authorized gift uses Bili's value units, dedupes across reception and shares only through explicit cross-platform link");
        observed.Save(Prices);
        var reopened = new PointStore(path);
        check(observed.Reward(verified, "open:1001:priced-by-item", 1, false, 250) == 11 &&
            reopened.Balance(crossPlatform) == 11,
            "authorized by-item gift increments the shared balance and persistent history");
        var giftedHistory = reopened.History(verified);
        check(giftedHistory.Count == linkedHistory.Length + 2 &&
            giftedHistory.Skip(2).SequenceEqual(linkedHistory) &&
            giftedHistory[0].Contains("+3    礼物 × 1", StringComparison.Ordinal) &&
            giftedHistory[1].Contains("+1    礼物 × 1 · 新增 2.5 电池", StringComparison.Ordinal) &&
            reopened.History(crossPlatform).SequenceEqual(giftedHistory),
            "exactly two gift entries persist with by-item and by-value reasons behind both linked identities");
        store.Save(Prices);
    }

    // Match ProbeEventWriter.InsertDuelResult and DerivedEventApplier.ApplyDeath.
    // In particular a status event is encoded in the evidence, not source_state_event_id.
    private static void BattlePair(SqliteConnection db, int victim, int campaign = 1, int actor = 3011,
        int seconds = 2, int session = 1, string? evidence = null, int age = 90, bool includeForce = false)
    {
        var death = DateTimeOffset.Now.AddSeconds(-age);
        string force = includeForce ? "killer=蜀;" : "";
        string cause = evidence ?? $"status_9_changed_to_dead:{victim};duel_slain;{force}killer_officer={actor}";
        db.Exec($"""
            INSERT INTO battle_events(campaign_id,session_id,observed_at,kind,actor_id,target_id,evidence)
            VALUES({campaign},{session},'{death.AddSeconds(-seconds):O}','duel',{actor},{victim},'duel_result_flags_and_hp_hook');
            INSERT INTO battle_events(campaign_id,session_id,observed_at,kind,actor_id,target_id,old_force_id,new_force_id,evidence)
            VALUES({campaign},{session},'{death:O}','death',{actor},{victim},1,2,'{cause}');
            """);
    }

    private static void SlayAwards(string path, PointStore store, Action<bool, string> check)
    {
        var source = Path.Combine(path, "battle.db");
        using var battle = new SqliteConnection(source);
        foreach (int campaign in new[] { 1, 2 })
        {
            battle.Exec($"INSERT INTO entities VALUES({campaign},'person',3011,'青岚')");
            for (int id = 71; id <= 120; id++)
                battle.Exec($"INSERT INTO entities VALUES({campaign},'person',{id},'目标{id}')");
        }
        var main = new Viewer("bili", "580", "甲方");
        var peer = new Viewer("douyin", "581", "乙方");
        var rules = new PointRules { Enabled = true };
        check(store.Settings().Slay == 10 && new PointRules().Slay == 10, "old and new ledgers default to ten per slay");
        check(Rejected(() => store.Save(rules with { Slay = -1 })) &&
            Rejected(() => store.Save(rules with { Slay = 1000001 })) && store.Settings().Slay == 10,
            "reject negative or excessive slay points");
        store.Save(rules);
        store.Remember(main);
        store.Remember(peer);
        store.Link(store.PreviewLink(main, peer));
        void Total(long expected, string label) =>
            check(store.Balance(main) == expected && store.Balance(peer) == expected, label);
        int Poll(string campaign = "甲局") => store.Poll(source, campaign);
        void Damage(int count, int sequence) => battle.Exec($"""
            INSERT INTO siege_damage_observations
                (campaign_id,session_id,observed_at,kind,city_id,leader_id,leader_force_id,
                attacker_id,attacker_force_id,damage,source_key)
            VALUES(1,1,CURRENT_TIMESTAMP,'unit',0,13,1,3011,2,{count},'slay{sequence}');
            """);

        BattlePair(battle, 71);
        BattlePair(battle, 72);
        battle.Exec("DELETE FROM battle_events WHERE kind='death' AND target_id=72");
        var officer = store.Officers(source, "甲局").Single(x => x.Id == 3011);
        store.BindPermanent(peer, source, "甲局", officer);
        battle.Exec("""
            INSERT INTO battle_events(campaign_id,session_id,observed_at,kind,actor_id,target_id,old_force_id,new_force_id,evidence)
            SELECT 1,1,observed_at,'death',3011,72,1,2,'status_9_changed_to_dead:72;duel_slain;killer_officer=3011'
            FROM battle_events WHERE target_id=72;
            """);
        Poll();
        Total(0, "pre-binding death or pre-binding duel does not pay");

        // Reproduce the last released schema inside this suite's synthetic ledger.
        string ledger = Path.Combine(path, "danmaku-points.sqlite3");
        using (var db = new SqliteConnection(ledger))
        {
            check(db.ScalarLong("PRAGMA user_version") == 4, "legacy account link schema");
            db.Exec("DROP TABLE slay_rules; DROP TABLE slay_progress; DROP TABLE slay_victims");
        }
        BattlePair(battle, 98);
        store = new PointStore(path);
        Poll();
        Total(0, "legacy v4 ledger remains inactive before explicit save");
        check(store.Settings().Slay == 10 && store.Accounts().Any(a => a.Viewer == main &&
            a.Partner == peer && a.Officer.Contains("3011")), "v4 linked identities retained before migration");
        store.Save(rules);
        Poll();
        BattlePair(battle, 98, session: 2);
        Poll();
        Total(0, "saving legacy ledger cannot backfill or replay an old victim");

        BattlePair(battle, 73, evidence: "status_9_changed_to_dead:73;executed");
        BattlePair(battle, 74, evidence: "battle_death_duel");
        BattlePair(battle, 75, evidence: "death_plain");
        BattlePair(battle, 76, evidence: "status_9_changed_to_dead:76;duel_slain;killer_officer=3012");
        BattlePair(battle, 77, seconds: 31);
        BattlePair(battle, 78, seconds: -1);
        for (int victim = 79; victim <= 87; victim++) BattlePair(battle, victim);
        battle.Exec("""
            DELETE FROM battle_events WHERE kind='death' AND target_id=79;
            DELETE FROM battle_events WHERE kind='duel' AND target_id=80;
            UPDATE battle_events SET actor_id=NULL WHERE target_id=81 AND kind='death';
            UPDATE battle_events SET actor_id=3012 WHERE target_id=82 AND kind='duel';
            UPDATE battle_events SET session_id=2 WHERE target_id=83 AND kind='duel';
            UPDATE battle_events SET new_force_id=old_force_id WHERE target_id=84 AND kind='death';
            UPDATE battle_events SET new_force_id=NULL WHERE target_id=85 AND kind='death';
            UPDATE battle_events SET evidence='ordinary_win' WHERE target_id=86 AND kind='duel';
            INSERT INTO battle_events(campaign_id,session_id,observed_at,kind,actor_id,target_id,evidence)
            SELECT 1,1,observed_at,'duel',3011,87,evidence FROM battle_events WHERE target_id=87 AND kind='duel';
            """);
        Poll();
        Total(0, "execution, plain deaths, mismatched identity, session, force, timing and ambiguous duels excluded");
        BattlePair(battle, 88, age: 1);
        Poll();
        Total(0, "recent status change held for correction");
        battle.Exec($"""
            UPDATE battle_events SET observed_at='{DateTimeOffset.Now.AddMinutes(-2):O}' WHERE target_id=88;
            UPDATE battle_events SET evidence='status_9_changed_to_dead:88;executed', actor_id=NULL
                WHERE target_id=88 AND kind='death';
            """);
        Poll();
        Total(0, "late execution correction cancels a pending slay");

        BattlePair(battle, 89, seconds: 0, includeForce: true);
        Damage(1600, 1);
        check(Poll() == 1, "one linked viewer for simultaneous slay and troop award");
        Total(11, "one slay plus 1000 troops; 600 troops retained");
        check(store.History(peer).Count(line => line.Contains("阵斩")) == 1 &&
            store.History(peer).Any(line => line.Contains("青岚") && line.Contains("目标89")),
            "slay separately visible in history with both names");
        store = new PointStore(path);
        Poll();
        BattlePair(battle, 89, session: 2);
        Poll();
        Total(11, "restart and repeated death in another session never repay");
        BattlePair(battle, 90, seconds: 30);
        BattlePair(battle, 91);
        Poll();
        Total(31, "different victims including 30-second boundary each pay");
        BattlePair(battle, 92, campaign: 2);
        Poll("乙局");
        Total(31, "no prior deaths imported on first campaign visit");
        BattlePair(battle, 89, campaign: 2);
        Poll("乙局");
        Poll();
        Poll("乙局");
        Poll();
        Total(41, "same victim in a second campaign pays once there");

        store.Save(rules with { Slay = 0 });
        BattlePair(battle, 93);
        Damage(400, 2);
        Poll();
        Total(42, "zero slay leaves accumulated troop rewards active");
        BattlePair(battle, 94);
        store.Save(rules with { Slay = 17, Award = 0 });
        store = new PointStore(path);
        check(store.Settings().Slay == 17, "custom slay price survives restart");
        Poll();
        Total(42, "disabled interval is never backfilled");
        BattlePair(battle, 95);
        Damage(1000, 3);
        Poll();
        Total(59, "zero troop award still permits custom slay reward");
        store.Bind(main, source, "甲局", 0);
        BattlePair(battle, 96);
        store.BindPermanent(main, source, "甲局", officer);
        Poll();
        Total(59, "unbound period excluded on rebind");
        BattlePair(battle, 95, session: 3);
        BattlePair(battle, 97);
        Poll();
        Total(76, "rebind rewards new deaths only");
        store.Save(rules);
        Poll();
        battle.Exec("ALTER TABLE battle_events RENAME TO absent_battle_events");
        Damage(1000, 4);
        Poll();
        Total(77, "missing duel table cannot block valid troop awards");
        battle.Exec("ALTER TABLE absent_battle_events RENAME TO battle_events");
        Poll();
        BattlePair(battle, 99, evidence: "status_9_changed_to_dead:99", age: 1);
        BattlePair(battle, 100);
        Poll();
        Total(87, "pending reassessment does not block a different mature death");
        battle.Exec($"""
            UPDATE battle_events SET observed_at='{DateTimeOffset.Now.AddMinutes(-2):O}' WHERE target_id=99;
            UPDATE battle_events SET evidence='status_9_changed_to_dead:99;duel_slain;killer_officer=3011'
                WHERE target_id=99 AND kind='death';
            """);
        store = new PointStore(path);
        Poll();
        Poll();
        Total(97, "in-place correction of the same row awards once after restart");
        BattlePair(battle, 101);
        using (var db = new SqliteConnection(ledger))
            db.Exec("CREATE TRIGGER deny_slay BEFORE INSERT ON ledger WHEN NEW.reason LIKE '阵斩%' " +
                "BEGIN SELECT RAISE(ABORT,'slay rollback'); END;");
        check(Rejected(() => Poll()), "slay ledger failure aborts the transaction");
        using (var db = new SqliteConnection(ledger))
        {
            check(db.ScalarLong("SELECT count(*) FROM slay_victims WHERE target=101") == 0,
                "failed posting does not mark the victim paid");
            db.Exec("DROP TRIGGER deny_slay");
        }
        byte[] Snapshot()
        {
            using var file = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return System.Security.Cryptography.SHA256.HashData(file);
        }
        var before = Snapshot();
        Poll();
        Poll();
        Total(107, "retry after rollback awards once");
        check(before.SequenceEqual(Snapshot()), "polling never modifies battle records");
        BattlePair(battle, 102, seconds: 10, session: 7);
        battle.Exec($"""
            INSERT INTO possible_save_boundaries(campaign_id,session_id,observed_at,
                changed_cities,changed_people,before_fingerprint,after_fingerprint)
            VALUES(1,7,'{DateTimeOffset.Now.AddSeconds(-95):O}',20,450,'before','after');
            """);
        Poll();
        Total(107, "a duel and death across a possible load boundary cannot be paired");
        store.Save(Prices);
    }

    private static async Task DamageProtectionAsync(string path, PointStore store, Action<bool, string> check)
    {
        string file = Path.Combine(path, "danmaku-points.sqlite3");
        store.Save(Prices);
        using (var db = new SqliteConnection(file))
            db.Exec("CREATE TRIGGER deny_finish BEFORE UPDATE ON ledger BEGIN SELECT RAISE(ABORT,'fixture'); END;");
        int writes = 0;
        Task<(string, bool)> Execute()
        {
            writes++;
            return Task.FromResult(("已回读", true));
        }
        var service = new PointService(store);
        var result = await service.SpendAsync(Owner, "troops", Execute, () => true);
        check(writes == 1 && result.Written && result.Text.Contains("核对") &&
            new PointStore(path).History(Owner).First().Contains("预留"), "failed settlement remains traceable, no retry");
        using (var db = new SqliteConnection(file))
            db.Exec("UPDATE rules SET soldiers=0");
        var invalid = File.ReadAllBytes(file);
        check(Rejected(() => store.Settings()) && Rejected(() => store.Save(Prices)) &&
            Rejected(() => store.Reserve(Owner, "food")) && File.ReadAllBytes(file).SequenceEqual(invalid),
            "zero soldiers in existing ledger blocks overwrite and payment");
        byte[] damaged = "invalid ledger, must not replace"u8.ToArray();
        File.WriteAllBytes(file, damaged);
        check(Rejected(() => store.Settings()) && Rejected(() => store.Save(Prices)), "reject broken ledger");
        try { await service.SpendAsync(Owner, "food", Execute, () => true); }
        catch (InvalidOperationException) { }
        check(writes == 1 && File.ReadAllBytes(file).SequenceEqual(damaged), "corruption blocks paid actions and overwrite");
    }

    private static async Task SpendAsync(PointStore store, Action<bool, string> check)
    {
        var service = new PointService(store);
        var viewer = new Viewer("douyin", "789", "甲");
        int calls = 0;
        Task<(string, bool)> Success()
        {
            calls++;
            return Task.FromResult(("已回读", true));
        }
        var denied = await service.SpendAsync(viewer, "gold", Success, () => true);
        check(!denied.Written && calls == 0 && store.Balance(viewer) == 0, "insufficient funds prevent execution");
        var anonymous = await service.SpendAsync(new Viewer("douyin", "", "甲"), "gold", Success, () => true);
        check(!anonymous.Written && calls == 0 && store.Balance(Douyin) == 15,
            "DOM name cannot spend another viewer's balance");
        store.Adjust(viewer, 30, "补发");
        var hold = store.Reserve(viewer, "troops");
        check(hold.Id > 0 && hold.Cost == 17 && store.Balance(viewer) == 13 &&
            Rejected(() => store.Adjust(viewer, -14, "预留中")), "held funds cannot be manually overspent");
        store.Finish(hold.Id, false);
        check(store.Balance(viewer) == 30, "release restores held funds");
        var noWrite = await service.SpendAsync(viewer, "food", () => Task.FromResult(("冷却中", false)), () => true);
        check(!noWrite.Written && store.Balance(viewer) == 30, "cooldown no charge");
        try
        {
            var failed = await service.SpendAsync(viewer, "troops", () => throw new IOException("写失败"), () => true);
            check(!failed.Written, "failed write does not report success");
        }
        catch (IOException error) when (error.Message == "写失败") { }
        check(store.Balance(viewer) == 30, "write exception restores funds");
        await service.SpendAsync(viewer, "gold", Success, () => false);
        check(calls == 0 && store.Balance(viewer) == 30, "stale target never enters adapter");
        int checks = 0;
        await service.SpendAsync(viewer, "gold", Success, () => ++checks == 1);
        check(calls == 0 && store.Balance(viewer) == 30, "invalidated during reserve releases funds");
        foreach (var (key, expected) in new[] { ("troops", 13), ("gold", 4), ("food", 0) })
        {
            var result = await service.SpendAsync(viewer, key, Success, () => true);
            check(result.Written && store.Balance(viewer) == expected, "custom price " + key);
        }
        check(calls == 3, "one write per successful charge");
        store.Adjust(viewer, 17, "补发");
        var both = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            service.SpendAsync(viewer, "troops", async () =>
            {
                await Task.Yield();
                return await Success();
            }, () => true)));
        check(both.Count(item => item.Written) == 1 && calls == 4 && store.Balance(viewer) == 0,
            "overlapping requests cannot overspend");
        bool current = true;
        store.Adjust(viewer, 4, "补发");
        var late = await service.SpendAsync(viewer, "food", () =>
        {
            current = false;
            return Success();
        }, () => current);
        check(late.Written && calls == 5 && store.Balance(viewer) == 0,
            "verified late result charges original account exactly once");
        store.Save(Prices with { Gold = 0 });
        check((await service.SpendAsync(viewer, "gold", Success, () => true)).Written &&
            store.Balance(viewer) == 0, "zero price valid");
        store.Save(Prices with { Enabled = false });
        check((await service.SpendAsync(viewer, "troops", Success, () => true)).Written &&
            store.Balance(viewer) == 0 && store.Balance(Owner) == 21, "disabled restores previous behavior");
    }
}
