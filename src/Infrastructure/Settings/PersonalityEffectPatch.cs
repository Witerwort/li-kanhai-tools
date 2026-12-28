using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Text;

namespace LiKanhaiTools;

[Flags]
internal enum PersonalityEffects
{
    None = 0,
    PercentDamageReduction = 1,
    MoraleOnHit = 2,
    Range = 4,
    TacticDamageReduction = 8,
    ConfusionOnNormalHit = 16,
    CustomOfficerSelection = 32,
    BattleTraits = 64
}

internal static partial class PatchService
{
    // 历史合成模板仍可验证和回退，不作为实际应用的动态映射。
    internal static byte[] ApplyLegacyEffectLayout(byte[] original, EffectBindings bindings, bool officerSelection) =>
        PersonalityEffectPatch.ApplyLegacyLayout(original, bindings, officerSelection);

    internal static byte[] CommitLegacyEffectLayout(byte[] image, EffectLayoutState baseline, EffectBindings requested,
        IEnumerable<EffectReference> references) =>
        PersonalityEffectPatch.ChangeLayout(image, baseline, requested, references, legacy: true);

    internal static byte[] ApplyEffectLayout(byte[] original, EffectBindings bindings, bool officerSelection) =>
        PersonalityEffectPatch.ApplyLayout(original, bindings, officerSelection);

    internal static EffectBindings ReadEffectLayout(byte[] image) => PersonalityEffectPatch.Layout(image);

    internal static byte[] RemoveEffectLayout(byte[] image) => PersonalityEffectPatch.RestoreLayout(image);

    internal sealed record EffectLayoutState(EffectBindings Bindings, PersonalityEffects Flags, bool LegacyBattle);

    internal static EffectLayoutState ReadEffectState(byte[] image) => PersonalityEffectPatch.Identify(image);

    internal static byte[] CommitEffectLayout(byte[] image, EffectLayoutState baseline, EffectBindings requested,
        IEnumerable<EffectReference> references) =>
        PersonalityEffectPatch.ChangeLayout(image, baseline, requested, references);

    private static void RejectPartialEffects(byte[] current)
    {
        PersonalityEffectPatch.Read(current, out bool partial);
        if (partial) throw new InvalidDataException("无法确认个性绑定，已停止修改主程序。");
    }

    internal static FeatureState InspectEffectLayout(byte[] image, string backup)
    {
        var effects = PersonalityEffectPatch.Read(image, out bool partial);
        if (partial)
        {
            try
            {
                var (bindings, flags, _) = ReadEffectState(image);
                if (bindings != SettingsMessages.Bindings(flags))
                {
                    var items = PersonalityEffectDefinitions.All.Where(e => bindings.Id(e.Key) != null)
                        .Select(e => e.Label(bindings.Id(e.Key)!.Value));
                    return new(false, false, false, false, false,
                        $"离线模板：{string.Join("、", items)}。无法确认实际效果，只读。", Effects: flags)
                        { RecognizedLayout = bindings };
                }
            }
            catch (InvalidDataException) { /* 未匹配的混合模板按原有损坏状态处理。 */ }
        }
        return new(false, false, false, false, false, "离线模板，无法核实主程序开关。", Effects: effects)
            { IncompleteEffects = partial };
    }

    private static class PersonalityEffectPatch
    {
        private sealed record Site(int Rva, byte[] Original, byte[] Patched);
        private sealed record Effect(PersonalityEffects Flag, Site[] Sites);

        private const int DescriptionCaveRva = 0x21DD700;
        private const int OfficerSelectionCaveRva = 0x21DDE80;
        private const PersonalityEffects BattleEffects =
            PersonalityEffects.TacticDamageReduction | PersonalityEffects.ConfusionOnNormalHit;
        private static readonly Site DescriptionHook = Hook(0x466F89, "418D47FC8BF5F7DE", DescriptionCaveRva);
        private static readonly Site LegacyBattleDescriptionHook = Hook(0x466F89, "418D47FC8BF5F7DE", 0x21DDC7D);
        private static readonly Site BattleDescriptionHook = Hook(0x466F89, "418D47FC8BF5F7DE", 0x21DDCB1);
        private static readonly Site[] DescriptionComposer =
        [
            Hook(0x46735B, "B9530300004C8BE0", 0x21DD900),
            Hook(0x467495, "B953030000488BF8", 0x21DD93D),
            // For an enabled effect the formatter returns a complete fragment.
            // Copy it with the native "%s" path so an empty localized effect
            // name cannot suppress the next argument in the game's formatter.
            Cave(0x21DD900,
                "0FB697B6000000E86E0000004C8BE0750AB953030000E9489A28FE"
                + "E8309EFAFD488BC84C896424204C8D0D45D50BFF41B800100000498BD6E9DF9A28FE"
                + "0FB697BA000000E831000000488BF8750AB953030000E9459B28FE"
                + "E8F39DFAFD488BC848897C24204C8D0D08D50BFF41B800100000488BD6E9C49B28FE"
                + "83FA28740D83FA59741083FA69741333D2C3F6050BFEFFFF01C3F60503FEFFFF02C3F605FBFDFFFF04C3")
        ];
        private static readonly Site[] LegacyBattleDescriptionComposer = BuildBattleDescriptionComposer(0x21DDCE7);
        private static readonly Site[] BattleDescriptionComposer = BuildBattleDescriptionComposer(0x21DDD31);

