using System.Buffers.Binary;
using System.Security.Cryptography;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records.Engine;
using LiKanhaiTools.Native.Records.Capture;
using Feed = LiKanhaiTools.Native.Records.Capture.RecordCaptureHost.LiveFeed;

internal static class AllianceNativeContracts
{
    internal static void Run(Action<bool, string> check)
    {
        check(!AllianceNativePatch.IsSettlement([]), "020 未识别程序不支持两阶段结算");
        Options(check);
        HomeSettings(check);
        FrontierSettings(check);
        KarmaHomecoming(check);
        HomecomingEvents(check);
        AwardAmounts(check);
        PublishNews(check);
        PublishStories(check);
        foreach (var image in new[] { Array.Empty<byte>(), "MZ"u8.ToArray(), new byte[0x100] })
            Reject(check, image, "未知或截断的程序");
        check(!new SettingsDraft().Alliance, "初次打开默认关闭");
        var busy = new InvalidOperationException("模拟游戏仍在运行");
        int writes = 0;
        try
        {
            ApplySettings.VerifyBeforeWrite(() => null, () => throw busy);
            writes++;
        }
        catch (InvalidOperationException e) when (ReferenceEquals(e, busy)) { }
        check(writes == 0, "游戏正在运行时中止保存");
    }

    private static string Digest(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static readonly AllianceOptions Custom = new(76, 8, 3, 2, 44, 3, 4900, 67, 181, false, false, false);
    private static readonly AllianceOptions Legacy = new(85, 12, 4, 5, 30, 4, 5000, 95, 100, false, false, false);

    private static readonly AllianceOptions PreviousBoost = new(80,8,2,5,40,5,3000,95,150,true,true,false);

    private static readonly AllianceOptions HomeCustom = new(StarScore: 72, MaxHops: 2, QuotaPercent: 71, Soldiers: 333, Wounded: 444);

    private static void HomeSettings(Action<bool,string> check)
    {
        var home = new AllianceOptions();
        check(home.HomeValues().SequenceEqual(new[]{80,3,60,500,1000}) &&
            AllianceOptions.Homecoming(home.HomeValues()) == home, "026 只显示并编辑五项参数及默认值");
        int[] minimum = [0,1,0,0,0], maximum = [150,50,100,300000,300000];
        foreach (var limit in new[] { minimum, maximum })
        {
            check(AllianceOptions.Homecoming(limit).HomeValues().SequenceEqual(limit), "026 接受五项边界");
            for (int i = 0; i < limit.Length; i++)
            {
                int[] bad = home.HomeValues();
                bad[i] = limit[i] + (limit == minimum ? -1 : 1);
                try { AllianceOptions.Homecoming(bad); }
                catch (ArgumentException) { check(true, "026 拒绝越界"); continue; }
                throw new InvalidOperationException($"026 第 {i + 1} 项未拒绝越界");
            }
        }
        foreach (int length in new[]{0,4,6,9})
        {
            try { AllianceOptions.Homecoming(new int[length]); }
            catch (ArgumentException) { check(true, "026 必须为新五项"); continue; }
            throw new InvalidOperationException("026 错误数量");
        }
    }

    private static void FrontierSettings(Action<bool, string> check)
    {
        var defaults = new AllianceOptions();
        check(defaults is { FrontierWeight: 2, FrontierTransfer: false },
            "旧臣赴边默认加权为 2，默认关闭调任");

        var legacy = AllianceOptions.Homecoming(HomeCustom.HomeValues());
        check(legacy is { FrontierWeight: 2, FrontierTransfer: false } &&
            legacy.HomeValues().SequenceEqual(HomeCustom.HomeValues()), "旧高级参数解析保留五项及赴边默认值");

        int[] expected = [40, 55, 70, 85, 90, 90, 80, 70, 40, 6, 3, 8, 4, 60, 80, 100, 140, 180, 200];
        check(defaults.Tuning.Values().SequenceEqual(expected) && legacy.Tuning.Values().SequenceEqual(expected),
            "十九项新建或旧配置迁移默认均沿用既有规则");
        for (int i = 0; i < expected.Length; i++)
        {
            var (min, max) = i < 9 ? (0, 100) : i < 13 ? (2, 20) : (0, 200);
            var values = expected.ToArray();
            foreach (int boundary in new[] { min, max })
            {
                values[i] = boundary;
                check(AllianceTuning.FromValues(values).Values().SequenceEqual(values), $"归途分档第 {i + 1} 项接受边界 {boundary}");
            }
            foreach (int invalid in new[] { min - 1, max + 1 })
            {
                values[i] = invalid;
                try { AllianceTuning.FromValues(values); }
                catch (ArgumentOutOfRangeException) { check(true, $"归途分档第 {i + 1} 项拒绝越界 {invalid}"); continue; }
                throw new InvalidOperationException($"归途分档第 {i + 1} 项错误接受 {invalid}");
            }
        }
        foreach (int invalid in new[] { 0, 11 })
        {
            try { (defaults with { FrontierWeight = invalid }).AsHomecoming(); }
            catch (ArgumentOutOfRangeException) { check(true, $"赴边倍率拒绝越界 {invalid}"); continue; }
            throw new InvalidOperationException($"赴边倍率错误接受 {invalid}");
        }
    }

    private static void Options(Action<bool, string> check)
    {
        var defaults = new AllianceOptions();
        var boosted = new AllianceOptions(80,8,2,5,40,5,3000,95,150,Chronicle:true,Enhanced:true,Breakout:true);
        check(defaults == boosted && AllianceOptions.Boosted == boosted &&
            AllianceOptions.FromValues(boosted.Values()) == (boosted with { Chronicle=false, Enhanced=false, Breakout=false }),
            "016 新默认是双开增强，旧版九项不隐式迁移");
        check(AllianceOptions.Legacy == Legacy && AllianceOptions.FromValues(Legacy.Values())==Legacy, "旧版模板明确区分");
        int[] lo = [60, 2, 1, 1, 1, 1, 0, 0, 0], hi = [100, 100, 50, 5, 100, 46, 300000, 100, 300];
        foreach (var boundary in new[] { lo, hi })
        {
            check(AllianceOptions.FromValues(boundary).Values().SequenceEqual(boundary), "接受边界");
            for (int i = 0; i < boundary.Length; i++)
            {
                var invalid = defaults.Values();
                invalid[i] = boundary[i] + (boundary == lo ? -1 : 1);
                try { AllianceOptions.FromValues(invalid); }
                catch (ArgumentOutOfRangeException e) { check(e.Message.Length > 0, $"拒绝第 {i+1} 项越界"); continue; }
                throw new InvalidOperationException($"第 {i+1} 项越界未被拒绝");
            }
        }
        var source = new SettingsSource();
        bool NeedsSave(AllianceOptions current, AllianceOptions previous)
        {
            var request = new ApplySettings
            {
                Root = "", Exe = "", PreviousAdjacency = null, PreviousGate = GateState.Disabled,
                PreviousExe = new(false,false,false,false,false,"") { Alliance = true, AllianceOptions = previous },
                Weights = [], Effects = PersonalityEffects.None, FakeNewsPoints = [],
                TradePriority = false, ManageTradePriority = false, Adjacency = false, Hook = false, Yangping = false,
                Heart = false, Policy = false, Gate = false, FakeNews = false, SpeedFour = false, DamageRepair = false,
                CustomSuccession = false, BattlefieldAI = false, GateGarrison = false, Mufu = false, Tooltip = false,
                Alliance = true, AllianceOptions = current
            };
            var method = typeof(ApplySettings).GetMethod("NeedsExecutableSave",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            return (bool)method.Invoke(request, null)!;
        }
        check(NeedsSave(HomeCustom, defaults) && NeedsSave(defaults, HomeCustom) && !NeedsSave(HomeCustom, HomeCustom),
            "2.7 开关未变时需要保存参数差异，同值不触发");
        foreach (var changed in new[] { HomeCustom with { StarScore=1 }, HomeCustom with { MaxHops=1 }, HomeCustom with { QuotaPercent=1 }, HomeCustom with { Soldiers=1 }, HomeCustom with { Wounded=1 }, new AllianceOptions() })
        {
            check(NeedsSave(changed, HomeCustom) && NeedsSave(HomeCustom, changed) && !NeedsSave(changed, changed),
                "016 仅切换新选项也走可执行程序保存");
            var original = new SettingsDraft { Alliance=true, AllianceOptions=HomeCustom, CustomTraits28=true };
            source.Remember(original);
            var updated = original with { AllianceOptions=changed };
            check(source.OnlyAllianceChanged(updated) && source.OnlyCombinationChanged(updated) &&
                !source.CanDiscard(updated, () => false), "016 原开关和数字不变时也识别草稿");
            source.Remember(updated);
            check(!source.HasChanges(updated) && source.HasChanges(original), "016 新选项保存回读并可撤销");
        }
        foreach (bool? traits in new bool?[] { null, true, false })
        {
            var draft = new SettingsDraft { Alliance = true, CustomTraits28 = traits };
            var pending = draft with { AllianceOptions = HomeCustom };
            source.Remember(draft);
            check(draft.AllianceOptions == defaults && source.HasChanges(pending) &&
                source.OnlyAllianceChanged(pending) && source.OnlyCombinationChanged(pending) == traits.HasValue &&
                !source.OnlyEffectsChanged(pending) && !source.OnlyObserverChanged(pending), "只改五项走正确保存分支");
            var both = pending with { ObserverSave = !draft.ObserverSave };
            check(!source.OnlyObserverChanged(both) && !source.OnlyAllianceChanged(both) &&
                source.OnlyCombinationChanged(both) == traits.HasValue, "与自动操控保存联动");
            check(!source.CanDiscard(pending, () => false) && source.CanDiscard(pending, () => true), "切换前保留取消权");
            source.Remember(pending);
            check(!source.HasChanges(pending) && source.HasChanges(draft), "读回自定义并区分推荐值");
        }
    }

    private static void Reject(Action<bool, string> check, byte[] image, string reason)
    {
        string before = Digest(image);
        check(AllianceNativePatch.Inspect(image) is null, reason + "不得识别成支持且关闭");
        foreach (bool enable in new[] { false, true })
        {
            try { AllianceNativePatch.Plan(image, enable); }
            catch (InvalidDataException ex)
            {
                check(ex.Message.Length > 0 && Digest(image) == before, reason + "拒绝覆盖且保留输入");
                continue;
            }
            throw new InvalidOperationException(reason + "仍允许生成改动计划");
        }
    }

    internal static void VerifyCompatibility(Action<bool, string> check, Stream input, string path27, string path28)
    {
        FrontierSettings(check);
        foreach (bool v28 in new[] { false, true })
        {
            var original = new byte[v28 ? 28628480 : 28623872];
            input.ReadExactly(original);
            string version = v28 ? "曲海 2.8" : "曲海 2.7";
            check(AllianceNativePatch.Trusted(original, v28), version + " 原版备份支持");
            check(!AllianceNativePatch.Trusted(original, !v28), version + " 原版备份不能跨版本");
            var variant = original.ToArray();
            variant[^1] ^= 1;
            check(AllianceNativePatch.Trusted(variant, v28), version + " 无关文件尾差异可启用");
            int peHeader = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(0x3C, 4));
            var timestampVariant = original.ToArray();
            timestampVariant[checked(peHeader + 8)] ^= 1;
            check(AllianceNativePatch.Trusted(timestampVariant, v28), version + " PE 时间戳变化不影响兼容");
            var planned = AllianceNativePatch.Plan(variant, true, HomeCustom);
            check(AllianceNativePatch.ReadOptions(planned) == HomeCustom &&
                AllianceNativePatch.Plan(planned, false).AsSpan().SequenceEqual(variant),
                version + " 无关字节与归途五项设置均完整保留");
            VerifyFrontier(check, version, variant);
            foreach (var (rva, reason) in new[]
            {
                (0x24A300, "原生函数"),
                (0x835140, "事件履历函数"),
                (0x271C49, "入口"),
                (0x21BA400, "预留代码区")
            })
            {
                var conflict = original.ToArray();
                conflict[PatchService.Offset(conflict, rva, 1)] ^= 1;
                string? issue = AllianceNativePatch.CompatibilityIssue(conflict, v28);
                check(issue != null && issue.Contains(reason, StringComparison.Ordinal) &&
                    !AllianceNativePatch.Trusted(conflict, v28), version + " 冲突原因 " + reason + " 实际 " + issue);
            }
            var overlapping = original.ToArray();
            int sections = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(overlapping.AsSpan(peHeader + 6, 2));
            int optionalSize = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(overlapping.AsSpan(peHeader + 20, 2));
            int sectionTable = peHeader + 24 + optionalSize;
            int reserveOffset = PatchService.Offset(original, 0x21BA400, 1);
            int changedSection = -1;
            for (int i = 0; i < sections; i++)
            {
                int section = sectionTable + i * 40;
                uint rawSize = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(overlapping.AsSpan(section + 16, 4));
                uint rawOffset = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(overlapping.AsSpan(section + 20, 4));
                if (rawSize == 0 || rawSize > overlapping.Length - reserveOffset ||
                    rawOffset <= reserveOffset && reserveOffset - rawOffset < rawSize) continue;
                changedSection = section;
                break;
            }
            check(changedSection >= 0, version + " 测试映像具有独立文件区段");
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(overlapping.AsSpan(changedSection + 20, 4),
                (uint)reserveOffset);
            check(!AllianceNativePatch.Trusted(overlapping, v28), version + " 其他区段指向归途预留区的文件地址时拒绝");
            string path = v28 ? path28 : path27;
            byte[] current = File.ReadAllBytes(path);
            int entry = PatchService.Offset(current, 0x271C49, 5);
            check(current[entry] == 0xE8, version + " 正式主程序的灭国入口为 call");
            int target = 0x271C49 + 5 +
                System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(current.AsSpan(entry + 1, 4));
            var actual = PatchService.InspectFeatures(path);
            check(actual.SupportsAlliance && actual.Alliance == (target != 0x25CBA0),
                version + " 正式主程序兼容且界面状态与灭国入口一致 " + actual.Detail);
        }
        check(input.ReadByte() < 0, "两份测试原件恰好全部读完");
    }

    private static void VerifyFrontier(Action<bool, string> check, string version, byte[] off)
    {
        var old = AllianceNativePatch.PlanStory(off, true, HomeCustom);
        var migrated = AllianceNativePatch.Plan(old, true);
        check(AllianceNativePatch.IsStoryLegacy(old) && !AllianceNativePatch.IsFrontier(old) &&
            AllianceNativePatch.IsFrontier(migrated) && AllianceNativePatch.ReadOptions(migrated) == HomeCustom,
            version + " 故国旧版升级保留归途五项，补入新的默认值");
        check(AllianceNativePatch.PlanStory(migrated, true, HomeCustom).AsSpan().SequenceEqual(old),
            version + " 故国旧版可以从候选精确重建");

        int[] customValues = [0, 13, 24, 35, 100, 100, 44, 22, 0, 20, 2, 11, 17, 0, 33, 66, 99, 132, 200];
        var custom = HomeCustom with { Tuning = AllianceTuning.FromValues(customValues) };
        VerifyLeaderRatios(check, version, off, custom);
        VerifyPartySizes(check, version, off, custom);
        VerifyDispersal(check, version, off, custom);
        VerifyFrontierCombat(check, version, off, custom with { FrontierWeight = 4, FrontierTransfer = true });
        if (Console.IsOutputRedirected && Environment.GetEnvironmentVariable("KANHAI_TEST_FRONTIER") == "1")
        {
            var presets = new (string, AllianceOptions)[]
            {
                ("story", HomeCustom), ("neutral", HomeCustom with { FrontierWeight = 1 }),
                ("weighted", HomeCustom with { FrontierWeight = 10 }),
                ("custom", custom with { FrontierWeight = 10 }),
                ("transfer", custom with { FrontierWeight = 1, FrontierTransfer = true })
            };
            foreach (var (name, options) in presets)
            {
                var plan = name == "story" ? old : AllianceNativePatch.PlanFrontierLegacy(off, true, options);
                PublishFrontierPlan(check, "FRONTIER", version, name, off, plan);
            }
        }
        if (Console.IsOutputRedirected && Environment.GetEnvironmentVariable("KANHAI_TEST_CONVOY") == "1")
        {
            var standard = new AllianceOptions(MaxHops: 3, QuotaPercent: 100);
            var weakest = standard.Tuning with
            {
                FollowSpouseOrOath = 0, FollowFamily = 0, FollowMutual = 0, FollowOneWay = 0,
                WeightRuler = 2, WeightArrived = 2, WeightStrong = 2, WeightWeak = 2
            };
            var strongest = standard.Tuning with
            {
                FollowSpouseOrOath = 100, FollowFamily = 100, FollowMutual = 100, FollowOneWay = 100,
                WeightRuler = 20, WeightArrived = 20, WeightStrong = 20, WeightWeak = 20
            };
            foreach (var (name, options) in new[]
            {
                ("standard", standard), ("low", standard with { QuotaPercent = 10 }),
                ("zero", standard with { QuotaPercent = 0 }),
                ("transfer", standard with { FrontierWeight = 1, FrontierTransfer = true }),
                ("without-combat", standard with { FrontierCombat = false }),
                ("relations-low", standard with { Tuning = weakest }),
                ("relations-high", standard with { Tuning = strongest })
            })
            {
                PublishFrontierPlan(check, "CONVOY", version, name, off, AllianceNativePatch.PlanPartySizePrevious(off, true, options));
            }
            PublishFrontierPlan(check, "CONVOY", version, "previous", off, AllianceNativePatch.PlanFrontierPrevious(off, true, standard));
        }
        byte[] selected = migrated;
        foreach (int weight in new[] { 1, 10 })
        foreach (bool transfer in new[] { false, true })
        {
            var options = custom with { FrontierWeight = weight, FrontierTransfer = transfer };
            var candidate = AllianceNativePatch.Plan(selected, true, options);
            check(AllianceNativePatch.IsFrontier(candidate) && AllianceNativePatch.ReadOptions(candidate) == options &&
                !candidate.AsSpan().SequenceEqual(selected), version + $" 赴边倍率 {weight} 与调任 {transfer} 独立保存并回读");
            selected = candidate;
        }
        check(AllianceNativePatch.Plan(selected, true).AsSpan().SequenceEqual(selected), version + " 新归途无变更时保存幂等");
        check(AllianceNativePatch.Plan(selected, false).AsSpan().SequenceEqual(off), version + " 关闭逐字节还原");
        int paramsOffset = PatchService.Offset(selected, 0x21DEFB0, 41);
        foreach (var (relative, value) in new (int, byte)[] { (20, 0), (21, 2), (22, 101), (31, 1), (35, 201) })
        {
            int position = paramsOffset + relative;
            byte original = selected[position];
            selected[position] = value;
            try { Reject(check, selected, version + $" 拒绝损坏新参数 {relative}"); }
            finally { selected[position] = original; }
        }
        foreach (int rva in new[] { 0x1C90FA, 0x1C90FF, 0x249B30 })
        {
            int position = PatchService.Offset(selected, rva, 1);
            selected[position] ^= 1;
            try { Reject(check, selected, version + $" 拒绝调任完成路径被篡改 0x{rva:X}"); }
            finally { selected[position] ^= 1; }
        }
    }

    private static void VerifyLeaderRatios(Action<bool, string> check, string version, byte[] clean, AllianceOptions options)
    {
        byte[] prior = AllianceNativePatch.PlanConvoyPrevious(clean, true, options);
        byte[] migrated = AllianceNativePatch.Plan(prior, true);
        check(AllianceNativePatch.IsPreviousConvoy(prior) && AllianceNativePatch.ReadOptions(prior) == options,
            version + " 旧结队模板读取默认领队比例并保留自定义设置");
        check(!AllianceNativePatch.IsPreviousConvoy(migrated) && AllianceNativePatch.ReadOptions(migrated) == options,
            version + " 旧结队模板升级完整保留设置");
        check(AllianceNativePatch.Plan(migrated, false).AsSpan().SequenceEqual(clean),
            version + " 领队模板关闭逐字节还原");

        const int ratiosRva = 0x21C03FC;
        int ratioOffset = PatchService.Offset(migrated, ratiosRva, 4);
        foreach (var (minimum, maximum) in new[] { (125,375), (0,0), (250,500), (374,374), (1000,1000) })
        {
            var selected = options with { LeaderMinPermille = minimum, LeaderMaxPermille = maximum };
            byte[] candidate = AllianceNativePatch.Plan(prior, true, selected);
            check(AllianceNativePatch.ReadOptions(candidate) == selected &&
                BinaryPrimitives.ReadUInt16LittleEndian(candidate.AsSpan(ratioOffset, 2)) == minimum &&
                BinaryPrimitives.ReadUInt16LittleEndian(candidate.AsSpan(ratioOffset + 2, 2)) == maximum,
                version + $" 领队比例原始刻度和参数回读 {minimum}/{maximum}");
            check(AllianceNativePatch.Plan(candidate, true).AsSpan().SequenceEqual(candidate) &&
                AllianceNativePatch.Plan(candidate, false).AsSpan().SequenceEqual(clean),
                version + $" 自定义比例重复应用与完整关闭 {minimum}/{maximum}");
        }
        foreach (var (minimum, maximum) in new[] { (-1,375), (125,1001), (500,250) })
        {
            var selected = options with { LeaderMinPermille = minimum, LeaderMaxPermille = maximum };
            bool rejected = false;
            try { _ = AllianceNativePatch.Plan(clean, true, selected); }
            catch (ArgumentException) { rejected = true; }
            check(rejected, version + $" 拒绝非法领队设置 {minimum}/{maximum}");
        }
        byte[] invalid = migrated.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(invalid.AsSpan(ratioOffset, 2), 376);
        Reject(check, invalid, version + " 拒绝损坏的倒置领队比例");
        invalid = migrated.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(invalid.AsSpan(ratioOffset + 2, 2), 1001);
        Reject(check, invalid, version + " 拒绝损坏的越界领队比例");
        invalid = migrated.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(invalid.AsSpan(ratioOffset, 2), 124);
        Reject(check, invalid, version + " 拒绝未经应用流程改动的合法比例");

        if (!Console.IsOutputRedirected || Environment.GetEnvironmentVariable("KANHAI_TEST_LEADER") != "1") return;
        var standard = new AllianceOptions(MaxHops: 3, QuotaPercent: 100);
        foreach (var (name, preset) in new[]
        {
            ("default", standard),
            ("both-zero", standard with { LeaderMinPermille = 0, LeaderMaxPermille = 0 }),
            ("zero-min", standard with { LeaderMinPermille = 0, LeaderMaxPermille = 125 }),
            ("fixed-quarter", standard with { LeaderMinPermille = 250, LeaderMaxPermille = 250 }),
            ("fixed-half", standard with { LeaderMinPermille = 500, LeaderMaxPermille = 500 }),
            ("fixed-374", standard with { LeaderMinPermille = 374, LeaderMaxPermille = 374 }),
            ("fixed-small", standard with { LeaderMinPermille = 1, LeaderMaxPermille = 1 }),
            ("cap-tenth", standard with { QuotaPercent = 10, LeaderMinPermille = 500, LeaderMaxPermille = 500 }),
            ("cap-zero", standard with { QuotaPercent = 0, LeaderMinPermille = 500, LeaderMaxPermille = 500 }),
            ("all", standard with { LeaderMinPermille = 1000, LeaderMaxPermille = 1000 }),
            ("combat-off", standard with { FrontierCombat = false })
        })
            PublishFrontierPlan(check, "LEADER", version, name, clean, AllianceNativePatch.PlanLeaderRatioPrevious(clean, true, preset));
        PublishFrontierPlan(check, "LEADER", version, "legacy-convoy", clean, AllianceNativePatch.PlanConvoyPrevious(clean, true, standard));
    }

    private static void VerifyPartySizes(Action<bool, string> check, string version, byte[] clean, AllianceOptions options)
    {
        options = options with { LeaderMinPermille = 250, LeaderMaxPermille = 475, FrontierTransfer = true };
        byte[] old = AllianceNativePatch.PlanLeaderRatioPrevious(clean, true, options);
        byte[] migrated = AllianceNativePatch.Plan(old, true);
        check(AllianceNativePatch.IsPreviousLeaderRatio(old) && AllianceNativePatch.ReadOptions(old) == options,
            version + " 旧领队模板补每队四项默认并保留原设置");
        check(!AllianceNativePatch.IsPreviousLeaderRatio(migrated) && AllianceNativePatch.ReadOptions(migrated) == options,
            version + " 新队伍模板从旧载荷迁移后读回比例和其他设置");

        int offset = PatchService.Offset(migrated, 0x21C03F8, 4);
        foreach (var (low, high, ordinaryLow, ordinaryHigh) in new[] { (1,1,2,4), (0,0,0,0), (0,5,2,10), (5,5,10,10) })
        {
            var settings = options with
            {
                DeputyMin = low, DeputyMax = high, OrdinaryMin = ordinaryLow, OrdinaryMax = ordinaryHigh
            };
            byte[] candidate = AllianceNativePatch.Plan(old, true, settings);
            byte[] raw = [(byte)low, (byte)high, (byte)ordinaryLow, (byte)ordinaryHigh];
            check(candidate.AsSpan(offset, 4).SequenceEqual(raw) && AllianceNativePatch.ReadOptions(candidate) == settings,
                version + $" 四项人数原始字节和读回 {low}/{high}/{ordinaryLow}/{ordinaryHigh}");
            check(AllianceNativePatch.Plan(candidate, true).AsSpan().SequenceEqual(candidate) &&
                AllianceNativePatch.Plan(candidate, false).AsSpan().SequenceEqual(clean),
                version + $" 自定义人数重复应用与关闭 {low}/{high}/{ordinaryLow}/{ordinaryHigh}");
        }
        foreach (var (low, high, ordinaryLow, ordinaryHigh) in new[] { (-1,1,2,4), (1,6,2,4), (2,1,2,4), (1,1,4,3), (1,1,2,11) })
        {
            var settings = options with
            {
                DeputyMin = low, DeputyMax = high, OrdinaryMin = ordinaryLow, OrdinaryMax = ordinaryHigh
            };
            bool rejected = false;
            try { _ = AllianceNativePatch.Plan(clean, true, settings); }
            catch (ArgumentException) { rejected = true; }
            check(rejected, version + $" 拒绝非法人数设置 {low}/{high}/{ordinaryLow}/{ordinaryHigh}");
        }
        foreach (var (field, value) in new (int Field, byte Value)[] { (0,2), (1,6), (2,5), (3,11), (3,5) })
        {
            byte[] invalid = migrated.ToArray();
            invalid[offset + field] = value;
            Reject(check, invalid, version + $" 拒绝损坏的每队人数原始字段 {field}/{value}");
        }

        if (!Console.IsOutputRedirected || Environment.GetEnvironmentVariable("KANHAI_TEST_PARTICIPANTS") != "1") return;
        var single = new AllianceOptions(MaxHops: 3, QuotaPercent: 100, LeaderMinPermille: 1, LeaderMaxPermille: 1);
        var full = single with { DeputyMin = 5, DeputyMax = 5, OrdinaryMin = 10, OrdinaryMax = 10 };
        foreach (var (name, preset) in new[]
        {
            ("standard", single),
            ("none", single with { DeputyMin = 0, DeputyMax = 0, OrdinaryMin = 0, OrdinaryMax = 0 }),
            ("deputies-only", full with { OrdinaryMin = 0, OrdinaryMax = 0 }),
            ("ordinary-only", full with { DeputyMin = 0, DeputyMax = 0 }),
            ("maximal", full),
            ("balanced", single with
            {
                LeaderMinPermille = 250, LeaderMaxPermille = 250, DeputyMin = 3, DeputyMax = 5,
                OrdinaryMin = 4, OrdinaryMax = 8
            }),
            ("variable", single with
            {
                LeaderMinPermille = 125, LeaderMaxPermille = 125, DeputyMin = 1, DeputyMax = 5,
                OrdinaryMin = 2, OrdinaryMax = 5
            }),
            ("quota", full with { QuotaPercent = 15 }),
            ("leader-cap", full with { QuotaPercent = 15, LeaderMinPermille = 500, LeaderMaxPermille = 500 }),
            ("combat-off", single with { FrontierCombat = false })
        })
            PublishFrontierPlan(check, "PARTICIPANTS", version, name, clean, AllianceNativePatch.PlanPartySizePrevious(clean, true, preset));
        PublishFrontierPlan(check, "PARTICIPANTS", version, "legacy", clean, AllianceNativePatch.PlanLeaderRatioPrevious(clean, true, single));
    }

    private static void VerifyDispersal(Action<bool, string> check, string version, byte[] clean, AllianceOptions options)
    {
        options = options with
        {
            DeputyMin = 2, DeputyMax = 3, OrdinaryMin = 4, OrdinaryMax = 8,
            LeaderMinPermille = 250, LeaderMaxPermille = 475, FrontierTransfer = true
        };
        byte[] previous = AllianceNativePatch.PlanPartySizePrevious(clean, true, options);
        byte[] migrated = AllianceNativePatch.Plan(previous, true);
        check(AllianceNativePatch.IsPreviousPartySize(previous) && AllianceNativePatch.ReadOptions(previous) == options,
            version + " 旧人数模板补突围设置默认并保留原参数");
        check(!AllianceNativePatch.IsPreviousPartySize(migrated) && AllianceNativePatch.ReadOptions(migrated) == options,
            version + " 新分流模板升级后保留比例、队员人数及赴边");
        int offset = PatchService.Offset(migrated, 0x21C03F6, 2);
        foreach (var (ordinary, influence) in new[] { (50,100), (0,0), (37,150), (100,200) })
        {
            var chosen = options with { OrdinaryEscapePercent = ordinary, EscapeInfluencePercent = influence };
            byte[] candidate = AllianceNativePatch.Plan(previous, true, chosen);
            check(candidate[offset] == ordinary && candidate[offset + 1] == influence &&
                AllianceNativePatch.ReadOptions(candidate) == chosen &&
                AllianceNativePatch.Plan(candidate, true).AsSpan().SequenceEqual(candidate) &&
                AllianceNativePatch.Plan(candidate, false).AsSpan().SequenceEqual(clean),
                version + $" 新突围参数读回、重复应用和关闭 {ordinary}/{influence}");
        }
        foreach (var (ordinary, influence) in new[] { (-1,100), (101,100), (50,-1), (50,201) })
        {
            bool rejected = false;
            try { _ = AllianceNativePatch.Plan(clean, true, options with { OrdinaryEscapePercent = ordinary, EscapeInfluencePercent = influence }); }
            catch (ArgumentException) { rejected = true; }
            check(rejected, version + $" 拒绝越界突围参数 {ordinary}/{influence}");
        }
        foreach (var (field, value) in new (int, byte)[] { (0,101), (1,201), (0,49) })
        {
            byte[] invalid = migrated.ToArray();
            invalid[offset + field] = value;
            Reject(check, invalid, version + $" 拒绝损坏或未经确认的突围字节 {field}/{value}");
        }

        if (!Console.IsOutputRedirected || Environment.GetEnvironmentVariable("KANHAI_TEST_DISPERSE") != "1") return;
        var standard = new AllianceOptions(MaxHops: 3, QuotaPercent: 100, LeaderMinPermille: 125, LeaderMaxPermille: 125,
            DeputyMin: 1, DeputyMax: 1, OrdinaryMin: 2, OrdinaryMax: 2);
        var quarter = standard with { LeaderMinPermille = 250, LeaderMaxPermille = 250 };
        foreach (var (name, preset) in new[]
        {
            ("standard", standard),
            ("quarter", quarter),
            ("half", standard with { LeaderMinPermille = 500, LeaderMaxPermille = 500 }),
            ("capped", quarter with { QuotaPercent = 5 }),
            ("zero", standard with { OrdinaryEscapePercent = 0 }),
            ("certain", standard with { OrdinaryEscapePercent = 100 }),
            ("no-personality", standard with { EscapeInfluencePercent = 0 }),
            ("double-personality", standard with { EscapeInfluencePercent = 200 }),
            ("no-leader", standard with { LeaderMinPermille = 0, LeaderMaxPermille = 0, OrdinaryEscapePercent = 100 }),
            ("transfer", standard with { FrontierTransfer = true, FrontierWeight = 1 }),
            ("combat-off", standard with { FrontierCombat = false })
        })
            PublishFrontierPlan(check, "DISPERSE", version, name, clean, AllianceNativePatch.Plan(clean, true, preset));
        PublishFrontierPlan(check, "DISPERSE", version, "previous", clean, AllianceNativePatch.PlanPartySizePrevious(clean, true, quarter));
    }

    private static void VerifyFrontierCombat(Action<bool, string> check, string version, byte[] clean, AllianceOptions options)
    {
        var legacy = AllianceNativePatch.PlanFrontierLegacy(clean, true, options);
        var enabled = AllianceNativePatch.Plan(legacy, true);
        var disabled = AllianceNativePatch.Plan(enabled, true, options with { FrontierCombat = false });
        check(AllianceNativePatch.IsFrontierLegacy(legacy) && AllianceNativePatch.ReadOptions(legacy) == options &&
            AllianceNativePatch.IsCurrentFrontier(enabled) && AllianceNativePatch.ReadOptions(enabled) == options &&
            !enabled.AsSpan().SequenceEqual(legacy), version + " 旧赴边布局升级并保留原参数");
        check(AllianceNativePatch.IsCurrentFrontier(disabled) &&
            AllianceNativePatch.ReadOptions(disabled) == (options with { FrontierCombat = false }),
            version + " 战场优先独立关闭并回读，不改赴边和调任");
        check(AllianceNativePatch.Plan(enabled, true).AsSpan().SequenceEqual(enabled) &&
            AllianceNativePatch.Plan(disabled, true).AsSpan().SequenceEqual(disabled),
            version + " 启用关闭各自重复应用一致");
        check(AllianceNativePatch.Plan(disabled, true, options).AsSpan().SequenceEqual(enabled) &&
            AllianceNativePatch.PlanFrontierLegacy(enabled, true, options).AsSpan().SequenceEqual(legacy),
            version + " 可以重新启用，也可以精确回退至旧赴边");
        check(AllianceNativePatch.Plan(enabled, false).AsSpan().SequenceEqual(clean) &&
            AllianceNativePatch.Plan(disabled, false).AsSpan().SequenceEqual(clean),
            version + " 关闭归途主开关从两种组合完整还原");
        foreach (int rva in new[] { 0x51402, 0x3E696, 0x406EF, 0x42895, 0x45566, 0x44686, 0x21DC000, 0x21DEFFF })
        {
            int position = PatchService.Offset(enabled, rva, 1);
            enabled[position] ^= rva == 0x21DEFFF ? (byte)4 : (byte)1;
            try { Reject(check, enabled, version + $" 拒绝受损战场入口或载荷 0x{rva:X}"); }
            finally { enabled[position] ^= rva == 0x21DEFFF ? (byte)4 : (byte)1; }
        }
        if (Console.IsOutputRedirected && Environment.GetEnvironmentVariable("KANHAI_TEST_COMBAT") == "1")
        {
            PublishFrontierPlan(check, "COMBAT", version, "enabled", clean, AllianceNativePatch.PlanFrontierPrevious(clean, true, options));
            PublishFrontierPlan(check, "COMBAT", version, "disabled", clean,
                AllianceNativePatch.PlanFrontierPrevious(clean, true, options with { FrontierCombat = false }));
        }
    }

    private static void PublishFrontierPlan(Action<bool, string> check, string key, string version, string name, byte[] original, byte[] plan)
    {
        check(plan.Length == original.Length, version + " 内存回放计划保持映像长度");
        using var delta = new MemoryStream();
        using var writer = new BinaryWriter(delta);
        const int blockSize = 256;
        for (int pos = 0; pos < plan.Length; pos += blockSize)
        {
            int length = Math.Min(blockSize, plan.Length - pos);
            var block = plan.AsSpan(pos, length);
            if (block.SequenceEqual(original.AsSpan(pos, length))) continue;
            writer.Write(pos);
            writer.Write(length);
            writer.Write(block);
        }
        string build = version.EndsWith("2.8", StringComparison.Ordinal) ? "2.8" : "2.7";
        Console.WriteLine($"{key} {build} {name} {Digest(plan)} {Convert.ToBase64String(delta.ToArray())}");
    }

    internal static void VerifyImages(Action<bool, string> check, Stream input)
    {
        const string on = "7018056F507D6CBB598911BED4DAF54F7DEE9E7F4A47D6EF5AC5DBFA8B5430E2";
        const string off = "DEA8A1565856983A2D9E01D1BE319FD472B89A12FFC94A41B9FA0F894F4934A6";
        byte[] sample = new byte[28623872];
        input.ReadExactly(sample);
        if (Digest(sample) is on or off or "DB9E95BD2FD97F874EFD5CFCB1BA4C2D0345BEFA020124E11F7677D63EBCEAD0" or Installed27) Verify(check,input,"2.7",sample.Length,off,sample);
        else
        {
            int prefix = sample.Length;
            Array.Resize(ref sample, 28624384);
            input.ReadExactly(sample.AsSpan(prefix));
            Verify(check,input,"2.7",sample.Length,"C9185ED1E92D8D96FF4DFAB37BA5809DB5D5C44E5B395F931AE5A3EDA1B4C8CA",sample);
        }
        Verify(check, input, "2.8", 28628480, "6892A9FE3DDF8AB4777D13D20527A83046FCF5FE5FECB8864EFF52D5A9C997E6");
        if(Environment.GetEnvironmentVariable("KANHAI_TEST_STORY")=="1")PublishStories(check,true);
        check(input.ReadByte() == -1, "仅读取两版程序和各自的专用备份");
    }

    private static void Verify(Action<bool, string> check, Stream input, string version, int size, string expected, byte[]? sample=null)
    {
        const int area = 0x1B24E00, span = 0x2000, entry = 0x21BA000;
        int[] calls = [0x271C49, 0x3FB8DC];
        var original = sample ?? new byte[size];
        if (sample == null) input.ReadExactly(original);
        string legacy = version == "2.7" ? "29C10E1CF3EBC7693FFCB42F06DAD0C049FDC90548F813B589AF9D1EADC5ED41"
            : "5FCFECCD1B2A9070B697257A507BC46FA88FB488738A3008C2FA2821B4F79164";
        if (size == 28623872) legacy = "7018056F507D6CBB598911BED4DAF54F7DEE9E7F4A47D6EF5AC5DBFA8B5430E2";
        var installed=Digest(original)==(version=="2.7"?Installed27:Installed28)?original:null;
        if (installed!=null)
        {
            original=AllianceNativePatch.Plan(installed,false);
            check(Digest(original)==expected && AllianceNativePatch.PlanCompanions(original,true,new AllianceOptions())
                .AsSpan().SequenceEqual(installed),version+" 027 当前开启组合关闭及旧五项模板完整还原");
        }
        if (Digest(original) == "DB9E95BD2FD97F874EFD5CFCB1BA4C2D0345BEFA020124E11F7677D63EBCEAD0")
        {
            check(AllianceNativePatch.IsSettlement(original) && !AllianceNativePatch.IsHomecoming(original) && AllianceNativePatch.Inspect(original) == true &&
                AllianceNativePatch.ReadOptions(original) == AllianceOptions.Boosted, "022 原三开模板回读");
            original = AllianceNativePatch.PlanLegacy(original, true, Legacy);
            check(Digest(original) == legacy, "022 原三开模板退回旧版精确摘要");
        }
        if (Digest(original) == legacy)
        {
            check(AllianceNativePatch.Inspect(original) == true && AllianceNativePatch.ReadOptions(original) == Legacy &&
                AllianceNativePatch.PlanLegacy(original, true).AsSpan().SequenceEqual(original), version + " 旧版已开原样识别");
            original = AllianceNativePatch.PlanLegacy(original, false);
        }
        check(Digest(original) == expected, version + " 输入摘要不符");
        check(AllianceNativePatch.Inspect(original) == false, version + " 原始状态应为关闭");
        check(Digest(AllianceNativePatch.PlanLegacy(original, false)) == expected, version + " 关闭重复保存不变");
        var first = AllianceNativePatch.PlanLegacy(original, true);
        check(AllianceNativePatch.ReadOptions(original)==new AllianceOptions() &&
            AllianceNativePatch.ReadOptions(first)==AllianceOptions.Boosted &&
            AllianceNativePatch.PlanLegacy(first,false).AsSpan().SequenceEqual(original),
            version+" 016 从未启用或已关闭时默认增强三项全开，关闭可完全恢复");
        var enabled = AllianceNativePatch.PlanLegacy(original, true, Legacy);
        check(Digest(original) == expected && enabled.Length == size &&
            AllianceNativePatch.Inspect(enabled) == true, version + " 只生成等长的独立启用计划");
        var enabledHash = Digest(enabled);
        check(enabledHash == legacy, version + " 旧版预设与已验证原启用摘要相同");
        var edited = AllianceNativePatch.PlanLegacy(enabled, true, Custom);
        check(Digest(edited.AsSpan(area, span)) == "3018B794CADCF490C0626463149C7E9C840C8E3BEE1C3C4ED9CFDA1CC38B203A",
            version + " 016 原高级版自定义模板保持不变");
        var priorBoost = AllianceNativePatch.PlanLegacy(original, true, PreviousBoost);
        check(Digest(priorBoost.AsSpan(area,span)) == "3AB263E4BF1810BC06BD7F60CCE6915A68D1093E0F3687A60E606F37C90CC5E7" &&
            AllianceNativePatch.ReadOptions(priorBoost)==PreviousBoost &&
            AllianceNativePatch.PlanLegacy(priorBoost,true).AsSpan().SequenceEqual(priorBoost) &&
            AllianceNativePatch.PlanLegacy(first,true,PreviousBoost).AsSpan().SequenceEqual(priorBoost),
            version+" 019 上一版增强参数不自动增加突围，且可精确还原");
        foreach (var options in new[] { Custom with { Chronicle=true }, Custom with { Enhanced=true }, PreviousBoost, Custom with { Breakout=true }, AllianceOptions.Boosted })
        {
            var latest = AllianceNativePatch.PlanLegacy(edited, true, options);
            check(AllianceNativePatch.ReadOptions(latest) == options && AllianceNativePatch.Inspect(latest)==true &&
                AllianceNativePatch.PlanLegacy(latest, true).AsSpan().SequenceEqual(latest) &&
                AllianceNativePatch.PlanLegacy(latest, true, options).AsSpan().SequenceEqual(latest),
                version + " 016 保留新选项，不传或重复保存均幂等");
            check(AllianceNativePatch.PlanLegacy(latest, true, Custom).AsSpan().SequenceEqual(edited) &&
                AllianceNativePatch.PlanLegacy(latest, true, Legacy).AsSpan().SequenceEqual(enabled) &&
                AllianceNativePatch.PlanLegacy(latest, false).AsSpan().SequenceEqual(original),
                version + " 016 可逐字节退回旧高级、旧默认、关闭");
            latest[area+0x1F80] ^= 1;
            Reject(check, latest, version + " 016 篡改新模板参数");
            foreach (int off in options.Breakout ? new[] { 0x1FA4, 0x1FA8, 0x1FAC } : new[] { 0x1FA4, 0x1FA8 })
            {
                var malformed = AllianceNativePatch.PlanLegacy(enabled,true,options);
                BinaryPrimitives.WriteInt32LittleEndian(malformed.AsSpan(area+off),2);
                int end = options.Breakout ? 0x1FB0 : 0x1FAC;
                SHA256.HashData(malformed.AsSpan(area,end)).CopyTo(malformed,area+end);
                Reject(check,malformed,version+" 016 重算校验仍拒绝非法布尔值");
            }
            if (options.Breakout)
                foreach (int routine in new[] {0x208A30, 0x2EFDC0})
                {
                    var malformed = AllianceNativePatch.PlanLegacy(enabled,true,options);
                    malformed[routine-0xA00] ^= 1;
                    Reject(check,malformed,version+" 018 不接收已变化的任务或城池查找函数");
                }
            if (options.Chronicle)
                foreach (int routine in new[] { 0x160BF0, 0x835140, 0x3E7480, 0x5D3FA0 })
                {
                    var malformed = AllianceNativePatch.PlanLegacy(enabled,true,options);
                    malformed[routine-0xA00] ^= 1;
                    Reject(check,malformed,version+" 014 依赖的原生履历函数有漂移");
                }
        }
        check(AllianceNativePatch.Inspect(edited) == true && AllianceNativePatch.ReadOptions(edited) == Custom &&
            !edited.AsSpan().SequenceEqual(enabled), version + " 同开关改九参并读回");
        check(AllianceNativePatch.PlanLegacy(edited, true).AsSpan().SequenceEqual(edited) &&
            AllianceNativePatch.PlanLegacy(edited, true, Custom).AsSpan().SequenceEqual(edited) &&
            AllianceNativePatch.PlanLegacy(edited, true, Legacy).AsSpan().SequenceEqual(enabled) &&
            AllianceNativePatch.PlanLegacy(edited, true, new()).AsSpan().SequenceEqual(first) &&
            AllianceNativePatch.PlanLegacy(edited, false).AsSpan().SequenceEqual(original), version + " 保留、恢复旧版和新推荐、关闭复原");
        if (Console.IsOutputRedirected && Environment.GetEnvironmentVariable("KANHAI_TEST_EMULATE") == "1")
        {
            void Scene(string name, AllianceOptions options)
            {
                var image = AllianceNativePatch.PlanLegacy(enabled, true, options);
                check(AllianceNativePatch.ReadOptions(image) == options, version + " " + name + " 精确回读");
                Console.WriteLine($"SCENE {version} {name} {Digest(image)} {Convert.ToBase64String(image, area, span)}");
            }
            Scene("default", Legacy);
            Scene("score", Legacy with {StarScore=100}); Scene("staff", Legacy with {MinStaff=13});
            Scene("stars", Legacy with {MinStars=5}); Scene("batch", Legacy with {BatchLimit=3});
            Scene("weak", Legacy with {WeakPercent=1}); Scene("ceil", Legacy with {WeakPercent=6});
            Scene("cities", Legacy with {MaxCities=1}); Scene("army", Legacy with {MinGarrison=300000});
            Scene("loyal", Legacy with {Loyalty=71});
            foreach (int rate in new[] { 0, 1, 200, 300 }) Scene("rate" + rate, Legacy with {TroopPercent=rate});
            if (Environment.GetEnvironmentVariable("KANHAI_TEST_CHRONICLE") == "1")
            {
                Scene("chronicle", Legacy with {Chronicle=true});
                Scene("enhanced", Legacy with {Enhanced=true});
                Scene("both", Legacy with {Chronicle=true, Enhanced=true});
                Scene("boost", PreviousBoost);
                Scene("limit", PreviousBoost with { BatchLimit=2 });
                Scene("zero", PreviousBoost with { TroopPercent=0 });
                if (Environment.GetEnvironmentVariable("KANHAI_TEST_BREAKOUT") == "1")
                {
                    Scene("breakout", AllianceOptions.Boosted);
                    Scene("breakoutSilent", AllianceOptions.Boosted with {Chronicle=false});
                    Scene("breakoutOnly", Legacy with {Breakout=true,Chronicle=true});
                    Scene("breakoutZero", AllianceOptions.Boosted with {TroopPercent=0});
                    Scene("breakoutLow", AllianceOptions.Boosted with {StarScore=60});
                    Scene("breakoutHigh", AllianceOptions.Boosted with {StarScore=90});
                }
            }
        }
        foreach (int index in new[] { area, area + 0x1F80, area + 0x1F80 + 36, area + span - 1, calls[1] - 0xA00 })
        {
            edited[index] ^= 1;
            Reject(check, edited, version + " 自定义入口、逻辑或尾部漂移");
            edited[index] ^= 1;
        }
        var invalid = (byte[])edited.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(area + 0x1F80), 101);
        SHA256.HashData(invalid.AsSpan(area, 0x1F80 + 36)).CopyTo(invalid, area + 0x1F80 + 36);
        Reject(check, invalid, version + " 即使参数区摘要符合，越界仍拒绝");
        check(Digest(AllianceNativePatch.PlanLegacy(enabled, true)) == enabledHash, version + " 幂等启用");
        var disabled = AllianceNativePatch.PlanLegacy(enabled, false);
        check(Digest(enabled) == enabledHash && disabled.AsSpan().SequenceEqual(original) &&
            AllianceNativePatch.Inspect(disabled) == false, version + " 关闭逐字节复原");

        var scratch = enabled.ToArray();
        foreach (int call in calls)
        {
            int offset = call - 0xA00;
            int Destination(byte[] image) => BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(offset + 1)) + call + 5;
            check(original[offset] == 0xE8 && Destination(original) == 0x25CBA0 &&
                enabled[offset] == 0xE8 && Destination(enabled) == entry, version + " 战斗入口 " + call.ToString("X"));
            original.AsSpan(offset, 5).CopyTo(scratch.AsSpan(offset));
            Reject(check, scratch, version + " 仅部分接口启用");
            enabled.AsSpan(offset, 5).CopyTo(scratch.AsSpan(offset));
        }
        check(original.AsSpan(area, span).IndexOfAnyExcept((byte)0) == -1 &&
            enabled.AsSpan(area, span).IndexOfAnyExcept((byte)0) >= 0, version + " 仅启用时有实现");
        scratch.AsSpan(area, span).Clear();
        Reject(check, scratch, version + " 入口开启但逻辑丢失");
        foreach (int call in calls)
            original.AsSpan(call - 0xA00, 5).CopyTo(scratch.AsSpan(call - 0xA00));
        check(scratch.AsSpan().SequenceEqual(original), version + " 不改动其他功能或头字段");
        scratch[area] ^= 1;
        Reject(check, scratch, version + " 原预留区已占用");
        enabled.CopyTo(scratch, 0);
        scratch[area] ^= 1;
        Reject(check, scratch, version + " 已开启的实现有冲突");
        original.CopyTo(scratch, 0);
        scratch[calls[0] - 0xA00] ^= 1;
        Reject(check, scratch, version + " 已有第三方改动");
        foreach (int index in new[] { 0x24A300 - 0xA00, 0x20B900 - 0xA00, area+span-1, 0x3C })
        {
            original.CopyTo(scratch, 0);
            scratch[index] ^= 1;
            Reject(check, scratch, version + " 原生函数、预留区末尾或头部冲突");
        }
        bool v28 = version == "2.8";
        var backup = new byte[v28 ? 28628480 : 28623872];
        input.ReadExactly(backup);
        string backupHash = Digest(backup);
        check(AllianceNativePatch.Trusted(backup, v28) && !AllianceNativePatch.Trusted(backup, !v28),
            version + " 专用备份不能跨版");
        var wrongBackup = backup.ToArray();
        wrongBackup[^1] ^= 1;
        check(AllianceNativePatch.Trusted(wrongBackup, v28), version + " 无关文件尾字节不影响兼容");
        var variantOn = AllianceNativePatch.Plan(wrongBackup, true, HomeCustom);
        check(AllianceNativePatch.ReadOptions(variantOn) == HomeCustom &&
            AllianceNativePatch.Plan(variantOn, false).AsSpan().SequenceEqual(wrongBackup),
            version + " 无关文件尾字节及五项设置可启用及精确恢复");
        foreach (int conflictingOffset in new[] { 0x24A300 - 0xA00, area + span - 1 })
        {
            var changedDependency = backup.ToArray();
            changedDependency[conflictingOffset] ^= 1;
            check(!AllianceNativePatch.Trusted(changedDependency, v28), version + " 原生函数与注入保留区不匹配时拒绝");
        }
        VerifySettlement(check, version, original, backup);
        VerifyHomecoming(check, version, original, backup);
        if (installed!=null)
        {
            VerifyRelocation(check,version,installed,original,backup);
            if (!v28) VerifyCurrent27(check,AllianceNativePatch.PlanSettlement(original,true,AllianceOptions.Boosted),original,backup);
        }
        if (sample != null && Digest(sample) == "DB9E95BD2FD97F874EFD5CFCB1BA4C2D0345BEFA020124E11F7677D63EBCEAD0")
            VerifyCurrent27(check, sample, original, backup);
        if (v28) Verify28(check, original, backup, wrongBackup);
        else Verify27(check, original, backup, wrongBackup);
        check(Digest(backup) == backupHash, version + " 备份保留原样");
        check(Digest(original) == expected && enabledHash == Digest(enabled), version + " 两份输入均未改动");
        Console.WriteLine($"ALLIANCE {version} {Digest(enabled.AsSpan(area, span))} {enabledHash}");
    }

    private const string Installed27="94ADC4D01299764D371E4697BBBA48CAB5D8390C82835006677CED81B038EE57";
    private const string Installed28="D6ED5B1239F0EFC1C252B3C471E85BE6DE532B3276739C5BABF3BD8463465862";
    private static void VerifyRelocation(Action<bool,string> check,string version,byte[] installed,byte[] off,byte[] backup)
    {
        const int oldRva=0x21BA000, newRva=0x21BA400, oldOffset=0x1B24E00, newOffset=oldOffset+0x400;
        int? Runtime(byte[] file) => AllianceNativePatch.RuntimeStart((at,length)=>
            file.AsSpan(oldOffset+at-oldRva,length).ToArray());
        var firstHome=AllianceNativePatch.PlanHomecoming(off,true,new AllianceOptions());
        check(Runtime(installed)==newRva && Runtime(firstHome)==oldRva && Runtime(off)==null && AllianceNativePatch.RuntimeStart((_,_)=>null)==null &&
            AllianceNativePatch.RuntimeStart((_,length)=>new byte[length-1])==null,
            version+" 028 旧模板精确读取、短读和停用不返回结果地址");
        var upgraded=AllianceNativePatch.Plan(installed,true);
        var runtime=upgraded.ToArray();
        var damaged=firstHome.ToArray();
        foreach (var file in new[]{runtime,damaged})
        {
            int slot=oldOffset-(version=="2.7"?0x6E0:0);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(slot),0x9B15);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(slot+8),0x192D50);
        }
        check(Runtime(damaged)==(version=="2.7"?oldRva:(int?)null) && Runtime(runtime)==newRva &&
            newRva+AllianceNativePatch.ResultsOffset==0x21C8400 && newRva+AllianceNativePatch.JournalOffset==0x21CB400,
            version+" 028 成长后验证完整代码及复仇、诊断地址");
        runtime[newOffset+AllianceNativeCode.Story.Length-1]^=1;
        check(Runtime(runtime)==null,version+" 028 模板尾部不符不得回退读取其他区");
        foreach (var (target,source) in new[]{(upgraded,firstHome),(firstHome,upgraded)})
        {
            var mixed=target.ToArray();
            foreach (int site in new[]{0x271C49,0x3FB90C})
            {
                int pos=site-0xA00;
                source.AsSpan(pos,5).CopyTo(mixed.AsSpan(pos));
                Reject(check,mixed,version+" 027 新旧攻城或复查入口混用拒绝");
                target.AsSpan(pos,5).CopyTo(mixed.AsSpan(pos));
            }
            mixed[newOffset+0x20FFF]^=1;
            Reject(check,mixed,version+" 027 新旧模板全区末字节占用拒绝");
        }
        runtime=upgraded.ToArray();
        runtime[oldOffset+0x3FF]=1;
        Reject(check,runtime,version+" 027 磁盘旧入口区残留拒绝");
        check(AllianceNativePatch.IsStory(upgraded) && AllianceNativePatch.IsCompanions(installed) && !AllianceNativePatch.IsHomecoming(upgraded) &&
            upgraded.AsSpan(oldOffset,0x400).SequenceEqual(off.AsSpan(oldOffset,0x400)) &&
            Digest(installed.AsSpan(newOffset,14636))=="17869A1376C67ECF50F1302102CB1829B509016EB872CC5EBFBA4BD489E33727" &&
            AllianceNativePatch.Plan(upgraded,false).AsSpan().SequenceEqual(off),
            version+" 027 迁移后成长数据区完整，关闭逐字节还原");
        check(Digest(installed)==(version=="2.7"?Installed27:Installed28), version+" 027 正式组合输入未变");
        Console.WriteLine($"STORY {version} BEFORE {Digest(installed)} ON {Digest(upgraded)} OFF {Digest(off)}");
    }

    private static void VerifyCurrent27(Action<bool, string> check, byte[] deployed, byte[] off, byte[] backup)
    {
        string before = Digest(deployed);
        var prior = PatchService.TryMatch(deployed, backup) ?? throw new InvalidDataException("2.7 现用组合识别失败");
        check(prior is { Alliance: true, AllianceUpgrade: true } && prior.AllianceOptions == AllianceOptions.Boosted,
            "022 现用组合已开、原参数、待升级");
        byte[] Rebuild(bool on) => PatchService.PlanChange(backup, prior.Effects, prior.Hook, prior.Yangping,
            prior.Heart, prior.Policy, prior.Gate, prior.Tooltip, prior.Bindings, prior.ObserverSave, on, prior.AllianceOptions);
        var updated = Rebuild(true);
        var closed = Rebuild(false);
        check(updated.AsSpan().SequenceEqual(AllianceNativePatch.Plan(deployed, true)) &&
            PatchService.TryMatch(updated, backup) == (prior with { AllianceUpgrade = false }) &&
            updated.AsSpan().SequenceEqual(AllianceNativePatch.Plan(updated, true)), "022 从真实原组合升级且重复保存不变");
        check(closed.AsSpan().SequenceEqual(off) && closed.AsSpan().SequenceEqual(AllianceNativePatch.Plan(updated, false)) &&
            updated.AsSpan().SequenceEqual(AllianceNativePatch.Plan(closed, true, prior.AllianceOptions)) &&
            deployed.AsSpan().SequenceEqual(AllianceNativePatch.PlanSettlement(updated, true)) &&
            deployed.AsSpan().SequenceEqual(AllianceNativePatch.PlanSettlement(closed, true, prior.AllianceOptions)) &&
            Digest(deployed) == before, "022 旧新分别完整还原且原件未变");
        Console.WriteLine($"MIGRATION 2.7 SETTLED {before} STORY {Digest(updated)} OFF {Digest(closed)}");
    }

    private static void VerifySettlement(Action<bool, string> check, string version, byte[] off, byte[] backup)
    {
        const int area = 0x1B24E00, length = 0x4000;
        int[] calls = [0x271C49, 0x3FB8DC, 0x3FB90C, 0x3F8D11, 0x3F8D18, 0x2F6F99, 0x2F7600, 0x2F6A67, 0x2E1F86, 0x3DBB74];
        var cases = new (string, AllianceOptions)[]
        {
            ("default", Legacy), ("advanced", Custom), ("boost", PreviousBoost),
            ("breakout", AllianceOptions.Boosted),
            ("silent", AllianceOptions.Boosted with { Chronicle = false }),
            ("zero", AllianceOptions.Boosted with { TroopPercent = 0 })
        };
        foreach (var (name, options) in cases)
        {
            var prior = AllianceNativePatch.PlanLegacy(off, true, options);
            var before = Digest(prior);
            var raw = version == "2.8" ? PatchService.Inspect28(prior) : PatchService.TryMatch(prior, backup);
            check(!AllianceNativePatch.IsSettlement(prior) && raw is { Alliance: true, AllianceUpgrade: true } &&
                raw.AllianceOptions == options, version + " 022 可识别旧 " + name);
            var updated = AllianceNativePatch.PlanSettlement(prior, true, options);
            check(AllianceNativePatch.IsSettlement(updated) && AllianceNativePatch.ReadOptions(updated) == options &&
                Digest(prior) == before && before != Digest(updated), version + " 022 迁移不改原件或参数");
            var state = version == "2.8" ? PatchService.Inspect28(updated) : PatchService.TryMatch(updated, backup);
            check(state is { Alliance: true, AllianceUpgrade: true } && state.AllianceOptions == options &&
                state.ObserverSave == raw!.ObserverSave && state.Gate == raw.Gate && state.Tooltip == raw.Tooltip &&
                state.Bindings == raw.Bindings, version + " 022 原设置保留");
            check(AllianceNativePatch.PlanSettlement(updated, true).AsSpan().SequenceEqual(updated) &&
                AllianceNativePatch.PlanSettlement(updated, false).AsSpan().SequenceEqual(off) &&
                AllianceNativePatch.PlanSettlement(prior, false).AsSpan().SequenceEqual(off),
                version + " 022 新旧均可关闭还原");
            var trial = updated.ToArray();
            foreach (int rva in calls)
            {
                int offset = rva - 0xA00;
                int target = rva + 5 + BinaryPrimitives.ReadInt32LittleEndian(updated.AsSpan(offset+1));
                check(updated[offset] == off[offset] && target >= 0x21BA000 && target < 0x21BDF80,
                    version + " 020 入口 " + rva.ToString("X"));
                off.AsSpan(offset,5).CopyTo(trial.AsSpan(offset));
            }
            trial.AsSpan(area, length).Clear();
            check(trial.AsSpan().SequenceEqual(off), version + " 022 仅改动登记位置");
            if (Console.IsOutputRedirected && Environment.GetEnvironmentVariable("KANHAI_TEST_SETTLEMENT") == "1")
            {
                var entries = calls.SelectMany(rva => updated.AsSpan(rva - 0xA00, 5).ToArray()).ToArray();
                Console.WriteLine($"SETTLEMENT {version} {name} {Digest(updated)} {Convert.ToBase64String(entries)} {Convert.ToBase64String(updated, area, length)}");
            }
            if (name != "breakout") continue;
            foreach (var source in new[] { off, prior, updated })
            {
                var readOnly = source.ToArray();
                int section = readOnly.AsSpan(0, 0x400).IndexOf(".pacth\0\0"u8);
                check(section > 0 && (readOnly[section+39] & 0x80) != 0, version + " 022 已登记的可写节");
                readOnly[section+39] &= 0x7F;
                Reject(check, readOnly, version + " 022 拒绝只读 .pacth，诊断与事件必须可写");
            }
            foreach (int offset in calls.Select(rva => rva - 0xA00).Concat(new[]
                     { area, area + 0x3F80, area + length - 1, area + length, area + 0x11000, area + 0x20FFF }))
            {
                updated[offset] ^= 1;
                Reject(check, updated, version + " 022 入口、正式逻辑、参数、事件及日志区域冲突拒绝");
                updated[offset] ^= 1;
            }
            BinaryPrimitives.WriteInt32LittleEndian(updated.AsSpan(area+0x3FAC),2);
            SHA256.HashData(updated.AsSpan(area,0x3FB0)).CopyTo(updated,area+0x3FB0);
            Reject(check, updated, version + " 022 拒绝摘要一致的非法布尔位");
        }
    }

    private static void VerifyHomecoming(Action<bool, string> check, string version, byte[] off, byte[] backup)
    {
        const int area = 0x1B25200, size = 0x4000;
        int[] sites = [0x271C49,0x3FB8DC,0x3FB90C,0x3F8D11,0x3F8D18,0x2F6F99,0x2F7600,0x2F6A67,0x2E1F86,0x3DBB74];
        var standard = new AllianceOptions();
        void PreserveOld28(byte[] previous)
        {
            if (version!="2.8") return;
            var status=PatchService.Inspect28(previous);
            bool traits=status.CustomTraits28!.Value;
            var changed=PatchService.PlanCombination28(previous,traits,status.Gate,status.Tooltip,backup,
                observerSave:!status.ObserverSave);
            var pending=PatchService.Inspect28(changed);
            check(pending.AllianceUpgrade && pending.AllianceOptions==status.AllianceOptions &&
                pending.ObserverSave!=status.ObserverSave &&
                PatchService.PlanCombination28(changed,traits,status.Gate,status.Tooltip,backup,
                    observerSave:status.ObserverSave).AsSpan().SequenceEqual(previous),
                "026 仅变更其他功能时原模板完整保留");
            check(PatchService.PlanCombination28(previous,traits,status.Gate,status.Tooltip,backup,alliance:true)
                .AsSpan().SequenceEqual(AllianceNativePatch.Plan(previous,true)),
                "026 明确升级时与单独迁移结果一致");
        }
        foreach (var original in new[]{Legacy,Custom,PreviousBoost,AllianceOptions.Boosted})
        {
            var old = AllianceNativePatch.PlanLegacy(off,true,original);
            PreserveOld28(old);
            var before = Digest(old);
            var migrated = AllianceNativePatch.Plan(old,true);
            check(!AllianceNativePatch.IsHomecoming(old) && !AllianceNativePatch.IsSettlement(old) &&
                AllianceNativePatch.IsStory(migrated) &&
                AllianceNativePatch.ReadOptions(migrated)==(standard with { StarScore=original.StarScore }) &&
                AllianceNativePatch.PlanLegacy(migrated,true,original).AsSpan().SequenceEqual(old) &&
                Digest(old)==before, version+" 026 四种旧版本只迁移评分，旧模板可以完整重建");
        }
        var s2 = AllianceNativePatch.PlanSettlement(off,true,Custom);
        PreserveOld28(s2);
        check(AllianceNativePatch.ReadOptions(AllianceNativePatch.Plan(s2,true)) == (standard with { StarScore=76 }),
            version+" 026 旧两阶段自定义只迁移评分");
        (string Name, AllianceOptions Options)[] cases = [
            ("standard",standard),("custom",HomeCustom),
            ("one",standard with {MaxHops=1}), ("two",standard with {MaxHops=2}),
            ("all",standard with {QuotaPercent=100}), ("none",standard with {QuotaPercent=0}),
            ("low",standard with {StarScore=0}), ("high",standard with {StarScore=150}),
            ("no-army",standard with {Soldiers=0,Wounded=0}),
            ("wide",standard with {MaxHops=50,Soldiers=300000,Wounded=300000})
        ];
        foreach (var (name,options) in cases)
        {
            var active = AllianceNativePatch.Plan(off,true,options);
            var state = version=="2.7" ? PatchService.TryMatch(active,backup) : PatchService.Inspect28(active);
            foreach (int generation in new[]{1,2,3,4,5})
            {
                byte[] Prior(byte[] source) => generation switch {
                    1=>AllianceNativePatch.PlanHomecoming(source,true,options),
                    2=>AllianceNativePatch.PlanRelocated(source,true,options),
                    3=>AllianceNativePatch.PlanRecognized(source,true,options),
                    4=>AllianceNativePatch.PlanCompanions(source,true,options),
                    _=>AllianceNativePatch.PlanAwardNews(source,true,options)
                };
                var oldHome=Prior(off);
                if(generation==5 && name=="standard" && Console.IsOutputRedirected &&
                    Environment.GetEnvironmentVariable("KANHAI_TEST_STORY")=="1")
                {
                    var oldEntries=sites.SelectMany(rva=>oldHome.AsSpan(rva-0xA00,5).ToArray()).ToArray();
                    Console.WriteLine($"HOMECOMING {version} award {Digest(oldHome)} {Convert.ToBase64String(oldEntries)} {Convert.ToBase64String(oldHome,area,size)}");
                }
                var before=version=="2.7"?PatchService.TryMatch(oldHome,backup):PatchService.Inspect28(oldHome);
                check(before is { Alliance:true, AllianceUpgrade:true, AllianceRelocation:true } &&
                    AllianceNativePatch.IsHomecoming(oldHome)==(generation==1) && AllianceNativePatch.IsRelocated(oldHome)==(generation==2) &&
                    AllianceNativePatch.IsRecognized(oldHome)==(generation==3) && AllianceNativePatch.IsCompanions(oldHome)==(generation==4) &&
                    AllianceNativePatch.IsAwardNews(oldHome)==(generation==5) && !AllianceNativePatch.IsStory(oldHome) &&
                    before.AllianceOptions==options && state==(before with { AllianceUpgrade=false,AllianceRelocation=false,
                        Snapshot28=version=="2.8"?Digest(active):before.Snapshot28 }) &&
                    (version!="2.8" || before.Snapshot28==Digest(oldHome)),
                    version+" 027 旧归途五项迁移不改变其他开关 "+name);
                check(AllianceNativePatch.Plan(oldHome,true).AsSpan().SequenceEqual(active) &&
                    AllianceNativePatch.Plan(oldHome,false).AsSpan().SequenceEqual(off) &&
                    Prior(active).AsSpan().SequenceEqual(oldHome),
                    version+" 027 原样迁移与反向重建 "+name);
                if (name is "standard" or "custom")
                {
                    PreserveOld28(oldHome);
                    if (version=="2.7")
                    {
                        var p=before!;
                        var saved=PatchService.PlanChange(backup,p.Effects,p.Hook,p.Yangping,p.Heart,p.Policy,p.Gate,
                            p.Tooltip,p.Bindings,p.ObserverSave,true,p.AllianceOptions);
                        check(saved.AsSpan().SequenceEqual(active),"027 2.7 旧组合带五项升级");
                    }
                }
            }
            check(AllianceNativePatch.IsStory(active) && !AllianceNativePatch.IsSettlement(active) &&
                state is { Alliance:true, AllianceUpgrade:false } && state.AllianceOptions==options &&
                AllianceNativePatch.ReadOptions(active)==options, version+" 026 归途组合完整回读 "+name);
            check(AllianceNativePatch.Plan(active,true).AsSpan().SequenceEqual(active) &&
                AllianceNativePatch.Plan(s2,true,options).AsSpan().SequenceEqual(active) &&
                AllianceNativePatch.Plan(active,false).AsSpan().SequenceEqual(off),
                version+" 026 保存幂等、独立升级、关闭逐字节还原 "+name);
            var trial = active.ToArray();
            foreach (int rva in sites)
            {
                int offset = rva - 0xA00;
                int target = rva + 5 + BinaryPrimitives.ReadInt32LittleEndian(active.AsSpan(offset+1));
                check(active[offset]==off[offset] && target>=0x21BA400 && target<0x21BE380 &&
                    (rva is not (0x271C49 or 0x3FB8DC) || target==0x21BA400),version+" 027 调用位置 "+rva.ToString("X"));
                off.AsSpan(offset,5).CopyTo(trial.AsSpan(offset));
            }
            trial.AsSpan(area,size).Clear();
            int movementOffset = PatchService.Offset(trial, 0x21DE000, 0x1000);
            off.AsSpan(movementOffset, 0x1000).CopyTo(trial.AsSpan(movementOffset));
            check(trial.AsSpan().SequenceEqual(off),version+" 026 原生修改仅限批准区域");
            if (Console.IsOutputRedirected && Environment.GetEnvironmentVariable("KANHAI_TEST_HOMECOMING")=="1")
            {
                var story = AllianceNativePatch.PlanStory(off, true, options);
                var entries = sites.SelectMany(rva=>story.AsSpan(rva-0xA00,5).ToArray()).ToArray();
                Console.WriteLine($"HOMECOMING {version} {name} {Digest(story)} {Convert.ToBase64String(entries)} {Convert.ToBase64String(story, area, size)}");
            }
            if (name!="standard") continue;
            foreach (int offset in sites.Select(rva=>rva-0xA00).Concat(new[]{area,area+0x3F80,area+size-1,area+size,
                area+0xE000,area+0x10C20,area+0x10FFF,area+0x11000,area+0x20FFF}))
            {
                active[offset]^=1;
                Reject(check,active,version+" 026 改动入口、设置、仇恨区或诊断区拒绝");
                active[offset]^=1;
            }
            var legacyStory = AllianceNativePatch.PlanStory(off, true, options);
            BinaryPrimitives.WriteInt32LittleEndian(legacyStory.AsSpan(area+0x3F88),101);
            SHA256.HashData(legacyStory.AsSpan(area,0x3F94)).CopyTo(legacyStory,area+0x3F94);
            Reject(check,legacyStory,version+" 026 旧故国模板摘要重算仍拒绝超额比例");
        }
    }

    private static KarmaEngine People()
    {
        var game = new KarmaEngine { Settings = new() };
        foreach (int id in new[]{1,2,20,21})
            game.People[id] = new(id,"原君主"+id,id) { RulerId=id, Status=1 };
        for (int id=22;id<=32;id++) game.People[id] = new(id,"归途"+id,1) {RulerId=1, Status=4};
        game.People[34] = new(34,"主将",20) {RulerId=20, Status=4};
        return game;
    }

    private static void KarmaHomecoming(Action<bool,string> check)
    {
        foreach (bool early in new[]{false,true})
        {
            var game = People();
            game.People[21].Force=0;
            game.People[21].Status=6;
            void Fall() => game.ApplyHostility("fall","destroyed",34,21,20,21,scene:"home/1",verifiedSiege:true);
            if (early) Fall();
            check(game.ApplyHomecoming("home/1/25",25,1,20,20,34) &&
                !game.ApplyHomecoming("home/1/25",25,1,20,20,34),"025 同一入仕只能计一次");
            if (!early) Fall();
            check(game.Hate(25,20).Score==20 && game.Hate(25,34).Score==20 &&
                game.Hate(34,25).Score==0 && game.Hate(20,25).Score==0 &&
                game.Hate(21,34).Score==50 && game.Hate(21,20).Score==0,"025 失国原主和归途旧臣各自记仇，顺序无关");
        }
        foreach (int commander in new[]{0,20,2,9000})
        {
            var game = People();
            check(game.ApplyHomecoming("same",25,1,20,20,commander) && game.Hate(25,20).Score==20 &&
                game.Hatreds.Values.Count(h=>h.Score!=0)==1, "025 主将与君主同人或证据不足仅给有效君主");
        }
        foreach (string reason in new[]{"停用","无效","转仕","被俘","在野","死亡","旧主","换主","同势力"})
        {
            var game=People();
            if (reason=="停用") game.Settings.Defeat=false;
            if (reason=="转仕") game.People[25].Force=2;
            if (reason=="被俘") game.People[25].Status=6;
            if (reason=="在野") game.People[25].Status=5;
            if (reason=="死亡") game.People[25].Dead=true;
            if (reason=="旧主") game.People[1].Status=4;
            if (reason=="换主") game.People[20].Status=4;
            check(!game.ApplyHomecoming(reason=="无效"?"":reason,25,1,reason=="同势力"?1:20,20,34) &&
                !game.Hatreds.Values.Any(h=>h.Score!=0), "025 无有效入仕证据 "+reason);
        }
    }

    private static void HomecomingEvents(Action<bool,string> check)
    {
        var at=DateTimeOffset.Parse("2026-12-25T00:01:00+00:00");
        bool Join(KarmaEngine g,int id,int town=27,int incident=1) =>
            g.ApplyHomecoming($"home/{Guid.Empty}/201/0/{incident}/{id}",id,1,20,20,34,21,town,at);
        void Win(KarmaEngine g,string kind,int id,int victim,int city,int later=1,int enemy=20) =>
            g.HomecomingVictory($"1/{kind}/{id}/{victim}/{city}/{later}/{enemy}",kind,id,victim,1,enemy,city,at.AddSeconds(later));
        static int Bond(KarmaEngine game,int a,int b) => game.Pair(a,b).Bond;
        foreach (string mode in new[]{"正常","关闭","零值","并肩关闭","不同城","不同批","旧版"})
        {
            var g=People();
            if(mode=="关闭")g.Settings.Defeat=false;
            if(mode=="并肩关闭")g.Settings.Cooperate=false;
            if(mode=="零值")g.Settings.Homecoming=0;
            if(mode=="旧版")g.ApplyHomecoming("legacy",25,1,20,20,34);
            else
            {
                Join(g,25);
                Join(g,26,mode=="不同城"?28:27,mode=="不同批"?2:1);
                Join(g,25);
            }
            bool enabled=mode is not ("关闭" or "零值");
            bool affection=enabled && mode is not ("并肩关闭" or "旧版");
            check(g.Hate(25,20).Score==(enabled?20:0) && g.Hate(25,34).Score==(enabled?20:0) &&
                Bond(g,1,25)==(affection?15:0) && Bond(g,25,26)==(mode=="正常"?10:0),
                "032 收留一次，同批同城重聚，原仇恨独立 "+mode);
            Win(g,"unit_defeat",25,34,0);
            check(g.HomecomingBonuses.Count==(enabled && mode!="旧版"?2:0),"033 旧证据和关闭时不领奖 "+mode);
        }
        var game=People();
        Join(game,25);
        Join(game,26);
        Join(game,27);
        check(new[]{(25,26),(26,27),(25,27)}.All(p=>Bond(game,p.Item1,p.Item2)==10) &&
            game.History.Any(h=>h.Reason.Contains("旧部重聚")) && game.History.Any(h=>h.Reason.Contains("收留之恩")),
            "032 三人三对，情义写因果履历");
        Win(game,"unit_defeat",25,34,0,0);
        Win(game,"unit_defeat",25,20,0,-1);
        Win(game,"unit_defeat",28,20,0);
        Win(game,"unit_defeat",25,21,0,1,21);
        Win(game,"city",25,20,22);
        Win(game,"destroyed",25,21,22,1,21);
        check(game.HomecomingBonuses.Count==0,"033 入仕前、同刻、他人代劳、错城及错仇国均无奖励");
        foreach(var (kind,target,city,offset,reason) in new[]{
            ("unit_defeat",34,0,0x125,"故国雪恨"), ("city",20,21,0x124,"收复故城"), ("destroyed",20,21,0x126,"大仇得报")})
        {
            Win(game,kind,25,target,city);
            Win(game,kind,25,target,city);
            Win(game,kind,25,target,city,2);
            check(game.HomecomingBonuses.Contains((25,offset)) && game.History.Count(e=>e.Reason.Contains(reason))==1,
                "033 本人首次确认一次 "+reason);
        }
        check(game.HomecomingBonuses.Count==5,"033 三类奖励互不覆盖");
        foreach (var n in new[]{0,119,120,146})
        {
            var source=game.People.Keys.ToDictionary(i=>i,_=>new byte[512]);
            var row=source[25];
            row.AsSpan(0x124,5).Fill((byte)n);
            row[0x12A]=0xBC; row[0x13C]=0xDE;
            var frame=new NativeGameReader.KarmaFrame(new(100,500,200,201,10,20,210),210*36,"fixture",2,game.People,source);
            var plan=NativeGameReader.PlanKarma(frame,game,id=>id*512L);
            var edits=plan.Edits.Where(e=>e.Offset is >=0x124 and <=0x128).ToArray();
            check(edits.Length==(n<120?5:0) && edits.All(e=>e.Id==25 && e.Before.Length==1 &&
                e.Before[0]==n && e.After.Length==1 && e.After[0]==Math.Min(120,n+new int[]{16,13,11,8,11}[e.Offset-0x124])),"034 五处单字节不降已有能力 "+n);
            if(n!=119)continue;
            var before=row.ToArray();
            byte[] Read(NativeGameReader.RelationshipEdit e) => row.AsSpan(e.Offset,e.Before.Length).ToArray();
            void Write(NativeGameReader.RelationshipEdit e,byte[] next) => next.CopyTo(row,e.Offset);
            bool restored=false;
            try { NativeGameReader.ApplyRelationshipEdits(edits,()=>{},Read,Write,()=>throw new IOException("TE-034")); }
            catch(IOException e) when(e.Message.Contains("TE-034")) { restored=true; }
            check(restored && row.SequenceEqual(before),"034 存储失败后所有能力及相邻字段回到原值");
            foreach (bool outsider in new[]{false,true})
            {
                byte[] likes=new byte[32];
                likes[0]=1;
                var relation=new NativeGameReader.RelationshipEdit(25,25*512L,new byte[32],likes);
                int progress=0;
                bool aborted=false;
                try
                {
                    NativeGameReader.ApplyRelationshipEdits([relation,..edits],()=>{},Read,(edit,next)=>
                    {
                        Write(edit,next);
                        if(next.Length==1 && ++progress==2)
                        {
                            if(outsider)row[edit.Offset]=111;
                            throw new IOException("TE-034-second");
                        }
                    });
                }
                catch(IOException e) when(e.Message.Contains("TE-034-second")) {aborted=true;}
                var expected=before.ToArray();
                if(outsider)expected[edits[1].Offset]=111;
                check(aborted && row.SequenceEqual(expected),outsider
                    ?"034 不覆盖第三方同时改变的单字节，其余能力和关系恢复"
                    :"034 第二个能力写入后异常，回退已写入的能力和关系");
                before.CopyTo(row,0);
            }
            NativeGameReader.ApplyRelationshipEdits(edits,()=>{},Read,Write);
            before.AsSpan(0x124,5).Fill(120);
            check(row.SequenceEqual(before),"034 五维受限提升，+12A及+13C经验无变化");
        }
    }

    private static void PublishNews(Action<bool,string> check)
    {
        byte[] named=new byte[512];
        System.Text.Encoding.Unicode.GetBytes(" 诸葛 "+(char)0+"尾").CopyTo(named,0x12);
        System.Text.Encoding.Unicode.GetBytes("孔明　12345尾").CopyTo(named,0x24);
        check(NativeGameReader.RawAwardName(named)==" 诸葛 孔明　12345".Aggregate(0u,(n,c)=>unchecked(n*31+c)),
            "038 按原始姓和名字各八单元计算，保留空格，不串读尾部");
        const int start=0x21BA400, box=0x21CB020, head=0x21C8400;
        byte[] image=new byte[0x21000];
        var writes=new List<(int Pos,int Size)>();
        byte[] Read(int pos,int n) => image.AsSpan(pos-start,n).ToArray();
        void Set(int pos,uint n) => BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(pos-start),n);
        uint Get(int pos) => BinaryPrimitives.ReadUInt32LittleEndian(Read(pos,4));
        void Write(int pos,byte[] bytes)
        {
            if(pos<box || pos+bytes.Length>box+992)throw new InvalidOperationException("越界");
            writes.Add((pos,bytes.Length));
            bytes.CopyTo(image,pos-start);
        }
        void Clear()
        {
            Array.Clear(image);
            AllianceNativeCode.AwardNews.CopyTo(image,0);
            Set(head,0x334D4348);Set(head+8,7);Set(head+12,4);
            Set(box,39);Set(box+4,39);writes.Clear();
        }
        KarmaNews first=new(25,1,1,1,0x53,0xA1B2C3D4,0);
        KarmaNews[] batch=[first,new(4001,2,2,2,0x20203,87,0),new(29,1,3,3,0x22222,53,72),
            new(30,1,4,3,0,24,72),first];
        Clear();
        check(NativeGameReader.PublishAwards(7,batch,Read,Write)==4 &&
            writes.SequenceEqual(new[]{(box+968,24),(box+32,24),(box+56,24),(box+80,24),(box,4)}) &&
            Get(box)==43 && Get(box+4)==39,"039 环末换行，逐行回读后最后发布，单帧四人");
        for(int i=0;i<4;i++)
        {
            var entry=batch[i];
            int ptr=box+32+(39+i)%40*24;
            check(Get(ptr)==40+i && Get(ptr+4)==7 && Get(ptr+8)==
                (uint)(entry.Person | entry.Force<<16 | (entry.Role*16+entry.Kind)<<24) &&
                Get(ptr+12)==entry.Actual && Get(ptr+16)==entry.NameHash && Get(ptr+20)==entry.Batch,
                "039 公共履历逐字段 "+i);
        }
        check(NativeGameReader.PublishAwards(7,batch,Read,Write)==0 && writes.Count==5,"039 在途消息不覆盖");
        Set(box+4,43);
        check(NativeGameReader.PublishAwards(7,batch[4..],Read,Write)==1 && Get(box)==44,"039 消费后可续发");
        foreach(string mode in new[]{"旧模板","改码","错代","旧环","缺头","保留位","序号满"})
        {
            Clear();
            if(mode=="旧模板")AllianceNativeCode.Companions.CopyTo(image,0);
            if(mode=="改码")image[AllianceNativeCode.AwardNews.Length-1]^=1;
            if(mode=="错代")Set(head+8,6);
            if(mode=="旧环")Set(head+12,3);
            if(mode=="缺头")Set(head,0);
            if(mode=="保留位")Set(box+28,1);
            if(mode=="序号满"){Set(box,uint.MaxValue-1);Set(box+4,uint.MaxValue-1);}
            check(NativeGameReader.PublishAwards(7,batch,Read,Write)==0 && writes.Count==0,"039 拒绝写入 "+mode);
        }
        foreach(var bad in new[]{first with {Person=0},first with {Person=5201},first with {Force=46},
            first with {Kind=5},first with {Role=3},first with {Actual=0x100},first with {Actual=0x54},
            first with {Role=2,Actual=0x53},batch[2] with {Actual=3}})
        {
            Clear();
            bool failed=false;
            try{NativeGameReader.PublishAwards(7,[bad],Read,Write);}catch(InvalidDataException){failed=true;}
            check(failed && writes.Count==0,"039 拒绝非法行 "+bad);
        }
        foreach(string mode in new[]{"行损坏","读档","进度改变"})
        {
            Clear();
            bool failed=false;
            try
            {
                NativeGameReader.PublishAwards(7,[first],Read,(p,b)=>{
                    Write(p,b);
                    if(mode=="行损坏")image[p-start+23]^=1;
                    if(mode=="读档")Set(head+8,8);
                    if(mode=="进度改变")Set(box+4,37);
                });
            }
            catch(IOException){failed=true;}
            check(failed && writes.Count==1 && Get(box)==39,"039 异常不推进发布 "+mode);
        }
    }

    private static void PublishStories(Action<bool,string> check,bool emit=false)
    {
        const int start=0x21BA400,box=0x21CB020,head=0x21C8400;
        byte[] memory=new byte[0x21000];
        var writes=new List<(int Position,int Size)>();
        byte[] Read(int pos,int length) => memory.AsSpan(pos-start,length).ToArray();
        void Set(int pos,uint n)=>BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(pos-start),n);
        uint Get(int pos)=>BinaryPrimitives.ReadUInt32LittleEndian(Read(pos,4));
        void Reset()
        {
            Array.Clear(memory);
            AllianceNativeCode.Story.CopyTo(memory,0);
            Set(head,0x334d4348);Set(head+8,7);Set(head+12,4);
            writes.Clear();
        }
        void Write(int pos,byte[] data)
        {
            if(pos<box || pos+data.Length>box+992)throw new InvalidOperationException("越界");
            writes.Add((pos,data.Length));data.CopyTo(memory,pos-start);
        }
        string Town(int id) => id switch {21=>"长安",15=>"郴州",_=>""};
        int Send(params KarmaNews[] rows) => NativeGameReader.PublishStories(7,rows,Read,Write,Town);
        KarmaNews Row(int p,int kind,int role,uint amount,string target="",int city=0,string? actor=null)
        {
            actor??=p==25?"夏侯渊":"张"+p;
            uint hash=actor.Aggregate(0u,(n,c)=>unchecked(n*31+c));
            return new(p,1,kind,role,amount,hash,role==3?99u:0u){Actor=actor,Target=target,City=city};
        }
        var duel=Row(25,1,1,0x53,"徐晃");
        var city=Row(25,2,2,0x20203,"",21);
        var fall=Row(25,3,1,0x55051,"杨坚");
        var finish=Row(25,4,3,0);
        var peers=Row(25,3,3,0x22222,"杨坚");
        var second=Row(26,3,3,0x22222,"杨坚");
        var longest=Row(25,1,1,0x53,new string('王',16),0,new string('张',8)+new string('陈',8));
        string Text(int pos,int length)
        {
            string raw=System.Text.Encoding.Unicode.GetString(Read(pos,length*2));
            int n=raw.IndexOf((char)0);
            check(n>=0 && n<length,"042 结尾和长度");
            string value=raw[..n];
            check(GameLogDeriver.Parse(value)==null && SiegeLogAttribution.Parse(value,"00121a")==null,
                "042 非真实战绩事件 "+value);
            return value;
        }
        const string customNames="败军归途：^02孙自称为王^00投^02吴的甲队压制了乙^00军驻^05成都^00兵1伤2";
        check(GameLogDeriver.Parse(customNames)==null && SiegeLogAttribution.Parse(customNames,"00121a")==null,
            "042 自建武将名中仿原声望和压制文本不派生城陷等战绩");
        const string genuine="^05杨坚军^00的^02炎刃织羽队^00压制了^05郴州^00。";
        check(GameLogDeriver.Parse(genuine) is {Kind:"siege",Subject:"炎刃织羽"} &&
            SiegeLogAttribution.Parse(genuine,"00121a") is {LeaderName:"炎刃织羽",CityName:"郴州",ForceName:"杨坚"} &&
            GameLogDeriver.Parse("^05嬴政军^00的^02赫连勃勃^00战死。") is {Kind:"death_in_battle",Subject:"赫连勃勃"} &&
            GameLogDeriver.Parse("^05杨坚军^00灭亡了。") is {Kind:"force_destroyed"},
            "042 原有带样式战绩仍按原规则识别");
        void Scene(string name,int count,params KarmaNews[] rows)
        {
            Reset();
            Set(box,1);Set(box+4,1);
            check(Send(rows)==rows.Length && Get(box)==1+count && Get(box+4)==1 &&
                writes[^1]==(box,4),"043 先完整写两槽再通告 "+name);
            for(int i=0;i<count;i++)
            {
                int p=box+32+480*((1+i)%2);
                uint hash=Read(p,424).Aggregate(2166136261u,(h,b)=>unchecked((h^b)*16777619u));
                check(Get(p)==2+i && Get(p+4)==7 && Get(p+424)==hash,"043 行校验 "+name);
                string brief=Text(p+24,55),full=Text(p+134,85),actual=Text(p+304,55);
                if(rows[i].Part!=2)
                    check(brief.Contains("^02") && full.Contains("^02"+rows[i].Actor+"^00"),
                        "042 姓名原生色 "+name);
                if(rows[i].Part!=1)
                    check(actual.Contains("^02"+rows[i].Actor+"^00"),"042 实增归属 "+name);
            }
            if(emit)Console.WriteLine($"STORYMAIL {name} {Convert.ToBase64String(Read(box,992))}");
            int limit=writes.Count;
            check(Send(duel)==0 && writes.Count==limit,"043 在途不覆盖 "+name);
        }
        Scene("duel",1,duel);
        Scene("wind",1,Row(25,1,1,0x53,"徐晃",0,"斩风"));
        Scene("siege",1,city);
        Scene("ending",2,fall,finish);
        Scene("friends",1,peers,second);
        Scene("independent",2,peers,second with {Batch=100});
        Scene("different",2,peers,second with {Actual=0x22221});
        Scene("rival",2,peers,second with {Target="刘备"});
        Scene("longest",1,longest);
        Scene("leading",1,duel with {Part=1});
        Scene("trailing",1,duel with {Part=2});
        Scene("roles",2,duel with {Role=2,Actual=0x32,Target="孙权"},city with {City=15,Role=1,Actual=0x30305});
        Scene("late",2,fall with {Role=2,Actual=0x33333,Target="刘备"},finish with {Role=1,Actual=0x33333});
        Scene("cap",1,finish);
        foreach(var bad in new[]{duel with {Actor="孙权被处决"},duel with {Actor="^02装饰"},duel with {Target="^05变造"},duel with {Target="~"},duel with {Target="灭亡了"},duel with {Actor="的甲队压制了乙"},
            duel with{Target=""},duel with{Target=new string('王',17)},duel with{Actor="甲\n乙"},duel with{Actor="甲\uFFFD"},
            duel with{Target="\uD800"},city with{City=0},city with{City=47},fall with{Target="  "}})
        {
            Reset();
            bool failed=false;
            try{Send(bad);}catch(InvalidDataException){failed=true;}
            check(failed && Get(box)==0,"042 非法故事不发布 "+bad.Person);
        }
        foreach(string mode in new[]{"旧模板","缺失","错代","落后"})
        {
            Reset();
            if(mode=="旧模板")AllianceNativeCode.AwardNews.CopyTo(memory,0);
            if(mode=="错代")Set(head+8,6);
            if(mode=="缺失")Set(head,0);
            if(mode=="落后")Set(box+4,1);
            check(Send(duel)==0 && writes.Count==0,"043 故事拒绝写入 "+mode);
        }
        Reset();
        check(NativeGameReader.PublishAwards(7,[duel],Read,Write)==0 && writes.Count==0,
            "043 新版不误用旧24字节通道");
        Reset();
        bool tamper=false;
        try{NativeGameReader.PublishStories(7,[duel],Read,(p,b)=>{Write(p,b);memory[p-start+135]^=1;},Town);}
        catch(IOException){tamper=true;}
        check(tamper && Get(box)==0,"043 文本回读异常不发布");
    }

    private static void AwardAmounts(Action<bool,string> check)
    {
        var at=DateTimeOffset.Parse("2026-12-25T00:01:00+00:00");
        KarmaEngine Story()
        {
            var game=People();
            game.ApplyHomecoming($"home/{Guid.Empty}/201/0/1/25",25,1,20,20,34,21,27,at);
            return game;
        }
        void Credit(KarmaEngine g,int i,string role="leader")
        {
            string kind=new[]{"unit_defeat","city","destroyed"}[i];
            g.HomecomingVictory($"1/{kind}/{role}",kind,25,i==0?34:20,1,20,i==0?0:21,at.AddMinutes(1),role);
        }
        static int[] Amounts(KarmaEngine g) => Enumerable.Range(0x124,5).Select(o=>g.ReturnAmount(25,o)).ToArray();
        int[][] full=[[3,5,0,0,0],[5,0,3,0,3],[5,5,5,5,5]];
        int[][] half=[[2,3,0,0,0],[3,0,2,0,2],[3,3,3,3,3]];
        foreach(var role in new[]{"leader","assist","ally"})
        {
            for(int i=role=="ally"?2:0;i<3;i++)
            {
                var game=Story();
                Credit(game,i,role);
                Credit(game,i,role);
                Credit(game,i);
                int[] expected=role=="leader"?full[i]:role=="assist"?half[i]:[2,2,2,2,2];
                check(Amounts(game).SequenceEqual(expected),"035/036 每档每类首次独占 "+role+" "+i);
            }
        }
        foreach(string order in new[]{"012","021","102","120","201","210"})
        foreach(var mode in new[]{"leader","assist","mixed"})
        {
            var g=Story();
            foreach(char k in order) Credit(g,k-'0',mode=="mixed"?k=='2'?"ally":k=='0'?"assist":"leader":mode);
            int[] amount=mode switch{"leader"=>[16,13,11,8,11],"assist"=>[11,9,8,6,8],_=>[12,8,8,5,8]};
            check(Amounts(g).SequenceEqual(amount) && (mode!="leader" || amount.Sum()==59) &&
                g.ReturnAwards.Contains("ability/25/all") && g.History.Count(h=>h.Reason.Contains("三事俱成"))==1,
                "035/036 乱序三类合计 "+order+" "+mode);
            g.PrepareReturnAwards((_,_)=>80);
            var notices=g.AwardNews;
            int[] roles=mode switch{"leader"=>[1,1,1],"assist"=>[2,2,2],_=>[2,1,3]};
            uint[] deltas=mode switch{"leader"=>[0x53,0x30305,0x55555],"assist"=>[0x32,0x20203,0x33333],_=>[0x32,0x30305,0x22222]};
            uint nameHash="归途25".Aggregate(0u,(n,c)=>unchecked(n*31+c));
            check(notices.Count==4 && Enumerable.Range(0,4).All(j=>{
                int i=order[Math.Min(j,2)]-'0';
                var news=notices[j];
                if(news.Actor!="归途25" || (j<3 && (i==0?news.Target!="主将":i==1?news.City!=21:news.Target!="原君主20")))return false;
                return news.Person==25 && news.Force==1 && news.Kind==(j==3?4:i+1) && news.Role==roles[i] &&
                    news.Actual==(j==3?0x33333u:deltas[i]) && news.NameHash==nameHash && (news.Batch!=0)==(roles[i]==3);
            }),"038 四项奖励实际增量与末项身份 "+mode+order);
            var claimed=System.Text.Json.JsonSerializer.Deserialize<KarmaEngine>(System.Text.Json.JsonSerializer.Serialize(g))!;
            foreach(int i in new[]{1,0,2})Credit(claimed,i);
            check(claimed.AwardNews.Count==0,"038 读档不重播 "+mode+order);
            check(Amounts(claimed).Sum()==0 && claimed.History.Count(h=>h.Reason.Contains("三事俱成"))==1 &&
                claimed.History.Count(h=>!string.IsNullOrEmpty(h.Award))==4,
                "037 载入完成记录不重发，四条奖励有实收明细 "+mode+order);
        }
        var cap=Story();
        foreach(int i in new[]{0,2,1})Credit(cap,i);
        cap.PrepareReturnAwards((_,o)=>o==0x124?119:o==0x125?114:o==0x126?145:120);
        check(cap.AwardNews.Select(a=>a.Actual).SequenceEqual(new uint[]{0x51,0x10,0,0}),
            "038 按事件实际分摊，含部分满、全满和超限");
        foreach(int mask in Enumerable.Range(1,7))
        {
            var legacy=Story();
            int[] keys=[293,292,294];
            int[] total=[0,0,0,0,0];
            for(int i=0;i<3;i++)if((mask&(1<<i))!=0)legacy.ReturnAwards.Add("ability/25/"+keys[i]);
            var g=System.Text.Json.JsonSerializer.Deserialize<KarmaEngine>(System.Text.Json.JsonSerializer.Serialize(legacy))!;
            foreach(int i in new[]{0,1,2})
            {
                Credit(g,i);
                if((mask&(1<<i))==0)for(int j=0;j<5;j++)total[j]+=full[i][j];
            }
            if(mask!=7)for(int j=0;j<5;j++)total[j]+=3;
            check(Amounts(g).SequenceEqual(total) && g.History.Count(h=>h.Reason.Contains("三事俱成"))==(mask==7?0:1),
                "037 旧主属性标记保留且不追领 "+mask);
        }
    }

    private static void StorySession(string folder,Action<bool,string> check,bool delayedReceipt,bool story=false,int startCount=1997,bool malformed=false)
    {
        var feed=new Feed(100,"TE-034.exe",201,"isolated.sqlite3",1,1,"TE-034",Guid.NewGuid(),default);
        var path=Path.Combine(folder,KarmaSession.Scope(feed)+".json");
        check(!File.Exists(path),"034 不覆盖现有档案");
        byte[] ring=new byte[10272];
        var world=People().People;
        world[25].Force=0;world[25].Status=5;world[25].RulerId=0;
        var memory=world.Keys.ToDictionary(i=>i,_=>new byte[512]);
        memory[25][0x124]=119;memory[25][0x125]=103;memory[25][0x126]=145;
        ulong[] trail=Enumerable.Range(1,startCount).Select(i=>(ulong)i).ToArray();
        var batches=new List<int>();
        bool pending=false;
        NativeGameReader.KarmaFrame Read(Feed _) => new(new(100,500,200,201,10,20,210),210*36,"fixture"+trail.Length,trail.Length,
            world.ToDictionary(k=>k.Key,k=>k.Value with {Likes=[..k.Value.Likes],Dislikes=[..k.Value.Dislikes]}),
            memory.ToDictionary(k=>k.Key,k=>k.Value.ToArray()),trail)
            {Homecomings=ring.ToArray(),AwardNews=true,Story=story,AwardNewsPending=pending};
        string? digest=null;
        int attempts=0;
        var announced=new List<KarmaNews>();
        var physical=new List<(int Person,int Kind,int Part)>();
        int done=story?9:7;
        bool broken=false,postCommit=true,failCommit=false,attemptedAward=false;
        var session=new KarmaSession(folder,_=>{},Read,(_,frame,draft,save)=>
        {
            var edits=NativeGameReader.PlanKarma(frame,draft,id=>id*512L).Edits;
            NativeGameReader.ApplyRelationshipEdits(edits,()=>{},
                e=>memory[e.Id].AsSpan(e.Offset,e.Before.Length).ToArray(),
                (e,b)=>b.CopyTo(memory[e.Id],e.Offset),()=>{
                    if(failCommit)
                    {
                        attemptedAward=memory[31][0x125]==87 && draft.AwardNews.Any(n=>n.Person==31 && n.Kind==1);
                        throw new IOException("模拟奖励存盘失败");
                    }
                    save();
                });
            digest=Digest(File.ReadAllBytes(path));
            world=draft.People;
        },(_,_,rows)=>{
            attempts++;
            postCommit &= digest!=null && Digest(File.ReadAllBytes(path))==digest &&
                memory[25][0x125]==116 && rows.Count is >0 and <=4;
            if(story && rows.Count>1 && rows.Any(item=>item.Part!=0))
                 throw new InvalidDataException("实增分行与完整故事不得混发");
            if(broken)throw new IOException("模拟通知失败");
            if(attempts==1)return 0;
            if(malformed)
            {
                if(rows.Any(row=>row.Person==25 && row.Kind==3))
                    throw new InvalidDataException("模拟一项故事标题非法");
                announced.AddRange(rows);
                return rows.Count;
            }
            var next=trail.ToList();
            foreach(var row in rows)
            {
                int[] parts=story && row.Part==0 ? [1,2] : [row.Part];
                foreach(int part in parts)
                {
                    ulong id=(ulong)(10000+physical.Count);
                    if(next.Count==2000)next.Insert(0,id);
                    else if(next.Count==2001)next[physical.Count-(2000-startCount)]=id;
                    else next.Add(id);
                    physical.Add((row.Person,row.Kind,part));
                }
                if(row.Part!=2)announced.Add(row);
            }
            batches.Add(rows.Count);
            postCommit &= KarmaSession.Continuous(trail,next.ToArray());
            trail=next.ToArray();
            return rows.Count;
        });
        var source=new GameSnapshot(new Dictionary<int,int>{{21,20}},world.ToDictionary(p=>p.Key,p=>new PersonSnapshot(p.Value.Force,p.Value.Status)));
        void Send(params SettledDefeat[] batch)
        {
            feed.Subscriber!.Invoke(feed,batch,source);
            check(session.State.Running,"034 接收战绩后仍运行 "+session.State.Status);
        }
        try
        {
            session.StartAsync(feed,new(),false).GetAwaiter().GetResult();
            var time=DateTimeOffset.UtcNow;
            world[25].Force=1;world[25].Status=4;world[25].RulerId=1;
            ring=new byte[11296];
            BinaryPrimitives.WriteUInt32LittleEndian(ring,0x334D4348);
            ring[4]=ring[32]=1;ring[12]=4;ring[10272]=1;
            BinaryPrimitives.WriteUInt32LittleEndian(ring.AsSpan(36),(21u<<26)|(27u<<20)|1u);
            ring[40]=25;ring[42]=20;ring[44]=34;ring[46]=1;ring[47]=20;
            ring[48]=210;ring[50]=1;ring[51]=1;
            // 25 is the actor, 26 the registered assistant, 27 a nonparticipant of the same faction.
            // 28 has no return story. 29 has changed service. Keep their memory isolated.
            foreach(byte id in new byte[]{24,26,27,29})
            {
                int slot=ring[4]++;
                Array.Copy(ring,32,ring,32+20*slot,20);
                ring[32+20*slot]=ring[4];
                ring[40+20*slot]=id;
                ring[10272+2*slot]=1;
            }
            foreach(int id in new[]{24,26,27,28,29})memory[id].AsSpan(0x124,5).Fill(80);
            var before=new SettledDefeat(901,25,34,[],true,1,20,time);
            Send(before);
            check(session.State.View!.Pair(1,25).Bond==15 && memory[25][0x125]==103,
                "032 当帧收留之恩取代普通录用，入仕当帧不急发故国奖励");
            var later=time.AddMinutes(1);
            var siege=new SiegeSource(feed.Campaign,feed.Session,904,25,20,1,20,21);
            var city=new SettledDefeat(904,25,20,[],true,1,20,later,"city",1,true,siege);
            Send(before with {Id=902},before with {Id=903,Winner=28,Assists=[25],Complete=false,ObservedAt=later},
                city with {Id=905,Siege=siege with {CityEvent=905,Session=feed.Session+1}},
                city with {Id=906,Kind="destroyed",Siege=null});
            check(memory[25].AsSpan(0x124,3).SequenceEqual(new byte[]{119,103,145}) &&
                !session.State.View!.History.Any(h=>h.Reason.Contains("大仇得报")),
                "033 迟到旧战绩、仅助攻、错会话、无署名来源均不结算奖励");
            foreach(bool zero in new[]{true,false})
            {
                void Toggle(bool active) => session.ChangeAsync(feed,g=>{
                    if(zero)g.Settings.Homecoming=active?20:0;else g.Settings.Defeat=active;
                }).GetAwaiter().GetResult();
                Toggle(false);
                var missed=DateTimeOffset.UtcNow;
                Toggle(true);
                int id=zero?921:931;
                Send(city with {Id=id,ObservedAt=missed,Siege=siege with {CityEvent=id}},
                    before with {Id=id+1,ObservedAt=missed});
                check(memory[25].AsSpan(0x124,3).SequenceEqual(new byte[]{119,103,145}),
                    "033 关闭期间的迟到战绩不追补 "+(zero?"归途记仇零值":"击破结仇关闭"));
            }
            world[29].Force=2;world[29].RulerId=2;
            world[24].Force=2;world[24].RulerId=2;
            Send(before with {Id=925,Winner=28,Loser=20,ObservedAt=later});
            // The confirmed pre-capture roster excludes 24 even though 24 joined the victor before the announcement.
            world[24].Force=1;world[24].RulerId=1;
            var kill=before with {Id=907,ObservedAt=later,Assists=[26,26,29]};
            city=city with {Assists=[26],Siege=siege with {Helpers=[26]}};

            var fall=city with {Kind="destroyed",Siege=city.Siege! with {Members=[1,25,26,27,28,29]}};
            check(attempts==0,"039 无效与关闭期事件不公告");
            Send(fall,city,kill);
            check(attempts==1 && announced.Count==0,"039 初次发布遇忙");
            if(malformed)
            {
                for(int i=0;i<12;i++)Send();
                check(announced.Count==8 && announced.DistinctBy(a=>(a.Person,a.Kind)).Count()==8 &&
                    !announced.Any(a=>a.Person==25 && a.Kind==3) && announced.Any(a=>a.Person==26 && a.Kind==3) &&
                    announced.Count(a=>a.Person==25)==3 && memory[25][0x125]==116 && postCommit,
                    "043 单条故事文本非法，不漏报同批其他角色与其余事件，不重发已结算奖励");
                session.PauseAsync().GetAwaiter().GetResult();
                return;
            }
            for(int i=1;i<done;i++)
            {
                Send();
                if(story && delayedReceipt && i==1)
                {
                    pending=true;
                    Send();
                    check(attempts==2 && physical.Count==1 && physical[0].Part==1,
                        "043 首条故事已显示但采样仍在途，等下一帧再发表实增");
                    pending=false;
                }
            }
            if(delayedReceipt)
            {
                // 游戏已经写出最后一条履历，本帧读取的投递状态仍在途。下一静默帧只改变回执。
                var completeTrail=trail.ToArray();
                var priorReceipt=digest;
                pending=true;
                Send();
                check(announced.Count==9 && trail.Length==2001 && digest==priorReceipt,
                    "039 末条履历可见、回执仍在途时不提前提交进度");
                pending=false;
                Send();
                check(trail.SequenceEqual(completeTrail) && attempts==done,
                    "039 下一静默帧仅回执变化，履历未动，不补发");
            }
            else Send();
            if(story)
                check(physical.Count==18 && Enumerable.Range(0,9).All(i=>
                    physical[2*i]==(announced[i].Person,announced[i].Kind,1) &&
                    physical[2*i+1]==(announced[i].Person,announced[i].Kind,2)),
                    "043 近满先故事后属性，确认每人每事各两条不串号");
            check(batches.SequenceEqual(story?new[]{1,1,1,1,2,2,2,1}:new[]{1,1,1,1,4,1}) && trail.Length==2001,
                "039 临近物理履历满环逐条发送，确认填满后恢复普通批量");
            check(postCommit && attempts==done && announced.Count==9 &&
                announced.DistinctBy(r=>(r.Person,r.Kind)).Count()==9 &&
                announced.Single(r=>r.Person==25 && r.Kind==3).Actual==0x55051 &&
                announced.Single(r=>r.Person==27).Role==3 && announced.Count(r=>r.Role==2)==4,
                "039 存档和写回后才发布，静默帧分批排空，主将实增和同国助攻");
            var history=session.State.View!.History;
            void Totals()
            {
                check(memory[25].AsSpan(0x124,5).SequenceEqual(new byte[]{120,116,145,8,11}) &&
                    memory[26].AsSpan(0x124,5).SequenceEqual(new byte[]{91,89,88,86,88}) &&
                    memory[27].AsSpan(0x124,5).SequenceEqual(new byte[]{82,82,82,82,82}),
                    "036 同场最高档，主将、助攻、同势力旧臣互不重复");
                check(new[]{24,28,29}.All(i=>memory[i].AsSpan(0x124,5).SequenceEqual(new byte[]{80,80,80,80,80})),
                    "036 战后转入、无归途记录和已转仕者不发");
            }
            Totals();
            check(history.Count(h=>h.A==25 && !string.IsNullOrEmpty(h.Award))==4 &&
                history.Any(h=>h.A==27 && h.Reason.Contains("同势力")) &&
                history.Any(h=>h.A==26 && h.Reason.Contains("助攻")),
                "037 同次亡国和城陷乱序送达，角色与实收写入履历");
            session.PauseAsync().GetAwaiter().GetResult();
            session.StartAsync(feed,null,false).GetAwaiter().GetResult();
            Send(city,fall,kill,kill with {Id=908});
            Totals();
            check(session.State.View!.History.Count(h=>h.A==25 && h.Reason.Contains("故国雪恨"))==1,
                "034 重读档案、重投及新一场击破均不重复奖励");
            var details=KarmaQuery.Rows(session.State.View!,"关系动态").Where(x=>x.A==25).ToArray();
            check(details.Any(x=>x.详情.Contains("大仇得报") && x.状态.Contains("统率 +1") &&
                x.状态.Contains("智力已达上限") && x.状态.Contains("魅力 +5")) &&
                details.Any(x=>x.详情.Contains("三事俱成") && x.状态.Contains("政治 +3")),
                "037 关系动态显示分摊后的各项实收和上限");
            check(attempts==done,"039 重读会话不重复排队");
            broken=true;
            // A new batch joins after the earlier grudge was settled. Its commander has no story.
            foreach(byte id in new byte[]{30,31,32})
            {
                int slot=ring[4]++;
                Array.Copy(ring,32,ring,32+20*slot,20);
                ring[32+20*slot]=ring[4];
                ring[36+20*slot]=2;
                ring[40+20*slot]=id;
                ring[10272+2*slot]=1;
                memory[id].AsSpan(0x124,5).Fill(80);
            }
            Send();
            var other=later.AddMinutes(2);
            var wrong=siege with {Actor=28,CityEvent=950,Helpers=[31]};
            var forged=city with {Id=950,Winner=28,Assists=[30],Siege=wrong,ObservedAt=other};
            Send(forged);
            check(memory[30][0x124]==80 && memory[31][0x124]==80,"036 未核实名单不领城陷奖");
            var actual=wrong with {CityEvent=951,Helpers=[30]};
            var regained=forged with {Id=951,Siege=actual};
            Send(kill with {Id=952,Winner=28,Assists=[30],ObservedAt=other},
                regained,regained with {Kind="destroyed",Siege=actual with{Members=[1,25,26,27,28,30,31,32]}});
            check(memory[28].AsSpan(0x124,5).SequenceEqual(new byte[]{80,80,80,80,80}) &&
                memory[30].AsSpan(0x124,5).SequenceEqual(new byte[]{91,89,88,86,88}) &&
                new[]{31,32}.All(id=>memory[id].AsSpan(0x124,5).SequenceEqual(new byte[]{82,82,82,82,82})),
                "036 主将无归途也能带领助攻和其他同势力旧臣结算");
            Send();Send();
            check(attempts==done+1 && postCommit && announced.Count==9 && memory[30][0x124]==91,
                "039 展示异常不倒退能力，不重发通知");
            broken=false;failCommit=true;
            byte[] before31=memory[31].ToArray();
            string? priorDigest=digest;
            feed.Subscriber!.Invoke(feed,[kill with {Id=959,Winner=31,Assists=[],ObservedAt=other.AddMinutes(1)}],source);
            check(!session.State.Running && attemptedAward && attempts==done+1 && before31.SequenceEqual(memory[31]) &&
                Digest(File.ReadAllBytes(path))==priorDigest,"039 事务存盘失败退回实际属性，不发虚假公告");
            session.PauseAsync().GetAwaiter().GetResult();
        }
        finally
        {
            if(File.Exists(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) &&
                Digest(File.ReadAllBytes(path))==digest)File.Delete(path);
        }
    }

    internal static void ChangeSession(Action<bool,string> check)
    {
        var folder=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../fixtures/alliance-play"));
        check(Directory.Exists(folder) && Environment.GetEnvironmentVariable("TMP")==folder &&
            !File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint), "025 仅操作已登记的隔离目录");
        var errors=new List<string>();
        foreach (string issue in new[]{"成功","锁定失败","校验失败","写入失败",
            "重启零值正常","重启零值空帧","重启零值坏签",
            "重启正常","重启空帧","重启坏签","重启序号倒退","重启代次倒退",
            "持续空帧","持续坏签","持续序号倒退","持续代次倒退",
            "重启连续序号倒退","重启连续代次倒退","重启倒退前空帧","重启下界空帧","重启提交失败空帧",
            "持续连续序号倒退","持续连续代次倒退","持续倒退前空帧","持续下界空帧"})
        {
            var feed=new Feed(100,"TE-home-F01.exe",201,"isolated.sqlite3",1,1,"TE-F01-025",Guid.NewGuid(),default);
            string path=Path.Combine(folder,KarmaSession.Scope(feed)+".json");
            check(!File.Exists(path),"025 禁止覆盖已有样本");
            var world=People().People;
            byte[] ring=new byte[10272];
            bool blocked=false, missing=false;
            NativeGameReader.KarmaFrame Read(Feed _) => new(new(100,500,200,201,10,20,210),210*36,"fixture",2,
                world.ToDictionary(k=>k.Key,k=>k.Value with {Likes=[..k.Value.Likes],Dislikes=[..k.Value.Dislikes]}),[])
                { Homecomings=missing?null:ring.ToArray() };
            string? digest=null;
            var session=new KarmaSession(folder,_=>{},Read,(_,_,draft,save)=>
            {
                if (blocked) throw new IOException("TE-F01-025");
                save();
                digest=Digest(File.ReadAllBytes(path));
                world=draft.People;
            });
            void Update(Action<KarmaEngine> action) => session.ChangeAsync(feed,action).GetAwaiter().GetResult();
            try
            {
                session.StartAsync(feed,new(),false).GetAwaiter().GetResult();
                Update(g=>{ g.Hate(25,20).Score=25; g.Hate(26,20).Score=50; g.Pair(27,28).Bond=50; });
                BinaryPrimitives.WriteUInt32LittleEndian(ring,0x334D4348);
                ring[4]=1; ring[32]=1; ring[36]=1; ring[40]=25; ring[42]=20; ring[44]=34;
                ring[46]=1; ring[47]=20; ring[48]=210; ring[50]=1; ring[51]=1;
                bool restart=issue.StartsWith("重启",StringComparison.Ordinal);
                if (restart || issue.StartsWith("持续",StringComparison.Ordinal))
                {
                    // A generation change sets the baseline. The next event arrives before settings are applied.
                    ring[8]=2;
                    bool zero=issue.Contains("零值");
                    Update(g=>{ if (zero) g.Settings.Homecoming=0; else g.Settings.Defeat=!restart; });
                    void Add(byte seq,byte person)
                    {
                        int slot=32+20*(seq-1);
                        Array.Copy(ring,32,ring,slot,20);
                        ring[4]=ring[slot]=ring[slot+4]=seq;
                        ring[slot+8]=person;
                    }
                    void Quiet()
                    {
                        feed.Subscriber!.Invoke(feed,[],new GameSnapshot(new Dictionary<int,int>(),new Dictionary<int,PersonSnapshot>()));
                        check(session.State.Running,"025 安静帧后仍运行 "+issue);
                    }
                    bool equal=issue.Contains("下界");
                    if (!equal) Add(2,29);
                    byte[] good=ring.ToArray();
                    missing=issue.EndsWith("空帧",StringComparison.Ordinal);
                    if (issue.EndsWith("坏签",StringComparison.Ordinal)) ring[0]=0;
                    if (issue.EndsWith("序号倒退",StringComparison.Ordinal)) ring[4]=0;
                    if (issue.EndsWith("代次倒退",StringComparison.Ordinal)) ring[8]=1;
                    Update(g=>{ if (zero) g.Settings.Homecoming=20; else g.Settings.Defeat=true; });
                    missing=false;
                    if (issue.Contains("连续")) Update(g=>g.Settings.Direct=9);
                    if (issue.Contains("倒退前"))
                    {
                        ring[4]=0;
                        Quiet();
                    }
                    ring=good;
                    if (equal)
                    {
                        Quiet();
                        Add(2,29);
                    }
                    if (issue.Contains("提交失败"))
                    {
                        string? previousDigest=digest;
                        blocked=true;
                        try { Update(g=>g.Settings.Direct=9); throw new InvalidOperationException("025 未拒绝提交"); }
                        catch (IOException e) when (e.Message=="TE-F01-025") { }
                        finally { blocked=false; }
                        check(digest==previousDigest && session.State.Running,"025 重建基线失败不提交");
                    }
                    if (issue.Contains("倒退前") || equal) Quiet();
                    else Update(g=>g.Settings.Direct=8);
                    int expected=restart && !equal?0:20;
                    bool Right(int person,int amount) => session.State.View!.Hate(person,20).Score==amount &&
                        session.State.View!.Hate(person,34).Score==amount;
                    bool previous=Right(29,expected);
                    Add(3,30);
                    if (issue.Contains("倒退前") || equal) Quiet();
                    else Update(g=>g.Settings.Direct=9);
                    Update(g=>g.Settings.Direct=8);
                    bool latest=Right(30,20);
                    Console.WriteLine($"025 {issue} 第2条 {session.State.View!.Hate(29,20).Score} 预期 {expected} 第3条 {session.State.View!.Hate(30,20).Score} 预期 20");
                    if (!previous || !Right(29,expected) || !latest || session.State.View!.Hate(25,20).Score!=25) errors.Add(issue);
                    session.PauseAsync().GetAwaiter().GetResult();
                    continue;
                }
                if (issue!="成功")
                {
                    bool rejected=false;
                    blocked=issue=="写入失败";
                    string? before=digest;
                    try
                    {
                        Update(g=>
                        {
                            if (issue=="锁定失败") throw new InvalidOperationException("TE-F01-025");
                            if (issue=="校验失败") g.Settings.KillRelief=-1;
                        });
                    }
                    catch (Exception e) when (e.Message=="TE-F01-025" || issue=="校验失败" && e is ArgumentException or InvalidDataException or InvalidOperationException)
                    { rejected=true; }
                    blocked=false;
                    check(rejected && digest==before && session.State.View!.Hate(25,20).Score==25 && session.State.Running,
                        "025 失败时原记录不变 "+issue);
                }
                Update(g=>g.Settings.Direct=8);
                Update(g=>g.Settings.Direct=9);
                var view=session.State.View!;
                bool paid=view.Hate(25,20).Score==45 && view.Hate(25,34).Score==20;
                bool listed=view.Hate(25,20).Active && world[25].Dislikes.Count(x=>x==20)==1;
                bool unaffected=!view.Hate(26,20).Active && !world[26].Dislikes.Contains(20) &&
                    !world[27].Likes.Contains(28) && !world[28].Likes.Contains(27);
                Console.WriteLine($"025 {issue} 25→20 分数 {view.Hate(25,20).Score} 写入 {listed} 无关候补不变 {unaffected}");
                if (!paid || !listed || !unaffected) errors.Add(issue);
                session.PauseAsync().GetAwaiter().GetResult();
            }
            finally
            {
                if (File.Exists(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) &&
                    Digest(File.ReadAllBytes(path))==digest) File.Delete(path);
            }
        }
        StorySession(folder,check,false);
        StorySession(folder,check,true);
        StorySession(folder,check,false,true);
        StorySession(folder,check,true,true);
        StorySession(folder,check,false,true,1998);
        StorySession(folder,check,false,true,1900,true);
        check(errors.Count==0,"025 首帧应用及失败后重读错误 "+string.Join("、",errors));
    }

    // Exercise the same cursor reader used by the live session. Never open a native reader or a real feed.
    private static void VerifyOutcomes(Action<bool,string> check, byte[] data, bool edges)
    {
        var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
        var session=new KarmaSession("",_=>throw new InvalidOperationException(),_=>throw new InvalidOperationException(),
            (_,_,_,_)=>throw new InvalidOperationException());
        var feed=new Feed(100,"fixture.exe",201,"fixture.sqlite3",1,1,"合成归途",Guid.NewGuid(),default);
        var read=typeof(KarmaSession).GetMethod("Homecomings",flags)!;
        var save=typeof(KarmaSession).GetField("_save",flags)!;
        var cursor=typeof(KarmaSession).GetField("_returns",flags)!;
        int count=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        var game=People();
        for(int i=0;i<count;i++)
        {
            int person=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(32+20*i+8));
            int host=data[32+20*i+14];
            game.People[person].Force=host;
            game.People[person].RulerId=host;
        }
        const int start=210*36;
        void Frame(byte[] bytes,int turn=start+1)
        {
            save.SetValue(session,new KarmaSave(1,"fixture",feed.Epoch,201,200,start,"original",2,game));
            var frame=new NativeGameReader.KarmaFrame(new(100,500,200,201,10,20,200),turn,"original",2,game.People,[])
                { Homecomings=bytes };
            var pending=read.Invoke(session,[feed,frame,game]);
            if (read.ReturnType!=typeof(void)) cursor.SetValue(session,pending);
        }
        Frame(new byte[10272],start);
        Frame(data);
        Frame(data);
        check(game.Seen.Count==count, "025 仅成功入仕进入事件，重复回调去重");
        for(int i=0;i<count;i++)
        {
            var row=data.AsSpan(32+20*i,20);
            int person=BinaryPrimitives.ReadUInt16LittleEndian(row[8..]);
            int commander=BinaryPrimitives.ReadUInt16LittleEndian(row[12..]);
            check(game.Hate(person,20).Score==20 && game.Hate(person,34).Score==(commander==34?20:0),
                "025 真实归途记录经会话发给君主与已核主将");
        }
        if (!edges) return;
        check(count==1, "025 单人基准");
        check(game.Pair(1,25).Bond==15 && game.ReturnStories[25] is {Town:27,Origin:21,Patron:1},
            "032 读取旁表和末城、投奔城，重复回调仍只记一次收留");
        foreach(string problem in new[]{"换主","空主","错版","截短","缺末城","同城","无事件号"})
        {
            game=People();
            cursor.SetValue(session,null);
            Frame(new byte[10272],start);
            byte[] sample=data.ToArray();
            if(problem=="换主")
            {
                game.People[1].Status=4;game.People[22].Status=1;game.People[22].RulerId=22;game.People[25].RulerId=22;
            }
            if(problem=="空主")sample[10272]=0;
            if(problem=="错版")sample[12]=3;
            if(problem=="截短")sample=sample[..10272];
            if(problem=="缺末城")sample[39]&=3;
            if(problem=="同城")BinaryPrimitives.WriteUInt32LittleEndian(sample.AsSpan(36),(21u<<26)|(21u<<20)|1);
            if(problem=="无事件号")sample[36]=0;
            Frame(sample);
            check(game.ReturnStories.Count==0 && game.Pair(1,25).Bond==0 && game.Pair(22,25).Bond==0,
                "032 无有效旁表与两城证据不能补记 "+problem);
        }
        foreach(string reason in new[]{"启用前","重置","跳旬","旧日期","未提交","错误头","截断","关闭","转仕"})
        {
            game=People();
            cursor.SetValue(session,null);
            if(reason!="启用前")Frame(new byte[10272],start);
            var sample=data.ToArray();
            if(reason=="重置")sample[8]=1;
            if(reason=="旧日期")sample[48]=209;
            if(reason=="未提交")sample[32]=0;
            if(reason=="错误头")sample[0]^=1;
            if(reason=="截断")sample=sample[..^1];
            if(reason=="关闭")game.Settings.Defeat=false;
            if(reason=="转仕")game.People[25].Force=2;
            Frame(sample,reason=="跳旬"?start+2:start);
            check(!game.Hatreds.Values.Any(h=>h.Score!=0), "025 会话拒绝 "+reason);
        }
    }

    internal static void Diagnostics(Action<bool, string> check, Stream input)
    {
        byte[] ring = new byte[0x10000];
        check(AllianceDiagnostics.Decode(ring,0).Length == 0, "021 空环不产生伪记录");
        void Bad(byte[] data, string message)
        {
            try { AllianceDiagnostics.Decode(data,0); }
            catch (InvalidDataException) { check(true,message); return; }
            throw new InvalidOperationException(message);
        }
        Bad(ring[..^1], "021 诊断截断时应拒读");
        using var reader = new BinaryReader(input);
        int count = reader.ReadInt32();
        bool home=count<0;
        if (home) count=-count;
        check(count is >= 1 and <= 512, "021 真实仿真环数量");
        for (int i = 0; i < count; i++)
        {
            input.ReadExactly(ring);
            if(home)
            {
                byte[] history=new byte[11296];
                input.ReadExactly(history);
                VerifyOutcomes(check,history,i==0);
            }
            uint last = BinaryPrimitives.ReadUInt32LittleEndian(ring.AsSpan(4));
            string[] rows = AllianceDiagnostics.Decode(ring,0);
            check(last > 0 && rows.Length >= Math.Min(last,511u) && rows.All(row => row.Any(c => c is >= '一' and <= '鿿')),
                "021 仿真日志中文内容");
            check(AllianceDiagnostics.Decode(ring,last).Length == 0 &&
                AllianceDiagnostics.Decode(ring,last-1).Last() == rows.Last(), "021 增量读取不重复");
            Console.WriteLine("DIAGNOSTICS " + System.Text.Json.JsonSerializer.Serialize(rows));
            if (i == 0) VerifyArchive(check, ring, rows, last);
        }
        check(input.ReadByte() == -1, "021 诊断样本恰好读完");
        ring[0] ^= 1;
        Bad(ring, "021 头标识错误");
        ring[0] ^= 1;
        ring[8] ^= 4;
        Bad(ring, "021 协议错误");
        ring[8] ^= 4;
        var first = ring.AsSpan(128,128).ToArray();
        for (uint seq = 1; seq <= 514; seq++)
        {
            var record = ring.AsSpan(128+(int)((seq-1)%511)*128,128);
            first.CopyTo(record);
            BinaryPrimitives.WriteUInt32LittleEndian(record,seq);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(ring.AsSpan(4),514);
        check(AllianceDiagnostics.Decode(ring,3).Length == 511 &&
            AllianceDiagnostics.Decode(ring,511).Length == 3, "021 跨环尾的顺序读取");
        ring[384] ^= 1;
        Bad(ring,"021 槽序号未提交，拒绝撕裂读取");
    }

    private static void VerifyArchive(Action<bool, string> check, byte[] ring, string[] rows, uint last)
    {
        var folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures/alliance-play"));
        var path = Path.Combine(folder, ring[8]==3?"败军归途-314159-271828.log":"败者联盟-314159-271828.log");
        check(folder == Environment.GetEnvironmentVariable("KANHAI_TEST_ARCHIVE") &&
            Directory.Exists(folder) && !File.Exists(path), "021 隔离归档仅使用已核对的临时样本位置");
        const string origin = "TE-F01-021";
        var archive = new AllianceDiagnostics();
        string absent = Path.Combine(folder, $"SAN14PK_SC_F01_021_ABSENT_{Guid.NewGuid():N}.exe");
        check(!File.Exists(absent) && archive.ArchiveAsync(absent).GetAwaiter().GetResult() is null && !File.Exists(path),
            "021 未启动指定程序时不绑定其他实例也不写日志");
        check(archive.Append(folder, path, origin, new byte[ring.Length]) == "" && !File.Exists(path),
            "021 无攻城记录不生成文件");
        var first = ring.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(first.AsSpan(4), last - 1);
        check(archive.Append(folder, path, origin, first) == path &&
            File.ReadAllLines(path).Where(x => x.StartsWith('#')).SequenceEqual(rows[..^1]),
            "021 中文归档包含所有已发布记录");
        var before = File.ReadAllBytes(path);
        check(archive.Append(folder, path, origin, first) == path &&
            File.ReadAllBytes(path).AsSpan().SequenceEqual(before), "021 同会话读取不重复");
        var next = new AllianceDiagnostics();
        check(next.Append(folder, path, origin, first) == path && File.ReadAllBytes(path).AsSpan().SequenceEqual(before),
            "021 新会话读取已归档进度不重复");
        bool blocked = false;
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            try { next.Append(folder, path, origin, ring); }
            catch (IOException) { blocked = true; }
        }
        check(blocked && File.ReadAllBytes(path).AsSpan().SequenceEqual(before), "021 文件被独占时追加失败且已写部分不变");
        check(next.Append(folder, path, origin, ring) == path &&
            File.ReadAllLines(path).Where(x => x.StartsWith('#')).SequenceEqual(rows),
            "021 重启解锁后从上次进度只续写一条，无重复无丢失");
        before = File.ReadAllBytes(path);
        try { next.Append(folder, path, origin, first); }
        catch (InvalidDataException)
        {
            check(File.ReadAllBytes(path).AsSpan().SequenceEqual(before), "021 进度倒退拒绝且原日志不变");
            return;
        }
        throw new InvalidOperationException("021 日志不得倒退");
    }

    private static void Verify27(Action<bool, string> check, byte[] original, byte[] backup, byte[] wrong)
    {
        var prior = PatchService.TryMatch(original, backup) ?? throw new InvalidDataException("2.7 当前组合不匹配");
        check(!prior.Alliance && prior.SupportsAlliance, "2.7 当前组合支持且未开启");
        byte[] Build(bool alliance, bool observer) => PatchService.PlanChange(backup, prior.Effects,
            prior.Hook, prior.Yangping, prior.Heart, prior.Policy, prior.Gate, prior.Tooltip, prior.Bindings, observer, alliance);
        var on = Build(true, prior.ObserverSave);
        var edited = PatchService.PlanChange(backup, prior.Effects, prior.Hook, prior.Yangping, prior.Heart,
            prior.Policy, prior.Gate, prior.Tooltip, prior.Bindings, !prior.ObserverSave, true, allianceOptions: HomeCustom);
        var expected = prior with { Alliance = true, ObserverSave = !prior.ObserverSave, AllianceOptions = HomeCustom };
        foreach (var options in new[] { HomeCustom with { StarScore=1 }, HomeCustom with { MaxHops=1 }, HomeCustom with { QuotaPercent=1 }, HomeCustom with { Soldiers=1 }, HomeCustom with { Wounded=1 }, new AllianceOptions() })
        {
            var updated = PatchService.PlanChange(backup, prior.Effects, prior.Hook, prior.Yangping, prior.Heart,
                prior.Policy, prior.Gate, prior.Tooltip, prior.Bindings, !prior.ObserverSave, true, allianceOptions: options);
            check(PatchService.TryMatch(updated, backup) == (expected with { AllianceOptions = options }) &&
                PatchService.TryMatch(updated, backup) != expected, "016 2.7 组合读回及同开关选项变更");
        }
        check(PatchService.TryMatch(edited, backup) == expected &&
            PatchService.TryMatch(Build(true, !prior.ObserverSave), backup) != expected, "2.7 组合记住五参并识别同开关参数冲突");
        check(PatchService.TryMatch(on, backup) == (prior with { Alliance = true }), "2.7 仅切换败者联盟");
        check(PatchService.TryMatch(on, wrong) is null, "2.7 拒绝已漂移的备份");
        var combined = Build(true, !prior.ObserverSave);
        check(PatchService.TryMatch(combined, backup) == (prior with { Alliance = true, ObserverSave = !prior.ObserverSave }),
            "2.7 重建其他设置时保留败者联盟");
        var restored = Build(false, prior.ObserverSave);
        check(restored.AsSpan().SequenceEqual(original), "2.7 原组合完全恢复");
        Console.WriteLine($"COMBINATION 2.7 ON {Digest(on)} OFF {Digest(restored)}");
    }

    private static void Verify28(Action<bool, string> check, byte[] original, byte[] backup, byte[] wrong)
    {
        bool traits = PatchService.CustomTraitsState(original) ?? throw new InvalidDataException("2.8 自建个性无法识别");
        bool gate = GatePatch.Read28(original), tooltip = AbilityTooltipPatch.Read28(original);
        bool observer = ObserverSavePatch.IsApplied28(original);
        var on = PatchService.PlanCombination28(original, traits, gate, tooltip, backup, alliance: true);
        var edited = PatchService.PlanCombination28(on, traits, gate, tooltip, backup, alliance: true, allianceOptions: HomeCustom);
        var optionsState = PatchService.Inspect28(edited);
        foreach (var options in new[] { HomeCustom with { StarScore=1 }, HomeCustom with { MaxHops=1 }, HomeCustom with { QuotaPercent=1 }, HomeCustom with { Soldiers=1 }, HomeCustom with { Wounded=1 }, new AllianceOptions() })
        {
            var updated = PatchService.PlanCombination28(edited, traits, gate, tooltip, backup, alliance:true, allianceOptions: options);
            var otherChanged = PatchService.PlanCombination28(updated,!traits,gate,tooltip,backup,observerSave:!observer);
            check(!PatchService.Matches28(updated, optionsState) && PatchService.Inspect28(updated).AllianceOptions==options &&
                PatchService.Inspect28(otherChanged).AllianceOptions==options, "016 2.8 仅改选项、其他开关组合均不丢值");
            check(PatchService.PlanCombination28(updated,traits,gate,tooltip,backup,alliance:true,allianceOptions:HomeCustom)
                .AsSpan().SequenceEqual(edited), "016 2.8 恢复旧自定义");
        }
        check(optionsState.AllianceOptions == HomeCustom && PatchService.Matches28(edited, optionsState) &&
            !PatchService.Matches28(on, optionsState), "2.8 识别五项和同开关并发漂移");
        var switched = PatchService.PlanCombination28(edited, !traits, gate, tooltip, backup, observerSave: !observer);
        check(AllianceNativePatch.ReadOptions(switched) == HomeCustom &&
            PatchService.PlanCombination28(switched, traits, gate, tooltip, backup, observerSave: observer)
                .AsSpan().SequenceEqual(edited), "2.8 其他开关保存不丢五参");
        check(PatchService.PlanCombination28(edited, traits, gate, tooltip, backup, alliance: false)
            .AsSpan().SequenceEqual(original), "2.8 自定义关闭恢复原组合");
        check(AllianceNativePatch.Inspect(on) == true && ObserverSavePatch.IsApplied28(on) == observer &&
            GatePatch.Read28(on) == gate && AbilityTooltipPatch.Read28(on) == tooltip &&
            PatchService.CustomTraitsState(on) == traits, "2.8 仅切换败者联盟");
        var combined = PatchService.PlanCombination28(on, !traits, gate, tooltip, backup, observerSave: !observer);
        check(AllianceNativePatch.Inspect(combined) == true && ObserverSavePatch.IsApplied28(combined) == !observer &&
            PatchService.CustomTraitsState(combined) == !traits, "2.8 旧入口组合重建时保留败者联盟");
        foreach (byte[]? mismatch in new byte[]?[] { null, wrong, on })
        {
            try { PatchService.PlanCombination28(on, traits, gate, tooltip, mismatch, alliance: false); }
            catch (InvalidDataException ex)
            {
                check(ex.Message.Length > 0, "2.8 拒绝备份缺失、已修改或被替换为启用版");
                continue;
            }
            throw new InvalidOperationException("2.8 接受不可信备份");
        }
        var restored = PatchService.PlanCombination28(combined, traits, gate, tooltip, backup,
            observerSave: observer, alliance: false);
        check(restored.AsSpan().SequenceEqual(original), "2.8 原组合完全恢复");
        Console.WriteLine($"COMBINATION 2.8 ON {Digest(on)} OFF {Digest(restored)}");
        var other = PatchService.Inspect28(wrong);
        var withoutTrust = other with { SupportsAlliance = false };
        check(other.SupportsAlliance && PatchService.Matches28(wrong, withoutTrust) &&
            !PatchService.Matches28(backup, withoutTrust) &&
            !PatchService.Matches28(wrong, withoutTrust with { Alliance = true }),
            "2.8 同布局不可信版本不拦截旧开关，真实内容和已开启状态仍须一致");
        bool old = other.CustomTraits28!.Value;
        var changed = PatchService.PlanCombination28(wrong, !old, other.Gate, other.Tooltip, wrong);
        check(PatchService.CustomTraitsState(changed) == !old && AllianceNativePatch.Inspect(changed) == false &&
            PatchService.PlanCombination28(changed, old, other.Gate, other.Tooltip, wrong).AsSpan().SequenceEqual(wrong),
            "2.8 非白名单同布局允许原自建个性切换及还原");
        var variantOn = PatchService.PlanCombination28(wrong, old, other.Gate, other.Tooltip, wrong,
            alliance: true, allianceOptions: HomeCustom);
        check(AllianceNativePatch.ReadOptions(variantOn) == HomeCustom &&
            PatchService.PlanCombination28(variantOn, old, other.Gate, other.Tooltip, wrong,
                alliance: false).AsSpan().SequenceEqual(wrong),
            "2.8 兼容原件启用后可完整恢复");
    }
}
