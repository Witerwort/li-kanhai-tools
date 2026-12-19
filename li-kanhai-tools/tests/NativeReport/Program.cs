using LiKanhaiTools.Native.Records;

if (args.Length != 3) throw new ArgumentException("Usage: NativeReport <database> <campaign> <output>");
new RecordExcelExportService(args[0]).Export(args[1], args[2]);
if (!File.Exists(args[2]) || new FileInfo(args[2]).Length < 1000)
    throw new Exception("Excel report was not written");
Console.WriteLine($"PASS native Excel export: {args[2]}");
