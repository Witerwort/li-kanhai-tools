using LiKanhaiTools.Native.Records.Interaction;

namespace LiKanhaiTools;

internal static class RecordPages
{
    public static IReadOnlyList<string> Queries => RecordPageNames.Queries;
    public static IReadOnlyList<string> Battles => RecordPageNames.Battles;

    private static RecordChange? Change(bool battle, string page) => (battle, page) switch
    {
        (false, RecordPageNames.BattleDetails) or (true, "攻城") => RecordChange.Events,
        (false, RecordPageNames.CityHarm) or (true, "攻城伤害") => RecordChange.Damage,
        _ => null
    };

    public static bool CanDelete(bool battle, string page) => Change(battle, page).HasValue;

    public static RecordMutation? Deletion(bool battle, string page, object? tag) =>
        (Change(battle, page), tag) switch
        {
            (RecordChange.Events, long id) => new(RecordChange.Events, [id]),
            (RecordChange.Damage, RecordDamageKey key) when !string.IsNullOrWhiteSpace(key.ObservedAt) =>
                new(RecordChange.Damage, Damage: key),
            _ => null
        };

    public static bool HasPages(IReadOnlyDictionary<string, RecordTable> tables, IReadOnlyList<string> names) =>
        tables.Count == names.Count && names.All(name => tables.TryGetValue(name, out var table) && table is not null);

    public static bool Failed(RecordTable table) => table.ReadFailed || table.Columns is ["提示"];
}
