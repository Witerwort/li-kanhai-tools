using System.Data;
using LiKanhaiTools.Native.Records;

if (args.Length != 2) throw new ArgumentException("Expected <database> <campaign>");
string database = args[0], campaign = args[1];
var details = new RecordDetailService(database);
var query = new RecordQueryPageService(database);
var forces = query.GetForces(campaign).ToDictionary(x => x.ForceId, x => x.Name);
var inputs = new (string Kind, object Rows)[]
{
    ("单挑", details.GetDuels(campaign)),
    ("抓捕", details.GetCaptures(campaign)),
    ("攻城", details.GetCityFalls(campaign)),
    ("攻城伤害", details.GetSiegeDamage(campaign)),
    ("武将战绩", details.GetOfficerAggregates(campaign)),
    ("势力查询", query.GetForces(campaign)),
    ("城池查询", query.GetCities(campaign)),
    ("城池战损", query.GetCityHarm(campaign)),
    ("武将查询", query.GetOfficers(campaign)),
    ("最近战绩", details.GetTimeline(campaign)),
};
foreach (var (kind, rows) in inputs)
{
    DataTable table = RecordDetailPresentation.Build(kind, rows, forces);
    if (table.Columns.Count == 0) throw new Exception($"{kind}: no columns");
    if (table.Columns.Cast<DataColumn>().Any(column => column.ColumnName.Any(char.IsAsciiLetter)))
        throw new Exception($"{kind}: English heading");
    if (table.Columns.Cast<DataColumn>().Any(column =>
            column.ColumnName.Contains("时间") || column.ColumnName.Contains("证据") ||
            column.ColumnName.Contains("编号")))
        throw new Exception($"{kind}: internal column visible");
    if (table.Rows.Count > 0 && table.Columns.Cast<DataColumn>().Any(column =>
            table.Rows.Cast<DataRow>().All(row => row.IsNull(column) ||
                row[column] is string text && string.IsNullOrWhiteSpace(text))))
        throw new Exception($"{kind}: empty column visible");
    Console.WriteLine($"{kind}: {table.Rows.Count} rows, {table.Columns.Count} Chinese columns");
}

DataTable harm = RecordDetailPresentation.Build("城池战损", query.GetCityHarm(campaign));
if (harm.Columns["兵力损失"]?.DataType != typeof(long))
    throw new Exception("Numeric columns must sort by number");
Console.WriteLine("PASS: user-facing record tables keep query counts and hide internal fields");
