using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools;

internal sealed class LiveSession(bool allowWithoutBattle = false) : ILiveSession<NativeGameReader>
{
    public Task<T> ReadAsync<T>(int processId, Func<NativeGameReader, T> read) =>
        RunAsync(processId, false, read);

    public Task<T> WriteAsync<T>(int processId, Func<NativeGameReader, T> write) =>
        RunAsync(processId, true, write);

    private static Task<T> RunAsync<T>(int processId, bool writable, Func<NativeGameReader, T> operation) =>
        Task.Run(() =>
        {
            using var reader = new NativeGameReader(processId, writable);
            return operation(reader);
        });

    public Task<T> ForGameAsync<T>(string preferredExe, bool writable, Func<NativeGameReader, T> apply) =>
        Task.Run(() =>
        {
            var target = GameProcessDiscovery.SelectSingle(GameProcessDiscovery.FindCandidates(preferredExe), preferredExe)
                ?? throw new InvalidOperationException("请先启动游戏并载入要修改的存档。");
            using var game = new NativeGameReader(target.ProcessId, writable, allowWithoutBattle);
            if (!string.IsNullOrWhiteSpace(preferredExe) &&
                !string.Equals(Path.GetFullPath(preferredExe), game.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请在「游戏主程序」页选择正在运行的游戏主程序。");
            return apply(game);
        });
}

internal static class LiveResources
{
    internal static IReadOnlyDictionary<NativeGameReader.LiveField, string>? Heart(
        NativeGameReader.LiveOfficerSnapshot officer, string executable)
    {
        var values = NativeGameReader.GetMissingLiveHeart(officer, executable);
        return values is null ? null : NativeGameReader.LiveFields
            .Where(field => field.Min == 1 && field.Group == "关系与内心")
            .ToDictionary(field => field, field => (values[(field.Offset - 0x1A2) / 2] / 10 + 3).ToString());
    }

    internal static (TChoice[] Personalities, TChoice[] Tactics, TChoice[] Policies, IReadOnlyDictionary<int, TStyle> Styles) Read<TChoice, TStyle>(
        string shared, Func<int, string, TChoice> choice, Func<byte[], TChoice[]> readPolicies,
        Func<byte, TStyle> style, TStyle customStyle)
    {
        var source = new RosterSource(() => shared);
        var traits = new List<TChoice>();
        var styles = new Dictionary<int, TStyle>();
        TChoice[] tactics = [];
        TChoice[] policies = [];
        try
        {
            var fixedFile = new RosterDocument(source.Shared, RosterKind.FixedPersonality, requireExisting: true);
            policies = readPolicies(fixedFile.Data);
            foreach (var row in fixedFile.Entries().Where(row => row.Id > 0 && row.Name.Length > 0))
            {
                var kind = style(fixedFile.Data[row.Offset + QuhaiPersonalityEditor.PersonalityCodec.DataOffset + 10]);
                traits.Add(choice(row.Id, row.Name));
                styles.Add(row.Id, kind);
            }
            var path = Path.Combine(source.Profile("editpersonalitySC.s14"), "editpersonalitySC.s14");
            var custom = new RosterDocument(path, RosterKind.CustomPersonality, fixedFile.FixedPersonalityCount, requireExisting: true);
            foreach (var row in custom.Entries().Where(row => row.Name.Length > 0))
            {
                traits.Add(choice(row.Id, row.Name));
                styles.Add(row.Id, customStyle);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { }
        try
        {
            tactics = TacticDataService.Load(source.Shared).Slots.Where(row => row.Id > 0 && !row.IsPlaceholder && row.Name.Length > 0)
                .Select(row => choice(row.Id, row.Name)).ToArray();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { }
        return (traits.ToArray(), tactics, policies, styles);
    }
}
