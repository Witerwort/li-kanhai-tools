namespace LiKanhaiTools;

internal sealed record OfficerField(int Offset, int Size = 1, int Max = byte.MaxValue, int Count = 1,
    int? DefaultValue = null, bool Required = false, bool ReadOnly = false)
{
    public bool Wide => Size == 2;
    public int Slot(int index) => index >= 0 && index < Count
        ? checked(Offset + index * Size) : throw new ArgumentOutOfRangeException(nameof(index));
}

internal sealed class OfficerLayout
{
    private readonly Dictionary<string, OfficerField> _fields = [];
    public OfficerField this[string label] => _fields[label];
    public bool Has(string label) => _fields.ContainsKey(label);
    public IReadOnlyDictionary<string, OfficerField> Fields => _fields;
    public bool Common { get; }
    public bool Custom { get; }
    public bool New { get; }
    public static IReadOnlyList<string> Types { get; } = Array.AsReadOnly<string>(
        ["无效", "粗鲁男", "豪杰男", "勇将男", "威严男", "自大男", "恭敬男",
         "策士男", "狡猾男", "普通男", "勇敢女", "贤明女", "妖艳女", "普通女"]);
    public static IReadOnlyList<string> Abilities { get; } =
        Array.AsReadOnly<string>(["统率", "武力", "智力", "政治", "魅力"]);

    public OfficerLayout(bool custom, int at, bool isNew, bool common = false)
    {
        if (at < 0 || at > int.MaxValue - 1153) throw new ArgumentOutOfRangeException(nameof(at));
        if (!custom && isNew) throw new InvalidOperationException("只能新建自建武将。");
        Common = common;
        Custom = common || custom;
        New = isNew;
        _offset = at;
        AddIdentity();
        AddAbilities();
        AddProfile();
        AddRelationships();
        AddFormatFields();
        if (Common)
        {
            foreach (var key in new[] { "姓", "名", "字", "列传", "导入相性参考" }) _fields.Remove(key);
            _fields["生年"] = _fields["生年"] with { ReadOnly = true };
        }
    }

    private readonly int _offset;

    private void Field(string label, int relative, int size = 1, int? max = null, int count = 1,
        int? initial = null, bool required = false, bool readOnly = false) =>
        _fields.Add(label, new(_offset + relative, size, max ?? (size == 2 ? ushort.MaxValue : byte.MaxValue),
            count, initial, required, readOnly));

    private void AddIdentity()
    {
        Field("姓", Custom ? 4 : 0, 18, required: New);
        Field("名", Custom ? 22 : 18, 18);
        Field("字", Custom ? 40 : 36, 18);
        Field("性别", Custom ? 0x3C : 0x110, max: 1);
        Field("人物类型", Custom ? 0x96 : 0x10B, max: Types.Count - 1);
    }

    private void AddAbilities()
    {
        for (int i = 0; i < Abilities.Count; i++) Field(Abilities[i], (Custom ? 0x6E : 0xDE) + i);
        Field("个性", OfficerTraitSlots.Offset(Custom), sizeof(ushort), count: OfficerTraitSlots.Count);
        Field("主义", Custom ? 0x93 : 0x14A);
        Field("政策", Custom ? 0x94 : 0x108);
        Field("施政等级", Custom ? 0x95 : 0x164, max: 6);
        Field("战法", Custom ? 0x89 : 0xFE, count: 10);
        Field("阵型", Custom ? 0x85 : 0xFA, 4);
    }

    private void AddProfile()
    {
        Field("头像资源 ID", Custom ? 0x3A : 0xCC, 2);
        Field("相性", Custom ? 0x4D : 0x11F, max: 149);
        Field("生年", Custom ? 0x3D : 0x113, 2, 350, initial: New ? 170 : null);
        Field("卒年", Custom ? 0x3F : 0x115, 2, 350, initial: New ? 239 : null);
    }

    private void AddRelationships()
    {
        foreach (var field in OfficerRelations.Common(Custom))
            Field(field.Label, field.Offset, 2, count: field.Count);
        Field("结义组编号", Custom ? 0x49 : 0xD2, 2, 6000);
    }

    private void AddFormatFields()
    {
        if (Custom)
        {
            Field("列传", 0x97, 1002);
            Field("家族／血缘组", 0x41, 2);
            Field("导入相性参考", OfficerRelations.ImportAffinity, 2);
            Field("记录格式版本", 2, 2, initial: New ? 4 : null, readOnly: true);
        }
        else
        {
            Field("类型派生", 0x109);
            Field("登场年", 0x111, 2, 350);
            Field("内心", 0x14C, 2, count: 12);
            Field("家族组", 0x118, 2, 6000);
            Field("身份码", 0xD9, max: 9);
            Field("所属势力 ID", 0xD4);
            Field("所在城市 ID", 0xD5, 2);
            Field("官职 ID", 0xDA);
            Field("忠诚字段", 0xDB);
            Field("拼音名", 0x36, 50);
        }
    }
}

