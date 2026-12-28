using System.IO.Compression;
using System.Text;
using LiKanhaiTools.Native.Bili;

internal static class DouyinContracts
{
    private const long Room = 7123456789123456789;
    private const string Page = "https://live.douyin.com/456";
    private const string Socket = "wss://webcast5-ws-web-lq.douyin.com/webcast/im/push/v2/";
    private const string Query = "查询战绩：赵云";

    public static void Run()
    {
        int checks = 0;
        void Expect(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Douyin: " + name);
            checks++;
        }

        Expect(DouyinRoomId.TryParse(" 456 ", out long id) && id == 456, "room digits");
        Expect(DouyinRoomId.TryParse(Page + "?from=live", out id) && id == 456, "room URL");
        Expect(!BiliRoomId.TryParse(Page, out _), "Douyin URL routed to Bilibili");
        foreach (var input in new[] { null, "", "0", "-1", "１２３", "456.0", "9223372036854775808",
            "https://live.bilibili.com/456", "https://live.douyin.com.invalid/456",
            "https://live.douyin.com@invalid.test/456", "https://live.douyin.com/456/999" })
            Expect(!DouyinRoomId.TryParse(input, out _), "invalid room " + input);
        Expect(DouyinRoomId.IsPage(Page + "?from=live", 456), "same page");
        Expect(!DouyinRoomId.IsPage(Page, 45) && !DouyinRoomId.IsPage("456", 456), "wrong page");
        string socketUrl = Socket + "?app_name=douyin_web&room_id=" + Room + "&compress=gzip";
        Expect(DouyinRoomId.TrySocket(socketUrl, out id) && id == Room, "room socket");
        foreach (string invalid in new[] { socketUrl.Replace("wss:", "ws:"), socketUrl.Replace(".com/", ".com.test/"),
            socketUrl.Replace("/push/", "/other/"), Socket, Socket + "?room_id=0", socketUrl + "&room_id=4" })
            Expect(!DouyinRoomId.TrySocket(invalid, out _), "invalid socket " + invalid);

        long start = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 2;
        var codec = new DouyinPacketCodec(Room, DateTimeOffset.FromUnixTimeSeconds(start));
        long now = (start + 1) * 1000;
        byte[] first = Chat(101, now);
        byte[] mixed = Frame([.. first, .. Chat(102, now, method: "WebcastGiftMessage"),
            .. Chat(103, now, Room + 1), .. Chat(104, (start - 60) * 1000),
            .. Chat(105, now, text: "第二条"), .. first]);
        var result = codec.Parse(mixed);
        Expect(result.Count == 2 && result[0].UserName == "测试观众" && result[0].Text == Query
            && result[1].Text == "第二条", "message fields, order, filtering, same-frame deduplication");
        Expect(codec.Parse(mixed).Count == 0, "replayed frame");
        Expect(codec.Parse(Frame(Chat(106, start + 1))).Single().Text == Query, "seconds and repeated text");
        Expect(codec.Parse(Frame(Chat(107, now, envelopeId: false))).Single().Text == Query, "common message ID");
        Expect(codec.Parse(Frame([.. Chat(0, now), .. Chat(108, 0), .. Chat(109, now, 0)])).Count == 0,
            "reject missing identity, timestamp or room");
        Expect(codec.Parse(Frame(Chat(111, now, text: new string('x', 4097)))).Count == 0, "oversized text");
        byte[] command = Chat(112, now, text: "增加金钱：福州");
        byte[] truncated = Blob(8, Gzip(command)[..^4]);
        try { Expect(codec.Parse(truncated).Count == 0, "accepted truncated gzip command"); }
        catch (InvalidDataException) { checks++; }
        Expect(codec.Parse(Frame(command)).Single().Text == "增加金钱：福州", "damaged frame consumed message ID");
        foreach (byte[] broken in new byte[][] { [0x42, 0x80], mixed[..^2], Blob(8, [31, 139, 8, 0, 1]),
            Frame([0x0A, 0xFF, 0xFF, 0xFF, 0xFF, 0x7F]), new byte[1024 * 1024 + 1],
            Frame(new byte[4 * 1024 * 1024 + 1]) })
        {
            try { Expect(codec.Parse(broken).Count == 0, "published malformed frame"); }
            catch (InvalidDataException) { checks++; }
        }
        Expect(codec.Parse(Frame(Chat(110, now))).Single().Text == Query, "recovery");
        CheckTimestamplessAndEventTime(Expect, start, now);
        CheckNativeIdentityUpgrade(Expect, start, now);
        CheckChatFeed(Expect);
        CheckRepeatedGold(Expect);
        Console.WriteLine($"PASS Douyin: {checks} checks");
    }

