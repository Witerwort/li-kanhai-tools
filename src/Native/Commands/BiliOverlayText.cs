namespace LiKanhaiTools.Native.Commands;

/// <summary>User-visible overlay text derived from the five feature switches.</summary>
internal static class BiliOverlayText
{
    internal static string BuildHeader(DanmakuFeatures features)
    {
        List<string> hints = [];
        if (features.Officer)
            hints.Add("输入  查询今日牢房：游戏名  查找自己所在地     输入  查询五维：武将名  查看统率武力智力政治魅力     输入  查询关系网：武将名  查看关系网");
        if (features.Record)
            hints.Add("战绩：查询战绩／战损／抓捕／单挑／攻城／官职／城池／势力：名称；查询名次");
        if (features.Troops) hints.Add("输入  增加兵力：城市名  增加城市兵力");
        if (features.Gold) hints.Add("输入  增加金钱：城市名  增加城市金钱");
        if (features.Food) hints.Add("输入  增加粮草：城市名  增加城市粮草");
        return hints.Count == 0 ? "当前功能均已关闭" : string.Join("     ", hints);
    }

    internal static string BuildVerticalHeader(DanmakuFeatures features, string additionalRules,
        Func<string, string>? describeResource = null)
    {
        List<string> hints = [];
        if (features.Officer)
            hints.Add("武将查询\n查询今日牢房：游戏名\n查询五维：武将名\n查询关系网：武将名");
        if (features.Record)
            hints.Add("战绩查询\n查询战绩／战损／抓捕／单挑／攻城／官职／城池／势力：名称\n查询名次");
        List<string> resources = [];
        if (features.Troops) AddResource("增加兵力：城市名", "troops");
        if (features.Gold) AddResource("增加金钱：城市名", "gold");
        if (features.Food) AddResource("增加粮草：城市名", "food");
        if (resources.Count > 0) hints.Add("城市资源\n" + string.Join("\n", resources));
        if (hints.Count == 0) hints.Add("当前功能均已关闭");
        if (!string.IsNullOrWhiteSpace(additionalRules)) hints.Add("直播规则\n" + additionalRules.Trim());
        return string.Join("\n\n", hints);

        void AddResource(string command, string key)
        {
            resources.Add(command);
            if (describeResource is not null) resources.Add(describeResource(key));
        }
    }

    /// <summary>Dead officers get the record-database detail appended, as in the Python assistant.</summary>
    internal static bool OfficerResultNeedsDeathDetail(string result)
        => result.Contains("：地府", StringComparison.Ordinal)
           || result.Contains("：已死亡", StringComparison.Ordinal);
}
