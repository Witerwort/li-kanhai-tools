using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LiKanhaiTools.Native.Records.Capture.Probes;

internal abstract record ProbeEvent(string EventType, DateTimeOffset ObservedAt, string ObservedAtText,
    int GamePid, string RawJson, string SourceKey);

internal sealed record DefeatProbeEvent(DateTimeOffset ObservedAt, string ObservedAtText, int GamePid,
    string RawJson, string SourceKey, int VictimSlot, int VictimId, int? ActorId)
    : ProbeEvent("unit_defeat", ObservedAt, ObservedAtText, GamePid, RawJson, SourceKey);

internal sealed record CaptureProbeEvent(DateTimeOffset ObservedAt, string ObservedAtText, int GamePid,
    string RawJson, string SourceKey, int VictimId, int UnitLeaderId, ulong PersonPointer,
    ulong UnitPointer, int UnitSlot)
    : ProbeEvent("capture", ObservedAt, ObservedAtText, GamePid, RawJson, SourceKey);

internal sealed record DuelStartedProbeEvent(DateTimeOffset ObservedAt, string ObservedAtText, int GamePid,
    string RawJson, string SourceKey, int FirstId, int SecondId, ulong FirstPointer, ulong SecondPointer)
    : ProbeEvent("duel_started", ObservedAt, ObservedAtText, GamePid, RawJson, SourceKey);

internal sealed record DuelResolvedProbeEvent(DateTimeOffset ObservedAt, string ObservedAtText, int GamePid,
    string RawJson, string SourceKey, int FirstId, int SecondId, int FirstResult, int SecondResult,
    int FirstHp, int SecondHp, int? WinnerId, int? LoserId)
    : ProbeEvent("duel_resolved", ObservedAt, ObservedAtText, GamePid, RawJson, SourceKey);

internal static class ProbeEventParser
{
    internal static ProbeEvent? Parse(string line, int expectedPid, ulong unitArrayFirst)
    {
        using var document = JsonDocument.Parse(line);
        JsonElement item = document.RootElement;
        if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("探针行不是 JSON 对象。");
        string type = Text(item, "event_type");
        if (type is "city_watch" or "siege_hit" or "unverified_defeat") return null; // 旧版校准事件，不作为战绩归因。
        int pid = Number(item, "pid");
        if (pid != expectedPid || pid <= 0) throw new InvalidDataException("探针事件 PID 与当前游戏不符。");
        string stamp = Text(item, "observed_at");
        DateTimeOffset observed = ParseTimestamp(stamp);

        var source = new EventSource(item, line, observed, stamp, pid);
        return type switch
        {
            "unit_defeat" => ParseDefeat(source),
            "capture" => ParseCapture(source, unitArrayFirst),
            "duel_started" => ParseDuelStart(source),
            "duel_resolved" => ParseDuelResult(source),
            _ => throw new InvalidDataException($"未知探针事件类型：{type}")
        };
    }

    private static DateTimeOffset ParseTimestamp(string stamp)
    {
        if (!DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out DateTimeOffset observed))
            throw new InvalidDataException("探针事件时间无效。");
        if (observed.Year is < 2020 or > 2100)
            throw new InvalidDataException("探针事件时间超出合理范围。");
        return observed;
    }

    private readonly record struct EventSource(JsonElement Item, string Line, DateTimeOffset Observed,
        string Stamp, int Pid);

    private static DefeatProbeEvent ParseDefeat(EventSource source)
    {
        var (item, line, observed, stamp, pid) = source;
        int victim = PersonId(item, "victim_id");
        int slot = Number(item, "victim_slot");
        int? actor = OptionalNumber(item, "actor_id");
        if (slot is < 0 or > 500 || actor is <= 0 or > 6000 || actor == victim)
            throw new InvalidDataException("击破结算槽位或主将无效。");
        return new DefeatProbeEvent(observed, stamp, pid, line,
            $"{pid}:{stamp}:{slot}:{victim}", slot, victim, actor);
    }

    private static CaptureProbeEvent ParseCapture(EventSource source, ulong unitArrayFirst)
    {
        var (item, line, observed, stamp, pid) = source;
        int victim = PersonId(item, "victim_id");
        int leader = PersonId(item, "unit_leader_id");
        ulong personPointer = Pointer(item, "person_pointer");
        ulong unitPointer = Pointer(item, "unit_pointer");
        if (unitArrayFirst < 0x10000 || unitPointer < unitArrayFirst)
            throw new InvalidDataException("抓捕探针部队指针不在当前部队数组。");
        ulong delta = unitPointer - unitArrayFirst;
        if (delta >= 501UL * 0x200 || delta % 0x200 != 0)
            throw new InvalidDataException("抓捕探针部队指针未对齐到有效槽位。");
        string key = $"{pid}:{stamp}:{victim}:{unitPointer:X}";
        return new CaptureProbeEvent(observed, stamp, pid, line, key, victim, leader,
            personPointer, unitPointer, checked((int)(delta / 0x200)));
    }

    private static DuelStartedProbeEvent ParseDuelStart(EventSource source)
    {
        var (item, line, observed, stamp, pid) = source;
        int first = PersonId(item, "first_id");
        int second = PersonId(item, "second_id");
        if (first == second) throw new InvalidDataException("单挑探针双方 ID 相同。");
        ulong firstPointer = Pointer(item, "first_pointer");
        ulong secondPointer = Pointer(item, "second_pointer");
        string key = $"{pid}:{stamp}:{first}:{second}";
        return new DuelStartedProbeEvent(observed, stamp, pid, line, key,
            first, second, firstPointer, secondPointer);
    }

    private static DuelResolvedProbeEvent ParseDuelResult(EventSource source)
    {
        var (item, line, observed, stamp, pid) = source;
        int first = PersonId(item, "first_id");
        int second = PersonId(item, "second_id");
        if (first == second) throw new InvalidDataException("单挑结算双方 ID 相同。");
        int firstResult = Number(item, "first_result");
        int secondResult = Number(item, "second_result");
        int firstHp = Number(item, "first_hp");
        int secondHp = Number(item, "second_hp");
        if (firstHp is < 0 or > 100 || secondHp is < 0 or > 100)
            throw new InvalidDataException("单挑探针 HP 超出 0–100。");
        int? winner = DetermineWinner(first, second, firstResult, secondResult, firstHp, secondHp);
        int? loser = winner == first ? second : winner == second ? first : null;
        int? claimed = OptionalNumber(item, "winner_id");
        if (claimed != winner || OptionalNumber(item, "loser_id") != loser)
            throw new InvalidDataException("单挑探针胜负与结果标志和 HP 不一致。");
        string key = $"{pid}:{stamp}:{first}:{second}";
        return new DuelResolvedProbeEvent(observed, stamp, pid, line, key,
            first, second, firstResult, secondResult, firstHp, secondHp, winner, loser);
    }

    private static int? DetermineWinner(int first, int second, int firstResult, int secondResult,
        int firstHp, int secondHp)
    {
        if (firstResult == 0 && secondResult == 1 && firstHp > secondHp) return first;
        if (firstResult == 1 && secondResult == 0 && secondHp > firstHp) return second;
        return null;
    }

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new InvalidDataException($"探针事件缺少 {name}。");

    private static int Number(JsonElement item, string name) =>
        item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int number)
            ? number : throw new InvalidDataException($"探针事件的 {name} 无效。");

    private static int? OptionalNumber(JsonElement item, string name) =>
        item.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null
            ? Number(item, name) : null;

    private static int PersonId(JsonElement item, string name)
    {
        int value = Number(item, name);
        if (value is < 1 or > 6000) throw new InvalidDataException($"探针事件的 {name} 超出武将范围。");
        return value;
    }

    private static ulong Pointer(JsonElement item, string name)
    {
        string text = Text(item, name);
        if (!text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong value) ||
            value < 0x10000)
            throw new InvalidDataException($"探针事件的 {name} 不是有效指针。");
        return value;
    }
}

