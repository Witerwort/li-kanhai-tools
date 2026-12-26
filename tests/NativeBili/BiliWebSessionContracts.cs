using System.Text.Json;
using System.Text.Json.Serialization;
using LiKanhaiTools.Native.Bili;

internal static class BiliWebSessionContracts
{
    private const long Room = 314159;
    private const string Page = "https://live.bilibili.com/314159";
    private const string Socket = "wss://broadcastlv.chat.bilibili.com/sub";
    private const string Request = "socket-1";
    private const long Sender = 9007199254740993;
    private static readonly DateTimeOffset Start = new(2026, 12, 25, 1, 2, 3, TimeSpan.Zero);
    private static readonly byte[] Auth = BiliPacketCodec.Encode(8, "{\"code\":0}"u8);
    private static readonly JsonSerializerOptions OmitNull = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    internal static void Run()
    {
        int count = 0;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("B站扫码登录: " + label);
            count++;
        }

        Check(BiliWebSession.IsRoomPage(Page, Room) &&
            BiliWebSession.IsRoomPage(Page + "/?f=1#section", Room), "official room page");
        foreach (string url in new[]
        {
            "http://live.bilibili.com/314159", "https://live.bilibili.com.evil.invalid/314159", Page + "8",
            "https://live.bilibili.com:8443/314159", "https://guest@live.bilibili.com/314159", Page + "/extra",
            "https://live.bilibili.com/%33%31%34%31%35%39"
        }) Check(!BiliWebSession.IsRoomPage(url, Room), "reject page " + url);
        const string metadata = "{\"code\":0,\"data\":{\"room_id\":314159,\"short_id\":84}}";
        Check(BiliWebSession.TryReadRoomId(metadata, Room, out long canonical) && canonical == Room,
            "room metadata verifies exact long room");
        Check(BiliWebSession.TryReadRoomId(metadata, 84, out canonical) && canonical == Room,
            "official short room resolves to long room");
        Check(!BiliWebSession.TryReadRoomId(metadata, 85, out _) &&
            !BiliWebSession.TryReadRoomId(metadata.Replace("314159", "\"314159\""), 84, out _) &&
            !BiliWebSession.TryReadRoomId(metadata.Replace("\"code\":0", "\"code\":-1"), 84, out _) &&
            !BiliWebSession.TryReadRoomId("{", 84, out _), "room metadata refuses mismatch, malformed and negative responses");

        using (var passport = new BiliWebSession(Room))
        {
            const string loginPage = "https://passport.bilibili.com/login";
            passport.Navigate(loginPage);
            passport.SocketCreated(loginPage, Request, Socket);
            passport.Receive(loginPage, Request, Auth, Start);
            Check(!passport.IsConnected && !passport.IsReceiving &&
                !passport.ApplyLoginCheck(loginPage, false, Start) && !passport.ApplyLoginCheck(loginPage, null, Start),
                "the official sign-in page cannot listen or leave before confirmed login");
            Check(!passport.ApplyLoginCheck(loginPage.Replace("bilibili.com", "bilibili.com.invalid"), true, Start),
                "an alternate login page cannot trigger the room return");
            Check(passport.ApplyLoginCheck(loginPage, true, Start) && !passport.IsReceiving,
                "the official sign-in page can request a room return without starting the receiver");
            passport.Navigate(Page, afterLoginReload: true);
            passport.SocketCreated(Page, Request, Socket);
            passport.Receive(Page, Request, Auth, Start);
            Check(!passport.IsReceiving && !passport.ApplyLoginCheck(loginPage, true, Start),
                "a returned room rejects old passport evidence and needs its own check");
            Check(!passport.ApplyLoginCheck(Page, true, Start) && passport.IsReceiving,
                "after passport login only the returned room and fresh handshake can start reception");
        }

