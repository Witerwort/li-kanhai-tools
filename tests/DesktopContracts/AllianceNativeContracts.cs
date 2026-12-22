using System.Buffers.Binary;
using System.Security.Cryptography;
using LiKanhaiTools;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records.Engine;
using Feed = LiKanhaiTools.Native.Records.Capture.RecordCaptureHost.LiveFeed;

internal static class AllianceNativeContracts
{
    internal static void Run(Action<bool, string> check)
    {
        check(!AllianceNativePatch.IsSettlement([]), "020 未识别程序不支持两阶段结算");
        Options(check);
        HomeSettings(check);
        KarmaHomecoming(check);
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

    internal static void VerifyImages(Action<bool, string> check, Stream input)
    {
        const string on = "7018056F507D6CBB598911BED4DAF54F7DEE9E7F4A47D6EF5AC5DBFA8B5430E2";
        const string off = "DEA8A1565856983A2D9E01D1BE319FD472B89A12FFC94A41B9FA0F894F4934A6";
        byte[] sample = new byte[28623872];
        input.ReadExactly(sample);
        if (Digest(sample) is on or off or "DB9E95BD2FD97F874EFD5CFCB1BA4C2D0345BEFA020124E11F7677D63EBCEAD0") Verify(check,input,"2.7",sample.Length,off,sample);
        else
        {
            int prefix = sample.Length;
            Array.Resize(ref sample, 28624384);
            input.ReadExactly(sample.AsSpan(prefix));
            Verify(check,input,"2.7",sample.Length,"C9185ED1E92D8D96FF4DFAB37BA5809DB5D5C44E5B395F931AE5A3EDA1B4C8CA",sample);
        }
        Verify(check, input, "2.8", 28628480, "6892A9FE3DDF8AB4777D13D20527A83046FCF5FE5FECB8864EFF52D5A9C997E6");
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
        check(!AllianceNativePatch.Trusted(wrongBackup, v28), version + " 一字节漂移拒绝");
        VerifySettlement(check, version, original, backup);
        VerifyHomecoming(check, version, original, backup);
        if (sample != null && Digest(sample) == "DB9E95BD2FD97F874EFD5CFCB1BA4C2D0345BEFA020124E11F7677D63EBCEAD0")
            VerifyCurrent27(check, sample, original, backup);
        if (v28) Verify28(check, original, backup, wrongBackup);
        else Verify27(check, original, backup, wrongBackup);
        check(Digest(backup) == backupHash, version + " 备份保留原样");
        check(Digest(original) == expected && enabledHash == Digest(enabled), version + " 两份输入均未改动");
        Console.WriteLine($"ALLIANCE {version} {Digest(enabled.AsSpan(area, span))} {enabledHash}");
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
        Console.WriteLine($"MIGRATION 2.7 SETTLED {before} HOMECOMING {Digest(updated)} OFF {Digest(closed)}");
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
        const int area = 0x1B24E00, size = 0x4000;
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
                AllianceNativePatch.IsHomecoming(migrated) &&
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
            check(AllianceNativePatch.IsHomecoming(active) && !AllianceNativePatch.IsSettlement(active) &&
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
                check(active[offset]==off[offset] && target>=0x21BA000 && target<0x21BDF80,version+" 026 调用位置 "+rva.ToString("X"));
                off.AsSpan(offset,5).CopyTo(trial.AsSpan(offset));
            }
            trial.AsSpan(area,size).Clear();
            check(trial.AsSpan().SequenceEqual(off),version+" 026 原生修改仅限批准区域");
            if (Console.IsOutputRedirected && Environment.GetEnvironmentVariable("KANHAI_TEST_HOMECOMING")=="1")
            {
                var entries = sites.SelectMany(rva=>active.AsSpan(rva-0xA00,5).ToArray()).ToArray();
                Console.WriteLine($"HOMECOMING {version} {name} {Digest(active)} {Convert.ToBase64String(entries)} {Convert.ToBase64String(active, area, size)}");
            }
            if (name!="standard") continue;
            foreach (int offset in sites.Select(rva=>rva-0xA00).Concat(new[]{area,area+0x3F80,area+size-1,area+size,
                area+0xE000,area+0x11000,area+0x20FFF}))
            {
                active[offset]^=1;
                Reject(check,active,version+" 026 改动入口、设置、仇恨区或诊断区拒绝");
                active[offset]^=1;
            }
            BinaryPrimitives.WriteInt32LittleEndian(active.AsSpan(area+0x3F88),101);
            SHA256.HashData(active.AsSpan(area,0x3F94)).CopyTo(active,area+0x3F94);
            Reject(check,active,version+" 026 摘要重算仍拒绝超额比例");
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

    internal static void ChangeSession(Action<bool,string> check)
    {
        var folder=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../fixtures/alliance-play"));
        check(Directory.Exists(folder) && Environment.GetEnvironmentVariable("TMP")==folder &&
            !File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint), "025 仅操作已登记的隔离目录");
        var errors=new List<string>();
        foreach (string issue in new[]{"成功","锁定失败","校验失败","写入失败",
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
                    Update(g=>g.Settings.Defeat=!restart);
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
                    Update(g=>g.Settings.Defeat=true);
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
        check(count is >= 1 and <= 256, "021 真实仿真环数量");
        for (int i = 0; i < count; i++)
        {
            input.ReadExactly(ring);
            if(home)
            {
                byte[] history=new byte[10272];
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
        try { PatchService.PlanCombination28(wrong, old, other.Gate, other.Tooltip, wrong, alliance: true); }
        catch (InvalidDataException e)
        {
            check(e.Message.Length > 0, "2.8 非白名单同布局禁止开启败者联盟");
            return;
        }
        throw new InvalidOperationException("2.8 未经核对的同布局软件可开启败者联盟");
    }
}
