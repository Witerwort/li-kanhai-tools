using System.Runtime.CompilerServices;
using System.Text;
using LiKanhaiTools;

internal sealed partial class LayoutChecks
{
    private static TraitLayout Layout(int count) => new(count == 0, count, RosterResources.TraitDataOffset);

    internal void Trait(string id, string label, int? local, int? fixedOffset, int size, int width,
        TraitChoices choices = TraitChoices.None, bool hex = false, bool locked = false,
        [CallerMemberName] string method = "")
    {
        current = id;
        foreach (int count in new[] { 0, 256, 259 })
        {
            var layout = Layout(count);
            var relative = count == 0 ? local : fixedOffset;
            Expect(layout.Has(label) == relative.HasValue, "trait availability");
            if (relative is not int offset) continue;
            var f = layout[label];
            Expect(f.Header == label && f.Offset == offset && f.Width == width && f.Size == size, "trait dimensions");
            Expect(f.Choices == choices && f.Hex == hex && f.Bit == -1, "format");
            Expect((f.ReadOnlyReason != null) == locked, "read-only");
            Order(layout, label, count);
            TestTrait(layout, f, Start + offset, count);
        }
        Finish(label, method);
    }

    private void Order(TraitLayout layout, string label, int count)
    {
        string fields = count == 0 ?
            "名称|触发条件 1|触发条件 2|效果 1|数值 1|效果 2|数值 2|条件 1 扩展|条件 2 扩展（只读）|拼音" :
            "名称|触发条件 1|触发条件 2|条件参数|效果 1|数值 1|效果 2|数值 2|类型|条件 1 扩展|条件 2 扩展|适用标志|" +
            "标志 1|标志 2|标志 3|标志 4|标志 5|标志 6|标志 7|标志 8|说明|拼音";
        var expected = fields.Split('|');
        Expect(layout.Fields.ElementAt(Array.IndexOf(expected, label)).Header == label, "trait order");
    }

    private static object Decode(byte[] bytes, TraitField f) =>
        RosterEdits.ReadTrait(bytes, Start + f.Offset, f.Size, f.Bit, f.Hex,
            f.Choices != TraitChoices.None, TacticDataService.DecodeText);

    private void TestTrait(TraitLayout layout, TraitField f, int at, int count)
    {
        var data = Buffer();
        Array.Clear(data, at, f.Size);
        var original = data.ToArray();
        var old = Decode(data, f);
        var options = Choices(layout, f, count);
        bool Set(int id, object value) => layout.Set(data, Start, id, f, value, old, options, RosterDocument.PutText);
        var expected = original.ToArray();
        object next = Example(f, at, expected);
        Expect(!Set(0, next) && !Set(8, old) && data.SequenceEqual(original), "zero id and no-op");
        if (f.ReadOnlyReason != null)
        {
            Expect(!Set(8, next) && data.SequenceEqual(original), "read-only preserved");
            data[at] = 39;
            Expect(Equals(Decode(data, f), "39"), "read-only decode");
            return;
        }
        InvalidTrait(f, data, v => Set(8, v));
        Expect(Set(8, next), "changed");
        Expect(data.SequenceEqual(expected), "trait exact record");
        Expect(Equals(Decode(data, f), next), "formatted value");
    }

    private int[]? Choices(TraitLayout layout, TraitField f, int count)
    {
        string[] conditions = Enumerable.Repeat("未知", 51).ToArray();
        conditions[1] = "甲";
        conditions[50] = "乙";
        var values = layout.Options(f.Choices, conditions, [(1, "甲"), (3, "未知三")]);
        if (f.Choices == TraitChoices.Condition)
        {
            Expect(values!.SequenceEqual(count == 259 ? [(1, "001  甲"), (50, "050  乙")] : [(1, "001  甲")]), "conditions");
            VerifyCondition50(layout, f, count);
        }
        if (f.Choices == TraitChoices.Effect) Expect(values!.SequenceEqual([(1, "001  甲")]), "effects");
        if (f.Choices == TraitChoices.Type)
            Expect(values!.SequenceEqual([(0, "00  无效"), (1, "01  正面"), (2, "02  负面"), (3, "03  金色／固有")]), "types");
        return values?.Select(x => x.Id).ToArray();
    }

    private void VerifyCondition50(TraitLayout layout, TraitField field, int count)
    {
        var data = Buffer();
        bool Set(int previous) => layout.Set(data, Start, 9, field, 50, previous, [50], RosterDocument.PutText);
        data[Start + field.Offset] = 50;
        Expect(!Set(50) && data[Start + field.Offset] == 50, "legacy condition untouched");
        data[Start + field.Offset] = 0;
        if (count == 259) Expect(Set(0) && data[Start + field.Offset] == 50, "259 condition added");
        else Reject(data, () => Set(0));
    }

    private static object Example(TraitField f, int at, byte[] expected)
    {
        if (f.Hex) { expected[at] = 0xBE; return "0xBE"; }
        if (f.Choices != TraitChoices.None) { expected[at] = 1; return 1; }
        if (f.Size is 2 or 4)
        {
            expected[at + f.Size - 1] = 128;
            return f.Size == 2 ? "-32768" : "-2147483648";
        }
        Encoding.Unicode.GetBytes("样本").CopyTo(expected, at);
        return "样本";
    }

    private void InvalidTrait(TraitField f, byte[] data, Action<object> set)
    {
        if (f.Choices != TraitChoices.None) Reject(data, () => set(99));
        else if (f.Hex) Reject(data, () => set("0xFFF"));
        else if (f.Size == 2) Reject(data, () => set("32768"));
        else if (f.Size == 4) Reject(data, () => set("2147483648"));
        else Reject(data, () => set(new string('甲', f.Size / 2)));
    }

    private void ValidateBits()
    {
        foreach (int count in new[] { 256, 259 })
        for (int bit = 0; bit < 8; bit++)
        {
            var layout = Layout(count);
            var f = layout[$"标志 {bit + 1}"];
            var data = Buffer();
            var expected = data.ToArray();
            int initial = (0xA5 >> bit) & 1;
            Expect(f.Bit == bit && Equals(Decode(data, f), initial), "bit read");
            Expect(layout.Set(data, Start, 1, f, 1 - initial, initial, [0, 1], RosterDocument.PutText), "bit edit");
            expected[Start + 159] ^= (byte)(1 << bit);
            Expect(data.SequenceEqual(expected), "bit neighbors");
            Expect(Equals(Decode(data, layout["适用标志"]), $"0x{expected[Start + 159]:X2}"), "mask");
        }
    }
}
