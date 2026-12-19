using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiKanhaiTools.Native.Commands;
using LiKanhaiTools.Native.Records;

if (args.Length != 4)
    throw new ArgumentException("Expected <database> <campaign> <input-json> <output-json>");
var service = new NativeRecordQueryService(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);
var inputs = JsonSerializer.Deserialize<string[]>(File.ReadAllText(args[2], Encoding.UTF8)) ?? [];
var results = new List<string>();
foreach (var input in inputs)
{
    if (input.StartsWith("死亡记录：", StringComparison.Ordinal))
        results.Add(service.DeathRecordDetail(input[5..], args[0], args[1]));
    else if (DanmakuCommands.ParseRecordCommand(input) is { } command)
        results.Add(service.Query(command, args[0], args[1]));
    else results.Add("<invalid-command>");
}
if (results.Any(result => Regex.IsMatch(result, @"\b(?:20\d\d-)?\d\d-\d\d\s+\d\d:\d\d\b")))
    throw new Exception("弹幕战绩回复不应含时间戳");
File.WriteAllText(args[3], JsonSerializer.Serialize(results), new UTF8Encoding(false));
Console.WriteLine($"PASS: {results.Count} native record queries");
