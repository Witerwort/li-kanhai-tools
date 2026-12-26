using LiKanhaiTools.Native.Game;

internal static class OfficerRelationsContracts
{
    public static void Run(Action<bool, string> check)
    {
        NativeGameReader.OfficerRelationProfile[] people =
        [
            new(1, "刘备", 0, 7, [10, 10, 0, 1], []),
            new(2, "关羽", 0, 7, [], []),
            new(10, "赵云", 11, 7, [12, 12, 0, 10, 9999], [13, 13, 0, 10, 8888]),
            new(11, "马云禄", 10, 0, [], []),
            new(12, "诸葛亮", 0, 0, [], []),
            new(13, "曹操", 0, 0, [14], []),
            new(14, "夏侯惇", 0, 0, [], [10, 10]),
            new(20, "无双", 20, 0, [0, 20, 9999], [0, 20, 8888]),
            new(21, "孤勇", 9999, 0, [12], []),
        ];

        string full = NativeGameReader.FormatOfficerRelations(10, people);
        check(full == "赵云关系网：配偶：马云禄；义兄弟：刘备、关羽；亲爱：诸葛亮；厌恶：曹操；被亲爱：刘备；被厌恶：夏侯惇",
            "F02 relations full bidirectional formatting: " + full);

        string partial = NativeGameReader.FormatOfficerRelations(13, people);
        check(partial == "曹操关系网：亲爱：夏侯惇；被厌恶：赵云",
            "F02 relations omits empty dimensions and ignores zero sworn group: " + partial);

        string invalidSpouse = NativeGameReader.FormatOfficerRelations(21, people);
        check(invalidSpouse == "孤勇关系网：亲爱：诸葛亮",
            "F02 relations filters invalid spouse id: " + invalidSpouse);

        string empty = NativeGameReader.FormatOfficerRelations(20, people);
        check(empty == "无双关系网：暂无关系记录",
            "F02 relations empty fallback with self/zero/invalid filtering: " + empty);
    }
}