        using var session = new BiliWebSession(Room);
        session.Navigate(Page);
        session.SocketCreated(Page, Request, "wss://broadcastlv.chat.bilibili.com.evil.invalid/sub");
        session.Receive(Page, Request, Auth, Start);
        Check(!session.IsConnected, "unofficial socket cannot authorize");
        session.SocketCreated(Page + "8", Request, Socket);
        session.Receive(Page, Request, Auth, Start);
        Check(!session.IsConnected, "wrong room socket cannot authorize");
        foreach (string initiator in new[] { "https://example.invalid/loader.js", Page + "8", "https://passport.bilibili.com/" })
        {
            session.SocketCreated(Page, Request, Socket, initiator);
            session.Receive(Page, Request, Auth, Start);
            Check(!session.IsConnected, "explicit foreign socket initiator cannot authorize");
        }
        const string guest = "guest-socket";
        session.SocketCreated(Page, guest, Socket, "https://s1.hdslb.com/live/loader.js");
        var fresh = Chat("new", Start.AddSeconds(1));
        Check(session.Receive(Page, guest, fresh, Start.AddSeconds(2)).Count == 0, "pre-auth frame cannot publish");
        session.Receive(Page, "unexpected", Auth, Start);
        Check(!session.IsConnected, "unknown connection cannot authorize");
        session.Receive(Page, guest, Auth, Start);
        Check(session.IsConnected && !session.IsReceiving &&
            !session.ApplyLoginCheck(Page, false, Start) && !session.ApplyLoginCheck(Page, null, Start) &&
            !session.ApplyLoginCheck(Page + "8", true, Start), "guest, indeterminate or alternate room cannot begin receiving");
        Check(session.Receive(Page, guest, fresh, Start.AddSeconds(2)).Count == 0, "guest transport cannot publish");
        Check(session.ApplyLoginCheck(Page, true, Start) && !session.IsReceiving,
            "confirmed login requests a clean room navigation without starting guest transport");
        Check(session.Receive(Page, guest, fresh, Start.AddSeconds(2)).Count == 0, "pre-login socket revoked");
        session.Navigate(Page, afterLoginReload: true);
        session.SocketCreated(Page, Request, Socket);
        session.Receive(Page, guest, Auth, Start);
        Check(!session.IsReceiving, "guest handshake cannot satisfy the fresh room connection");
        session.Receive(Page, Request, Auth, Start);
        Check(session.IsConnected, "official socket authorized");
        var now = Start.AddSeconds(3);
        Check(!session.IsReceiving && session.Receive(Page, Request, fresh, now).Count == 0,
            "fresh websocket handshake alone cannot publish");
        Check(!session.ApplyLoginCheck(Page, true, Start.AddMilliseconds(500)) && session.IsReceiving,
            "confirmed login and a fresh official handshake start automatically");
        Check(session.Receive(Page + "8", Request, fresh, now).Count == 0, "wrong room cannot publish");
        var messages = session.Receive(Page, Request, fresh, now);
        Check(messages.Count == 1 && messages[0].UserId == "9007199254740993" &&
            messages[0].Text == "我的积分" && messages[0].UserName == "合成账号", "exact numeric UID and message");
        Check(session.Receive(Page, Request, fresh, now).Count == 0, "same event cannot replay");
        Check(session.Receive(Page, Request, Chat("second", Start.AddSeconds(1)), now).Count == 1,
            "distinct events with equal sender timestamp remain independent");
        Check(session.Receive(Page, Request, Chat("packet-room", Start.AddSeconds(1), explicitRoom: Room + 1), now).Count == 0 &&
            session.Receive(Page, Request, Chat("packet-room", Start.AddSeconds(1), explicitRoom: Room), now).Count == 1,
            "explicit packet room mismatch is rejected and does not consume a valid event");
        foreach (var (label, sent) in new (string, DateTimeOffset?)[]
        {
            ("missing time", null), ("before handshake", Start.AddMilliseconds(-1)),
            ("at handshake", Start), ("before official confirmation", Start.AddMilliseconds(499)),
            ("at official confirmation", Start.AddMilliseconds(500)), ("future", now.AddMilliseconds(2001))
        }) Check(session.Receive(Page, Request, Chat(label, sent), now).Count == 0, label);
        var clockSkew = Chat("server-clock-ahead", now.AddSeconds(2));
        Check(session.Receive(Page, Request, clockSkew, now).Count == 1 &&
            session.Receive(Page, Request, clockSkew, now).Count == 0, "small server clock lead is allowed without disabling deduplication");
        Check(session.Receive(Page, Request, Chat(null, Start.AddSeconds(2)), now).Count == 0,
            "fresh packet without a replay key");
        var nestedId = Chat("", Start.AddSeconds(2), extraId: "31ae6fcdd988423fa6a1c4a0962d1167");
        var nestedIdReplay = Chat(null, Start.AddSeconds(2), extraId: "31ae6fcdd988423fa6a1c4a0962d1167");
        var signedInChat = session.Receive(Page, Request, nestedId, now);
        Check(signedInChat.Count == 1 && signedInChat[0].UserId == "9007199254740993" &&
            signedInChat[0].Text == "我的积分", "fresh DANMU_MSG with empty dm_v2 and nested extra id_str reaches the tool");
        Check(session.Receive(Page, Request, nestedId, now).Count == 0 &&
            session.Receive(Page, Request, nestedIdReplay, now).Count == 0, "nested id remains deduplicated with empty or absent dm_v2");
        var disguisedChat = Chat("", Start.AddSeconds(2), "***", extraId: "284749eed38c55993c6d9a9513912a7e");
        var anonymous = session.Receive(Page, Request, disguisedChat, now);
        Check(anonymous.Count == 1 && anonymous[0].UserId is null, "stable nested ID does not confer identity on masked UID");
        Check(session.Receive(Page, Request, Chat("", Start.AddSeconds(2), explicitRoom: Room + 1,
            extraId: "7ac392b86bbadffa56151996dec4b95b"), now).Count == 0, "nested ID cannot bypass wrong room rejection");
        var rootId = Chat("", Start.AddSeconds(2), rootId: "optional-msg-id-1");
        Check(session.Receive(Page, Request, rootId, now).Count == 1 &&
            session.Receive(Page, Request, rootId, now).Count == 0, "documented root message ID also supplies a stable replay key");
        Check(session.Receive(Page, Request, Chat("", Start.AddSeconds(2), extraId: "-1", rootId: "0"), now).Count == 0,
            "placeholder IDs cannot become replay keys");
        var legacyNonce = Chat("", Start.AddSeconds(2), nonce: -853207114);
        Check(session.Receive(Page, Request, legacyNonce, now).Count == 1 &&
            session.Receive(Page, Request, legacyNonce, now).Count == 0,
            "timestamp, numeric UID and documented legacy nonce still supply a replay key");
        foreach (var (label, uid, nested, expected) in new (string, object, long, string?)[]
        {
            ("zero", 0L, 0, null), ("masked", "***", 0, null), ("conflicting", Sender, Sender + 1, null),
            ("official nested UID", 0L, Sender, "9007199254740993")
        })
        {
            var identity = session.Receive(Page, Request, Chat(label, Start.AddSeconds(2), uid, nested), now);
            Check(identity.Count == 1 && identity[0].UserId == expected, label);
        }

