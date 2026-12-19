namespace LiKanhaiTools;

internal static class FormationCopy
{
    public static string WriteCopy(string input, string output, byte[] bytes, Func<string, string> report)
    {
        output = Path.GetFullPath(output);
        if (string.Equals(Path.GetFullPath(input), output, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请为副本选择新的文件名。");
        var reportPath = output + ".report.json";
        if (File.Exists(output) || File.Exists(reportPath))
            throw new IOException("目标文件或同名报告已存在，请选择新的文件名。");

        var reportText = report(output);
        using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
        bool reportCreated = false;
        try
        {
            stream.Write(bytes);
            stream.Dispose();
            using var reportStream = new FileStream(reportPath, FileMode.CreateNew, FileAccess.Write);
            reportCreated = true;
            using var writer = new StreamWriter(reportStream);
            writer.Write(reportText);
        }
        catch
        {
            stream.Dispose();
            File.Delete(output);
            if (reportCreated) File.Delete(reportPath);
            throw;
        }
        return output;
    }
}