        private static Site[] BuildBattleDescriptionComposer(int checkRva)
        {
            Site composer = DescriptionComposer[2];
            byte[] code = (byte[])composer.Patched.Clone();
            foreach (int call in new[] { 0x07, 0x44 })
                BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(call + 1),
                    checkRva - (composer.Rva + call + 5));
            return [DescriptionComposer[0], DescriptionComposer[1], composer with { Patched = code }];
        }

        private static Site BuildLegacyBattleCode()
        {
            // Recognize and remove the earlier 1.2.6 preview payload on upgrade.
            byte[] code = Convert.FromHexString(
                "4183FC1B756A4585F67E65488B4C24384881EC3002000048898C2418020000BA29000000"
                + "E86E00000085C07E3C89842410020000488B8C2418020000BA28000000E85100000085C0"
                + "7413F6054DFCFFFF017505B819000000E81F0000008B842410020000E8130000004881C4"
                + "300200008B44244C458BC6E90CB1F8FD85C07E16B9640000003BC10F4FC1490FAFC633D2"
                + "48F7F1442BF0C3534883EC308BDA4C8D4424704533C9C744242000000000E82D6206FE8B"
                + "449C704883C4305BC34C8D15CD8AF8FD4C399424980000000F859A0000004585E40F8E91"
                + "000000807E10020F84870000004881EC3002000089842410020000498BCFE8F54511FE85"
                + "C0745F4C3BFE745A6641837F16007452488BCEBA2A000000E87EFFFFFF85C07E4183F864"
                + "7D0B8BC8E817C21CFE85C07431498BCF488BD64533C041B90C00000048C7442420000000"
                + "00488B058CCC70FF4889442428C744243000000000E8E2DF0DFE8B8424100200004881C4"
                + "30020000448BED85C07505E968CFF8FDE970CFF8FD4183FF29740B4183FF2A741CE972FA"
                + "FFFFF60509FBFFFF0874F2E8B49AFAFD4C8D0DDD000000EB15F605F2FAFFFF1074DBE89D"
                + "9AFAFD4C8D0D460100004533D2B96400000085ED440F4FD5443BD1440F4FD1488BC84489"
                + "5424208BF5488BD741B800100000E90F9328FE83FA29740A83FA2A740DE984FCFFFFF605"
                + "A1FAFFFF08C3F60599FAFFFF10C3");
            return BuildBattleCode(code, "遭普攻时 %d％ 概率使攻击者混乱（基础 3 日）");
        }

        private static Site BuildBattleCode()
        {
            // Assembled from PersonalityBattleEffects.asm for the supported executable layout.
            byte[] code = Convert.FromHexString(
                "4183FC1B756A4585F67E65488B4C24384881EC3002000048898C2418020000BA29000000"
                + "E86E00000085C07E3C89842410020000488B8C2418020000BA28000000E85100000085C0"
                + "7413F6054DFCFFFF017505B819000000E81F0000008B842410020000E8130000004881C4"
                + "300200008B44244C458BC6E90CB1F8FD85C07E16B9640000003BC10F4FC1490FAFC633D2"
                + "48F7F1442BF0C3534883EC308BDA4C8D4424704533C9C744242000000000E82D6206FE8B"
                + "449C704883C4305BC34C8D15CD8AF8FD4C399424980000000F85B30000004585E40F8EAA"
                + "000000807E10020F84A00000004881EC3002000089842410020000498BCFE8F54511FE85"
                + "C074784C3BFE74736641837F1600746B488BCEBA2A000000E87EFFFFFF85C07E5AE87400"
                + "000085D2745185C0744DC1E2028994241802000083F8647D0B8BC8E800C21CFE85C07433"
                + "498BCF488BD64533C0448B8C241802000048C744242000000000488B0573CC70FF488944"
                + "2428C744243000000000E8C9DF0DFE8B8424100200004881C430020000448BED85C07505"
                + "E94FCFF8FDE957CFF8FD33D285C07E12B90A000000F7F1B9640000003BC10F47C1C333C0"
                + "C34183FF29740B4183FF2A741CE93EFAFFFFF605D5FAFFFF0874F2E8809AFAFD4C8D0DA9"
                + "000000EB2BF605BEFAFFFF1074DBE8699AFAFD4C8BD88BC5E8A5FFFFFF4C8D0D08010000"
                + "448BD0498BC389542428EB154533D2B96400000085ED440F4FD5443BD1440F4FD1488BC8"
                + "44895424208BF5488BD741B800100000E9C59228FE83FA29740A83FA2A740DE93AFCFFFF"
                + "F60557FAFFFF08C3F6054FFAFFFF10C3");
            return BuildBattleCode(code, "遭普攻时 %d％ 概率使攻击者混乱（基础 %d 日）");
        }

        private static Site BuildBattleCode(byte[] code, string confusionText)
        {
            var payload = new byte[0x380];
            code.CopyTo(payload, 0);
            Encoding.Unicode.GetBytes("所受战法伤害减少 %d％").CopyTo(payload, 0x280);
            Encoding.Unicode.GetBytes(confusionText).CopyTo(payload, 0x300);
            return new Site(0x21DDB00, new byte[payload.Length], payload);
        }

        private static readonly Site LegacyBattleHandlers = BuildLegacyBattleCode();
        private static readonly Site BattleHandlers = BuildBattleCode();