        var gift = Gift("gold-delta", Start.AddSeconds(1).ToUnixTimeSeconds(), "gold");
        var rewards = session.Receive(Page, Request, gift, now);
        Check(rewards.Count == 1 && rewards[0].GiftId == "gold-delta" && rewards[0].GiftCount == 2 &&
            rewards[0].GiftValue == 300 && !rewards[0].Cumulative, "verified gift retains the existing fields for awarding points");
        Check(session.Receive(Page, Request, gift, now).Count == 0, "replayed gift does not yield a reward");
        byte[] secondViewerGift = Gift("gold-delta", Start.AddSeconds(1).ToUnixTimeSeconds(), "gold", uid: Sender + 1);
        var secondViewerRewards = session.Receive(Page, Request, secondViewerGift, now);
        Check(secondViewerRewards.Count == 1 && secondViewerRewards[0].UserId == "9007199254740994" &&
            secondViewerRewards[0].GiftId == "gold-delta", "two viewers can have independent gifts with the same transaction ID");
        Check(session.Receive(Page, Request, secondViewerGift, now).Count == 0, "second viewer's own gift replay is still dropped");
        var silver = session.Receive(Page, Request, Gift("silver-delta", Start.AddSeconds(1).ToUnixTimeSeconds(), "silver"), now);
        Check(silver.Count == 1 && silver[0].GiftCount == 2 && silver[0].GiftValue == 0,
            "gifts without verified gold value retain the per-item count");
        Check(session.Receive(Page, Request, Gift("no-time", null, "gold"), now).Count == 0 &&
            session.Receive(Page, Request, Gift("invalid-time", "time", "gold"), now).Count == 0 &&
            session.Receive(Page, Request, Gift("old-time", Start.ToUnixTimeSeconds(), "gold"), now).Count == 0,
            "missing, malformed and early gift timestamp cannot yield a reward");
        Check(session.Receive(Page, Request, Gift(null, Start.AddSeconds(1).ToUnixTimeSeconds(), "gold"), now).Count == 0,
            "gift without a stable transaction ID does not yield a reward");
        Check(session.Receive(Page, Request, Gift("future-gift", now.AddSeconds(1).ToUnixTimeSeconds(), "gold"), now).Count == 0,
            "chat clock tolerance does not permit future gifts");
        Check(session.Receive(Page, Request, Gift("foreign-gift", Start.AddSeconds(1).ToUnixTimeSeconds(), "gold", Room + 1),
            now).Count == 0, "gift with a different explicit room cannot yield a reward");

