using LiKanhaiTools;
using System.Security.Cryptography;
using System.Reflection.PortableExecutable;

internal static class ObserverSaveContracts
{
    internal static void Run(Action<bool, string> check)
    {
        string folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures/observer-save-te"));
        if (!folder.EndsWith(@"\outputs\dev\栗子看海工具\2.0.4\checks\fixtures\observer-save-te",
            StringComparison.OrdinalIgnoreCase)) throw new IOException("Expected fixed isolated folder");
        Directory.CreateDirectory(folder);
        for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked fixture directory");

        byte[] Read(string name, string hash)
        {
            string path = Path.GetFullPath(Path.Combine(folder, name));
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) ||
                File.GetAttributes(Path.GetDirectoryName(path)!).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Linked observer fixture");
            var bytes = File.ReadAllBytes(path);
            check(Convert.ToHexString(SHA256.HashData(bytes)) == hash, "offline input " + name);
            return bytes;
        }
        var original = Read("../gate-launch-te/fixture.dat.siege-backup",
            "1A72E1D0509AD7C5E05A6F1287CCB4A7D0C13F4D2EF2726D8331BEEBF2C0E88B");
        var other = Read("../custom-traits-28-te/first.dat",
            "93BF5FC686B96577157249F310BEB0224058042CCDDFF2C94B1FA6AAB6A36AC9");
        var source = new SettingsSource();
        var draft = new SettingsDraft { Root = folder, Exe = "sandbox.dat" };
        source.Remember(draft);
        var changed = draft with { ObserverSave = true };
        check(!draft.ObserverSave && !source.HasChanges(draft) && source.HasChanges(changed) &&
            !source.OnlyEffectsChanged(changed) && !source.OnlyCombinationChanged(changed), "default and save route");