    private static void CheckNativeIdentityUpgrade(Action<bool, string> expect, long start, long now)
    {
        var codec = new DouyinPacketCodec(Room, DateTimeOffset.FromUnixTimeSeconds(start));
        var arrived = DateTimeOffset.UtcNow;
        const long id = 201;
        var original = codec.ParseAt(Frame(Chat(id, now, userId: 0)), arrived).Single();
        expect(original.UserId is null && original.ReceivedAt == arrived && !original.LateIdentity, "observe a UID-less native chat");
        expect(codec.ParseAt(Frame(Chat(id, now + 1)), arrived.AddSeconds(1)).Count == 0,
            "same ID with conflicting sent time is not an identity update");
        expect(codec.ParseAt(Frame(Chat(id, now, additionalUser: Text(3, "其他观众"))),
            arrived.AddSeconds(1)).Count == 0, "same ID with conflicting nickname is not an identity update");
        var upgraded = codec.ParseAt(Frame(Chat(id, now)), arrived.AddSeconds(2)).Single();
        expect(upgraded.LateIdentity && upgraded.UserId == "123" && upgraded.ReceivedAt == arrived,
            "a native account update retains the original observation time");
        expect(codec.ParseAt(Frame(Chat(id, now)), arrived.AddSeconds(3)).Count == 0,
            "replayed native account update");
        codec.ParseAt(Frame(Chat(id + 1, now, userId: 0)), arrived);
        expect(codec.ParseAt(Frame(Chat(id + 1, now)), arrived.AddSeconds(11)).Count == 0,
            "account update outside the pairing window");

        var feed = new DouyinChatFeed();
        feed.Page("""[[1,"历史","旧消息"]]""", arrived.AddSeconds(-1));
        expect(feed.Push(original, out _), "first native display before the account update");
        var mirror = System.Text.Json.JsonSerializer.Serialize(new object[][] { [2, original.UserName, original.Text] });
        expect(feed.Page(mirror, arrived.AddSeconds(3)).Count == 0 &&
            feed.Page(mirror, arrived.AddSeconds(6)).Count == 0, "later DOM mirror of upgraded native message");
    }