        var malformed = Chat("must-not-publish", Start.AddSeconds(2)).Concat(new byte[7]).ToArray();
        Check(session.Receive(Page, Request, malformed, now).Count == 0 && !session.IsConnected && session.NeedsReload,
            "partly valid packet with malformed trailing bytes cannot publish and clears authorization");
        session.SocketCreated(Page, Request, Socket);
        session.Receive(Page, Request, Auth, now);
        Check(!session.IsConnected, "damaged channel cannot reauthorize before navigation");
        string next = "socket-2";
        session.Navigate(Page);
        Check(session.ApplyLoginCheck(Page, true, Start.AddSeconds(4)), "regular navigation must confirm and refresh again");
        session.Navigate(Page, afterLoginReload: true);
        session.SocketCreated(Page, next, Socket);
        session.Receive(Page, Request, Auth, Start);
        Check(!session.IsConnected && session.Receive(Page, Request, fresh, now).Count == 0,
            "old request remains invalid after navigation");
        session.Receive(Page, next, Auth, Start.AddSeconds(4));
        Check(!session.IsReceiving && !session.ApplyLoginCheck(Page + "8", true, Start.AddSeconds(4)),
            "navigation revokes authorization and another room cannot restore it");
        Check(!session.ApplyLoginCheck(Page, true, Start.AddSeconds(4)) && session.IsReceiving,
            "new document confirms official login and starts automatically");
        Check(session.Receive(Page, next, fresh, Start.AddSeconds(6)).Count == 0,
            "reconnect cannot replay old frames");
        Check(session.Receive(Page, next, Chat("new", Start.AddSeconds(5)), Start.AddSeconds(6)).Count == 0,
            "replay identifier remains blocked even if new timestamp passes after navigation");
        Check(session.Receive(Page, next, Chat("reconnect", Start.AddSeconds(5)), Start.AddSeconds(6)).Count == 1,
            "new authorized connection receives fresh messages");
        session.SocketClosed(Request);
        Check(session.IsConnected, "obsolete close cannot disconnect the current socket");
        session.SocketClosed(next);
        Check(!session.IsConnected && session.Receive(Page, next, fresh, now).Count == 0,
            "current socket close invalidates later frames");
        string automatic = "socket-3";
        session.SocketCreated(Page, automatic, Socket);
        session.Receive(Page, automatic, Auth, Start.AddSeconds(7));
        Check(!session.IsReceiving && !session.ApplyLoginCheck(Page, null, Start.AddSeconds(7)),
            "browser reconnect requires a fresh positive login check");
        Check(!session.ApplyLoginCheck(Page, true, Start.AddSeconds(7)) && session.IsReceiving,
            "new browser socket and current login evidence restore reception");
        Check(session.IsReceiving && session.Receive(Page, automatic, Chat("before automatic socket", Start.AddSeconds(6)),
            Start.AddSeconds(9)).Count == 0, "browser retry uses a new cutoff");
        Check(session.Receive(Page, automatic, Chat("after automatic socket", Start.AddSeconds(8)),
            Start.AddSeconds(9)).Count == 1, "new browser socket receives fresh messages");
        Check(!session.ApplyLoginCheck(Page, false, Start.AddSeconds(9)) && !session.IsReceiving &&
            session.Receive(Page, automatic, Chat("after sign-out", Start.AddSeconds(10)), Start.AddSeconds(11)).Count == 0,
            "confirmed sign-out invalidates the current authorized socket");
        session.Navigate(Page + "8");
        session.SocketCreated(Page, Request, Socket);
        session.Receive(Page, Request, Auth, Start);
        Check(!session.IsConnected, "unapproved navigation rejects prior room callbacks");
        session.Dispose();
        session.Navigate(Page);
        session.SocketCreated(Page, Request, Socket);
        Check(!session.ApplyLoginCheck(Page, true, Start) &&
            session.Receive(Page, Request, Auth, Start).Count == 0 && !session.IsConnected,
            "disposed detector cannot authorize late callbacks");

