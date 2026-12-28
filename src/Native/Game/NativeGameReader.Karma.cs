using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal sealed record KarmaFrame(LiveBattle Battle, int Turn, string LogAnchor, int LogCount,
        Dictionary<int, KarmaOfficer> People, Dictionary<int, byte[]> Source, ulong[]? LogTrail = null)
    {
        public bool ReadOnlyResume { get; init; }
        public bool AwardNews { get; init; }
        public bool Story { get; init; }
        public bool AwardNewsPending { get; init; }
        public byte[]? Homecomings { get; init; }
        public KarmaLegionFeed? Legion { get; init; }
    }

    internal int KarmaTurn(LiveBattle battle)
    {
        var day = Read(battle.Calendar + CalendarYearOffset, 4);
        if (BinaryPrimitives.ReadUInt16LittleEndian(day) != battle.Year || day[2] is < 1 or > 12 ||
            day[3] is < 1 or > 31) throw new IOException("无法确认战局日期。");
        return (battle.Year * 12 + day[2] - 1) * 3 + Math.Min(2, (day[3] - 1) / 10);
    }

    private (string Hash, ulong[] Trail) Progress()
    {
        const int stride = 0x140;
        long logs = TryUInt64(_root + 0x795B8);
        if (logs < 0x10000 || TryUInt64(_root + 0x795B8 + 2000 * 8) != logs + 2000 * stride)
            throw new IOException("战局日志尚未就绪");
        var raw = Read(logs, 2001 * stride);
        var trail = new List<ulong>();
        Span<byte> digest = stackalloc byte[32];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int i = 0; i <= 2000; ++i)
        {
            var row = raw.AsSpan(i * stride, stride);
            if (row[0x14] == 0 && row[0x15] == 0 && row[0x8A] == 0 && row[0x8B] == 0) continue;
            SHA256.HashData(row[0x10..0x13A], digest);
            trail.Add(BinaryPrimitives.ReadUInt64LittleEndian(digest));
            hash.AppendData(digest);
        }
        return (Convert.ToHexString(hash.GetHashAndReset()), trail.ToArray());
    }

    internal KarmaFrame ReadKarma(RecordCaptureHost.LiveFeed feed)
    {
        if (ProcessId != feed.Pid || (ulong)_root != feed.Root ||
            !StringComparer.OrdinalIgnoreCase.Equals(ExecutablePath, feed.Exe))
            throw new IOException("战绩与当前游戏进程不匹配");
        var battle = CurrentLiveBattle();
        int turn = KarmaTurn(battle);
        // 先读消费进度，再读履历。游戏线程回执表示已取走，履历仍须实测变化。
        byte[]? newsHeader = TryRead(_moduleBase + AllianceNativePatch.NewsRva, 8);
        bool pending = newsHeader == null || BinaryPrimitives.ReadUInt32LittleEndian(newsHeader) !=
            BinaryPrimitives.ReadUInt32LittleEndian(newsHeader.AsSpan(4));
        var (anchor, trail) = Progress();
        // 只采集本代归途模板已提交的入仕记录。先读环再读人物，换局中断时废弃本帧归途记录。
        bool awardNews = false, story = false;
        int? returns = AllianceNativePatch.RuntimeStart((rva, size) =>
        {
            var bytes = TryRead(_moduleBase + rva, size);
            if (bytes != null && (bytes.AsSpan().SequenceEqual(AllianceNativeCode.Story) ||
                bytes.AsSpan().SequenceEqual(AllianceNativeCode.Frontier))) story = true;
            if (size == AllianceNativeCode.AwardNews.Length && bytes != null &&
                bytes.AsSpan().SequenceEqual(AllianceNativeCode.AwardNews)) awardNews = true;
            return bytes;
        })
            + AllianceNativePatch.ResultsOffset;
        story &= returns.HasValue;
        byte[]? outcomes = returns is int start ? TryRead(_moduleBase + start, 32 + 512 * 20) : null;
        if (outcomes != null && BinaryPrimitives.ReadUInt32LittleEndian(outcomes.AsSpan(12)) == 4)
            outcomes = TryRead(_moduleBase + returns!.Value, 32 + 512 * 22);
        var legion = ReadLegionFeed();
        var rows = Read(_persons, (PersonCount + 1) * PersonStride);
        var pointers = Read(_root + 0x148, (MaxPersonId + 1) * sizeof(long));
        var corps = Read(_corps, CorpsCount * CorpsStride);
        Dictionary<int, KarmaOfficer> people = [];
        Dictionary<int, byte[]> source = [];
        for (int slot = 1; slot <= PersonCount; ++slot)
        {
            var row = rows.AsSpan(slot * PersonStride, PersonStride);
            byte state = row[PersonStatusOffset];
            if (state == 0) continue;
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(row[PersonIdOffset..]);
            if (state > 9 || PersonIndex(id) != slot ||
                BinaryPrimitives.ReadInt64LittleEndian(pointers.AsSpan(id * 8)) != _persons + slot * PersonStride)
                throw new IOException($"无法核实人物槽位 {slot}");
            int corpsId = row[0x118];
            int force = corpsId is > 0 and < CorpsCount ? corps[corpsId * CorpsStride + 0x10] : 0;
            string name = DecodeName(row.Slice(0x12, 18)) + DecodeName(row.Slice(0x24, 18));
            var person = new KarmaOfficer(id, name, force)
            {
                Status = state,
                Dead = state == 9,
                Available = state is >= 1 and <= 6 && name.Length > 0
            };
            for (int i = 0; i < RelationSlots * 2; ++i)
            {
                int target = BinaryPrimitives.ReadUInt16LittleEndian(row[(LikeOffset + i * 2)..]);
                if (target > 0) (i < RelationSlots ? person.Likes : person.Dislikes)[i % RelationSlots] = target;
            }
            people.Add(id, person);
            source.Add(id, row.ToArray());
        }
        RequireRelationshipRuler(source.Values.Any(row => row[PersonStatusOffset] == 1));
        // 同战局实时编辑页，以在位君主校验势力名称，未能核验时由查询显示势力编号。
        var forces = Read(_forces, ForceCount * ForceStride);
        foreach (var person in people.Values.Where(x => x.Force is > 0 and < ForceCount))
        {
            int ruler = BinaryPrimitives.ReadUInt16LittleEndian(forces.AsSpan(person.Force * ForceStride + 0x10));
            if (people.TryGetValue(ruler, out var leader) && leader.Force == person.Force &&
                source[ruler][PersonStatusOffset] == 1 && leader.Name.Length > 0)
            {
                person.RulerId = ruler;
                person.ForceName = leader.Name;
            }
        }
        CheckLiveBattle(battle);
        if (KarmaTurn(battle) != turn) throw new IOException("战局日期正在切换，请重新确认");
        if (outcomes != null && (TryRead(_moduleBase + returns!.Value, 16) is not { } head ||
            !head.AsSpan().SequenceEqual(outcomes.AsSpan(0, 16)))) outcomes = null;
        EnsureLegionFeed(legion);
        return new(battle, turn, anchor, trail.Length, people, source, trail)
        {
            Homecomings = outcomes, AwardNews = awardNews || story, Story = story, AwardNewsPending = pending, Legion = legion
        };
    }

    // 姓名、城、势力均来自核实过的战绩和当局表。游戏短栏 55、长栏 85，须给结尾留一格。
    private static bool StoryLines(byte[] data, KarmaNews row, KarmaNews? partner, Func<int, string> cityName)
    {
        static string Checked(string value, int limit)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > limit ||
                value.Any(c => c is '^' or '~' or '\uFFFD' || char.IsControl(c) || char.IsSurrogate(c)))
                throw new InvalidDataException("归途履历姓名或地名不完整");
            return value;
        }
        static void Put(byte[] data, int offset, string text)
        {
            // 不修改战绩识别和原日志，阻止自建姓名模拟压制、处决或灭亡等系统消息。
            if (text.Contains("处决") ||
                LiKanhaiTools.Native.Records.Capture.Correlators.GameLogDeriver.Parse(text) != null ||
                LiKanhaiTools.Native.Records.Engine.SiegeLogAttribution.Parse(text, "000000") != null)
                throw new InvalidDataException("归途履历与系统战报冲突");
            System.Text.Encoding.Unicode.GetBytes(text, data.AsSpan(offset));
        }
        string actor = "^02" + Checked(row.Actor,16) + "^00";
        if (partner != null) actor += "、^02" + Checked(partner.Actor,16) + "^00";
        string target = row.Kind switch
        {
            1 => "^02" + Checked(row.Target,16) + "^00",
            2 when row.City is >= 1 and <= 46 => "^05" + Checked(cityName(row.City),4) + "^00",
            3 => "^05" + Checked(row.Target,16) + "军^00",
            4 => "",
            _ => throw new InvalidDataException("归途履历缺少故城凭据")
        };
        string role = row.Role == 1 ? "主将" : row.Role == 2 ? "助攻" : "同国";
        string heading = row.Kind switch { 1 => "故国雪恨", 2 => "收复故城", 3 => "大仇得报", _ => "三事俱成" };
        string tale = (row.Kind,row.Role) switch
        {
            (1,1) => $"主将{actor}阵前击破{target}！",
            (1,_) => $"{actor}助攻，击破{target}！",
            (2,1) => $"主将{actor}收复{target}，故地再归！",
            (2,_) => $"{actor}助攻收复{target}，故土重光！",
            (3,1) => $"主将{actor}攻灭{target}，告慰旧主！",
            (3,2) => $"{actor}助攻，合力攻灭{target}！",
            (3,_) => $"本军攻灭{target}，同国旧臣{actor}同庆！",
            _ => $"{actor}夙愿尽偿（{role}）。"
        };
        string full = heading + "·" + tale;
        string verb = row.Kind switch { 1 => "击破", 2 => "收复", 3 => "攻灭", _ => "夙愿得偿" };
        string brief = full.Length <= 54 ? full : row.Role == 3 && row.Kind == 3
            ? $"大仇得报·同国{actor}见{target}覆灭"
            : $"{heading}·{role}{actor}{verb}{target}";
        if (brief.Length > 54 && row.Kind == 3 && row.Role == 3)
            brief = $"大仇得报·同国{actor}见{target}灭";
        List<string> fields = [];
        for (int i=0;i<5;i++)
        {
            if ((row.Kind == 1 && i > 1) || (row.Kind == 2 && (i & 1) != 0)) continue;
            uint points = (row.Actual >> (i * 4)) & 15;
            fields.Add("统武智政魅"[i] + (points == 0 ? "满" : "+" + points));
        }
        string credit = actor + (partner == null ? " " : " 各") +
            (row.Actual == 0 ? "已达上限" : string.Join(" ", fields));
        if (brief.Length > 54 || full.Length > 84 || credit.Length > 54) return false;
        Put(data,24,brief);
        Put(data,134,full);
        Put(data,304,credit);
        data[414]=(byte)row.Part;
        if (partner != null)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(416),(ushort)partner.Person);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(420),partner.NameHash);
        }
        uint hash=2166136261;
        foreach(byte b in data.AsSpan(0,424)) hash=unchecked((hash^b)*16777619);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(424),hash);
        return true;
    }

    // 固定地址、固定数据格式，不接受进程地址或外来文本。新模板以外不写。
    internal static int PublishAwards(uint epoch, IReadOnlyList<KarmaNews> news,
        Func<int, int, byte[]?> read, Action<int, byte[]> write) =>
        Publish(epoch, news, read, write, null);

    internal static int PublishStories(uint epoch, IReadOnlyList<KarmaNews> news,
        Func<int, int, byte[]?> read, Action<int, byte[]> write, Func<int, string> cityName) =>
        Publish(epoch, news, read, write, cityName ?? throw new ArgumentNullException(nameof(cityName)));

    private static int Publish(uint epoch, IReadOnlyList<KarmaNews> news,
        Func<int, int, byte[]?> read, Action<int, byte[]> write, Func<int, string>? cityName)
    {
        const int mailbox = AllianceNativePatch.NewsRva;
        const int outcomes = mailbox - 11296;
        const int start = outcomes - AllianceNativePatch.ResultsOffset;
        bool SameWorld() => read(outcomes, 16) is { Length: 16 } h &&
            BinaryPrimitives.ReadUInt32LittleEndian(h) == 0x334D4348 &&
            BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(8)) == epoch &&
            BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(12)) == 4;
        byte[] expected = cityName == null ? AllianceNativeCode.AwardNews : AllianceNativeCode.Story;
        bool Matches(byte[] code) => read(start, code.Length) is { } template && template.AsSpan().SequenceEqual(code);
        if (news.Count == 0 || !(Matches(expected) || cityName != null && Matches(AllianceNativeCode.Frontier)) || !SameWorld() ||
            read(mailbox, 32) is not { Length: 32 } header || header.AsSpan(8).IndexOfAnyExcept((byte)0) >= 0)
            return 0;
        uint published = BinaryPrimitives.ReadUInt32LittleEndian(header);
        uint taken = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4));
        if (published != taken || published > uint.MaxValue - 4) return 0;
        int count = Math.Min(cityName == null ? 4 : 2, news.Count);
        bool merged = false;
        for (int i = 0; i < count; i++)
        {
            var item = news[i];
            if (item.Person is < 1 or > 5200 || item.Force is < 1 or > 45 || item.Kind is < 1 or > 4 ||
                item.Role is < 1 or > 3 || item.Role == 3 && item.Kind < 3 || item.Actual >> 20 != 0)
                throw new InvalidDataException("奖励履历人物或事件不合法");
            uint maximum = item.Kind switch
            {
                1 => item.Role == 1 ? 0x53u : 0x32u,
                2 => item.Role == 1 ? 0x30305u : 0x20203u,
                3 => item.Role == 1 ? 0x55555u : item.Role == 2 ? 0x33333u : 0x22222u,
                _ => 0x33333u
            };
            for (int bit = 0; bit < 20; bit += 4)
                if (((item.Actual >> bit) & 15) > ((maximum >> bit) & 15))
                    throw new InvalidDataException("奖励履历实增不合法");
            uint seq = published + (uint)i + 1;
            byte[] data = new byte[cityName == null ? 24 : 480];
            BinaryPrimitives.WriteUInt32LittleEndian(data, seq);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), epoch);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8), (ushort)item.Person);
            data[10] = (byte)item.Force;
            data[11] = (byte)(item.Role * 16 + item.Kind);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), item.Actual);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(16), item.NameHash);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(20), item.Batch);
            if (cityName != null)
            {
                if (item.Part is < 0 or > 2 || item.Part != 0 && count > 1)
                    throw new InvalidDataException("归途履历分段无效");
                if (i == 0 && count == 2 && item.Part == 0 && item.Role == 3 && item.Batch != 0)
                {
                    var other = news[1];
                    if (other.Part == 0 && other.Role == 3 && other.Kind == item.Kind && other.Batch == item.Batch &&
                        other.Force == item.Force && other.Target == item.Target && other.Actual == item.Actual &&
                        other.Person is >= 1 and <= 5200 && other.Person != item.Person)
                        merged = StoryLines(data,item,other,cityName);
                }
                if (!merged && !StoryLines(data,item,null,cityName))
                    throw new InvalidDataException("归途故事过长，未写入游戏");
            }
            int rva = mailbox + 32 + (int)((seq - 1) % (cityName == null ? 40u : 2u)) * data.Length;
            write(rva, data);
            if (!read(rva, data.Length).AsSpan().SequenceEqual(data))
                throw new IOException("奖励履历回读失败");
            if (merged) break;
        }
        if (!SameWorld() || !read(mailbox, 32).AsSpan().SequenceEqual(header))
            throw new IOException("奖励履历战局或进度变化");
        write(mailbox, BitConverter.GetBytes(published + (merged ? 1u : (uint)count)));
        return count;
    }

    // 姓名显示会去掉首尾空格，原生重验使用游戏内的未修剪双段姓名。
    internal static uint RawAwardName(ReadOnlySpan<byte> row)
    {
        uint hash = 0;
        for (int start = 0x12; start <= 0x24; start += 0x12)
            for (int i = 0; i < 8; ++i)
            {
                ushort c = BinaryPrimitives.ReadUInt16LittleEndian(row[(start + 2 * i)..]);
                if (c == 0) break;
                hash = unchecked(hash * 31 + c);
            }
        return hash;
    }

    internal int SendAwards(RecordCaptureHost.LiveFeed feed, KarmaFrame frame, IReadOnlyList<KarmaNews> news, Action verify)
    {
        if (!_writable || !frame.AwardNews || frame.ReadOnlyResume || frame.Homecomings is not { Length: 11296 } outcomes ||
            ProcessId != feed.Pid || (ulong)_root != feed.Root || !StringComparer.OrdinalIgnoreCase.Equals(ExecutablePath, feed.Exe))
            throw new IOException("奖励履历目标进程已变化");
        if (CurrentLiveBattle() != frame.Battle) throw new IOException("奖励履历进程或战局已切换");
        var stamped = news.Select(n => frame.Source.TryGetValue(n.Person, out var row)
            ? n with { NameHash = RawAwardName(row) }
            : throw new IOException("无法核实奖励履历中的人物")).ToArray();
        return Publish(BinaryPrimitives.ReadUInt32LittleEndian(outcomes.AsSpan(8)), stamped,
            (rva, size) => TryRead(_moduleBase + rva, size), (rva, data) =>
            {
                verify();
                CheckLiveBattle(frame.Battle);
                if (!WriteProcessMemory(_handle, new IntPtr(_moduleBase + rva), data, (nuint)data.Length,
                        out nuint written) || written != (nuint)data.Length)
                    throw new IOException("奖励履历交付失败");
            }, frame.Story ? id => DecodeName(Read(CityRecord(id)+0x12,8)) : null);
    }

    internal static (List<RelationshipEdit> Edits, HashSet<int> Targets) PlanKarma(
        KarmaFrame frame, KarmaEngine next, Func<ushort, long> address)
    {
        var edits = new List<RelationshipEdit>();
        var targets = new HashSet<int>();
        foreach (var (id, person) in next.People)
        {
            if (person.Missing || person.Temporary) continue;
            if (!frame.Source.TryGetValue(id, out var row)) throw new IOException("武将身份待核实");
            var before = row.AsSpan(LikeOffset, RelationBytes).ToArray();
            var after = new byte[RelationBytes];
            int index = 0;
            foreach (int target in person.Likes.Concat(person.Dislikes))
            {
                int old = BinaryPrimitives.ReadUInt16LittleEndian(before.AsSpan(index));
                ushort value = target == -1 ? (ushort)0 : checked((ushort)target);
                if (old != value)
                {
                    if (old > 0) targets.Add(old);
                    if (value > 0) targets.Add(value);
                }
                BinaryPrimitives.WriteUInt16LittleEndian(after.AsSpan(index), value);
                index += 2;
            }
            if (!before.AsSpan().SequenceEqual(after))
                edits.Add(new(checked((ushort)id), address((ushort)id), before, after));
        }
        // 与名单合并为一次事务。同一武将的每个基础能力只核验并写回一次。
        foreach (var (id, offset) in next.HomecomingBonuses)
        {
            if (offset is < 0x124 or > 0x128 || !next.Present(id) || !frame.Source.TryGetValue(id, out var row) ||
                row.Length <= offset || next.People[id].Status is < 1 or > 4)
                throw new IOException("归途属性奖励待核实");
            byte value = row[offset];
            int amount = next.ReturnAmount(id, offset);
            if (amount <= 0) throw new IOException("归途奖励增量无效");
            if (value < 120)
                edits.Add(new(checked((ushort)id), address((ushort)id), [value], [(byte)Math.Min(120, value + amount)], offset));
        }
        if (frame.ReadOnlyResume && edits.Count != 0)
            throw new IOException("同局接续时禁止修改名单");
        if (targets.Any(id => !next.Present(id) || !frame.Source.ContainsKey(id)))
            throw new IOException("关系涉及暂缺或临时武将");
        return (edits, targets);
    }

    internal void CommitKarma(KarmaFrame frame, KarmaEngine next, Action verifyFeed, Action commit)
    {
        var (edits, targets) = PlanKarma(frame, next, LiveOfficerAddress);
        if (!_writable && edits.Count > 0) throw new InvalidOperationException("未授权关系写入");
        void Check()
        {
            verifyFeed();
            CheckLiveBattle(frame.Battle);
        }
        byte[] VerifiedRow(int id)
        {
            if (!next.Present(id) || !frame.Source.TryGetValue(id, out var original)) throw new IOException("关系涉及暂缺或临时武将");
            var row = Read(LiveOfficerAddress(checked((ushort)id)), PersonStride);
            if (!row.AsSpan(0x10, 38).SequenceEqual(original.AsSpan(0x10, 38)) ||
                row[PersonStatusOffset] != original[PersonStatusOffset] || row[0x118] != original[0x118] ||
                LiveForceForCorps(row[0x118]) != next.People[id].Force)
                throw new IOException($"武将 {id} 身份有变化");
            return row;
        }
        byte[] Current(RelationshipEdit edit)
        {
            var row = VerifiedRow(edit.Id);
            return row.AsSpan(edit.Offset, edit.Before.Length).ToArray();
        }
        void CheckPosition()
        {
            Check();
            foreach (int target in targets) VerifiedRow(target);
            EnsureLegionFeed(frame.Legion);
            if (KarmaTurn(frame.Battle) != frame.Turn || Progress().Hash != frame.LogAnchor)
                throw new IOException("战局进度待确认，已停止关系变更");
        }
        if (edits.Count > 0) CheckPosition();
        ApplyRelationshipEdits(edits, Check, Current, (edit, bytes) =>
        {
            if (!WriteProcessMemory(_handle, new IntPtr(edit.Address + edit.Offset), bytes,
                    (nuint)bytes.Length, out nuint written) || written != (nuint)bytes.Length)
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"写入武将 {edit.Id} 的关系或归途奖励失败");
        }, () =>
        {
            if (edits.Count > 0 || frame.ReadOnlyResume) CheckPosition();
            commit();
        }, () =>
        {
            CheckLiveBattle(frame.Battle);
            EnsureLegionFeed(frame.Legion, allowNewEvents: true);
            if (KarmaTurn(frame.Battle) != frame.Turn) throw new IOException("恢复前战局已变化");
        });
    }
}