        private static Site DescriptionCave(PersonalityEffects flags)
        {
            // The game shares this single-effect formatter between the list and
            // officer tooltip. R15D holds the effect ID and EBP holds its value.
            // Use the original formatting call and epilogue for the result.
            var code = Convert.FromHexString(
                "4183FF2874194183FF59742A4183FF697460" // Dispatch 040, 089, 105.
                + "418D47FC8BF5F7DEE9729828FE" // Replay replaced instructions and resume for stock effects.
                + "F605780000000174EAE823A0FAFD4C8D0D6C000000EB51" // 040 template.
                + "F605610000000274D3E80CA0FAFD85ED7C21488BC88BC533D241BA6400000041F7F2" // 089 divide by 100.
                + "89542420894424284C8D0D79000000EB254C8D0D10010000EB15" // Pass remainder and quotient.
                + "F60525000000047497E8D09FFAFD4C8D0DB9000000" // 105 template.
                + "488BC8896C24208BF5488BD741B800100000E9589828FE"); // Resume at the native formatting call.
            var payload = new byte[448];
            code.CopyTo(payload, 0);
            payload[158] = (byte)flags;
            Encoding.Unicode.GetBytes("所受伤害减少 %d％").CopyTo(payload, 160);
            Encoding.Unicode.GetBytes("普攻命中时 %d％ 概率使目标士气减少 %d 点").CopyTo(payload, 224);
            Encoding.Unicode.GetBytes("射程增加 %d 格").CopyTo(payload, 320);
            Encoding.Unicode.GetBytes("普攻削士气，数值 %d").CopyTo(payload, 384);
            return new Site(DescriptionCaveRva, new byte[payload.Length], payload);
        }

        // Relocate the 2.8 handlers into unused executable space in 2.7.
        // Distinct destinations also keep the stock 2.8 hooks recognizable.
        private static readonly Effect[] Effects =
        [
            new(PersonalityEffects.CustomOfficerSelection,
            [
                Hook(0x1F6594, "41807F4A000F849D000000", OfficerSelectionCaveRva),
                OfficerSelectionCave()
            ]),
            new(PersonalityEffects.PercentDamageReduction,
            [
                Hook(0x15C45C, "418B06C1E80290", 0x21DD540),
                Cave(0x21DD540, "418B0E0FAFC199B964000000F7F9E910EFF7FD")
            ]),
            new(PersonalityEffects.TacticDamageReduction,
            [
                Hook(0x168C81, "8B44244C458BC6", 0x21DDB00)
            ]),
            new(PersonalityEffects.ConfusionOnNormalHit,
            [
                Hook(0x16ABD9, "448BED85C0750D", 0x21DDBBD)
            ]),
            new(PersonalityEffects.MoraleOnHit,
            [
                Hook(0x16ABD1, "488BCEE8E75B0A00", 0x21DD400),
                Cave(0x21DD400, "4881EC400200004C89A42420020000807E1A000F84EC000000807E10020F84E2000000"
                    + "4C89F9E8C54D11FE85C0741A4C89BC24300200004C89F9E8519FE8FD4889842438020000EB28"
                    + "4C89E9E89F4D11FE85C00F84AC0000004C89AC24300200004C89E9E857D602FE4889842438020000"
                    + "488B8C24300200004C8D44244031D24531C9C744242000000000E8506906FE8B8424A4010000"
                    + "31D2B964000000F7F1898424280200008994242C02000085C074538B94242C02000089D1E880C91CFE"
                    + "85C07441488D4C24304889F2E84F31F8FD8B942428020000F7DA4C8B8424380200004589F1"
                    + "44897424204889F1E88EBC06FE488D4C24308B942428020000F7DAE8FB9A15FE4C8BA42420020000"
                    + "4881C4400200004889F1E8A43203FEE9B8D6F8FD")
            ]),
            new(PersonalityEffects.Range,
            [
                Hook(0x1D76C, "BF01000000B90200000085C00F45F9", 0x21DD630),
                Hook(0x15E96D, "85C00F95C3FFC3EB33", 0x21DD650),
                Hook(0x15E994, "85C00F95C3FFC3EB0C", 0x21DD668),
                Hook(0x160FB6, "33DB85C00F95C3FFC3895DE7", 0x21DD680),
                Cave(0x21DD600, "4881EC18020000C7442420000000004C8D442430BA690000004531C9E8BF6706FE"
                    + "8B8424D40100004881C418020000C3BF01000000B90200000085C00F45F9488B4C2460"
                    + "E8B7FFFFFF01C7E92B01E4FD85C00F95C3FFC3488B4C2450E89FFFFFFF01C3E94113F8FD"
                    + "85C00F95C3FFC3488B4C2450E887FFFFFF01C3E92913F8FD31DB85C00F95C3FFC3498BCC"
                    + "E86FFFFFFF01C3895DE7E92739F8FD")
            ])
        ];