        using var idle = new BiliWebSession(Room);
        idle.Navigate(Page);
        idle.SocketCreated(Page, Request, Socket);
        idle.Receive(Page, Request, BiliPacketCodec.Encode(8, "{\"code\":-1}"u8), Start);
        Check(!idle.IsConnected && idle.NeedsReload, "explicit auth failure invalidates this browser channel");
        idle.Navigate(Page);
        idle.SocketCreated(Page, Request, Socket);
        idle.SocketCreated(Page, next, Socket);
        Check(!idle.IsConnected && idle.NeedsReload, "ambiguous two active sockets require a fresh page");
        idle.Navigate(Page);
        Check(idle.ApplyLoginCheck(Page, true, Start), "first positive login check requests a reload");
        idle.Navigate(Page, afterLoginReload: true);
        Check(!idle.ApplyLoginCheck(Page, true, Start) && !idle.IsReceiving,
            "post-reload login check arriving first does not start a receiver without a handshake");
        idle.SocketCreated(Page, Request, Socket);
        idle.Receive(Page, Request, Auth, Start);
        Check(idle.IsReceiving, "successful handshake starts automatically when login check arrived first");
        byte[] heartbeat = BiliPacketCodec.Encode(3, []);
        idle.Receive(Page, Request, heartbeat, Start.AddSeconds(60));
        idle.Receive(Page, Request, heartbeat, Start.AddSeconds(120));
        Check(idle.Receive(Page, Request, Chat("expired", Start.AddSeconds(1)), Start.AddSeconds(122)).Count == 0 &&
            idle.IsReceiving, "old message blocked although current connection still has a heartbeat");
        Check(idle.CheckTimeout(Start.AddSeconds(196)) && idle.NeedsReload && !idle.IsReceiving,
            "lost heartbeat stops receiving and requires reload");
        Console.WriteLine($"PASS Bili web session: {count} synthetic checks");
    }

    private static byte[] Chat(string? eventId, DateTimeOffset? sent, object? uid = null, long nestedUid = 0,
        long? explicitRoom = null, string? extraId = null, string? rootId = null, long? nonce = null)
    {
        var metadata = new object?[16];
        metadata[4] = sent?.ToUnixTimeMilliseconds();
        metadata[5] = nonce;
        if (nestedUid > 0 || extraId is not null)
            metadata[15] = new
            {
                user = nestedUid > 0 ? new { uid = nestedUid } : null,
                extra = extraId is null ? null : JsonSerializer.Serialize(new { id_str = extraId })
            };
        return BiliPacketCodec.Encode(5, JsonSerializer.SerializeToUtf8Bytes(new
        {
            cmd = "DANMU_MSG:4:0:2:2:2:0",
            dm_v2 = eventId,
            msg_id = rootId,
            data = explicitRoom is { } roomId ? new { roomid = roomId } : null,
            info = new object[] { metadata, "我的积分", new[] { uid ?? Sender, "合成账号" } }
        }, OmitNull));
    }

    private static byte[] Gift(string? id, object? stamp, string coinType, long room = Room, long uid = Sender) =>
        BiliPacketCodec.Encode(5, JsonSerializer.SerializeToUtf8Bytes(new
        {
            cmd = "SEND_GIFT",
            data = new
            {
                uid, uname = "合成账号", tid = id, timestamp = stamp, roomid = room,
                num = 2, coin_type = coinType, price = 150, total_coin = 300
            }
        }));
}
