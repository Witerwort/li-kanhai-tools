using LiKanhaiTools;
using static LiKanhaiTools.LiveGovernanceRules;

internal static class GovernanceContracts
{
    public static void Run(Action<bool, string> check)
    {
        foreach (var (kind, id, expected, target) in new[]
        {
            (7, 44, AllianceKind.Force, 44), (2, 1, AllianceKind.City, 1),
            (5, 46, AllianceKind.City, 46), (5, 52, AllianceKind.Force, 0),
            (2, 52, AllianceKind.Gate, 52), (2, 61, AllianceKind.Gate, 61),
            (6, 1, AllianceKind.Gate, 52), (6, 10, AllianceKind.Gate, 61),
            (6, 11, AllianceKind.Force, 0), (2, 51, AllianceKind.Force, 0),
            (2, 62, AllianceKind.Force, 0), (2, 0, AllianceKind.Force, 0)
        })
            check(AllianceTarget(kind, id, 46) == (expected, target), $"F11 alliance {kind}/{id}");
        check(AllianceTarget(2, 52, 52) == (AllianceKind.City, 52), "F11 city precedence");
        RequireAlliance(7, 3, 3, 4, 3);
        const string alliance = "军团 007 的委任目标仍指向同盟对象。请先在游戏中撤销该目标。";
        Reject(() => RequireAlliance(7, 3, 3, 4, 4), alliance, check);
        Reject(() => RequireAlliance(7, 4, 3, 4, 3), alliance, check);

        foreach (int city in new[] { 1, 46, 52, 61 }) RequireAppointment(city, 45);
        foreach (var (city, force) in new[] { (0, 1), (47, 1), (51, 1), (62, 1), (1, 0), (1, 46) })
            Reject(() => RequireAppointment(city, force), "当前据点或势力不支持这项任免。", check);
        RequireResidents(0, 0, 2, 4);
        RequireResidents(1, 1, 0, 0);
        Reject(() => RequireResidents(1, 0, 2, 4), "太守须为当前势力驻在本城的现役武将。", check);
        Reject(() => RequireResidents(1, 1, 2, 5), "太守须为当前势力驻在本城的现役武将。", check);
        check(IsRuler(1) && !IsRuler(2) && CanSucceed(2) && CanSucceed(4) &&
            !CanSucceed(1) && !CanSucceed(5), "F11 succession");
        check(!ValidHome(0) && ValidHome(1) && ValidHome(47) && ValidHome(61) && !ValidHome(62), "F11 home");
        check(Exchange(1, 1, 2) == 2 && Exchange(2, 1, 2) == 1 && Exchange(3, 1, 2) is null, "F11 exchange");
        Transfer(check);
        District(check);
        Console.WriteLine("PASS F11 six offline governance decisions");
    }

    private static void Transfer(Action<bool, string> check)
    {
        RequireTransfer(2, 45, 1);
        foreach (var (order, owner, next) in new[] { (1, 1, 1), (2, 46, 1), (2, 1, 0), (2, 1, 46) })
            Reject(() => RequireTransfer(order, owner, next),
                "第一军团随君主和势力一起管理。可先在游戏中调整军团，再移交独立军团。", check);
        // Null sentinels make accidental traversal of skipped sets fail immediately.
        const string unavailable = "甲 仍在行动或身兼君主，请先处理后再移交军团。";
        HashSet<int> cities = [1], gates = [52];
        Reject(() => RequireTransferStation(1, 1, null!, null!, "甲"), unavailable, check);
        RequireTransferStation(2, 1, cities, null!, "甲");
        RequireTransferStation(2, 52, cities, gates, "甲");
        Reject(() => RequireTransferStation(2, 3, cities, gates, "甲"), unavailable, check);
        check(Away(1, 2) && !Away(2, 2), "F11 transfer position");
        check(!ShouldCheckBuilding(0, null!) && !ShouldCheckBuilding(52, gates) &&
            ShouldCheckBuilding(1, gates), "F11 skip before bounds");
        RequireBuilding(1, 2, 7);
        Exception? error = null;
        try { RequireBuilding(2, 2, 7); }
        catch (IOException e) { error = e; }
        check(error?.Message == "地图格 7 的建筑编号无法确认。", "F11 building error");
    }

    private static void District(Action<bool, string> check)
    {
        RequireSource(45);
        Reject(() => RequireSource(0), "请选择有普通势力归属的据点。", check);
        Reject(() => RequireSource(46), "请选择有普通势力归属的据点。", check);
        RequireDistrict(true, 1, 2, 1);
        RequireDistrict(false, 1, 1, 1);
        Reject(() => RequireDistrict(false, 1, 2, 1), "关隘须选择同势力下的附属城市。", check);
        Reject(() => RequireDistrict(true, 0, 1, 1), "城市须移交给有效的普通势力军团。", check);
        RequireFallback(false, 0);
        Reject(() => RequireFallback(true, 0), "该城是原军团的最后一个城市，需先在游戏中调整军团结构。", check);
        check(Rebase(1, 2, 1, true, 3, true, "甲") && Rebase(1, 2, 1, false, 2, false, "甲") &&
            !Rebase(1, 2, 1, false, 3, false, "甲"), "F11 relocation precedence");
        const string busy = "据点内有君主、都督或正在行动的武将 甲，无法直接调整军团。";
        Reject(() => Rebase(1, 2, 1, false, 1, true, "甲"), busy, check);
        Reject(() => Rebase(1, 1, 1, true, 3, false, "甲"), busy, check);
        Reject(() => Rebase(0, 2, 1, false, 2, false, "甲"), busy, check);
    }

    private static void Reject(Action action, string message, Action<bool, string> check)
    {
        string? actual = null;
        try { action(); }
        catch (InvalidOperationException e) { actual = e.Message; }
        check(actual == message, "F11 " + message);
    }
}