        string exe = Path.Combine(folder, "sandbox.dat");
        string backup = PatchService.BackupPath(exe);
        string code = Path.Combine(folder, "observer-code.bin");
        string special = exe + ".custom-traits-28-backup";
        string code28 = Path.Combine(folder, "observer-code-28.bin");
        if (new[] { exe, backup, code, special, code28 }.Any(path => File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)))
            throw new IOException("Linked output");
        if (File.Exists(exe) || File.Exists(backup) || File.Exists(special)) throw new IOException("Unexpected sandbox contents");
        PatchService.FeatureState State() => PatchService.InspectFeatures(exe);
        byte[] Current() => File.ReadAllBytes(exe);
        void Save(PatchService.FeatureState s, bool? enabled) =>
            PatchService.Save(exe, s.Hook, s.Yangping, s.Heart, s.Policy, s.Gate, s.Tooltip, s.Effects,
                observerSave: enabled);
        void Reject(string name, Action action)
        {
            var before = Current();
            var prior = File.Exists(backup) ? File.ReadAllBytes(backup) : null;
            var traitBackup = File.Exists(special) ? File.ReadAllBytes(special) : null;
            try { action(); throw new InvalidOperationException("Expected rejection " + name); }
            catch (InvalidDataException) { }
            check(before.AsSpan().SequenceEqual(Current()) &&
                (traitBackup == null ? !File.Exists(special) : traitBackup.AsSpan().SequenceEqual(File.ReadAllBytes(special))) &&
                (prior == null ? !File.Exists(backup) : prior.AsSpan().SequenceEqual(File.ReadAllBytes(backup))), name);
        }

        try
        {
            File.WriteAllBytes(exe, original);
            var clean = State();
            check(clean.SupportsObserverSave && !clean.ObserverSave, "pristine default off");
            Save(clean, true);
            var enabled = Current();
            var on = State();
            check(on.SupportsObserverSave && on.ObserverSave && SettingsContracts.ImageError(exe) == 0 &&
                ObserverSavePatch.IsApplied(enabled) && !enabled.AsSpan().SequenceEqual(original) &&
                original.AsSpan().SequenceEqual(File.ReadAllBytes(backup)), "readback, backup and nonexecuting image");
            Reject("stale settings after external enable", () => PatchService.SaveChecked(exe,
                false, false, false, false, false, false, null, null, observerSave: false, previous: clean));
            using (var pe = new PEReader(new MemoryStream(enabled)))
            {
                var section = pe.PEHeaders.SectionHeaders.Single(s => s.Name == ".pacth");
                int at = section.PointerToRawData + 0x21dbc00 - section.VirtualAddress;
                File.WriteAllBytes(code, enabled.AsSpan(at, 0x400).ToArray());
                var text = pe.PEHeaders.SectionHeaders.Single(s => s.Name == ".text");
                var copy = enabled.ToArray();
                foreach (var (site, size, destination) in new[]
                {
                    (0x7a9b2f, 9, 0x100), (0x2f71d6, 6, 0x180), (0x2e23b2, 5, 0x240),
                    (0x2f7237, 5, 0x280), (0x2e7985, 9, 0x2c0)
                })
                {
                    int offset = text.PointerToRawData + site - text.VirtualAddress;
                    check(copy[offset] == 0xe9 && site + 5 + BitConverter.ToInt32(copy, offset + 1) == 0x21dbc00 + destination,
                        "actual entry reaches simulated observer branch");
                    Array.Copy(original, offset, copy, offset, size);
                }
                check(copy.AsSpan(text.PointerToRawData, text.SizeOfRawData).SequenceEqual(
                    original.AsSpan(text.PointerToRawData, text.SizeOfRawData)), "native slot selector and all other code intact");
            }

            Save(on, false);
            check(!State().ObserverSave && Current().AsSpan().SequenceEqual(original), "byte-exact off");
            PatchService.Save(exe, true, true, false, true, true, true, PersonalityEffects.CustomOfficerSelection);
            var mixed = Current();
            var before = State();
            Save(before, true);
            var after = State();
            check(after.ObserverSave && after.Hook && after.Yangping && after.Policy && after.Gate && after.Tooltip &&
                after.Effects == before.Effects && SettingsContracts.ImageError(exe) == 0, "combined feature readback");
            PatchService.Save(exe, true, false, false, true, true, true);
            check(State().ObserverSave && !State().Yangping, "ordinary save retains observer");
            PatchService.Save(exe, true, true, false, true, true, true, observerSave: false);
            check(Current().AsSpan().SequenceEqual(mixed), "disable preserves other features");

            var input = Read("current.dat", "1F6C4084104EEEE363542AF34A2D71F40B2BC0EE8D275C80B69A937F1839B019");
            File.WriteAllBytes(exe, input);
            var loaded = State();
            check(!loaded.ObserverSave && loaded.SupportsObserverSave, "current settings recognized");
            Save(loaded, true);
            check(State().ObserverSave && SettingsContracts.ImageError(exe) == 0, "current settings enabled");
            Save(State(), false);
            check(Current().AsSpan().SequenceEqual(input), "current settings restored exactly");
            var partial = enabled.ToArray();
            int last = -1;
            for (int i = partial.Length - 1; i >= 0; i--)
                if (partial[i] != original[i]) { last = i; break; }
            partial[last] ^= 1;
            File.WriteAllBytes(exe, partial);
            Reject("partial observer layout", () => Save(on, false));
            File.WriteAllBytes(exe, enabled);
            File.Delete(backup);
            Reject("missing original backup", () => Save(on, false));
            File.WriteAllBytes(backup, other);
            Reject("foreign backup", () => Save(on, false));
            File.Delete(backup);
            var unknown = original.ToArray();
            unknown[PatchService.Offset(unknown, 0x2f7178, 1)] ^= 1;
            File.WriteAllBytes(exe, unknown);
            check(!ObserverSavePatch.Supports(unknown), "unrecognized save caller");
            Reject("unrecognized save flow", () => Save(clean, true));
            var paired = Read("v28-current.dat.custom-traits-28-backup",
                "93BF5FC686B96577157249F310BEB0224058042CCDDFF2C94B1FA6AAB6A36AC9");
            var active = Read("v28-current.dat",
                "97C1E17F6402B6C408A19A23C83871C39301775A367FDA07ABE6DD33A584B2D4");
            check(paired.AsSpan().SequenceEqual(other), "paired 2.8 original matches previous stock fixture");
            foreach (bool start in new[] { false, true })
            {
                var bytes = start ? active : paired;
                File.WriteAllBytes(exe, bytes);
                if (start) File.WriteAllBytes(special, paired);
                var previous = State();
                Check28(previous, start, start, start, false);
                check(ObserverSavePatch.Supports28(bytes), "2.8 compatible inactive layout");
                void Observer(PatchService.FeatureState s, bool value) => PatchService.SaveChecked(exe,
                    s.Hook, s.Yangping, s.Heart, s.Policy, s.Gate, s.Tooltip, s.Effects, null,
                    s.Bindings, s.Bindings, value, s);
                Observer(previous, true);
                var activated = Current();
                Console.WriteLine("2.8 activated " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(activated)));
                var loaded28 = State();
                Check28(loaded28, start, start, start, true);
                check(loaded28.Bindings == previous.Bindings && loaded28.Effects == previous.Effects &&
                    loaded28.NativeEffects == previous.NativeEffects && SameBackup(), "2.8 keeps native effects and backup");
                check(ObserverSavePatch.IsApplied(activated) &&
                    activated.AsSpan(PatchService.Offset(activated, 0x21dbc00, 0x400), 0x400).SequenceEqual(File.ReadAllBytes(code)),
                    "2.8 runs the same observer payload as 2.7");
                if (start) File.WriteAllBytes(code28, activated.AsSpan(PatchService.Offset(activated, 0x21dbc00, 0x400), 0x400).ToArray());
                Reject("2.8 stale state", () => Observer(previous, true));
                Observer(loaded28, false);
                check(bytes.AsSpan().SequenceEqual(Current()) && SameBackup(), "2.8 exact restore via standalone switch");

                var map = start ? GateState.Enabled : GateState.Disabled;
                void Apply(bool traits, bool tip, bool? observer, Action? after = null) =>
                    ApplySettings.ApplyCombination28(folder, exe, State(), map, traits, start, tip, after, observerSave: observer);
                bool injected = false;
                try
                {
                    Apply(!start, !start, true, () =>
                    {
                        Check28(State(), !start, start, !start, true);
                        injected = true;
                        throw new IOException("test rollback");
                    });
                }
                catch (IOException e) when (e.Message == "test rollback") { }
                check(injected && bytes.AsSpan().SequenceEqual(Current()) && SameBackup(), "2.8 atomic rollback");
                Apply(!start, !start, true);
                Check28(State(), !start, start, !start, true);
                Apply(start, start, null);
                Check28(State(), start, start, start, true);
                check(activated.AsSpan().SequenceEqual(Current()), "2.8 changing traits and tooltip keeps observer");
                Apply(start, start, false);
                check(bytes.AsSpan().SequenceEqual(Current()) && SameBackup(), "2.8 restore via combined settings");

                File.WriteAllBytes(exe, activated);
                File.Delete(special);
                Reject("2.8 missing backup", () => Observer(loaded28, false));
                File.WriteAllBytes(special, original);
                Reject("2.8 mismatched backup", () => Observer(loaded28, false));
                File.WriteAllBytes(special, paired);
                foreach (var rva in new[] { 0x7a9b2f, 0x2f71d6, 0x2e23b2, 0x2f7237, 0x2e7985, 0x21dbc00 })
                {
                    var damaged = activated.ToArray();
                    damaged[PatchService.Offset(damaged, rva, 1)] ^= 1;
                    AbilityTooltipPatch.UpdateChecksum(damaged);
                    File.WriteAllBytes(exe, damaged);
                    Reject("2.8 incomplete observer layout", () => Observer(loaded28, false));
                }
                File.Delete(special);
                var occupied = bytes.ToArray();
                occupied[PatchService.Offset(occupied, 0x21dbc00, 1)] ^= 1;
                AbilityTooltipPatch.UpdateChecksum(occupied);
                File.WriteAllBytes(exe, occupied);
                check(!ObserverSavePatch.Supports28(occupied), "2.8 overlapping extension unavailable");
                Reject("2.8 occupied code region", () => Save(previous, true));
                check(!File.Exists(backup) && !File.Exists(special), "2.8 occupied layout creates no backup");
            }

            bool SameBackup() => !File.Exists(backup) && paired.AsSpan().SequenceEqual(File.ReadAllBytes(special));
            void Check28(PatchService.FeatureState state, bool traits, bool gate, bool tooltip, bool observer) =>
                check(state.SupportsObserverSave && state.ObserverSave == observer && state.CustomTraits28 == traits &&
                    state.Gate == gate && state.Tooltip == tooltip && SettingsContracts.ImageError(exe) == 0,
                    $"2.8 observer={observer}, traits={traits}, gate={gate}, tooltip={tooltip}");
        }
        finally
        {
            File.Delete(exe);
            File.Delete(backup);
            File.Delete(special);
        }
    }
}
