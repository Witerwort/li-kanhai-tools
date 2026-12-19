using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using LiKanhaiTools;
using Kind = RosterGridContracts.Kind;

internal sealed partial class LayoutChecks
{
    private static readonly string[] Common =
        "姓|名|字|性别|人物类型|统率|武力|智力|政治|魅力|个性|主义|政策|施政等级|战法|阵型|头像资源 ID|相性|生年|卒年|父亲|母亲|配偶|亲爱武将|厌恶武将|结义组编号".Split('|');

    internal void Officer(string id, string label, int? custom, int? scenario, int width, Kind kind,
        int max = 255, int count = 1, int? initial = null, [CallerMemberName] string method = "")
    {
        current = id;
        foreach (var (local, fresh) in new[] { (false, false), (true, false), (true, true) })
        {
            var layout = new OfficerLayout(local, Start, fresh);
            var relative = local ? custom : scenario;
            Expect(layout.Has(label) == relative.HasValue, "availability");
            if (relative is not int offset) continue;
            var field = layout[label];
            int at = Start + offset;
            var expected = new OfficerField(at, width, max, count, fresh ? initial : null,
                fresh && label == "姓", kind == Kind.VersionField);
            Expect(field == expected, $"field {local}/{fresh}");
            VerifyOrder(layout, label);
            VerifySlots(field, at, width, count);
            Exercise(layout, field, label, at, kind);
        }
        Finish(label, method);
    }

    private void VerifyOrder(OfficerLayout layout, string label)
    {
        var tail = layout.Custom ? "列传|家族／血缘组|导入相性参考|记录格式版本" :
            "类型派生|登场年|内心|家族组|身份码|所属势力 ID|所在城市 ID|官职 ID|忠诚字段|拼音名";
        var expected = Common.Concat(tail.Split('|')).ToList();
        var fields = (Dictionary<string, OfficerField>)typeof(OfficerLayout)
            .GetField("_fields", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(layout)!;
        Expect(fields.Keys.ToList().IndexOf(label) == expected.IndexOf(label), "layout order");
    }

    private void VerifySlots(OfficerField field, int at, int width, int count)
    {
        for (int i = 0; i < count; i++) Expect(field.Slot(i) == at + i * width, "slot " + i);
        foreach (int index in new[] { -1, count })
        {
            try { field.Slot(index); throw new Exception(current + " slot accepted"); }
            catch (ArgumentOutOfRangeException) { Expect(true, "invalid slot rejected"); }
        }
    }

    private void Exercise(OfficerLayout layout, OfficerField field, string label, int at, Kind kind)
    {
        var bytes = Buffer();
        var expected = bytes.ToArray();
        switch (kind)
        {
            case Kind.Text: WriteText(field, label, at, bytes, expected); break;
            case Kind.Number: WriteNumber(field, label, at, bytes, expected); break;
            case Kind.Choice: WriteChoices(field, label, at, bytes, expected); break;
            case Kind.Relations: WriteRelations(field, at, bytes, expected); break;
            default: Special(layout, field, at, bytes, expected, kind); break;
        }
        Expect(bytes.SequenceEqual(expected), "exact record including neighbors");
    }

    private void WriteText(OfficerField f, string label, int at, byte[] data, byte[] expected)
    {
        void Edit(string text) => RosterEdits.TextEdit(label, text, "原", f.Required, f.Offset, f.Size, RosterDocument.PutText)(data);
        if (f.Required) Reject(data, () => Edit(" "));
        Reject(data, () => Edit(new string('甲', f.Size / 2)));
        Edit(" 原文 ");
        Array.Clear(expected, at, f.Size);
        Encoding.Unicode.GetBytes("原文").CopyTo(expected, at);
        Expect(TacticDataService.DecodeText(data, at, f.Size) == "原文", "trim and decode");
    }

    private void WriteNumber(OfficerField f, string label, int at, byte[] data, byte[] expected)
    {
        void Edit(string value, string old = "42") =>
            RosterEdits.NumericEdit(label, value, old, f.Offset, 0, f.Max, f.Wide)(data);
        Edit("99999", "99999");
        Expect(data.SequenceEqual(expected), "unchanged legacy");
        Reject(data, () => Edit("-1"));
        Reject(data, () => Edit((f.Max + 1).ToString()));
        int number = f.DefaultValue ?? f.Max;
        Edit(number.ToString());
        Put(expected, at, number, f.Wide);
    }

    private static void Put(byte[] expected, int at, int number, bool wide)
    {
        expected[at] = (byte)number;
        if (wide) expected[at + 1] = (byte)(number >> 8);
    }

    private void WriteChoices(OfficerField f, string label, int at, byte[] data, byte[] expected)
    {
        Reject(data, () => RosterEdits.ChoiceEdit(label, null, f.Offset, f.Wide)(data));
        for (int i = 0; i < f.Count; i++)
        {
            int value = (f.Wide ? 3021 : 1) + i;
            RosterEdits.ChoiceEdit(label, value, f.Slot(i), f.Wide)(data);
            Put(expected, at + i * f.Size, value, f.Wide);
        }
    }

    private void WriteRelations(OfficerField field, int at, byte[] data, byte[] expected)
    {
        Reject(data, () => RosterEdits.Relations(field.Offset, [], new int[9], field.Count)(data));
        RosterEdits.Relations(field.Offset, [], [3001, 22], field.Count)(data);
        Array.Clear(expected, at, 16);
        Put(expected, at, 3001, true);
        Put(expected, at + 2, 22, true);
    }

    private void Special(OfficerLayout layout, OfficerField f, int at, byte[] data, byte[] expected, Kind kind)
    {
        switch (kind)
        {
            case Kind.Mask:
                RosterEdits.Formations(f.Offset, 0xA5A5A5A5, 0x402)(data);
                expected[at] = 3;
                expected[at + 1] = 0xA4;
                break;
            case Kind.VersionField:
                Expect(f.ReadOnly, "version locked");
                if (!layout.New) break;
                RosterEdits.NewOfficer(Start, 3001)(data);
                Put(expected, Start, 3001, true);
                Put(expected, at, 4, true);
                break;
            case Kind.Derived:
                var type = layout["人物类型"];
                data[type.Offset] = expected[Start + 267] = 13;
                RosterEdits.DerivedType(type.Offset, f.Offset, 2)(data);
                expected[at] = 13;
                break;
            case Kind.HeartField:
                for (int i = 0; i < 12; i++)
                {
                    int grade = (i % 5 - 2) * 10;
                    RosterEdits.HeartGrade(f.Slot(i), grade)(data);
                    Put(expected, at + i * 2, grade, true);
                }
                break;
            default: throw new Exception("Unknown officer kind");
        }
    }

    private void ValidateAbilities()
    {
        var labels = new[] { "统率", "武力", "智力", "政治", "魅力" };
        Expect(OfficerLayout.Abilities.SequenceEqual(labels), "abilities");
        foreach (bool local in new[] { false, true })
        for (int i = 0; i < 5; i++)
        {
            var layout = new OfficerLayout(local, Start, false);
            int at = Start + (local ? 110 : 222) + i;
            Expect(layout[labels[i]].Offset == at, labels[i]);
            Exercise(layout, layout[labels[i]], labels[i], at, Kind.Number);
        }
    }
}