internal enum TraitChoices { None, Condition, Effect, Type, Bit }
internal sealed record TraitField(string Header, int Offset, int Size, int Width,
    TraitChoices Choices = TraitChoices.None, int Bit = -1, bool Hex = false, string? ReadOnlyReason = null);

internal sealed class TraitLayout
{
    private readonly Dictionary<string, TraitField> _fields;
    private readonly bool _condition50;
    public TraitField this[string label] => _fields[label];
    public bool Has(string label) => _fields.ContainsKey(label);
    public IEnumerable<TraitField> Fields => _fields.Values;
    public bool AllowsCondition(int id) => id is >= 0 and <= 41 || id == 50 && _condition50;

    public static bool CanEdit(int id) => id != 0;

    public (int Id, string Name)[]? Options(TraitChoices kind, IReadOnlyList<string> conditions,
        IEnumerable<(int Id, string Name)> effects) => kind switch
    {
        TraitChoices.Condition => conditions.Select((name, id) => (id, name))
            .Where(item => AllowsCondition(item.id) && !item.name.StartsWith("未知"))
            .Select(item => (item.id, $"{item.id:D3}  {item.name}")).ToArray(),
        TraitChoices.Effect => effects.Where(item => !item.Name.StartsWith("未知"))
            .Select(item => (item.Id, $"{item.Id:D3}  {item.Name}")).ToArray(),
        TraitChoices.Type => [(0, "00  无效"), (1, "01  正面"), (2, "02  负面"), (3, "03  金色／固有")],
        TraitChoices.Bit => [(0, "×"), (1, "√")],
        _ => null
    };

    public bool Set(byte[] bytes, int offset, int id, TraitField field, object? value, object original,
        IEnumerable<int>? choices, Action<byte[], int, int, string> put)
    {
        if (!CanEdit(id) || field.ReadOnlyReason is not null || value is null || Equals(value, original)) return false;
        ValidateChoice(field, value, choices);
        RosterEdits.SetTrait(bytes, offset + field.Offset, field.Size, field.Header,
            field.Bit, field.Hex, field.Choices != TraitChoices.None, value, put);
        return true;
    }

    private void ValidateChoice(TraitField field, object value, IEnumerable<int>? choices)
    {
        if (field.Choices != TraitChoices.None &&
            (value is not int selected || choices is null || !choices.Contains(selected) ||
             field.Choices == TraitChoices.Condition && !AllowsCondition(selected)))
            throw new InvalidDataException($"{field.Header}编号不适用于当前个性表。");
    }

    public TraitLayout(bool custom, int fixedCount, int dataOffset)
    {
        _condition50 = !custom && fixedCount == 259;
        int data = custom ? 47 : dataOffset;
        int effect = data + (custom ? 2 : 4);
        var layout = new List<TraitField>
        {
            new("名称", custom ? 3 : 0, 12, 85),
            new("触发条件 1", data, 1, 180, TraitChoices.Condition),
            new("触发条件 2", data + 1, 1, 180, TraitChoices.Condition)
        };
        if (!custom) layout.Add(new("条件参数", data + 2, 2, 78));
        layout.AddRange([
            new("效果 1", effect, 1, 215, TraitChoices.Effect), new("数值 1", effect + 1, 2, 70),
            new("效果 2", effect + 3, 1, 215, TraitChoices.Effect), new("数值 2", effect + 4, 2, 70)
        ]);
        if (!custom) layout.Add(new("类型", data + 10, 1, 120, TraitChoices.Type));
        layout.Add(new("条件 1 扩展", custom ? 55 : data + 12, 4, 94));
        AddTraitDetails(layout, custom, data);
        _fields = layout.ToDictionary(field => field.Header);
    }

    private static void AddTraitDetails(List<TraitField> layout, bool custom, int data)
    {
        if (!custom)
        {
            layout.Add(new("条件 2 扩展", data + 16, 4, 94));
            layout.Add(new("适用标志", data + 11, 1, 86, Hex: true));
            for (int bit = 0; bit < 8; bit++)
                layout.Add(new($"标志 {bit + 1}", data + 11, 1, 63, TraitChoices.Bit, Bit: bit));
            layout.Add(new("说明", 44, 104, 300));
        }
        else layout.Add(new("条件 2 扩展（只读）", 59, 4, 145,
            ReadOnlyReason: "自建存档中有原始值，曲海 V2.7 的账号载入路径不将它应用到游戏个性。"));
        layout.Add(new("拼音", custom ? 15 : 12, 32, 160));
    }
}
