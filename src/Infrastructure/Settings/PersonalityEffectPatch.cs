using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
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
    CustomOfficerSelection = 32
}

internal static partial class PatchService
{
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

        public static bool Supports(byte[] original)
        {
            string hash = Convert.ToHexString(SHA256.HashData(original));
            return hash is
                "10F089B74C2BD0FF95CDFAD564360556F5C3626E564C944E1D47A7D67E8270C8" or
                "1A72E1D0509AD7C5E05A6F1287CCB4A7D0C13F4D2EF2726D8331BEEBF2C0E88B" or
                "52AAEA5381BE6F611FBFAEB2636D630AFAE2CDDC0B0D03BCBA38CAEE5ADACB93";
        }

        public static PersonalityEffects Read(byte[] image, out bool partial)
        {
            partial = false;
            var result = PersonalityEffects.None;
            foreach (var effect in Effects)
            {
                try
                {
                    var matches = effect.Sites.Select(site =>
                        Bytes(image, site.Rva, site.Patched.Length).SequenceEqual(site.Patched)).ToArray();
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

        private static void CheckFormatting(byte[] image, PersonalityEffects result, ref bool partial)
        {
            try
            {
                var formattedEffects = result & ~PersonalityEffects.CustomOfficerSelection;
                bool hasBattleEffects = (formattedEffects & BattleEffects) != 0;
                bool legacyBattle = Matches(image, LegacyBattleDescriptionHook);
                bool battleFormatterInstalled = legacyBattle || Matches(image, BattleDescriptionHook);
                bool battleCodeInstalled = Matches(image, legacyBattle ? LegacyBattleHandlers : BattleHandlers);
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

        public static byte[] Remove(byte[] image, PersonalityEffects flags) => Rewrite(image, flags, enable: false);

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
                var expected = enable ? site.Original : site.Patched;
                if (!Bytes(image, site.Rva, expected.Length).SequenceEqual(expected))
                    throw new InvalidDataException($"个性效果补丁位置 0x{site.Rva:X} 与预期字节不符。");
                Write(patched, site.Rva, enable ? site.Patched : site.Original);
            }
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