    private static void CheckTimestamplessAndEventTime(Action<bool, string> expect, long start, long now)
    {
        const string points = "查询积分";
        const long userId = 7123456789123456787;
        var codec = new DouyinPacketCodec(Room, DateTimeOffset.FromUnixTimeSeconds(start));
        byte[] frame = Frame(Chat(120, null, text: points, userId: userId));
        var deliveries = codec.Parse(frame);
        expect(deliveries.Count == 1 && deliveries[0] is {
            Text: points, UserId: "7123456789123456787", IdentityOnly: false, SentAt: null,
            GiftId: null, FromPage: false, UnconfirmedHistory: false
        } && deliveries[0].MessageId == $"{Room}-120",
            "stable same-room push without Common field 4 or event_time should deliver full live chat with numeric UID");
        expect(codec.Parse(frame).Count == 0 &&
            codec.Parse(Frame(Chat(120, null, text: points, userId: userId + 1))).Count == 0 &&
            codec.Parse(Frame(Chat(120, now, text: "增加金钱：福州", userId: userId))).Count == 0,
            "timestampless message must suppress exact, different-UID and fresh timestamp replays of its ID");
        expect(codec.Parse(Frame(Chat(121, now, text: points, userId: userId))).Single() is
            { IdentityOnly: false, SentAt: not null, UserId: "7123456789123456787" },
            "timed chat should still carry both UID and server time");
        expect(codec.Parse(Frame([.. Chat(122, 0, text: points), .. Chat(123, (start - 60) * 1000, text: points),
            .. Chat(124, (start + 3600) * 1000, text: points)])).Count == 0,
            "explicit zero, history and future Common create_time timestamps cannot qualify as missing time");
        expect(codec.Parse(Frame([.. Chat(125, null, Room + 1, text: points), .. Chat(126, null, 0, text: points),
            .. Chat(0, null, text: points), .. Chat(127, null, text: points, userId: 0)])).Count == 0,
            "timestampless chat requires verified room, message ID and positive numeric UID");

        expect(codec.Parse(Frame(Chat(128, null, text: points, envelopeId: false))).Single() is
            { IdentityOnly: false, SentAt: null, UserId: "123" } commonOnly && commonOnly.MessageId == $"{Room}-128",
            "positive Common ID alone identifies the timestamp-less message");
        expect(codec.Parse(Frame([.. Chat(129, null, text: points, additionalCommon: Blob(4, [])),
            .. Chat(130, null, text: points, additionalCommon: Number(2, 130)),
            .. Chat(131, null, text: points, additionalUser: Number(1, 124))])).Count == 0,
            "malformed time wire type or duplicate security-sensitive fields must be rejected");

        // ChatMessage.event_time (field 15, tag 120) fallback when Common.create_time is omitted.
        expect(codec.Parse(Frame(Chat(132, null, text: points, userId: userId, eventTime: start + 1))).Single() is
            { IdentityOnly: false, UserId: "7123456789123456787", SentAt: { } secSent } &&
            secSent == DateTimeOffset.FromUnixTimeSeconds(start + 1),
            "valid second-level ChatMessage.event_time populates SentAt with IdentityOnly == false");
        expect(codec.Parse(Frame(Chat(133, null, text: points, userId: userId, eventTime: now))).Single() is
            { IdentityOnly: false, UserId: "7123456789123456787", SentAt: { } msSent } &&
            msSent == DateTimeOffset.FromUnixTimeMilliseconds(now),
            "valid millisecond-level ChatMessage.event_time populates SentAt with IdentityOnly == false");
        expect(codec.Parse(Frame([
            .. Chat(134, null, text: points, userId: userId, eventTime: 0),
            .. Chat(135, null, text: points, userId: userId, eventTime: start - 1),
            .. Chat(136, null, text: points, userId: userId, eventTime: (start - 60) * 1000),
            .. Chat(137, null, text: points, userId: userId, eventTime: start + 3600),
            .. Chat(138, null, text: points, userId: userId, eventTime: (start + 3600) * 1000),
            .. Chat(139, null, text: points, userId: userId, eventTime: start + 1, additionalContent: Number(15, start + 1)),
            .. Chat(140, null, text: points, userId: userId, additionalContent: Blob(15, []))
        ])).Count == 0,
            "zero, pre-connect, future, duplicate or malformed ChatMessage.event_time must be rejected");

        var t = deliveries[0].ReceivedAt;
        var accepted = deliveries[0];
        const string first = """[[1,"测试观众","历史"]]""";
        const string next = """[[2,"测试观众","查询积分"]]""";

        var pending = new DouyinChatFeed();
        pending.Page(first, t);
        expect(pending.Page(next, t.AddSeconds(1)).Count == 0 &&
            pending.Push(accepted with { ReceivedAt = t.AddSeconds(2) }, out var paired) &&
            paired is { IdentityOnly: false, SentAt: null, LateIdentity: false, UserId: "7123456789123456787" } &&
            paired.ReceivedAt == t.AddSeconds(1) && pending.Page(next, t.AddSeconds(5)).Count == 0,
            "pending DOM pairing replaces with identified push without emitting a separate page copy");

        var shown = new DouyinChatFeed();
        shown.Page(first, t);
        shown.Page(next, t.AddSeconds(1));
        expect(shown.Page(next, t.AddSeconds(4)).Single() is { FromPage: true, UserId: null } &&
            shown.Push(accepted with { ReceivedAt = t.AddSeconds(5) }, out var late) &&
            late is { IdentityOnly: false, SentAt: null, LateIdentity: true, UserId: "7123456789123456787" },
            "already displayed DOM query receives late identified push with UID");

        var native = new DouyinChatFeed();
        native.Page(first, t);
        expect(native.Push(accepted with { ReceivedAt = t.AddSeconds(1) }, out var original) &&
            original is { IdentityOnly: false, SentAt: null, UserId: "7123456789123456787" } &&
            native.Page(next, t.AddSeconds(2)).Count == 0 && native.Page(next, t.AddSeconds(5)).Count == 0,
            "DOM mirror must not replay native-first timestampless push as a separate live row");
    }

