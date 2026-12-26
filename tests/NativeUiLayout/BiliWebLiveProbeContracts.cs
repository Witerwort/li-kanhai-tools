using System.Buffers.Binary;
using System.IO;
using System.Text.Json;

namespace NativeUiLayout;

internal static class BiliWebLiveProbeContracts
{
    public static void Run(string fixture)
    {
        const long room = 314159;
        const string owner = "9007199254740993";
        const string query = "我的积分";
        DateTimeOffset armedAt = new(2026, 12, 25, 1, 2, 3, TimeSpan.Zero);
        DateTimeOffset now = armedAt.AddSeconds(20);
        DateTimeOffset sentAt = armedAt.AddSeconds(10);
        int checks = 0;

        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("Bili web live probe contract: " + name);
            checks++;
        }

        Check(BiliWebLiveProbe.IsRoomPage("https://live.bilibili.com/314159/?foo=1#section", room), "same room");
        foreach (string url in new[]
        {
            "https://live.bilibili.com/314158", "https://live.bilibili.com.evil.invalid/314159",
            "http://live.bilibili.com/314159", "https://bilibili.com/314159",
            "https://live.bilibili.com:8443/314159", "https://user@live.bilibili.com/314159",
            "https://live.bilibili.com/314159/other", "https://live.bilibili.com/%33%31%34%31%35%39"
        }) Check(!BiliWebLiveProbe.IsRoomPage(url, room), "reject room URL " + url);

        Check(BiliWebLiveProbe.IsDanmakuSocket("wss://broadcastlv.chat.bilibili.com/sub"), "official socket");
        Check(BiliWebLiveProbe.IsDanmakuSocket("wss://broadcastlv.chat.bilibili.com:2245/sub"), "official alternate port");
        foreach (string url in new[]
        {
            "ws://broadcastlv.chat.bilibili.com/sub", "wss://broadcastlv.chat.bilibili.com.evil.invalid/sub",
            "wss://evil.invalid/sub", "wss://chat.bilibili.com/sub", "wss://broadcastlv.chat.bilibili.com:9000/sub",
            "wss://broadcastlv.chat.bilibili.com/other", "wss://broadcastlv.chat.bilibili.com/sub?fake=1",
            "wss://broadcastlv.chat.bilibili.com/sub#fake", "wss://user@broadcastlv.chat.bilibili.com/sub"
        }) Check(!BiliWebLiveProbe.IsDanmakuSocket(url), "reject socket URL " + url);

        bool Match(string? uid, string text, DateTimeOffset? sent) =>
            BiliWebLiveProbe.IsFreshOwnerQuery(uid, owner, text, sent, armedAt, now);

        Check(Match(owner, query, sentAt), "fresh exact command from owner with full numeric UID");
        foreach (string? uid in new[] { null, "", "0", "-1", "09007199254740993", "9007199254740992", "open:1001:MTI" })
            Check(!Match(uid, query, sentAt), "reject absent, invalid or different UID");
        foreach (string text in new[] { "查询积分", " 我的积分", "我的积分 ", "我的积分\n", "我的积分？", "普通弹幕" })
            Check(!Match(owner, text, sentAt), "reject other or non-exact command");
        foreach (DateTimeOffset? sent in new DateTimeOffset?[] { null, armedAt.AddTicks(-1), armedAt, now.AddTicks(1) })
            Check(!Match(owner, query, sent), "reject missing, replayed or future time");
        Check(Match(owner, query, now), "accept exact upper time boundary");
        Check(!BiliWebLiveProbe.IsFreshOwnerQuery(owner, owner, query, sentAt, armedAt, armedAt.AddMinutes(2).AddTicks(1)),
            "expired arming window cannot accept an otherwise matching command");
        Check(!BiliWebLiveProbe.IsFreshOwnerQuery("0", "0", query, sentAt, armedAt, now), "invalid owner cannot authorize itself");

        var (remembered, accounts, balance) = BiliWebLiveProbeStore.Check(fixture, owner);
        Check(remembered && accounts == 1 && balance == 0, "original store saves and reads exactly one identified account");
        Check(!Directory.Exists(Path.Combine(fixture, "store")), "probe store fixture cleaned after success");

        foreach (string invalid in new[] { "0", "open:1001:MTI" })
        {
            bool rejected = false;
            try { BiliWebLiveProbeStore.Check(fixture, invalid); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected && !Directory.Exists(Path.Combine(fixture, "store")), "invalid UID is refused before opening the store");
        }

        bool wrongPathRejected = false;
        string otherPath = Path.Combine(fixture, "other");
        try { BiliWebLiveProbeStore.Check(otherPath, owner); }
        catch (ArgumentException) { wrongPathRejected = true; }
        Check(wrongPathRejected && !Directory.Exists(otherPath), "store refuses a path outside the exact fixture");

        static byte[] Packet(int operation, byte[] body)
        {
            byte[] packet = new byte[16 + body.Length];
            BinaryPrimitives.WriteInt32BigEndian(packet, packet.Length);
            BinaryPrimitives.WriteInt16BigEndian(packet.AsSpan(4), 16);
            BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(8), operation);
            body.CopyTo(packet, 16);
            return packet;
        }

        int decoded = 0;
        void Read(string? uid, string text, DateTimeOffset? sent)
        {
            Check(Match(uid, text, sent), "decoder keeps exact UID, command and timestamp");
            decoded++;
        }

        Check(BiliWebLiveProbeStore.Decode(Packet(8, "{\"code\":0}"u8.ToArray()), Read), "decoder distinguishes accepted socket auth");
        Check(!BiliWebLiveProbeStore.Decode(Packet(8, "{\"code\":-1}"u8.ToArray()), Read), "decoder rejects failed socket auth");
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            cmd = "DANMU_MSG",
            info = new object[] { new object[] { 0, 0, 0, 0, sentAt.ToUnixTimeMilliseconds() }, query, new object[] { long.Parse(owner), "合成账号" } }
        });
        Check(!BiliWebLiveProbeStore.Decode(Packet(5, body), Read) && decoded == 1,
            "fresh chat reaches the probe once and cannot grant socket authorization");
        Console.WriteLine($"PASS Bili web live probe: {checks} synthetic checks");
    }
}