/// <summary>Reads only newline-terminated JSONL records; preserve incomplete or unrecognized input.</summary>
internal sealed class ProbeEventReader(string path, int expectedPid, ulong unitArrayFirst) : IDisposable
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly IncrementalHash _digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly List<string> _errors = [];
    private bool _uncertain;
    private long _offset;

    internal bool FullyConsumed(string expectedPath, Stream final) =>
        !_uncertain && _errors.Count == 0 && final.Length == _offset &&
        string.Equals(Path.GetFullPath(path), expectedPath, StringComparison.OrdinalIgnoreCase) &&
        _digest.GetCurrentHash().AsSpan().SequenceEqual(SHA256.HashData(final));

    public void Dispose() => _digest.Dispose();

    internal IReadOnlyList<string> Errors => _errors;

    internal IReadOnlyList<ProbeEvent> ReadPending()
    {
        if (!File.Exists(path)) return [];
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        if (source.Length < _offset)
        {
            _uncertain = true;
            _offset = 0;
        }
        source.Position = _offset;
        byte[] buffer = new byte[Math.Min(1024 * 1024, checked((int)Math.Min(source.Length - _offset, int.MaxValue)))];
        int count = source.Read(buffer);
        if (count == 0) return [];
        int lastNewline = Array.LastIndexOf(buffer, (byte)'\n', count - 1, count);
        if (lastNewline < 0) return [];
        var result = new List<ProbeEvent>();
        int start = 0;
        while (start <= lastNewline)
        {
            int end = Array.IndexOf(buffer, (byte)'\n', start, lastNewline + 1 - start);
            if (end < 0) break;
            ReadLine(buffer, start, end, result);
            start = end + 1;
        }
        _digest.AppendData(buffer, 0, lastNewline + 1);
        _offset += lastNewline + 1;
        return result;
    }

    private void ReadLine(byte[] buffer, int start, int end, List<ProbeEvent> result)
    {
        try
        {
            string line = Utf8.GetString(buffer, start, end - start).TrimEnd('\r');
            if (_offset == 0 && start == 0) line = line.TrimStart('\uFEFF');
            if (line.Length > 0)
            {
                ProbeEvent? parsed = ProbeEventParser.Parse(line, expectedPid, unitArrayFirst);
                if (parsed is not null) result.Add(parsed);
                else
                {
                    // DefeatLine emits just these two fields for a non-unit hit.
                    using var row = JsonDocument.Parse(line);
                    var item = row.RootElement;
                    if (item.GetProperty("event_type").GetString() != "unverified_defeat" ||
                        !item.TryGetProperty("pid", out var pid) || pid.ValueKind != JsonValueKind.Number ||
                        !pid.TryGetInt32(out int observed) || observed != expectedPid ||
                        item.EnumerateObject().Count() != 2) _uncertain = true;
                }
            }
        }
        catch (Exception error) when (error is JsonException or DecoderFallbackException or InvalidDataException)
        {
            _errors.Add($"JSONL 字节偏移 {_offset + start}：{error.Message}");
        }
    }
}