    private static void CheckChatFeed(Action<bool, string> expect)
    {
        var t = DateTimeOffset.Now;
        var feed = new DouyinChatFeed();
        const string before = """[[0,"甲","历史1"],[1,"甲","历史2"]]""";
        const string after = """[[0,"甲","历史1"],[1,"甲","历史2"],[2,"甲","查询战绩：赵云"],[3,"乙","查询战绩：赵云"]]""";
        expect(feed.Page(before, t).Count == 0, "silent DOM baseline");
        expect(feed.Page(after, t.AddSeconds(1)).Count == 0, "DOM must wait for socket");
        var rows = feed.Page(after, t.AddSeconds(4));
        expect(rows.Count == 2 && rows[0].UserName == "甲" && rows[1].UserName == "乙" &&
            rows.All(row => row.FromPage && row.Text == Query), "two new DOM messages, no socket");
        expect(!feed.Push(new(t.AddSeconds(5), "甲", Query), out _), "late socket duplicated fallback");
        expect(feed.Page(before, t.AddSeconds(6)).Count == 0 && feed.Page(after, t.AddSeconds(9)).Count == 0,
            "old DOM rows replayed");

        const string first = """[[4,"甲","原生先到"]]""";
        expect(feed.Push(new(t.AddSeconds(10), "甲", "原生先到"), out _), "socket first");
        expect(feed.Page(first, t.AddSeconds(11)).Count == 0 && feed.Page(first, t.AddSeconds(14)).Count == 0,
            "DOM duplicated socket");
        const string early = """[[5,"甲","等待期间"]]""";
        expect(feed.Page(early, t.AddSeconds(15)).Count == 0 &&
            feed.Push(new(t.AddSeconds(16), "甲", "等待期间"), out var merged) &&
            merged.ReceivedAt == t.AddSeconds(15) &&
            feed.Page(early, t.AddSeconds(19)).Count == 0, "socket while DOM pending");
        const string command = """[[6,"甲","增加金钱：福州"]]""";
        expect(feed.Page(command, t.AddSeconds(20)).Count == 0 &&
            feed.Page(command, t.AddSeconds(23)).Single().FromPage, "DOM resource text lost source");
        expect(feed.Push(new(t.AddSeconds(60), "甲", Query), out _), "socket deduplication window never expires");

        const string troops = "增加兵力:北平", food = "增加粮草：盛京";
        var supplies = new DouyinChatFeed();
        const string history = """[[1,"甲","增加兵力:北平"],[2,"乙","增加粮草：盛京"]]""";
        const string live = """[[3,"丙","增加兵力:北平"],[4,"丁","增加粮草：盛京"]]""";
        expect(supplies.Page("null", t).Count == 0 && supplies.Page(history, t.AddSeconds(1)).Count == 0 &&
            supplies.Page(history, t.AddSeconds(4)).Count == 0, "replayed historical supplies");
        expect(supplies.Push(new(t.AddSeconds(5), "丁", food), out var native) && !native.FromPage &&
            supplies.Page(live, t.AddSeconds(6)).Count == 0, "native supply received before DOM");
        var result = supplies.Page(live, t.AddSeconds(9)).Single();
        expect(result.FromPage && result.Text == troops && result.ReceivedAt == t.AddSeconds(6) &&
            !supplies.Push(new(t.AddSeconds(10), "丙", troops), out _), "late native duplicated page supply");
        expect(supplies.Page(live, t.AddSeconds(30)).Count == 0, "same DOM indexes replayed after dedup window");
        const string pending = """[[5,"戊","增加粮草：盛京"]]""";
        expect(supplies.Page(pending, t.AddSeconds(31)).Count == 0 &&
            supplies.Push(new(t.AddSeconds(32), "戊", food), out var combined) &&
            combined.ReceivedAt == t.AddSeconds(31) && supplies.Page(pending, t.AddSeconds(34)).Count == 0,
            "native supply lost earlier DOM timestamp or duplicated while pending");
        var blank = new DouyinChatFeed();
        expect(blank.Page("[]", t).Count == 0 && blank.Page(history, t.AddSeconds(1)).Count == 0,
            "blank page replay before fallback");
        var firstBatch = blank.Page(history, t.AddSeconds(4));
        expect(firstBatch.Count == 2 && firstBatch.All(x => x.FromPage && x.UnconfirmedHistory),
            "late initial history allowed to write");
        blank.Page(live, t.AddSeconds(5));
        var nextBatch = blank.Page(live, t.AddSeconds(8));
        expect(nextBatch.Count == 2 && nextBatch.All(x => x.FromPage && !x.UnconfirmedHistory),
            "subsequent rows marked as history");
    }

