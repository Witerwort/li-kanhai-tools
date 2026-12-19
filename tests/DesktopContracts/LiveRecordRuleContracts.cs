using System.Globalization;
using LiKanhaiTools;
using static LiKanhaiTools.LiveRecordRules;

internal static class LiveRecordRuleContracts
{
    public static void Run(Action<bool, string> check)
    {
        const string textError = "值须填写 1–2 个字。";
        foreach (string text in new[] { "", " ", "甲\t", "甲乙丙" })
            check(TextError("值", text, 1, 2) == textError &&
                LiveRules.RecordError("值", text, true, true, 1, 2, null) == textError, "L5 text rejects " + text);
        check(TextError("值", "", 0, 2) == null && TextError("值", "甲乙", 1, 2) == null, "L5 text bounds");
        int calls = 0;
        IEnumerable<uint> Choices()
        {
            yield return 2;
            throw new Exception("eager choice traversal");
        }
        IEnumerable<uint> GetChoices() { calls++; return Choices(); }
        const string range = "值须为 1–3 的整数。";
        foreach (string input in new[] { "x", "0", "4" })
            check(NumberError("值", input, 1, 3, GetChoices, out _) == range && calls == 0,
                "L5 range before choice provider " + input);
        check(NumberError("值", " 2 ", 1, 3, GetChoices, out var number) == null && number == 2 && calls == 1,
            "L5 stop on first eligible choice");
        check(NumberError("值", "4294967295", 0, uint.MaxValue, () => null, out number) == null &&
            number == uint.MaxValue, "L5 full unsigned range");
        check(NumberError("值", "1", 1, 3, () => [], out _) == "值须选用当前战局中的有效编号。",
            "L5 empty choices exclude all");
        var field = new RecordInput("甲", "99", true, false, false, 1, 3, [2]);
        var values = new Dictionary<string, string> { ["乙"] = "x", ["甲"] = "1" };
        RecordForm Form() => new([field, field with { Name = "乙" }], values);
        check(Form().Error == "甲须选用当前战局中的有效编号。", "L5 schema order wins");
        values["甲"] = "99";
        check(Form().Error == "乙须为 1–3 的整数。", "L5 unchanged old value skipped");
        VerifyCulture(check);
        VerifyConflicts(check);
        Console.WriteLine("PASS F11 isolated live record field rules");
    }

    private static void VerifyCulture(Action<bool, string> check)
    {
        var saved = CultureInfo.CurrentCulture;
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NegativeSign = "~";
        culture.NumberFormat.PositiveSign = "!";
        try
        {
            CultureInfo.CurrentCulture = culture;
            check(SignedWordError("值", "~32768", out var low) == null && low == short.MinValue &&
                SignedWordError("值", "!32767", out var high) == null && high == short.MaxValue, "L5 local signs");
            check(LiveRules.RecordError("值", "-32768", false, true, 1, 3, []) == "值须为 ~32768–32767 的整数。",
                "L5 local signed error");
            check(LiveRules.RecordError("值", "!2", false, false, 1, 3, [2]) == null, "L5 local positive sign");
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    private static void VerifyConflicts(Action<bool, string> check)
    {
        void Reject(Action action, string expected)
        {
            string? actual = null;
            try { action(); }
            catch (InvalidDataException e) { actual = e.Message; }
            check(actual == expected, "L5 " + expected);
        }
        int reads = 0;
        string Original() { reads++; return "1"; }
        var input = new Dictionary<string, string>();
        RequireSeparateAdvisor(input, "1");
        RequireSeparateGovernor(input, "守将", Original);
        RequireSeparateDistrict(input, "势力", "军团", "1");
        check(reads == 0, "L5 missing appointment skips lookup");
        input["军师"] = input["守将"] = input["军团"] = "1";
        RequireSeparateAdvisor(input, "1");
        RequireSeparateGovernor(input, "守将", Original);
        RequireSeparateDistrict(input, "势力", "军团", "1");
        check(reads == 1, "L5 unchanged appointment");
        input["军师"] = input["守将"] = input["太守"] = input["军团"] = "01";
        Reject(() => RequireSeparateAdvisor(input, "1"), "请分开应用君主和军师的修改。");
        Reject(() => RequireSeparateGovernor(input, "守将", Original), "请分开应用据点归属和任免的修改。");
        Reject(() =>
        {
            RequireSeparateGovernor(input, "太守", Original);
            RequireSeparateDistrict(input, "势力", "军团", "1");
        }, "请分开应用据点归属和任免的修改。");
        RequireSeparateDistrict(input, "军团", "军团", "1");
        Reject(() => RequireSeparateDistrict(input, "势力", "军团", "1"),
            "调整城市归属时，请选择「势力」或「军团」其中一项。");
    }
}
