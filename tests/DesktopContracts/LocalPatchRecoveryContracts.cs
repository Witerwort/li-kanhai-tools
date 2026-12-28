using LiKanhaiTools;
using System.Security.Cryptography;

internal static class LocalPatchRecoveryContracts
{
    internal static void Run(string executable27, string executable28, string checks, Action<bool, string> check)
    {
        var original27 = File.ReadAllBytes(executable27);
        var original28 = File.ReadAllBytes(executable28);
        string path = Path.Combine(Path.GetFullPath(checks), "local-patch-recovery-contract.exe");
        string backup = PatchService.BackupPath(path);
        string traitsBackup = path + ".custom-traits-28-backup";
        for (DirectoryInfo? parent = new(Path.GetDirectoryName(path)!); parent != null; parent = parent.Parent)
            if (!parent.Exists || (parent.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"测试目录不可用 {parent.FullName}");
        if (File.Exists(path) || File.Exists(backup) || File.Exists(traitsBackup))
            throw new IOException("测试文件已存在，请核对归属后回收");

        try
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                stream.Write(original27);
            ChangeLauncher(path, 0x2999D1, [0x90, 0x90, 0x90, 0x90, 0x90, 0x90],
                0x32AE1D, [0x90, 0x90]);
            check(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) ==
                "793CBEF5B7C9E7F533870FA784EA29FCCCB9C39282AC042B76C2B403D39FB887",
                "从实际 DBE44D9B 严格复原历史两处启动器修改");
            check(!File.Exists(backup), "V2.7 无备份时从已有补丁图像开始");
            CheckCycle(path, "V2.7 无备份", check);
            CheckRollback(path, check);
            check(!File.Exists(backup), "V2.7 局部恢复不创建整份备份");

            string actualBackup = PatchService.BackupPath(executable27);
            if (File.Exists(actualBackup))
            {
                File.Copy(actualBackup, backup, false);
                var stale = File.ReadAllBytes(backup);
                ChangeLauncher(path, 0x2999D1, [0x90, 0x90, 0x90, 0x90, 0x90, 0x90], 0x32AE1D, [0x90, 0x90]);
                CheckCycle(path, "V2.7 陈旧备份", check);
                check(stale.AsSpan().SequenceEqual(File.ReadAllBytes(backup)), "旧备份完全保留");
                File.Delete(backup);
            }
            else
                check(false, "V2.7 需要可只读访问的旧备份");
            File.WriteAllBytes(path, original28);
            CheckCycle(path, "V2.8 无备份", check);
            CheckTraits28(path, original28, check);
            CheckAllFeatures(path, original27, executable28, check);
            check(!File.Exists(backup), "V2.8 局部恢复不创建整份备份");
        }
        finally
        {
            File.Delete(path);
            if (File.Exists(backup))
                File.Delete(backup);
            if (File.Exists(traitsBackup))
                File.Delete(traitsBackup);
        }

