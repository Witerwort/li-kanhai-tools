using System.Collections.ObjectModel;

namespace LiKanhaiTools;

internal sealed record OfficerInput<T>(T Key, string Name, string Original, bool Text, int Count, int Min, int Max)
    where T : notnull;

internal sealed class OfficerForm<T> where T : notnull
{
    public IReadOnlyDictionary<T, string> Values { get; }
    public IReadOnlyList<int> Formations { get; }
    public string? Error { get; }
    public bool Dirty { get; }

    private bool HasCompleteSchema(OfficerInput<T>[] schema) =>
        schema.Length > 0 && schema.Length == Values.Count &&
        schema.Select(field => field.Key).Distinct().Count() == schema.Length &&
        schema.All(field => Values.ContainsKey(field.Key));

    public OfficerForm(IEnumerable<OfficerInput<T>> fields, IReadOnlyDictionary<T, string> values,
        IEnumerable<int> formations, IEnumerable<int> previous, IEnumerable<int>? formationKeys = null)
    {
        Values = new ReadOnlyDictionary<T, string>(new Dictionary<T, string>(values));
        Formations = Array.AsReadOnly(formations.ToArray());
        var schema = fields.ToArray();
        if (!HasCompleteSchema(schema))
        {
            Error = "武将字段不完整，请重新读取武将。";
            return;
        }
        if (formationKeys is not null && !LiveRules.HasAllFormations(formationKeys))
        {
            Error = "阵型字段不完整，请重新读取武将。";
            return;
        }
        if (Formations.Any(bit => bit is < 1 or > LiveRules.FormationCount) ||
            Formations.Distinct().Count() != Formations.Count)
        {
            Error = "可用阵型无效，请重新读取武将。";
            return;
        }
        var originals = schema.ToDictionary(field => field.Key, field => field.Original);
        Dirty = LiveRules.Changed(Values, key => originals[key], Formations, previous);
        foreach (var field in schema)
        {
            string value = Values[field.Key];
            if (value == field.Original) continue;
            Error = LiveRules.OfficerError(field.Name, value, field.Text, field.Count, field.Min, field.Max);
            if (Error is not null) return;
        }
    }
}

internal sealed record RecordInput(string Name, string Original, bool Editable, bool Text, bool SignedWord,
    uint Min, uint Max, IEnumerable<uint>? Choices);

internal sealed class RecordForm
{
    public IReadOnlyDictionary<string, string> Values { get; }
    public string? Error { get; }

    public RecordForm(IEnumerable<RecordInput> fields, IReadOnlyDictionary<string, string> values)
    {
        Values = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(values, StringComparer.Ordinal));
        var schema = fields.ToArray();
        var editable = schema.Where(field => field.Editable).ToArray();
        if (editable.Length == 0 || editable.Length != Values.Count ||
            editable.Select(field => field.Name).Distinct(StringComparer.Ordinal).Count() != editable.Length ||
            schema.Any(field => field.Editable != Values.ContainsKey(field.Name)))
        {
            Error = "战局字段不完整或包含只读字段，请重新读取。";
            return;
        }
        foreach (var field in editable)
        {
            string value = Values[field.Name];
            if (value == field.Original) continue;
            Error = LiveRules.RecordError(field.Name, value, field.Text, field.SignedWord,
                field.Min, field.Max, field.Choices);
            if (Error is not null) return;
        }
    }
}

internal enum LiveChoiceKind { None, Trait, Tactic, Policy, Doctrine, Title, Gender, Level, Officer, Heart }

internal static class LiveOptions
{
    public static int? Target(int? current, IEnumerable<int> ids)
    {
        var available = ids.ToArray();
        if (current is int id && available.Contains(id)) return id;
        return available.Length == 1 ? available[0] : null;
    }

    public static bool Serving(int status) => status == 4;
    public static byte PlacedStatus(int force) => force == 0 ? (byte)5 : (byte)4;

    public static (int[] Ids, int? Selected) Forces(int status, int current, IEnumerable<int> ids)
    {
        if (!LiveRules.CanPlace(status)) return ([], null);
        var choices = ids.Where(id => id != 0 && LiveRules.AllowsForce(status, id)).ToList();
        if (!Serving(status)) choices.Insert(0, 0);
        int preferred = Serving(status) ? current : 0;
        return (choices.ToArray(), choices.Contains(preferred) ? preferred : null);
    }

    public static (int[] Ids, int? Selected) Cities(int force, int? current, IEnumerable<(int Id, int Owner)> cities)
    {
        var choices = cities.Where(c => LiveRules.AllowsCity(c.Id, c.Owner, force)).Select(c => c.Id).ToArray();
        return (choices, current is int id && choices.Contains(id) ? id : null);
    }

    public static LiveChoiceKind ChoiceKind(string name, string group, int min) => name switch
    {
        "个性" => LiveChoiceKind.Trait,
        "战法" => LiveChoiceKind.Tactic,
        "政策编号" => LiveChoiceKind.Policy,
        "主义" => LiveChoiceKind.Doctrine,
        "官职编号" => LiveChoiceKind.Title,
        "性别" => LiveChoiceKind.Gender,
        "施政等级" => LiveChoiceKind.Level,
        _ => RelationshipChoice(name, group, min)
    };

    private static LiveChoiceKind RelationshipChoice(string name, string group, int min) => name switch
    {
        "父亲" or "母亲" or "配偶" or "亲爱" or "厌恶" or "家族组" or "结义组" => LiveChoiceKind.Officer,
        _ when group == "关系与内心" && min == 1 => LiveChoiceKind.Heart,
        _ => LiveChoiceKind.None
    };

    public static IReadOnlyList<(int Id, string Name)> Doctrines => RosterEdits.Doctrines;
    public static IReadOnlyList<(int Id, string Name)> Gender { get; } =
        Array.AsReadOnly<(int, string)>([(0, "男"), (1, "女")]);
    public static IReadOnlyList<(int Id, string Name)> PolicyLevels { get; } =
        Array.AsReadOnly<(int, string)>([(0, "无施政等级"), .. Enumerable.Range(1, 6).Select(id => (id, $"施政 {id} 级"))]);
    public static IReadOnlyList<(int Id, string Name)> Hearts { get; } =
        Array.AsReadOnly<(int, string)>([(1, "很低（−20）"), (2, "较低（−10）"), (3, "中立（0）"),
            (4, "较高（+10）"), (5, "很高（+20）")]);
}
