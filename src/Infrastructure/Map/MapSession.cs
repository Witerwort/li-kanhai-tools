using System.Diagnostics;

namespace LiKanhaiTools;

internal sealed class MapSession : IMapSession
{
    private Process? _process;
    private long _generation;
    public bool Running => _process is { HasExited: false };

    public void Stop()
    {
        ++_generation;
        if (_process is not { } process) return;
        try
        {
            if (!process.HasExited) process.Kill();
        }
        catch (InvalidOperationException) when (process.HasExited) { }
        _process = null;
        process.Dispose();
    }

    public async Task<(string EditorRoot, Uri Url)> StartAsync(string root, Action<string> report,
        Action<Action> dispatch, Action exited)
    {
        Stop();
        long generation = _generation;
        void CheckCurrent()
        {
            if (_generation != generation) throw new OperationCanceledException("地图启动已停止。");
        }
        string editorRoot = await Task.Run(MapEditorBundle.Prepare);
        CheckCurrent();
        string script = Path.Combine(editorRoot, "map-3d-editor", "editor.py");
        if (!File.Exists(script)) throw new FileNotFoundException("当前构建缺少三维编辑器文件。");
        report("正在查找可用的 Python 环境…");
        string python = await MapEditorPython.FindAsync(editorRoot);
        CheckCurrent();
        var info = MapEditorPython.StartInfo(python);
        info.WorkingDirectory = Path.GetDirectoryName(script)!;
        foreach (string arg in new[] { "-B", "-X", "utf8", script, "--game", root, "--port", "0",
                     "--export-root", Path.Combine(AppContext.BaseDirectory, "地图导出"),
                     "--baseline-root", Path.Combine(AppContext.BaseDirectory, "原始地图"),
                     "--profile-root", Path.Combine(AppContext.BaseDirectory, "地图方案") })
            info.ArgumentList.Add(arg);
        if (Environment.ProcessPath is { } executable)
        {
            info.ArgumentList.Add("--scenario-codec");
            info.ArgumentList.Add(executable);
        }
        report("正在读取原生高度和贴图…");
        CheckCurrent();
        var process = Process.Start(info) ?? throw new IOException("三维编辑器未能启动。");
        _process = process;
        process.Exited += (_, _) => dispatch(() =>
        {
            if (ReferenceEquals(_process, process)) exited();
        });
        process.EnableRaisingEvents = true;
        Uri url = await ReadyAsync(process);
        CheckCurrent();
        if (process.HasExited) throw new IOException("地图服务在初始化时退出。");
        return (editorRoot, url);
    }

    private static async Task<Uri> ReadyAsync(Process process)
    {
        Task<string> errors = process.StandardError.ReadToEndAsync();
        string? ready = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(90));
        if (ready is null || !ready.StartsWith("EDITOR_READY ", StringComparison.Ordinal)
            || !Uri.TryCreate(ready["EDITOR_READY ".Length..], UriKind.Absolute, out Uri? url)
            || url.Scheme != "http" || url.Host != "127.0.0.1")
            throw new IOException(ready is null ? MapDiagnostics.LastError(await errors) : "三维编辑器未返回本机地址。");
        return url;
    }
}
