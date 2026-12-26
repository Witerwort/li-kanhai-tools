using System.IO.Compression;
using System.Text;
using LiKanhaiTools.Native.Bili;

static void Check(bool value, string name)
{
    if (!value) throw new Exception(name);
}

await OpenLiveContracts.RunAsync();
BiliWebSessionContracts.Run();

Check(BiliRoomId.TryParse("123", out var room) && room == 123, "Numeric room ID");
Check(BiliRoomId.TryParse("https://live.bilibili.com/456?foo=1", out room) && room == 456, "Room URL");
Check(!BiliRoomId.TryParse("https://live.bilibili.com.evil.com/456", out _), "Host check");
Check(!BiliRoomId.TryParse("0", out _), "Zero room ID");
DouyinContracts.Run();

var auth = BiliPacketCodec.Encode(7, "{}"u8);
Check(auth[0] == 0 && auth[3] == 18 && auth[11] == 7, "Big endian packet header");

var codec = new BiliPacketCodec();
var messages = 0;
var heartbeats = 0;
var authCode = -999;
codec.Danmaku += message =>
{
    Check(message.UserName == "测试观众" && message.Text == "查询五维：赵云", "Danmaku fields");
    messages++;
};
codec.Heartbeat += () => heartbeats++;
codec.AuthReply += code => authCode = code;

var body = Encoding.UTF8.GetBytes("{\"cmd\":\"DANMU_MSG:4:0:2:2:2:0\",\"info\":[[],\"查询五维：赵云\",[0,\"测试观众\"]]}");
var raw = BiliPacketCodec.Encode(5, body);
codec.Parse(raw);
Check(messages == 1, "Plain packet");
var rosterCodec = new BiliPacketCodec();
var roster = new List<BiliDanmakuMessage>();
rosterCodec.Danmaku += roster.Add;
void DeliverRoster(long uid, long nestedUid, string name)
{
    object?[] metadata = new object?[16];
    if (nestedUid > 0) metadata[15] = new { user = new { uid = nestedUid } };
    var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
    {
        cmd = "DANMU_MSG",
        info = new object[] { metadata, "普通弹幕", new object[] { uid, name } }
    });
    rosterCodec.Parse(BiliPacketCodec.Encode(5, payload));
}
DeliverRoster(0, 123, "甲***");
DeliverRoster(0, 0, "甲***");
DeliverRoster(123, 999, "甲***");
Check(roster.Select(message => message.UserId).SequenceEqual(new string?[] { "123", null, null }) &&
    roster.All(message => message.UserName == "甲***" && message.Text == "普通弹幕"),
    "Bili roster: nested UID retained with masked name, empty/conflicting UID stays unidentified");
Console.WriteLine("PASS Bili roster: masked sender with nested UID, absent UID, conflicting UID");
codec.Parse(BiliPacketCodec.Encode(3, new byte[4]));
codec.Parse(BiliPacketCodec.Encode(8, "{\"code\":0}"u8));
Check(heartbeats == 1 && authCode == 0, "Heartbeat and auth reply");

foreach (var version in new[] { 2, 3 })
{
    using var output = new MemoryStream();
    using (Stream compressed = version == 2
        ? new ZLibStream(output, CompressionLevel.Fastest, true)
        : new BrotliStream(output, CompressionLevel.Fastest, true))
        compressed.Write(raw);
    var outer = BiliPacketCodec.Encode(5, output.ToArray());
    outer[6] = 0;
    outer[7] = (byte)version;
    codec.Parse(outer);
}
Check(messages == 3, "Zlib and Brotli packets");

var malformed = (byte[])raw.Clone();
malformed[3] = 0;
try
{
    codec.Parse(malformed);
    throw new Exception("Malformed packet accepted");
}
catch (InvalidDataException) { }

var heartbeat = BiliPacketCodec.Encode(3, []);
var unknown = (byte[])raw.Clone();
unknown[7] = 9;
var badJson = BiliPacketCodec.Encode(5, "{"u8);
codec.Parse([.. unknown, .. badJson, .. raw, .. heartbeat, .. BiliPacketCodec.Encode(8, "{}"u8)]);
Check(messages == 4 && heartbeats == 2 && authCode == int.MinValue, "skip unknown/invalid and continue");
var nested = raw;
for (int depth = 1; depth <= 5; depth++)
{
    using var output = new MemoryStream();
    using (var compressed = new ZLibStream(output, CompressionLevel.Fastest, true))
        compressed.Write(nested);
    nested = BiliPacketCodec.Encode(5, output.ToArray());
    nested[7] = 2;
    if (depth == 4) codec.Parse(nested);
}
Check(messages == 5, "depth four accepted");
foreach (var invalid in new[] { raw[..15], raw[..^1], nested, new byte[8 * 1024 * 1024 + 1] })
{
    try { codec.Parse(invalid); throw new Exception("bad length or depth accepted"); }
    catch (InvalidDataException) { }
}
Check(messages == 5, "invalid packets do not publish");
Console.WriteLine("PASS: room ID, big endian header, plain/zlib/brotli danmaku, auth, heartbeat, invalid packet");

if (args.Length == 2 && args[0] == "--live" && BiliRoomId.TryParse(args[1], out var liveRoom))
{
    using var bootstrap = new BiliRoomBootstrap();
    var server = await bootstrap.GetAsync(liveRoom, CancellationToken.None);
    Console.WriteLine($"PASS: live room bootstrap, room={server.RoomId}, hosts={server.Hosts.Count}");
    await using var client = new BiliDanmakuClient();
    var authenticated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    client.Status += status =>
    {
        if (status.StartsWith("已连接直播间", StringComparison.Ordinal)) authenticated.TrySetResult();
    };
    client.Error += error => Console.Error.WriteLine($"live connection: {error.GetType().Name}: {error.Message}");
    await client.StartAsync(liveRoom);
    await authenticated.Task.WaitAsync(TimeSpan.FromSeconds(25));
    await client.StopAsync();
    Console.WriteLine("PASS: live WebSocket authentication and clean stop");
}
