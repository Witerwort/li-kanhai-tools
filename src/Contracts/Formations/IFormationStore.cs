namespace LiKanhaiTools;

internal sealed record FormationData(int Id, string Name, string Pinyin, int PhysicalIndex,
    string Role, IReadOnlyDictionary<string, int> Values);

internal interface IFormationDocument
{
    string InputPath { get; }
    int ByteCount { get; }
    IReadOnlyList<FormationData> Formations { get; }
}

// 由后台构建操作交给一次副本写入。报告接收绝对输出路径，与副本共用同一次构建结果。
internal sealed record FormationCopyPlan(byte[] Bytes, Func<string, string> Report);

internal interface IFormationStore
{
    // 旧的只编辑剧本的适配器没有生成副本的能力。
    FormationCopyPlan PrepareCopy(string input) =>
        throw new NotSupportedException("当前阵型服务不支持生成副本。");

    IFormationDocument Load(string path);
    int Save(IFormationDocument source, Dictionary<int, IReadOnlyDictionary<string, int>> changes);
    string Label(string field);
    bool Valid(string field, int value);
}