    private static void CheckRepeatedGold(Action<bool, string> expect)
    {
        var t = DateTimeOffset.UnixEpoch;
        const string gold = "增加金钱：福州";
        const string initial = """[[0,"乙","历史"]]""";
        const string one = """[[1,"甲","增加金钱：福州"]]""";
        const string two = """[[2,"甲","增加金钱：福州"]]""";
        const string both = """[[1,"甲","增加金钱：福州"],[2,"甲","增加金钱：福州"]]""";
        const string three = """[[3,"甲","增加金钱：福州"]]""";

        var pageFirst = new DouyinChatFeed();
        pageFirst.Page(initial, t);
        expect(pageFirst.Page(both, t.AddSeconds(1)).Count == 0 &&
            pageFirst.Page(both, t.AddSeconds(4)).Count == 2, "two distinct page indexes collapsed");
        expect(!pageFirst.Push(new(t.AddSeconds(5), "甲", gold), out _) &&
            !pageFirst.Push(new(t.AddSeconds(6), "甲", gold), out _) &&
            pageFirst.Push(new(t.AddSeconds(7), "甲", gold), out _), "page deliveries did not consume exactly two pushes");

        var pushFirst = new DouyinChatFeed();
        pushFirst.Page(initial, t);
        expect(pushFirst.Push(new(t.AddSeconds(1), "甲", gold), out _) &&
            pushFirst.Push(new(t.AddSeconds(2), "甲", gold), out _), "distinct native deliveries collapsed");
        expect(pushFirst.Page(both, t.AddSeconds(3)).Count == 0 &&
            pushFirst.Page(both, t.AddSeconds(6)).Count == 0, "pushes repeated on page");
        pushFirst.Page(three, t.AddSeconds(7));
        expect(pushFirst.Page(three, t.AddSeconds(10)).Single().ReceivedAt == t.AddSeconds(7),
            "extra page delivery incorrectly paired with prior push");

        var mixed = new DouyinChatFeed();
        mixed.Page(initial, t);
        mixed.Page(one, t.AddSeconds(1));
        expect(mixed.Page(one, t.AddSeconds(4)).Count == 1 &&
            mixed.Page(two, t.AddSeconds(5)).Count == 0 &&
            !mixed.Push(new(t.AddSeconds(6), "甲", gold), out _), "late push did not consume first emitted row");
        expect(mixed.Page(two, t.AddSeconds(8)).Single().ReceivedAt == t.AddSeconds(5),
            "late push for first row consumed a newer pending row");

        var history = new DouyinChatFeed();
        history.Page("[]", t);
        history.Page(one, t.AddSeconds(1));
        history.Page(two, t.AddSeconds(2));
        var rows = history.Page(both, t.AddSeconds(5));
        expect(rows.Count == 2 && rows[0].UnconfirmedHistory && !rows[1].UnconfirmedHistory,
            "initial history consumed a new identical gold command");

        // A read-only initial row must never serve as the live push's matching copy.
        string Trace(double pushAt)
        {
            var feed = new DouyinChatFeed();
            feed.Page("[]", t);
            var deliveries = new List<BiliDanmakuMessage>();
            bool accepted = false;
            void Push() => accepted = feed.Push(new(t.AddSeconds(pushAt), "甲", gold), out _);
            if (pushAt < 1) Push();
            deliveries.AddRange(feed.Page(one, t.AddSeconds(1)));
            if (pushAt == 2) Push();
            if (pushAt > 3)
            {
                deliveries.AddRange(feed.Page(one, t.AddSeconds(4)));
                Push();
            }
            int copyAt = pushAt > 3 ? 6 : 3;
            deliveries.AddRange(feed.Page(two, t.AddSeconds(copyAt)));
            deliveries.AddRange(feed.Page(two, t.AddSeconds(copyAt + 3)));
            return $"{accepted}/{deliveries.Count(x => !x.UnconfirmedHistory)}";
        }
        var traces = new[] { Trace(2), Trace(5), Trace(0.5) };
        expect(traces.All(trace => trace == "True/0"),
            "history pending / displayed / native first, expected True/0 for native accepted and writable page copies: " +
            string.Join(", ", traces));
    }