        private static Site OfficerSelectionCave()
        {
            const int include = 0x1F659F;
            const int exclude = 0x1F663C;
            // This branch is reached only for source conditions 21/22 with a
            // valid new officer. The native ID getter takes the trait in RSI.
            var code = Convert.FromHexString("488BCEE8000000002D0001000083F8630F860000000041807F4A000F8400000000");
            BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(4), 0x20B2F0 - (OfficerSelectionCaveRva + 8));
            BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(18), include - (OfficerSelectionCaveRva + 22));
            BinaryPrimitives.WriteInt32LittleEndian(code.AsSpan(29), exclude - (OfficerSelectionCaveRva + 33));
            byte[] payload = [.. code, .. Jump(OfficerSelectionCaveRva + code.Length, include)];
            return Cave(OfficerSelectionCaveRva, Convert.ToHexString(payload));
        }

        private static Site Hook(int rva, string originalHex, int destination)
        {
            var original = Convert.FromHexString(originalHex);
            var patched = new byte[original.Length];
            Array.Fill(patched, (byte)0x90);
            Jump(rva, destination).CopyTo(patched, 0);
            return new Site(rva, original, patched);
        }

        private static Site Cave(int rva, string payloadHex)
        {
            var payload = Convert.FromHexString(payloadHex);
            return new Site(rva, new byte[payload.Length], payload);
        }

        // 主程序已有的入口归原程序所有。未选中的模板不写入，也不在解除时清零这些位置。
        private static readonly (PersonalityEffects Flag, Site Entry)[] BuiltIn =
        [
            (PersonalityEffects.PercentDamageReduction, Hook(0x15C45C, "418B06C1E80290", 0x21E1000)),
            (PersonalityEffects.MoraleOnHit, Hook(0x16ABD1, "488BCEE8E75B0A00", 0x21DF000)),
            (PersonalityEffects.Range, Hook(0x1D76C, "BF01000000B90200000085C00F45F9", 0x21B98CA)),
            (PersonalityEffects.Range, Hook(0x15E96D, "85C00F95C3FFC3EB33", 0x21B98EA)),
            (PersonalityEffects.Range, Hook(0x15E994, "85C00F95C3FFC3EB0C", 0x21B9902)),
            (PersonalityEffects.Range, Hook(0x160FB6, "33DB85C00F95C3FFC3895DE7", 0x21B991A))
        ];

        internal static PersonalityEffects Native(byte[] image)
        {
            var result = PersonalityEffects.None;
            foreach (var group in BuiltIn.GroupBy(row => row.Flag))
                if (group.All(row => Matches(image, row.Entry))) result |= group.Key;
            return result;
        }

        public static bool Supports(byte[] original)
        {
            try
            {
                using var pe = new PEReader(new MemoryStream(original, writable: false));
                var headers = pe.PEHeaders;
                if (headers.CoffHeader.Machine != Machine.Amd64 || headers.PEHeader?.Magic != PEMagic.PE32Plus) return false;
                var empty = Compose(EffectBindings.Empty, PersonalityEffects.None);
                foreach (var site in empty.Sites)
                {
                    int index = headers.GetContainingSectionIndex(site.Rva);
                    if (index < 0 || !headers.SectionHeaders[index].SectionCharacteristics.HasFlag(SectionCharacteristics.MemExecute))
                        return false;
                }
                return empty.MatchesAll(original);
            }
            catch (Exception error) when (error is BadImageFormatException or IOException or InvalidDataException
                or ArgumentException or OverflowException)
            {
                return false;
            }
        }

        public static PersonalityEffects Read(byte[] image, out bool partial)
        {
            partial = false;
            if (HasMapping(image))
            {
                try { return ReadMapping(image).Flags; }
                catch (InvalidDataException) { partial = true; return PersonalityEffects.None; }
            }
            var result = PersonalityEffects.None;
            foreach (var effect in Effects)
            {
                try
                {
                    var matches = effect.Sites.Select(site => Matches(image, AdaptSite(image, site))).ToArray();
                    if (matches.All(match => match))
                        result |= effect.Flag;
                    else if (matches.Any(match => match))
                        partial = true;
                }
                catch (InvalidDataException)
                {
                    // Unrelated executable layouts may not contain these RVAs.
                }
            }
            CheckFormatting(image, result, ref partial);
            return result;
        }

        public static bool UsesLegacy(byte[] image, PersonalityEffects flags) =>
            (flags & BattleEffects) != 0 && Matches(image, LegacyBattleDescriptionHook);

        private static void CheckFormatting(byte[] image, PersonalityEffects result, ref bool partial)
        {
            try
            {
                var formattedEffects = result & ~PersonalityEffects.CustomOfficerSelection;
                bool hasBattleEffects = (formattedEffects & BattleEffects) != 0;
                bool legacyBattle = Matches(image, LegacyBattleDescriptionHook);
                bool battleFormatterInstalled = legacyBattle || Matches(image, BattleDescriptionHook);
                bool battleCodeInstalled = Matches(image, legacyBattle ? LegacyBattleHandlers : AdaptSite(image, BattleHandlers));
                partial |= hasBattleEffects != battleFormatterInstalled || hasBattleEffects != battleCodeInstalled;
                bool hasFormatter = Matches(image, DescriptionHook) || battleFormatterInstalled;
                if (hasFormatter)
                {
                    var text = DescriptionCave(formattedEffects);
                    partial |= formattedEffects == PersonalityEffects.None
                        || !Bytes(image, text.Rva, text.Patched.Length).SequenceEqual(text.Patched);
                }
                var composer = ComposerFor(hasBattleEffects, legacyBattle);
                int composerSites = composer.Count(site => Matches(image, site));
                partial |= (composerSites != 0 || hasBattleEffects) && (!hasFormatter || composerSites != composer.Length);
            }
            catch (InvalidDataException)
            {
                partial |= result != PersonalityEffects.None;
            }
        }

        private static Site[] ComposerFor(bool battle, bool legacyBattle) =>
            battle ? legacyBattle ? LegacyBattleDescriptionComposer : BattleDescriptionComposer : DescriptionComposer;

        private static bool Matches(byte[] image, Site site) =>
            Bytes(image, site.Rva, site.Patched.Length).SequenceEqual(site.Patched);

        public static byte[] Apply(byte[] image, PersonalityEffects flags) => Rewrite(image, flags, enable: true);

        public static byte[] Remove(byte[] image, PersonalityEffects flags) =>
            HasMapping(image) ? RestoreLayout(image) : Rewrite(image, flags, enable: false);

        private static byte[] Rewrite(byte[] image, PersonalityEffects flags, bool enable)
        {
            if (flags == PersonalityEffects.None) return image;
            var patched = (byte[])image.Clone();
            RewriteEffects(flags, RewriteSite);
            // Older builds wrote only the battle handlers. They remain valid inputs.
            var formattedEffects = flags & ~PersonalityEffects.CustomOfficerSelection;
            if (formattedEffects == PersonalityEffects.None) return patched;
            bool battle = (formattedEffects & BattleEffects) != 0;
            bool legacyBattle = battle && !enable && Matches(image, LegacyBattleDescriptionHook);
            var formatter = battle ? legacyBattle ? LegacyBattleDescriptionHook : BattleDescriptionHook : DescriptionHook;
            if (enable || Matches(image, formatter))
            {
                RewriteSite(formatter);
                RewriteSite(DescriptionCave(formattedEffects));
            }
            var composer = ComposerFor(battle, legacyBattle);
            if (enable || Matches(image, composer[0]))
            {
                foreach (var site in composer) RewriteSite(site);
            }
            if (battle) RewriteSite(legacyBattle ? LegacyBattleHandlers : BattleHandlers);
            return patched;

            void RewriteSite(Site site)
            {
                site = AdaptSite(image, site);
                var expected = enable ? site.Original : site.Patched;
                if (!Bytes(image, site.Rva, expected.Length).SequenceEqual(expected))
                    throw new InvalidDataException($"个性效果补丁位置 0x{site.Rva:X} 与预期字节不符。");
                Write(patched, site.Rva, enable ? site.Patched : site.Original);
            }
        }

        private static Site AdaptSite(byte[] image, Site site)
        {
            if (site.Patched == site.Original) return site;
            if (site.Rva == BattleHandlers.Rva && Matches(image, BuiltIn[0].Entry))
            {
                // 内置 040 始终按百分比结算。跳过旧版固定 25 的回退，不把 040 记成工具绑定。
                var body = site.Patched.ToArray();
                ReplaceOperand(body, "F6054DFCFFFF017505B819000000", 7, 0xEB);
                return site with { Patched = body };
            }
            if (site.Rva == OfficerSelectionCaveRva && IsCustomTraits28Image(image))
            {
                // 扩展固定个性的编号 256–258 不能视作新武将的自建个性。
                var body = site.Patched.ToArray();
                body[9] = 3;
                body[15] = 96;
                return site with { Patched = body };
            }
            return site;
        }

        private static Template AdaptTemplate(byte[] image, Template template) =>
            template with { Sites = template.Sites.Select(site => AdaptSite(image, site)).ToArray() };

        // 仅核对自有模板覆盖的区域，包含未启用行为的原始字节。
        private sealed record Template(EffectBindings Bindings, PersonalityEffects Flags, bool LegacyBattle, Site[] Sites)
        {
            public bool MatchesAll(byte[] image)
            {
                var native = Native(image);
                if (Conflicts(native, Bindings)) return false;
                foreach (var site in Sites)
                    if (!Matches(image, site) && !(site.Patched == site.Original &&
                        BuiltIn.Any(row => row.Entry.Rva == site.Rva && native.HasFlag(row.Flag)))) return false;
                return true;
            }
        }

        internal static bool Conflicts(PersonalityEffects native, EffectBindings requested)
        {
            var reserved = SettingsMessages.Bindings(native);
            return requested.Definitions.Any(item => requested.Id(item.Key) is byte id &&
                (reserved.Id(item.Key) != null || reserved.Get(id) != null));
        }

        private static IEnumerable<(EffectBindings Bindings, PersonalityEffects Flags)> Layouts()
        {
            for (int bits = 0; bits < 64; bits++)
            {
                var flags = (PersonalityEffects)bits;
                var original = SettingsMessages.Bindings(flags);
                foreach (var variant in Variants(original)) yield return (variant, flags);
            }
        }

        private static IEnumerable<EffectBindings> Variants(EffectBindings original)
        {
            yield return original;
            // 041/042 占用互斥。先枚举可腾出 041 的布局，再独立判断值表行为。
            if (original.Get(41) == PersonalityEffectKey.TacticDamageReduction && original.Get(42) == null)
            {
                var tactic = original.Change(41, 42, PersonalityEffectKey.TacticDamageReduction, original, EffectBindings.Offline);
                yield return tactic;
                foreach (var pair in ValueVariants(tactic)) yield return pair;
            }
            if (original.Get(41) != null) yield break;
            if (original.Get(42) == PersonalityEffectKey.ConfusionOnNormalHit)
                yield return original.Change(42, 41, PersonalityEffectKey.ConfusionOnNormalHit, original, EffectBindings.Offline);
            foreach (var pair in ValueVariants(original)) yield return pair;
        }

        private static IEnumerable<EffectBindings> ValueVariants(EffectBindings layout)
        {
            foreach (var key in new[] { PersonalityEffectKey.MoraleOnHit, PersonalityEffectKey.Range })
                if (layout.Id(key) is byte from)
                    yield return layout.Change(from, 41, key, layout, EffectBindings.Offline);
        }

        private static Template Compose(EffectBindings bindings, PersonalityEffects flags, bool legacy = false)
        {
            var selected = new List<Site>();
            foreach (var item in Effects)
                foreach (var site in item.Sites)
                    selected.Add(flags.HasFlag(item.Flag) ? site : OriginalSite(site));
            var enabled = flags & ~PersonalityEffects.CustomOfficerSelection;
            bool battle = (enabled & BattleEffects) != 0;
            var hook = battle ? legacy ? LegacyBattleDescriptionHook : BattleDescriptionHook : DescriptionHook;
            selected.Add(enabled == 0 ? OriginalSite(hook) : hook);
            var formatter = DescriptionCave(enabled);
            selected.Add(enabled == 0 ? OriginalSite(formatter) : formatter);
            foreach (var site in ComposerFor(battle, legacy))
                selected.Add(enabled == 0 ? OriginalSite(site) : site);
            selected.Add(battle ? legacy ? LegacyBattleHandlers : BattleHandlers : OriginalSite(BattleHandlers));
            return new(bindings, flags, legacy, selected.Select(site => Remap(site, bindings)).ToArray());
        }

        private static Site OriginalSite(Site site) => site with { Patched = site.Original };

        private static Site Remap(Site site, EffectBindings bindings)
        {
            var assigned = bindings.Definition(41);
            bool valueMoved = assigned?.Key is PersonalityEffectKey.Range or PersonalityEffectKey.MoraleOnHit;
            bool swap = bindings.Get(42) == PersonalityEffectKey.TacticDamageReduction ||
                assigned?.Key == PersonalityEffectKey.ConfusionOnNormalHit;
            byte spare = valueMoved ? PersonalityEffectDefinitions.DefaultId(assigned!.Key) : (byte)41;
            if (site.Rva == BattleHandlers.Rva && (bindings.Id(PersonalityEffectKey.TacticDamageReduction) != null ||
                bindings.Id(PersonalityEffectKey.ConfusionOnNormalHit) != null) && (swap || valueMoved))
                return swap ? BattleVariant(site, 42, spare) : BattleVariant(site, spare, 42);
            return valueMoved ? ValueVariant(site, spare, 41) : site;
        }

        private static void ReplaceOperand(byte[] body, string pattern, int offset, byte value)
        {
            byte[] expected = Convert.FromHexString(pattern);
            int at = body.AsSpan().IndexOf(expected);
            if (at < 0 || body.AsSpan(at + 1).IndexOf(expected) >= 0)
                throw new InvalidDataException("模板编号位置缺失或不唯一。");
            body[at + offset] = value;
        }

        private static Site BattleVariant(Site site, byte tactic, byte confusion)
        {
            // 同步索引、格式化和两处说明共用的启用判断，未选中的行为不激活。
            var body = site.Patched.ToArray();
            ReplaceOperand(body, "BA29000000E86E", 1, tactic);
            ReplaceOperand(body, "BA2A000000E87E", 1, confusion);
            ReplaceOperand(body, "4183FF29740B", 3, tactic);
            ReplaceOperand(body, "4183FF2A741C", 3, confusion);
            ReplaceOperand(body, "83FA29740A", 2, tactic);
            ReplaceOperand(body, "83FA2A740D", 2, confusion);
            return site with { Patched = body };
        }

        private static Site ValueVariant(Site site, byte source, byte target)
        {
            var body = site.Patched.ToArray();
            if (site.Rva == DescriptionCaveRva)
                ReplaceOperand(body, $"4183FF{source:X2}74", 3, target);
            else if (site.Rva == DescriptionComposer[2].Rva)
                ReplaceOperand(body, $"83FA{source:X2}74", 2, target);
            else if (source == 89 && site.Rva == 0x21DD400)
                ChangeValueIndex(body, 0x40, source, target);
            else if (source == 105 && site.Rva == 0x21DD600)
            {
                ReplaceOperand(body, "BA690000004531C9", 1, target);
                ChangeValueIndex(body, 0x30, source, target);
            }
            else return site;
            return site with { Patched = body };
        }

        // 自有模板把结果表首址交给原生填充函数；只验证索引关系，不推断真实运行时能填充新号。
        private static void ChangeValueIndex(byte[] body, byte start, byte source, byte target)
        {
            byte[] origin = [0x4C, 0x8D, 0x44, 0x24, start];
            byte[] load = [0x8B, 0x84, 0x24, 0, 0, 0, 0];
            BinaryPrimitives.WriteInt32LittleEndian(load.AsSpan(3), start + source * sizeof(int));
            int table = body.AsSpan().IndexOf(origin), index = body.AsSpan().IndexOf(load);
            if (table < 0 || index <= table || body.AsSpan(index + 1).IndexOf(load) >= 0)
                throw new InvalidDataException("效果值表与原索引不匹配。");
            BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(index + 3), start + target * sizeof(int));
        }

        // 仅占用已有说明模板的末 16 字节。元数据只用于重建，整份模板逐字节相等才接受。
        private const int MappingRva = DescriptionCaveRva + 432;
        private const int PercentHook = 0x15C44A;
        private const int PercentCave = 0x21DD560;
        private const int CombinedCave = 0x21DDA00;

        internal static bool HasMapping(byte[] image)
        {
            if (BattleTraitPatch.Detected(image)) return true;
            try
            {
                return !Blank(image, MappingRva, 16) && (Matches(image, DescriptionHook) ||
                    Matches(image, BattleDescriptionHook) || Bytes(image, MappingRva, 4).AsSpan().SequenceEqual("KHE1"u8));
            }
            catch (InvalidDataException) { return false; }
        }

        private static Template ReadMapping(byte[] image)
        {
            if (BattleTraitPatch.Detected(image))
            {
                var core = BattleTraitPatch.Remove(image, out var slots);
                var original = Recognize(core);
                var full = original.Bindings;
                for (int i = 0; i < slots.Length; i++)
                    if (slots[i] != 0)
                        full = full.Change(null, slots[i], PersonalityEffectKey.Reflect + i, full, EffectBindings.Approved);
                if (Conflicts(Native(core), full) || full == original.Bindings)
                    throw new InvalidDataException("战斗个性与原有编号冲突或映射为空。");
                return original with { Bindings = full, Flags = original.Flags | PersonalityEffects.BattleTraits };
            }
            byte[] record = Bytes(image, MappingRva, 16);
            if (!record.AsSpan(0, 4).SequenceEqual("KHE1"u8))
                throw new InvalidDataException("个性效果映射标记损坏。");
            var bindings = EffectBindings.Empty;
            for (int i = 1; i <= 5; i++)
                if (record[i + 4] != 0)
                    bindings = bindings.Change(null, record[i + 4], (PersonalityEffectKey)i, bindings, EffectBindings.Approved);
            var flags = (PersonalityEffects)record[4];
            if (SettingsMessages.Flags(bindings, flags.HasFlag(PersonalityEffects.CustomOfficerSelection)) != flags ||
                bindings == SettingsMessages.Bindings(flags))
                throw new InvalidDataException("个性效果映射和启用项不一致。");
            var layout = AdaptTemplate(image, Dynamic(bindings, flags));
            if (!layout.MatchesAll(image)) throw new InvalidDataException("个性效果映射与执行模板不一致。");
            return layout;
        }

        public static byte[] ApplyLayout(byte[] original, EffectBindings bindings, bool officer)
        {
            var flags = SettingsMessages.Flags(bindings, officer);
            if (flags.HasFlag(PersonalityEffects.BattleTraits))
            {
                if (Conflicts(Native(original), bindings))
                    throw new InvalidDataException("战斗个性与游戏内置编号冲突。");
                var core = bindings;
                var slots = new byte[10];
                for (int i = 0; i < slots.Length; i++)
                    if (bindings.Id(PersonalityEffectKey.Reflect + i) is byte slot)
                    {
                        slots[i] = slot;
                        core = core.Without(slot);
                    }
                var output = BattleTraitPatch.Install(ApplyLayout(original, core, officer), slots);
                if (ReadMapping(output).Bindings != bindings)
                    throw new InvalidDataException("战斗个性效果回读不一致。");
                return output;
            }
            return Install(original, bindings == SettingsMessages.Bindings(flags)
                ? Compose(bindings, flags) : Dynamic(bindings, flags));
        }

        private static Template Dynamic(EffectBindings bindings, PersonalityEffects flags)
        {
            var sites = Compose(SettingsMessages.Bindings(flags), flags).Sites.ToList();
            // 未启用的说明分支使用表外哨兵，避免抢占别的行为已复用的原号。
            byte Slot(PersonalityEffectKey key) => bindings.Id(key) ?? 127;
            byte percent = Slot(PersonalityEffectKey.PercentDamageReduction);
            byte morale = Slot(PersonalityEffectKey.MoraleOnHit);
            byte range = Slot(PersonalityEffectKey.Range);
            bool moved = percent is not (127 or 40);
            bool combined = moved && flags.HasFlag(PersonalityEffects.TacticDamageReduction);
            for (int i = 0; i < sites.Count; i++)
            {
                Site site = sites[i];
                if (site.Rva == DescriptionCaveRva || site.Rva == DescriptionComposer[2].Rva)
                {
                    var body = site.Patched.ToArray();
                    bool description = site.Rva == DescriptionCaveRva;
                    void Dispatch(byte source, byte target)
                    {
                        var pattern = Convert.FromHexString((description ? "4183FF" : "83FA") + $"{source:X2}74");
                        int at = site.Patched.AsSpan().IndexOf(pattern);
                        if (at < 0 || site.Patched.AsSpan(at + 1).IndexOf(pattern) >= 0)
                            throw new InvalidDataException("个性说明模板分派位置不唯一。");
                        body[at + pattern.Length - 2] = target;
                    }
                    Dispatch(40, percent);
                    Dispatch(89, morale);
                    Dispatch(105, range);
                    if (description)
                    {
                        var record = body.AsSpan(432, 16);
                        "KHE1"u8.CopyTo(record);
                        record[4] = (byte)flags;
                        for (int j = 1; j <= 5; j++) record[j + 4] = bindings.Id((PersonalityEffectKey)j) ?? 0;
                    }
                    sites[i] = site with { Patched = body };
                }
                else if (site.Rva == BattleHandlers.Rva && (flags & BattleEffects) != 0)
                {
                    var battle = BattleVariant(site, Slot(PersonalityEffectKey.TacticDamageReduction),
                        Slot(PersonalityEffectKey.ConfusionOnNormalHit));
                    if (combined)
                    {
                        // 原生040非零继续按25%，再执行独立百分比及原战法减伤。
                        battle.Patched[0x50] = 0;
                        Jump(site.Rva + 0x5D, CombinedCave).CopyTo(battle.Patched, 0x5D);
                    }
                    sites[i] = battle;
                }
                else if (site.Rva == 0x21DD400 && morale != 127) sites[i] = ValueVariant(site, 89, morale);
                else if (site.Rva == 0x21DD600 && range != 127) sites[i] = ValueVariant(site, 105, range);
                else if (moved && site.Rva is 0x15C45C or 0x21DD540) sites[i] = OriginalSite(site);
            }
            var hook = Hook(PercentHook, "418B80A0000000", PercentCave);
            sites.Add(moved ? hook : OriginalSite(hook));
            sites.Add(PercentHandler(moved ? percent : null));
            sites.Add(CombinedHandler(combined ? percent : null));
            return new(bindings, flags, false, sites.ToArray());
        }

        private static void Call(List<byte> code, int start, int target)
        {
            byte[] call = Jump(start + code.Count, target);
            call[0] = 0xE8;
            code.AddRange(call);
        }

        private static Site PercentHandler(byte? slot)
        {
            var body = new byte[0xA0];
            if (slot is byte id)
            {
                // 沿用原调用帧。先结算040的旧四分之一，再用相同对象、独立编号重新聚合。
                var code = new List<byte>(Convert.FromHexString(
                    "418B80A000000085C07409418B06C1E802412906" +
                    "897C2420448BCF4C8D442430" + $"BA{id:X2}000000498BCD"));
                Call(code, PercentCave, 0x243DE0);
                code.AddRange([0x8B, 0x84, 0x24]);
                code.AddRange(BitConverter.GetBytes(0x30 + 4 * id));
                // 百分比限制在 0..100，乘法用 64 位，除法向下取整。
                code.AddRange(Convert.FromHexString("31D285C00F4EC2B9640000003BC10F4FC1418B16480FAFC24831D248F7F14129064881C400030000"));
                code.AddRange(Jump(PercentCave + code.Count, 0x15C466));
                code.CopyTo(body);
            }
            return new(PercentCave, new byte[body.Length], body);
        }

        private static Site CombinedHandler(byte? slot)
        {
            var body = new byte[0x40];
            if (slot is byte id)
            {
                var code = new List<byte>(Convert.FromHexString($"488B8C2418020000BA{id:X2}000000"));
                Call(code, CombinedCave, BattleHandlers.Rva + 0x97);
                Call(code, CombinedCave, BattleHandlers.Rva + 0x7C);
                code.AddRange(Convert.FromHexString("8B842410020000"));
                code.AddRange(Jump(CombinedCave + code.Count, BattleHandlers.Rva + 0x64));
                code.CopyTo(body);
            }
            return new(CombinedCave, new byte[body.Length], body);
        }

        public static byte[] ApplyLegacyLayout(byte[] original, EffectBindings bindings, bool officer)
        {
            var candidates = Layouts().Where(pair => pair.Bindings == bindings &&
                pair.Flags.HasFlag(PersonalityEffects.CustomOfficerSelection) == officer).ToArray();
            if (candidates.Length != 1) throw new InvalidDataException("未核对该组合的离线模板。");
            return Install(original, Compose(bindings, candidates[0].Flags));
        }

        private static byte[] Install(byte[] original, Template layout)
        {
            layout = AdaptTemplate(original, layout);
            if (Conflicts(Native(original), layout.Bindings))
                throw new InvalidDataException("所选效果或编号已被主程序内置效果占用。");
            var result = original.ToArray();
            foreach (var site in layout.Sites)
            {
                if (site.Patched == site.Original) continue;
                if (!Matches(original, OriginalSite(site))) throw new InvalidDataException("模板原始状态不符。");
                Write(result, site.Rva, site.Patched);
            }
            if (!layout.MatchesAll(result)) throw new InvalidDataException("模板合成复核不符。");
            return result;
        }

        private static Template Recognize(byte[] image)
        {
            if (HasMapping(image)) return ReadMapping(image);
            Template? match = null;
            bool legacy = Matches(image, LegacyBattleDescriptionHook);
            foreach (var (bindings, flags) in Layouts())
            {
                if (legacy && ((flags & BattleEffects) == 0 || bindings != SettingsMessages.Bindings(flags))) continue;
                var candidate = AdaptTemplate(image, Compose(bindings, flags, legacy));
                if (!candidate.MatchesAll(image)) continue;
                if (match != null) throw new InvalidDataException("多种布局匹配，无法确认效果。");
                match = candidate;
            }
            return match ?? throw new InvalidDataException("没有完整匹配的效果布局。");
        }

        public static EffectLayoutState Identify(byte[] image)
        {
            var layout = Recognize(image);
            return new(layout.Bindings, layout.Flags, layout.LegacyBattle);
        }

        public static EffectBindings Layout(byte[] image) => Recognize(image).Bindings;

        public static byte[] ChangeLayout(byte[] image, EffectLayoutState baseline, EffectBindings requested,
            IEnumerable<EffectReference> references, bool legacy = false)
        {
            var previous = Identify(image);
            if (previous != baseline) throw new InvalidDataException("当前布局已变化，请重新读取。");
            requested.CheckTransition(baseline.Bindings, references, legacy);
            if (requested == baseline.Bindings &&
                (legacy || !previous.Flags.HasFlag(PersonalityEffects.BattleTraits) || !BattleTraitPatch.NeedsText(image)))
                return image.ToArray();
            var original = RestoreLayout(image);
            bool officer = previous.Flags.HasFlag(PersonalityEffects.CustomOfficerSelection);
            var output = legacy ? ApplyLegacyLayout(original, requested, officer) : ApplyLayout(original, requested, officer);
            var actual = Recognize(output);
            if (actual.LegacyBattle || actual.Bindings != requested ||
                ((actual.Flags ^ previous.Flags) & PersonalityEffects.CustomOfficerSelection) != 0)
                throw new InvalidDataException("完整布局回读失败，原始输入保持不变。");
            return output;
        }

        public static byte[] RestoreLayout(byte[] image)
        {
            var template = Recognize(image);
            var restored = template.Flags.HasFlag(PersonalityEffects.BattleTraits)
                ? BattleTraitPatch.Remove(image, out _) : image.ToArray();
            foreach (var site in template.Sites)
                if (site.Patched != site.Original) Write(restored, site.Rva, site.Original);
            return restored;
        }

        private static void RewriteEffects(PersonalityEffects flags, Action<Site> rewriteSite)
        {
            foreach (var effect in Effects)
            {
                if ((flags & effect.Flag) == 0) continue;
                foreach (var site in effect.Sites)
                {
                    rewriteSite(site);
                }
            }
        }
    }
}
