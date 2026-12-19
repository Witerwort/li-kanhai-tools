using QuhaiSharedEditor;

namespace LiKanhaiTools;

internal sealed class FormationStore : IFormationStore
{
    private sealed class Document(SharedScenarioDocument source) : IFormationDocument
    {
        public SharedScenarioDocument Source { get; } = source;
        public string InputPath => Source.InputPath;
        public int ByteCount => Source.OriginalBytes.Length;
        public IReadOnlyList<FormationData> Formations { get; } = source.Formations.Select(row =>
            new FormationData(row.Definition.Id, row.Definition.Name, row.Definition.Pinyin,
                row.Definition.PhysicalIndex, row.Role, row.Values)).ToArray();
    }

    public FormationCopyPlan PrepareCopy(string input)
    {
        var result = FormationRuntimePatch.Build(input);
        return new FormationCopyPlan(result.Bytes, output =>
            FormationRuntimePatch.CreateReportJson(input, output, result));
    }

    public IFormationDocument Load(string path) => new Document(SharedScenarioCodec.Load(path, verifyIntegrity: false));
    public int Save(IFormationDocument source, Dictionary<int, IReadOnlyDictionary<string, int>> changes) =>
        SharedScenarioCodec.SaveInPlace(((Document)source).Source, changes);
    public string Label(string field) => SharedScenarioCodec.Fields[field].Label;
    public bool Valid(string field, int value) => SharedScenarioCodec.IsFieldValueValid(field, value);
}
