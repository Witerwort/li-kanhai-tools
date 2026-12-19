using LiKanhaiTools.Native.Records.Interaction;

internal static class QueryFilterCases
{
    public static void Run()
    {
        var checks = new QueryFilterContracts.SampleChecks(QuerySamples.Build());
        Force(checks);
        Ruler(checks);
        ForceRank(checks);
        CurrentCities(checks);
        MaxCities(checks);
        Status(checks);
        RulerChain(checks);
        Officer(checks);
        CurrentForce(checks);
        ForceChanges(checks);
        DamageDealt(checks);
        DamageTaken(checks);
        DuelCount(checks);
        DuelOpponent(checks);
        CaptureCount(checks);
        CaptureTarget(checks);
        CapturedCount(checks);
        CapturedBy(checks);
        Siege(checks);
        PassAttack(checks);
        Kills(checks);
        Deaths(checks);
        Kind(checks);
        City(checks);
        OfficerA(checks);
        OfficerB(checks);
        Suppressor(checks);
        Support(checks);
        OldForce(checks);
        NewForce(checks);
        Prisoner(checks);
        Owner(checks);
        Transfers(checks);
        ForceChain(checks);
        CityOrPass(checks);
        TroopLoss(checks);
        DurabilityLoss(checks);
        CityDamage(checks);
        HitCount(checks);
        checks.Complete();
    }

    internal static void Force(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-023", "势力");
        c.Text(0, 0, 0, "青军", "青", "白", "势力");
        c.Finish();
    }

    internal static void Ruler(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-024", "君主");
        c.Text(0, 1, 1, "刘备", "备", "曹", "君主");
        c.Finish();
    }

    internal static void ForceRank(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-025", "官职");
        c.Text(0, 2, 2, "丞相", "丞", "魏", "官职");
        c.Text(1, 2, 3, "牙门将军", "牙", "魏", "官职");
        c.Finish();
    }

    internal static void CurrentCities(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-026", "当前城池");
        c.Number(0, 3, 3, 2, "2", "当前城池");
        c.Finish();
    }

    internal static void MaxCities(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-027", "最大城池");
        c.Number(0, 4, 4, 5, "5", "最大城池");
        c.Finish();
    }

    internal static void Status(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-028", "状态");
        c.Text(0, 5, 5, "已灭亡", "灭", "存", "状态");
        c.Text(1, 4, 5, "在仕", "仕", "野", "状态");
        c.Finish();
    }

    internal static void RulerChain(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-029", "君主变化链");
        c.Text(0, 6, 6, "刘备 → 刘禅", "禅", "曹", "君主变化链");
        c.Finish();
    }

    internal static void Officer(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-030", "武将");
        c.Text(1, 0, 1, "赵云", "云", "飞", "武将");
        c.Text(2, 0, 1, "赵云", "云", "飞", "武将");
        c.Finish();
    }

    internal static void CurrentForce(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-031", "现势力");
        c.Text(1, 1, 2, "青军", "青", "白", "现势力");
        c.Finish();
    }

    internal static void ForceChanges(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-032", "变化次数");
        c.Number(1, 3, 4, 1, "在野 → 🟥青军", "势力变化");
        c.Finish();
    }

    internal static void DamageDealt(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-033", "伤害造成");
        c.Number(2, 1, 2, 100, "100", "伤害造成");
        c.Finish();
    }

    internal static void DamageTaken(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-034", "伤害承受");
        c.Number(2, 2, 3, 80, "80", "伤害承受");
        c.Finish();
    }

    internal static void DuelCount(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-035", "单挑次数");
        c.Number(2, 3, 4, 5, "吕布（1-2），马超（2-0）", "单挑对手");
        c.Finish();
    }

    internal static void DuelOpponent(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-036", "单挑对手");
        c.Text(2, 4, 4, "吕布（1-2），马超（2-0）", "超", "曹", "单挑对手");
        c.Finish();
    }

    internal static void CaptureCount(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-037", "抓捕次数");
        c.Number(2, 5, 6, 7, "孙权（3），刘备（4）", "抓捕");
        c.Finish();
    }

