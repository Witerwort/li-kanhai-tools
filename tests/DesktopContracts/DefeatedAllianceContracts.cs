using System.Buffers.Binary;
using System.Security.Cryptography;
using LiKanhaiTools;
using RulerSwitch;

internal static class DefeatedAllianceContracts
{
    private const int Block = 0x126;
    private static readonly AllianceKey Person = new(17, 1);
    private static readonly AllianceKey Target = new(7, 1);
    private static readonly AllianceDeparture Traveler = new(Person, Target, 12, 5, 700, 9000) { Leadership = 84 };
    private static readonly AllianceObservation Arrival = new(Target)
        { City = 12, FreeSpace = 160, Joined = true, TroopsConfirmed = true };
    private static Guid Id(int n) => new(n, 0, 0, new byte[8]);
    private static AllianceGame Outbound() => AllianceGame.Start(Id(1)).Depart(Id(2), Traveler);

    internal static void Run(Action<bool, string> check)
    {
        NativeFormat(check);
        Roster(check);
        Branches(check);
        Travel(check);
        Quotas(check);
        AlliancePlayContracts.Run(check);
        AllianceNativeContracts.Run(check);
    }

    private static byte[] Native()
    {
        var header = new byte[Block];
        BinaryPrimitives.WriteInt32LittleEndian(header, 92);
        "SN14SVEXVER0000\0"u8.CopyTo(header.AsSpan(4));
        var body = new byte[256];
        BinaryPrimitives.WriteInt32LittleEndian(body, 92);
        int[] tail = [101, 102, 104, 105];
        for (int i = 0; i < tail.Length; i++)
            BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(body.Length - 16 + 4 * i), tail[i]);
        return [.. header, .. LwcCodec.Compress(body)];
    }

    private static byte[] Body(byte[] save) => LwcCodec.Decompress(save.AsSpan(Block));

    private static byte[] Changed(byte[] source, int index)
    {
        var copy = source.ToArray();
        copy[index] ^= 1;
        return copy;
    }

    private static void Invalid(Action<bool, string> check, byte[] bytes, string name)
    {
        var report = AllianceSaveReader.Inspect(bytes);
        check(!report.Valid && !string.IsNullOrWhiteSpace(report.Reason), $"D12 拒绝{name}");
        var state = report.Restore();
        check(!state.CanDispatch && state.Active.Count == 0, $"D12 {name}不锁人且停发");
    }

    private static void NativeFormat(Action<bool, string> check)
    {
        byte[] save = Native(), body = Body(save);
        var report = AllianceSaveReader.Inspect(save);
        check(report.Valid && report.BodyLength == 256 && report.Stamp is null &&
            string.Equals(report.Sha256, Convert.ToHexString(SHA256.HashData(save)), StringComparison.OrdinalIgnoreCase),
            "D10 v92 原生快照全长与摘要");
        foreach (int n in new[] { 0, 0x125, Block, Block + 0x10b, save.Length - 1 })
            Invalid(check, save[..n], $"截断至 {n}");
        foreach (int i in new[] { 0, 4, 19, Block, Block + 8 })
            Invalid(check, Changed(save, i), $"原生头或 LWC 字段 {i}");
        Invalid(check, [.. save, 0], "在 LWC 外追加字节");
        byte[] hidden = [.. save, 0];
        BinaryPrimitives.WriteInt32LittleEndian(hidden.AsSpan(Block + 8), hidden.Length - Block - 0x10c);
        Invalid(check, hidden, "扩充 LWC 标称长度但位流有余字节");
        var duplicate = save.ToArray();
        duplicate[Block + 13] = duplicate[Block + 12];
        Invalid(check, duplicate, "重复的置换表条目");
        var oversized = save.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(oversized.AsSpan(Block + 4), 32 * 1024 * 1024 + 1);
        Invalid(check, oversized, "超限正文");
        foreach (int i in new[] { 0, 240, 244, 248, 252 })
            Invalid(check, [.. save[..Block], .. LwcCodec.Compress(Changed(body, i))], $"版本或正文尾标 {i}");
        Invalid(check, [.. save[..Block], .. LwcCodec.Compress(body[..16])], "不足四个尾标的正文");
        Invalid(check, [.. save[..Block], .. LwcCodec.Compress([.. body, .. body[^16..]])], "重叠候选正文尾标");
        check(!AllianceSaveReader.InspectFile("bad-extension.txt").Valid, "只允许原生存档扩展名");
    }

    private static void Roster(Action<bool, string> check)
    {
        // 四个变长文本含 1024 的两侧。使用真实段边界，合成正文不包含任何玩家数据。
        byte[] native = Native();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(92);
        writer.Write(new byte[13]);
        int start = (int)stream.Position;
        foreach (int field in new[] { 9, 31, 10, 1651 }) writer.Write(field);
        int first = (int)stream.Position;
        for (int i = 0; i < 1651; ++i)
        {
            int units = i switch { 0 => 1, 100 => 1023, 400 => 1024, 1300 => 1025, _ => 0 };
            var record = new byte[444 + (units == 0 ? 0 : Math.Max(1024, units) * 2)];
            record[0xd9] = (byte)(i switch { 16 or 17 => 5, 15 => 6, 25 => 7, _ => i % 10 });
            BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(440), units);
            writer.Write(record);
        }
        int end = (int)stream.Position;
        foreach (int field in new[] { 11, 21, 12, 201, 13, 201 }) writer.Write(field);
        writer.Write(new byte[7]);
        writer.Write(Body(native)[^16..]);
        var body = stream.ToArray();
        byte[] Wrap(byte[] data) => [.. native[..Block], .. LwcCodec.Compress(data)];
        var valid = Wrap(body);
        var report = AllianceSaveReader.InspectRoster(valid);
        check(report.Valid && report.StatusCounts is [166, 165, 165, 165, 165, 165, 165, 165, 165, 165],
            "D10 完整 1651 人含变长文本，身份分档 0 到 9");
        check(!AllianceSaveReader.InspectRoster(native).Valid, "D12 原生外壳不能替代完整人物段");
        foreach (var index in new[] { start + 12, end, end + 20 })
            check(!AllianceSaveReader.InspectRoster(Wrap(Changed(body, index))).Valid, $"D12 人物段边界 {index}");
        var invalid = body.ToArray();
        invalid[first + 0xd9] = 10;
        check(!AllianceSaveReader.InspectRoster(Wrap(invalid)).Valid, "D12 拒绝原生身份 10");
        var overrun = body.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(overrun.AsSpan(first + 440), uint.MaxValue);
        check(!AllianceSaveReader.InspectRoster(Wrap(overrun)).Valid, "D12 拒绝超长文本");
        var packed = AllianceSaveReader.Pack(valid, Outbound(), Id(3), Id(4));
        var enabled = AllianceSaveReader.InspectRoster(packed);
        check(enabled.Valid && enabled.Restore().IsExiled(Person) && enabled.StatusCounts is { } actual &&
            actual.SequenceEqual(report.StatusCounts!), "D09 叠加旅途不影响原生人物计数");
    }

    private static void Branches(Action<bool, string> check)
    {
        byte[] native = Native(), before = native.ToArray();
        var game = Outbound().Advance(3, Person, Arrival);
        var a = AllianceSaveReader.Pack(native, game, Id(3), Id(4));
        var original = Body(native);
        var expanded = Body(a);
        check(native.SequenceEqual(before) && native.AsSpan(0, Block).SequenceEqual(a.AsSpan(0, Block)) &&
            expanded.Length > original.Length && expanded.AsSpan(0, original.Length).SequenceEqual(original),
            "D08 不改输入，原生头、正文和四尾标完整");
        var report = AllianceSaveReader.Inspect(a);
        check(report.Valid && report.Stamp is { } stamp && stamp.Campaign == Id(1) &&
            stamp.Branch == Id(3) && stamp.Snapshot == Id(4), "D08 读取启用档代际");
        var off = report.Restore(false);
        check(!off.CanDispatch && !off.IsExiled(Person) && !off.Active.Any() && off.HasDeparted(Person) &&
            off.Received(Target) == 1 && off.Receipts[Person].Result == AllianceFinish.Disabled &&
            off.Receipts[Person].Disbanded == 700, "D09 关闭读取途中档放行原生，解除占用并保留历史");
        var b = AllianceSaveReader.Inspect(native).Restore();
        check(!b.CanDispatch && !b.Active.Any() && !b.Advance(5, Person, Arrival).Receipts.Any(),
            "D09 同日同头关闭重存丢失扩展，不追发");
        var resumed = AllianceSaveReader.Inspect(a.ToArray()).Restore();
        check(resumed.Turn == 3 && resumed.Active[Person].Due == 5 && resumed.IsExiled(Person) &&
            resumed.HasDeparted(Person) && resumed.CanDispatch, "D08 读 A 从第 3 旬继续");
        var joined = resumed.Advance(5, Person, Arrival);
        var c = AllianceSaveReader.Pack(native, joined, Id(3), Id(5));
        var loaded = AllianceSaveReader.Inspect(c).Restore();
        check(loaded.Turn == 5 && !loaded.IsExiled(Person) && loaded.HasDeparted(Person) &&
            loaded.Receipts[Person].Accepted == 160 && loaded.Receipts[Person].Disbanded == 540 &&
            loaded.Receipts[Person].Result == AllianceFinish.Arrived, "D08 读 C 保留入账和终身次数");
        var offC = AllianceSaveReader.Inspect(c).Restore(false);
        check(!offC.CanDispatch && offC.Receipts[Person].Accepted == 160, "D09 关闭不回收已成立入账");
        var replay = loaded.Advance(6, Person, Arrival with { FreeSpace = 900 });
        check(replay.Receipts.Count == 1 && replay.Receipts[Person].Accepted == 160, "D08 到达后重复推进不补兵");
        var again = AllianceSaveReader.Inspect(a).Restore();
        check(again.Turn == 3 && again.Active.Count == 1 && !again.Receipts.Any(), "D08 B、C 不污染旧 A");
        var sameTime = AllianceSaveReader.Pack(native, AllianceGame.Start(Id(6), 3), Id(7), Id(8));
        var other = AllianceSaveReader.Inspect(sameTime).Restore();
        check(other.Turn == 3 && other.Campaign == Id(6) && !other.HasDeparted(Person) && !other.IsExiled(Person),
            "D10 相同日期和原生正文的另一战局独立");
        Invalid(check, Changed(a, 0x74), "更换存档头");
        foreach (int i in new[] { 7, 240, 256, expanded.Length - 1 })
            Invalid(check, [.. a[..Block], .. LwcCodec.Compress(Changed(expanded, i))], $"重压正文改动 {i}");
        Invalid(check, [.. a[..Block], .. LwcCodec.Compress(expanded[..^1])], "扩展截断");
        // 让格式和摘要都正确，仅让最终旬与重放结果冲突。v1 扩展以 32 字节摘要结束。
        var inconsistent = expanded.ToArray();
        Span<byte> extension = inconsistent.AsSpan(original.Length);
        int turn = extension.IndexOf("\"Turn\":3"u8);
        check(turn > 0, "D12 夹具包含显式结束旬");
        extension[turn + 7] = (byte)'4';
        SHA256.HashData(extension[..^32], extension[^32..]);
        Invalid(check, [.. a[..Block], .. LwcCodec.Compress(inconsistent)], "可解压且摘要正确的历史冲突");
        var wrongCity = Body(c);
        var changedReceipt = wrongCity.AsSpan(original.Length);
        int receiptCity = changedReceipt.LastIndexOf("\"City\":12"u8);
        check(receiptCity > changedReceipt.IndexOf("\"City\":12"u8), "D12 夹具分离启程与到达城市");
        "13"u8.CopyTo(changedReceipt[(receiptCity + 7)..]);
        SHA256.HashData(changedReceipt[..^32], changedReceipt[^32..]);
        Invalid(check, [.. c[..Block], .. LwcCodec.Compress(wrongCity)], "摘要正确但目的城不符的旧回执");
        bool rejected = false;
        try { AllianceSaveReader.Pack(a, joined, Id(3), Id(9)); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, "D12 禁止重复追加扩展");
    }

    private static void Travel(Action<bool, string> check)
    {
        foreach (var (distance, due) in new[] { (0, 2), (1, 3), (2, 3), (3, 4), (12, 8), (13, 9), (30, 9), (-1, 5) })
        {
            var trip = AllianceGame.Start(Id(1), 10).Depart(Id(2), Traveler with { Distance = distance });
            check(trip.Active[Person].Due == 10 + due, $"C02 城际距离 {distance}");
        }
        var original = Outbound();
        var third = original.Advance(3, Person, Arrival);
        check(third.Advance(2, Person, Arrival).Turn == 3 && original.Turn == 0 &&
            third.Advance(3, Person, Arrival).Active[Person].Due == 5, "C01 时间倒退与重复观察");
        check(original.IsExiled(Person) && !original.IsExiled(new(Person.Id, 2)), "D10 人物编号复用");
        var lost = new AllianceObservation(Target) { City = 12, CityLost = true, AlternateCity = 3 };
        foreach (int city in new[] { 0, -1, 9 })
        {
            var noCity = original.Advance(5, Person, lost with { City = city });
            check(noCity.Turn == 5 && noCity.Active[Person] == original.Active[Person] && !noCity.Receipts.Any(),
                $"C04 无有效失守城 {city}，不得改道");
            var noProofOfCity = original.Advance(5, Person, Arrival with { City = city });
            check(noProofOfCity.Turn == 5 && noProofOfCity.IsExiled(Person) && !noProofOfCity.Receipts.Any(),
                $"C12 无有效入账城 {city}，不得发兵");
        }
        var diverted = original.Advance(5, Person, lost);
        check(diverted.Active[Person].Due == 7 && diverted.Active[Person].City == 3 &&
            diverted.Active[Person].Troops == 700 && !diverted.Receipts.Any(), "C04 到达当旬先改道");
        check(diverted.Advance(5, Person, lost).IsExiled(Person), "C04 不重放原目的城失守");
        var orphan = lost with { City = 0 };
        var ambiguous = diverted.Advance(5, Person, orphan).Advance(5, Person, orphan)
            .Advance(7, Person, Arrival with { City = 0 });
        check(ambiguous.Active[Person] == diverted.Active[Person] && !ambiguous.Receipts.Any(),
            "C04 无城失守重复及无城到达不得影响新城");
        var stale = diverted.Advance(6, Person, lost).Advance(7, Person, Arrival);
        check(stale.Turn == 7 && stale.Active[Person] == diverted.Active[Person] && !stale.Receipts.Any(),
            "C04 旧城失守重播、到期旧城回执均无效");
        var restored = AllianceSaveReader.Inspect(AllianceSaveReader.Pack(Native(), stale, Id(3), Id(10))).Restore();
        check(restored.Active[Person] == diverted.Active[Person] && !restored.Receipts.Any(),
            "D08 回放旧城消息不撤销改道且不发兵");
        var correct = restored.Advance(7, Person, Arrival with { City = 3 });
        check(correct.Receipts[Person] is { Accepted: 160, Trip.City: 3 } &&
            correct.Advance(7, Person, Arrival).Receipts.Count == 1, "C04 新城回执生效一次");
        check(diverted.Advance(6, Person, Arrival with { DeadOrReassigned = true }).Receipts[Person].Result ==
            AllianceFinish.Reassigned, "C06 旧城消息不阻止人物身份失效");
        check(diverted.Advance(6, Person, Arrival with { City = 0, TargetGone = true }).Receipts[Person].Result ==
            AllianceFinish.Scattered, "C05 缺少城市仍应识别接收势力灭亡");
        var foreign = original.Advance(5, Person, Arrival with { Target = new(8, 1), TargetGone = true });
        check(foreign.IsExiled(Person) && !foreign.Receipts.Any(), "C05 其他势力灭亡不得解散当前旅途");
        var foreignArrival = original.Advance(5, Person, Arrival with { Target = new(8, 1) });
        check(foreignArrival.IsExiled(Person) && !foreignArrival.Receipts.Any(), "C12 其他势力回执不得确认本次入账");
        var failed = diverted.Advance(6, Person, lost with { City = 3, AlternateCity = 11 });
        check(!failed.Active.Any() && failed.HasDeparted(Person) && failed.Receipts[Person].Accepted == 0,
            "C05 再次失守不二次改道");
        foreach (var (observation, result) in new[]
                 {
                     (Arrival with { TargetGone = true }, AllianceFinish.Scattered),
                     (Arrival with { Target = new(Target.Id, 2) }, AllianceFinish.Scattered),
                     (Arrival with { DeadOrReassigned = true, TargetGone = true }, AllianceFinish.Reassigned),
                     (Arrival with { Joined = false }, AllianceFinish.JoinFailed),
                     (Arrival with { FreeSpace = 0 }, AllianceFinish.Arrived)
                 })
        {
            var done = original.Advance(5, Person, observation);
            check(!done.IsExiled(Person) && done.HasDeparted(Person) && done.Receipts[Person].Accepted == 0 &&
                done.Receipts[Person].Result == result && done.Receipts[Person].Disbanded == 700,
                $"C05/C06/C09/C12 不入兵 {observation}");
        }
        var pending = original.Advance(5, Person, Arrival with { Missing = true });
        check(!pending.Receipts.Any() && pending.IsExiled(Person), "C12 资料缺失不得误判");
        var omitted = original.Advance(5, Person, new(Target) { City = 12, FreeSpace = 900 });
        check(omitted.Receipts[Person] is { Result: AllianceFinish.JoinFailed, Accepted: 0 },
            "C12 只有容量，不能默认已入仕");
        var noProof = original.Advance(5, Person, new(Target) { City = 12, FreeSpace = 900, Joined = true });
        check(noProof.Receipts[Person] is { Result: AllianceFinish.Unconfirmed, Accepted: null },
            "C12 已入仕无入兵回执，不能默认已发兵");
        var unsure = original.Advance(5, Person, Arrival with { TroopsConfirmed = false });
        check(unsure.Receipts[Person].Accepted is null && !unsure.IsExiled(Person) &&
            unsure.Advance(6, Person, Arrival).Receipts[Person].Accepted is null, "C12 未知入账不追发");
        var ended = original.Advance(2, Person, Arrival with { Ended = true });
        check(!ended.CanDispatch && !ended.Active.Any(), "D11 结局不等流亡者");
        var late = AllianceGame.Start(Id(1), 719).Depart(Id(2), Traveler);
        var stopped = late.Advance(720, Person, Arrival);
        check(!stopped.CanDispatch && stopped.IsExiled(Person) &&
            stopped.Advance(724, Person, Arrival with { FreeSpace = 1000 }).Receipts[Person].Accepted == 700,
            "D05 满 720 旬只停新发放，在途按原约抵达");
        check(!AllianceGame.Start(Guid.Empty).CanDispatch && !AllianceGame.Start(Id(1), -1).CanDispatch &&
            !AllianceGame.Start(Id(1), 100001).CanDispatch, "D12 非法战局与起始旬停发");
    }

    private static void Quotas(Action<bool, string> check)
    {
        var other = Traveler with { Person = new(18, 1), Target = new(8, 1) };
        var repeated = Outbound().Depart(Id(2), other);
        check(repeated.Active.Count == 1 && !repeated.HasDeparted(other.Person), "A01 同一灭国不重放");
        var reserved = Outbound().Depart(Id(3), other with { Target = Target });
        check(reserved.Active.Count == 1 && !reserved.HasDeparted(other.Person), "B04 在途占用不可重复");
        var joined = Outbound().Advance(5, Person, Arrival);
        check(!joined.Depart(Id(4), Traveler with { Target = other.Target }).IsExiled(Person), "B09 已启程者不能重发");
        var below = Traveler with { Score100 = 8499 };
        var filtered = AllianceGame.Start(Id(1)).Depart(Id(3), below);
        check(!filtered.Depart(Id(3), Traveler).Active.Any(), "A05 未达线且空事件不补抽");
        var high = AllianceGame.Start(Id(1)).Depart(Id(3), Traveler with { Score100 = 9500 },
            other with { Score100 = 10500 });
        check(high.IsExiled(Person) && !high.HasDeparted(other.Person), "A03 同批高分只认首个");
        var first = AllianceGame.Start(Id(1)).Depart(Id(3), Traveler with { Score100 = 10500 });
        var cooling = first.Advance(17, Person, Arrival);
        var second = other with { Target = Target, Score100 = 9600 };
        check(!cooling.Depart(Id(4), second).IsExiled(other.Person), "B05 第 17 旬仍冷却");
        var ready = cooling.Advance(18, Person, Arrival);
        check(!ready.Depart(Id(5), second with { Score100 = 10500 }).IsExiled(other.Person),
            "B06 第二名神将不可接");
        var two = ready.Depart(Id(6), second).Advance(36, other.Person, Arrival);
        check(two.Received(Target) == 2 && !two.Depart(Id(7), second with { Person = new(22, 1) }).Active.Any(),
            "B05/B06 满 18 旬可接，第三名高分拒绝");
        for (int i = 2; i < 5; i++)
        {
            var person = new AllianceKey(30 + i, 1);
            two = two.Depart(Id(10 + i), Traveler with { Person = person });
            check(two.Active.ContainsKey(person), $"B05/B07 第 {18 * i} 旬正常预占");
            two = two.Advance(18 * (i + 1), person, Arrival);
        }
        check(two.Received(Target) == 5 && !two.Depart(Id(20), Traveler with { Person = new(40, 1) }).Active.Any(),
            "B07 受援累计五人后永久拒绝第六人");
        foreach (var (ability, expected, contradictory) in new[] { (0, 500, 700), (79, 500, 900), (80, 700, 500),
                     (89, 700, 900), (90, 900, 700) })
        {
            var officer = Traveler with { Leadership = ability, Troops = expected };
            var valid = AllianceGame.Start(Id(1)).Depart(Id(3), officer);
            check(valid.Active[Person].Troops == expected, $"C08 统率 {ability} 对应 {expected}");
            var invalid = AllianceGame.Start(Id(1)).Depart(Id(3), officer with { Troops = contradictory });
            check(!invalid.HasDeparted(Person) && invalid.Received(Target) == 0, $"C08 拒绝统率与兵数矛盾 {ability}");
        }
        int[] troops = [900, 900, 700, 700, 500], leadership = [95, 90, 87, 80, 79];
        var batch = troops.Select((t, i) => new AllianceDeparture(new(20 + i, 1), new(4 + i, 1), 4 + i, 2, t, 9000)
            { Leadership = leadership[i] }).ToArray();
        var active = AllianceGame.Start(Id(1)).Depart(Id(2), batch).Active;
        check(batch.Select(x => active[x.Person].Troops).SequenceEqual(new[] { 700, 600, 600, 600, 500 }),
            "C07 全批合计3000，余兵按统率发放");
        var unordered = batch.Reverse().ToArray();
        var reordered = AllianceGame.Start(Id(1)).Depart(Id(2), unordered).Active;
        check(unordered.Select(x => reordered[x.Person].Troops).SequenceEqual(new[] { 500, 600, 600, 600, 700 }),
            "C07 统率逆序仍由最高统率获得末份");
        unordered[3] = unordered[3] with { Leadership = 95 };
        var tied = AllianceGame.Start(Id(1)).Depart(Id(2), unordered).Active;
        check(unordered.Select(x => tied[x.Person].Troops).SequenceEqual(new[] { 500, 600, 600, 700, 600 }),
            "C07 同统率先抽中者优先");
    }
}