    // Synthetic protobuf wire values, independent of the production reader.
    private static byte[] Chat(long id, long? time, long room = Room, string method = "WebcastChatMessage",
        string text = Query, bool envelopeId = true, long userId = 123, byte[]? additionalCommon = null,
        byte[]? additionalUser = null, long? eventTime = null, byte[]? additionalContent = null)
    {
        byte[] timeField = time.HasValue ? Number(4, time.Value) : [];
        byte[] eventTimeField = eventTime.HasValue ? Number(15, eventTime.Value) : [];
        byte[] common = [.. Number(2, id), .. Number(3, room), .. timeField, .. additionalCommon ?? []];
        byte[] user = [.. Number(1, userId), .. Text(3, "测试观众"), .. additionalUser ?? []];
        byte[] content = [.. Blob(1, common), .. Blob(2, user), .. Text(3, text), .. eventTimeField, .. Number(20, 1),
            .. additionalContent ?? []];
        byte[] envelope = [.. Text(1, method), .. Blob(2, content)];
        return Blob(1, envelopeId ? [.. envelope, .. Number(3, id)] : envelope);
    }

    private static byte[] Frame(byte[] response) =>
        [.. Number(1, 9), .. Text(6, "gzip"), .. Text(7, "msg"), .. Blob(8, Gzip(response))];

    private static byte[] Gzip(byte[] response)
    {
        using var buffer = new MemoryStream();
        using (var zip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
            zip.Write(response);
        return buffer.ToArray();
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
}