    internal static void CaptureTarget(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-038", "抓捕对象");
        c.Text(2, 6, 6, "孙权（3），刘备（4）", "刘", "曹", "抓捕");
        c.Finish();
    }

    internal static void CapturedCount(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-039", "被抓次数");
        c.Number(2, 7, 7, 3, "黄忠（2），吕蒙（1）", "被抓");
        c.Finish();
    }

    internal static void CapturedBy(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-040", "被谁抓");
        c.Text(2, 8, 7, "黄忠（2），吕蒙（1）", "蒙", "曹", "被抓");
        c.Finish();
    }

    internal static void Siege(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-041", "攻城");
        c.Number(2, 9, 8, 2, "2", "攻城");
        c.Finish();
    }

    internal static void PassAttack(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-042", "攻关");
        c.Number(2, 10, 9, 4, "4", "攻关");
        c.Finish();
    }

    internal static void Kills(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-043", "击杀");
        c.Number(2, 11, 10, 6, "6", "击杀");
        c.Finish();
    }

    internal static void Deaths(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-044", "阵亡");
        c.Number(2, 12, 11, 8, "8", "阵亡");
        c.Finish();
    }

    internal static void Kind(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-045", "类型");
        c.Choice();
        c.Finish();
    }

    internal static void City(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-046", "城市");
        c.Text(3, 1, 2, "洛阳", "洛", "成", "城市");
        c.Text(4, 0, 1, "洛阳", "洛", "成", "城市");
        c.Text(5, 0, 0, "洛阳", "洛", "成", "城市");
        c.Finish();
    }

    internal static void OfficerA(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-047", "武将甲");
        c.Text(3, 2, 3, "赵云", "云", "飞", "武将甲");
        c.Finish();
    }

    internal static void OfficerB(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-048", "武将乙");
        c.Text(3, 3, 4, "吕布", "布", "操", "武将乙");
        c.Finish();
    }

    internal static void Suppressor(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-049", "镇压武将");
        c.Text(4, 1, 2, "赵云", "云", "飞", "记名镇压武将");
        c.Finish();
    }

    internal static void Support(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-050", "辅佐部队");
        c.Text(4, 2, 3, "马超、黄忠", "黄", "曹", "辅佐部队");
        c.Finish();
    }

    internal static void OldForce(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-051", "原势力");
        c.Text(4, 3, 4, "🟥青军", "青", "白", "原势力");
        c.Finish();
    }

    internal static void NewForce(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-052", "新势力");
        c.Text(4, 4, 5, "🟦白军", "白", "赤", "新势力");
        c.Finish();
    }

    internal static void Prisoner(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-053", "抓获武将");
        c.Text(4, 5, 6, "关羽、刘备", "备", "权", "抓获武将");
        c.Finish();
    }

    internal static void Owner(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-054", "当前所属势力");
        c.Text(5, 1, 1, "青军", "青", "白", "当前所属势力");
        c.Finish();
    }

    internal static void Transfers(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-055", "换手次数");
        c.Number(5, 2, 2, 1, "1", "换手次数");
        c.Finish();
    }

    internal static void ForceChain(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-056", "势力变化链");
        c.Text(5, 3, 3, "🟦白军 → 🟥青军", "青", "在野", "势力变化链");
        c.Finish();
    }

    internal static void CityOrPass(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-057", "城市/关隘");
        c.Text(6, 0, 0, "壶关", "关", "成", "城市/关隘");
        c.Finish();
    }

    internal static void TroopLoss(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-058", "受到兵力");
        c.Number(6, 1, 1, 200, "200", "受到兵力伤害");
        c.Finish();
    }

    internal static void DurabilityLoss(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-059", "受到耐久");
        c.Number(6, 2, 2, 400, "400", "受到耐久伤害");
        c.Finish();
    }

    internal static void CityDamage(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-060", "造成伤害");
        c.Number(6, 3, 3, 700, "700", "造成伤害");
        c.Finish();
    }

    internal static void HitCount(QueryFilterContracts.SampleChecks c)
    {
        c.Begin("F03-061", "受伤次数");
        c.Number(6, 4, 4, 9, "9", "受伤次数");
        c.Finish();
    }
}
