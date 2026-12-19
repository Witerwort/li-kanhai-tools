using static LiKanhaiTools.LiveOfficerRules;

internal static class OfficerRuleContracts
{
    public static void Run(Action<bool, string> check)
    {
        void Reject<T>(Action action, string message) where T : Exception
        {
            Exception? error = null;
            try { action(); }
            catch (T e) { error = e; }
            check(error?.Message == message, "F11 " + message);
        }

        RequireText("甲乙", "姓名", 2);
        foreach (var text in new[] { "甲乙丙", "甲\t" })
            Reject<InvalidDataException>(() => RequireText(text, "姓名", 2), "姓名须为不超过 2 个字的文本。");
        check(Numbers("1, 2，3、4 5\t6", "数值", 6, 1, 6).SequenceEqual([1, 2, 3, 4, 5, 6]), "F11 separators");
        check(Numbers("， 、", "数值", 2, 1, 6).Length == 0, "F11 optional list");
        foreach (var text in new[] { "", "x,2" })
            Reject<InvalidDataException>(() => Numbers(text, "数值", 1, 1, 6), "数值最多可填 1 项。");
        foreach (var text in new[] { "0", "7", "x" })
            Reject<InvalidDataException>(() => Numbers(text, "数值", 1, 1, 6), "数值须填写 1–6 的整数。");
        check(FormationBits([]) == 0 && FormationBits([10, 1, 1]) == 1026, "F11 formation limits and duplicates");
        foreach (int invalid in new[] { 0, 11 })
            Reject<InvalidDataException>(() => FormationBits([1, invalid]), "阵型编号应在 1–10 之间。");

        RequireTransferForce(1);
        Reject<InvalidOperationException>(() => RequireTransferForce(0), "现役武将调动须选择目标势力。");
        RequirePlacement(46, 9, 10, 4, true);
        foreach (byte state in new byte[] { 5, 7, 9 }) RequirePlacement(1, 0, 10, state, false);
        foreach (var (city, corps, status, transfer) in new[]
        {
            (0, 1, 4, true), (47, 1, 4, true), (1, -1, 7, false), (1, 10, 7, false),
            (1, 0, 4, true), (1, 1, 5, true), (1, 1, 4, false)
        })
            Reject<InvalidOperationException>(() => RequirePlacement(city, corps, 10, (byte)status, transfer),
                "该武将状态或目标城市不支持此次调动。");
        RequireSeparatePlacement(0, false);
        foreach (var (count, formations) in new[] { (1, false), (0, true) })
            Reject<InvalidOperationException>(() => RequireSeparatePlacement(count, formations),
                "请先应用武将属性，再单独操作登场。");
        check(Years(7, 200, 0, 186, 200) is (200, 185, 350), "F11 undebuted dates");
        check(Years(9, 14, 15, 1, 13) is (14, 0, 350), "F11 restored dates clamp");
        check(Years(9, 350, 350, 335, 350) is (null, null, null), "F11 retained dates at thresholds");
        check(Years(7, 200, 199, 0, 201) is (null, null, null), "F11 unknown birth");
        check(Years(5, 200, 0, 190, 180) is (null, null, null), "F11 other states");
        check(InitialLoyalty(true, 0) == 255 && InitialLoyalty(true, 1) == 255, "F11 fixed loyalty takes priority");
        check(InitialLoyalty(false, 0) == 0, "F11 unaffiliated loyalty");
        check(InitialLoyalty(false, 1) == 100, "F11 assigned loyalty");

        check(!IsForeign(45, 46) && !IsForeign(51, 52), "F10 domestic boundaries");
        check(IsForeign(46, 1) && IsForeign(50, 1) && IsForeign(1, 47) && IsForeign(1, 51), "F10 foreign bounds");
        foreach (byte state in new byte[] { 0, 9 })
            check(!RelationshipSubject(false, state) && !RelationshipCandidate(false, state, 199, 200),
                $"F10 excluded state {state}");
        check(!RelationshipSubject(true, 4) && !RelationshipCandidate(true, 4, 199, 200), "F10 foreign");
        check(RelationshipSubject(false, 7) && !RelationshipCandidate(false, 7, 199, 200), "F10 undeclared subject");
        check(RelationshipSubject(false, 4) && RelationshipCandidate(false, 4, 200, 200) &&
            !RelationshipCandidate(false, 4, 201, 200), "F10 debut year only filters candidates");
        Console.WriteLine("PASS F10 F11 isolated officer rules");
    }
}