        check(original27.AsSpan().SequenceEqual(File.ReadAllBytes(executable27)), "V2.7 正式输入原字节");
        check(original28.AsSpan().SequenceEqual(File.ReadAllBytes(executable28)), "V2.8 正式输入原字节");
    }

    private static void ChangeLauncher(string path, int first, byte[] a, int second, byte[] b)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write);
        stream.Position = first;
        stream.Write(a);
        stream.Position = second;
        stream.Write(b);
    }

    private static void CheckCycle(string path, string label, Action<bool, string> check)
    {
        var before = PatchService.InspectFeatures(path);
        var beforeBytes = File.ReadAllBytes(path);
        var exactExpected = before.LegionNeedsMigration
            ? PatchService.PlanLegionOnly(beforeBytes, before.CustomTraits28.HasValue, before.Legion)
            : beforeBytes;
        check(before.SupportsObserverSave && before.SupportsLegionObservation,
            $"{label} 实际管理两种独立开关");
        var next = before.Legion with { Observe = !before.Legion.Observe };
        Save(path, before, next, !before.ObserverSave);
        check(SettingsContracts.ImageError(path) == 0, $"{label} 开关变化后 Windows 可映射主程序");
        var changed = PatchService.InspectFeatures(path);
        check(changed.Legion == next && changed.ObserverSave != before.ObserverSave,
            $"{label} 配置从实际磁盘回读");
        check(changed.Bindings == before.Bindings && changed.Effects == before.Effects &&
            changed.Alliance == before.Alliance && changed.AllianceOptions == before.AllianceOptions &&
            changed.CustomTraits28 == before.CustomTraits28 && changed.Gate == before.Gate &&
            changed.Tooltip == before.Tooltip, $"{label} 个性、败军、关隘与提示状态保留");

        bool version28 = before.CustomTraits28.HasValue;
        if (!version28)
        {
            byte[] afterApply = File.ReadAllBytes(path);
            check(afterApply.AsSpan(0x2999D1, 6).SequenceEqual(beforeBytes.AsSpan(0x2999D1, 6)) &&
                afterApply.AsSpan(0x32AE1D, 2).SequenceEqual(beforeBytes.AsSpan(0x32AE1D, 2)),
                $"{label} 首次保存保留已有启动器修改");
            ChangeLauncher(path, 0x2999D1, [0x0F, 0x8F, 0xD7, 0x1A, 0x00, 0x00], 0x32AE1D, [0x74, 0x0C]);
        }
        changed = PatchService.InspectFeatures(path);
        Save(path, changed, before.Legion, before.ObserverSave);
        if (!version28)
        {
            byte[] roundtrip = File.ReadAllBytes(path);
            check(roundtrip.AsSpan(0x2999D1, 6).SequenceEqual(new byte[] { 0x0F, 0x8F, 0xD7, 0x1A, 0, 0 }) &&
                roundtrip.AsSpan(0x32AE1D, 2).SequenceEqual(new byte[] { 0x74, 0x0C }),
                $"{label} 安装补丁后再次改动的启动器字节被保留");
            beforeBytes.AsSpan(0x2999D1, 6).CopyTo(roundtrip.AsSpan(0x2999D1));
            beforeBytes.AsSpan(0x32AE1D, 2).CopyTo(roundtrip.AsSpan(0x32AE1D));
            var expectedCore = LegionNativePatch.StripForVersion(beforeBytes, false);
            var restoredCore = LegionNativePatch.StripForVersion(roundtrip, false);
            check(expectedCore.AsSpan().SequenceEqual(restoredCore),
                $"{label} 剥离可升级军团载荷后其余字节逐字一致");
            check(exactExpected.AsSpan().SequenceEqual(roundtrip), $"{label} 按已验签现版载荷精确恢复");
        }
        else
            check(exactExpected.AsSpan().SequenceEqual(File.ReadAllBytes(path)), $"{label} 开关往返逐字一致");
    }

    private static void CheckTraits28(string path, byte[] original, Action<bool, string> check)
    {
        int[] categoryWindows = [0x1E52B7, 0x1F8195];
        int[] sharedWindows = [0x1F6975, 0x1F6B09, 0x203C01];
        byte[][] sharedOff = [[0x90, 0x90], [0x66, 0x90], [0x90, 0x90, 0x90, 0x90]];
        foreach (byte category in new byte[] { 2, 5 })
        {
            var active = (byte[])original.Clone();
            foreach (int offset in categoryWindows)
                active[offset + 6] = category;
            check(PatchService.CustomTraitsState(active) == true, $"V2.8 类别{category}原布局识别");
            var inactive = PatchService.PlanCustomTraits28(active, true, false);
            foreach (int offset in categoryWindows)
            {
                byte[] expected = category == 2
                    ? [0x66, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90]
                    : [0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90];
                check(inactive.AsSpan(offset, 7).SequenceEqual(expected) &&
                    inactive.AsSpan(offset + 7, 4).SequenceEqual(active.AsSpan(offset + 7, 4)),
                    $"类别{category}关闭后不吞掉既有 test/jne 偏移{offset:X}");
            }
            check(PatchService.PlanCustomTraits28(inactive, false, true).AsSpan().SequenceEqual(active),
                $"V2.8 类别{category}无整份备份精确往返");

            var legacy = (byte[])inactive.Clone();
            foreach (int offset in categoryWindows)
            {
                legacy.AsSpan(offset, 6).Fill(0x90);
                legacy[offset + 6] = 0x03;
            }
            check(PatchService.CustomTraitsState(legacy) == false,
                $"类别{category}历史关闭图可识别");
            Reject(() => PatchService.PlanCustomTraits28(legacy, false, true), check,
                $"类别{category}历史关闭图缺少类别证据拒绝开启");
            var repaired = PatchService.PlanCustomTraits28(legacy, false, false);
            check(categoryWindows.All(offset => repaired.AsSpan(offset, 7)
                    .SequenceEqual(Convert.FromHexString("0F1F8000000000"))),
                $"类别{category}历史关闭图升级为七字节安全指令且保留类别未知");
            Reject(() => PatchService.PlanCustomTraits28(repaired, false, true), check,
                "修复历史指令不会猜测未知类别");
            Reject(() => PatchService.PlanCustomTraits28(legacy, false, true, active), check,
                $"类别{category}名义同源备份也不能替当前文件选择类别");

            var orphan = (byte[])active.Clone();
            orphan[^1] ^= 1;
            string backup = path + ".custom-traits-28-backup";
            File.WriteAllBytes(path, legacy);
            using (var stream = new FileStream(backup, FileMode.CreateNew, FileAccess.Write))
                stream.Write(orphan);
            try
            {
                check(PatchService.CustomTraitsState(orphan) == true, $"类别{category}过时备份具有合法布局");
                Reject(() => PatchService.SaveCustomTraits28(path, false, true), check,
                    $"类别{category}合法但未配对备份不能开启旧未知类别");
                check(legacy.AsSpan().SequenceEqual(File.ReadAllBytes(path)) &&
                    orphan.AsSpan().SequenceEqual(File.ReadAllBytes(backup)),
                    "拒绝历史未知类别后源文件与备份逐字保持");
            }
            finally
            {
                File.Delete(backup);
            }

            for (int index = 0; index < sharedWindows.Length; index++)
            {
                int offset = sharedWindows[index];
                check(inactive.AsSpan(offset, sharedOff[index].Length).SequenceEqual(sharedOff[index]),
                    $"V2.8 共享窗{offset:X}完整关闭形态");
                var mixed = (byte[])active.Clone();
                sharedOff[index].CopyTo(mixed, offset);
                var before = SHA256.HashData(mixed);
                Reject(() => PatchService.PlanCustomTraits28(mixed, true, false), check,
                    $"V2.8 共享窗{offset:X}独立被写时冲突拒绝");
                check(before.AsSpan().SequenceEqual(SHA256.HashData(mixed)),
                    $"共享窗{offset:X}拒绝后原缓冲保持");
            }
        }
    }

    private static void Reject(Action operation, Action<bool, string> check, string label)
    {
        try
        {
            operation();
            check(false, label);
        }
        catch (InvalidDataException)
        {
            check(true, label);
        }
    }

    private static void CheckAllFeatures(string path, byte[] actual27, string executable28, Action<bool, string> check)
    {
        var core27 = PatchService.RecoverLocalBase27(LegionNativePatch.StripForVersion(actual27, false));
        foreach (int offset in new[] { 0x2999D1, 0x32AE1D })
            core27.AsSpan(offset, offset == 0x2999D1 ? 6 : 2).Fill(0x90);
        var legacy28 = File.ReadAllBytes(executable28 + ".custom-traits-28-backup");
        check(Convert.ToHexString(SHA256.HashData(legacy28)) ==
            "93BF5FC686B96577157249F310BEB0224058042CCDDFF2C94B1FA6AAB6A36AC9",
            "V2.8 原始关隘关闭的已知历史夹具");
        var core28 = (byte[])legacy28.Clone();
        foreach (int offset in new[] { 0x1E52B7, 0x1F8195 })
            core28.AsSpan(offset, 7).Fill(0x90);

        var all = new LegionSettings(Enabled: true, KeepSaveHistory: true, Observe: true);
        RunMatrix(core27, false, PersonalityEffects.MoraleOnHit | PersonalityEffects.Range, all);
        RunMatrix(core28, true, PersonalityEffects.TacticDamageReduction, all);

        void RunMatrix(byte[] clean, bool v28, PersonalityEffects effects, LegionSettings gameplay)
        {
            string version = v28 ? "V2.8" : "V2.7";
            File.WriteAllBytes(path, clean);
            var off = PatchService.InspectFeatures(path);
            check(off.Gate == false && off.Tooltip == false && off.Alliance == false && off.ObserverSave == false &&
                off.Legion == new LegionSettings() && off.Effects == PersonalityEffects.None &&
                off.CustomTraits28 == (v28 ? false : null), $"{version} 无补丁矩阵前像");
            var effectBindings = SettingsMessages.Bindings(effects);
            (string Label, PatchService.FeatureState Target)[] shared =
            [
                ("关隘", off with { Gate = true }),
                ("战法提示", off with { Tooltip = true }),
                ("个性效果", off with { Effects = effects, DynamicBindings = effectBindings }),
                ("败军归途", off with { Alliance = true }),
                ("自动操控存档", off with { ObserverSave = true }),
                ("军团存档兼容", off with { Legion = new LegionSettings(KeepSaveHistory: true) }),
                ("军团观测", off with { Legion = new LegionSettings(Observe: true) }),
                ("军团玩法", off with { Legion = new LegionSettings(Enabled: true, KeepSaveHistory: true) }),
            ];
            (string Label, PatchService.FeatureState Target)[] specific = v28
                ? [("自建个性", off with { CustomTraits28 = true })]
                : [("战绩监控", off with { Hook = true }), ("梓潼", off with { Yangping = true }),
                    ("随机内心", off with { Heart = true }), ("施政", off with { Policy = true })];
            var enabled = off with
            {
                Hook = !v28, Yangping = !v28, Heart = !v28, Policy = !v28, CustomTraits28 = v28 ? true : null,
                Gate = true, Tooltip = true, Alliance = true, ObserverSave = true, Legion = gameplay,
                Effects = effects, DynamicBindings = effectBindings
            };
            foreach (var (label, target) in shared.Concat(specific).Append(("全开", enabled)))
            {
                Apply(off, target);
                var read = PatchService.InspectFeatures(path);
                check(read.Hook == target.Hook && read.Yangping == target.Yangping && read.Heart == target.Heart &&
                    read.Policy == target.Policy && read.Gate == target.Gate && read.Tooltip == target.Tooltip &&
                    read.Effects == target.Effects && read.ObserverSave == target.ObserverSave &&
                    read.Alliance == target.Alliance && read.Legion == target.Legion.Canonical() &&
                    read.CustomTraits28 == target.CustomTraits28, $"{version} 单开和组合 {label}回读");
                check(SettingsContracts.ImageError(path) == 0, $"{version} {label}可被Windows映射");
                Apply(read, off);
                check(clean.AsSpan().SequenceEqual(File.ReadAllBytes(path)), $"{version} {label}关闭逐字恢复");
                check(!File.Exists(PatchService.BackupPath(path)) &&
                    !File.Exists(path + ".custom-traits-28-backup"), $"{version} {label}没有产生整份备份");
            }

            void Apply(PatchService.FeatureState expected, PatchService.FeatureState target)
            {
                bool? alliance = target.Alliance == expected.Alliance ? null : target.Alliance;
                if (v28)
                {
                    PatchService.SaveCombination28(path, expected, target.CustomTraits28!.Value, target.Gate,
                        target.Tooltip, bindings: target.Bindings, effects: target.Effects,
                        observerSave: target.ObserverSave, alliance: alliance, allianceOptions: target.AllianceOptions,
                        legion: target.Legion);
                }
                else
                    PatchService.SaveChecked(path, target.Hook, target.Yangping, target.Heart, target.Policy,
                        target.Gate, target.Tooltip, target.Effects, null, target.Bindings, previous: expected,
                        observerSave: target.ObserverSave, alliance: alliance, allianceOptions: target.AllianceOptions,
                        legion: target.Legion);
            }
        }
    }

    private static void CheckRollback(string path, Action<bool, string> check)
    {
        var previous = PatchService.InspectFeatures(path);
        var original = File.ReadAllBytes(path);
        var next = previous.Legion with { Observe = !previous.Legion.Observe };
        bool sawTarget = false;
        try
        {
            Save(path, previous, next, previous.ObserverSave, (_, _, target, restore) => () =>
            {
                sawTarget = target.AsSpan().SequenceEqual(File.ReadAllBytes(path));
                restore();
                throw new TestCommitException();
            });
            check(false, "事务应报告模拟的协作组件失败");
        }
        catch (TestCommitException)
        {
            check(sawTarget && original.AsSpan().SequenceEqual(File.ReadAllBytes(path)),
                "调用真实事务恢复，完整前像逐字回滚且无需备份");
        }

        bool wroteLauncher = false;
        try
        {
            Save(path, previous, next, previous.ObserverSave, (_, _, _, _) =>
            {
                ChangeLauncher(path, 0x2999D1, [0x90, 0x90, 0x90, 0x90, 0x90, 0x90],
                    0x32AE1D, [0x90, 0x90]);
                wroteLauncher = true;
                return () => throw new InvalidOperationException("竞争时不得提交");
            });
            check(false, "准备提交时外部修改必须使原事务退出");
        }
        catch (IOException)
        {
            original.AsSpan(0x2999D1, 6).Fill(0x90);
            original.AsSpan(0x32AE1D, 2).Fill(0x90);
            check(wroteLauncher && original.AsSpan().SequenceEqual(File.ReadAllBytes(path)),
                "提交前竞争只保留外部启动器改动");
        }
    }

    private sealed class TestCommitException : Exception { }

    private static void Save(string path, PatchService.FeatureState state, LegionSettings legion, bool observer,
        Func<byte[], byte[], byte[], Action, Action>? prepare = null) =>
        PatchService.SaveChecked(path, state.Hook, state.Yangping, state.Heart, state.Policy, state.Gate,
            state.Tooltip, state.Effects, prepare, state.Bindings, previous: state, observerSave: observer,
            alliance: null, allianceOptions: state.AllianceOptions, legion: legion);
}
