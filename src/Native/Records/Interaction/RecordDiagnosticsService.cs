namespace LiKanhaiTools.Native.Records.Interaction;

internal sealed record RecordDiagnosticLight(string Name, bool Ok, string Detail);

internal sealed record RecordDiagnosticsResult(IReadOnlyList<RecordDiagnosticLight> Lights,
    string Report)
{
    /// <summary>Readiness conclusion shown under the lights (diagnostics.py's self-check idea).</summary>
    public string Conclusion
    {
        get
        {
            int failed = Lights.Count(light => !light.Ok);
            return failed == 0 ? "自检通过：数据库可读，原生采集宿主已就绪。" : $"自检发现 {failed} 项异常，见下方明细。";
        }
    }
}

/// <summary>
/// Read-only diagnostics for the native recorder: database quick check and in-process host state.
/// The legacy Python engine's engine_status.json and monitor-*.log are not produced by this host.
/// It never writes, runs SAVEPOINT or touches the game.
/// </summary>
internal static class RecordDiagnosticsService
{
    public static RecordDiagnosticsResult Inspect(string databasePath, string hostStatusText, bool hostConnected)
    {
        var lights = new List<RecordDiagnosticLight>();
        var lines = new List<string>();
        string fullPath = "";
        try { fullPath = Path.GetFullPath(databasePath); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { }

        // 1) database file / schema / quick check (read-only)
        bool fileOk = fullPath.Length > 0 && File.Exists(fullPath);
        lights.Add(new RecordDiagnosticLight("数据库文件", fileOk, fileOk ? fullPath : "文件不存在"));
        if (fileOk)
        {
            CheckDatabase(fullPath, lights);
        }
        else
        {
            lights.Add(new RecordDiagnosticLight("库结构", false, "数据库不存在"));
            lights.Add(new RecordDiagnosticLight("只读自检", false, "数据库不存在"));
        }

        // 2) capture host
        lights.Add(new RecordDiagnosticLight("采集宿主", hostConnected, hostStatusText));

        lines.Add("== 自检 ==");
        lines.AddRange(lights.Select(light => $"[{(light.Ok ? "正常" : "异常")}] {light.Name}：{light.Detail}"));
        return new RecordDiagnosticsResult(lights, string.Join(Environment.NewLine, lines));
    }

    private static void CheckDatabase(string fullPath, List<RecordDiagnosticLight> lights)
    {
        try
        {
            var store = new RecordReadService(fullPath);
            using var db = store.Open();
            bool quick = false;
            string detail = "";
            try
            {
                using var query = db.Prepare("PRAGMA quick_check(1)");
                quick = query.Step() && string.Equals(query.Text(0), "ok", StringComparison.OrdinalIgnoreCase);
                if (!quick) detail = query.Text(0) ?? "quick_check 未通过";
            }
            catch (RecordReadException error)
            {
                detail = error.Message;
            }
            lights.Add(new RecordDiagnosticLight("库结构", true, "必需表齐全（campaigns/battle_events/entities/events/siege_damage_observations）"));
            lights.Add(new RecordDiagnosticLight("只读自检", quick, quick ? "quick_check = ok" : detail));
        }
        catch (RecordReadException error)
        {
            lights.Add(new RecordDiagnosticLight("库结构", false, error.Message));
            lights.Add(new RecordDiagnosticLight("只读自检", false, "无法打开数据库"));
        }
    }
}
