namespace LiKanhaiTools.Native.Records.Capture.Probes;

/// <summary>App.OnStartup calls this before constructing any WPF window.</summary>
internal static class ProbeCommandLine
{
    internal const string WorkerSwitch = "--capture-probe-worker";
    internal const string GuardSwitch = "--capture-probe-guard";

    internal static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length == 0) return false;
        if (args[0] == GuardSwitch)
        {
            try { exitCode = ProbeGuard.Run(args[1..]); }
            catch (Exception error)
            {
                try
                {
                    if (args.Length > 1)
                        File.AppendAllText(args[1], "【错误】探针守护启动：" + error + Environment.NewLine);
                }
                catch (IOException) { }
                exitCode = 21;
            }
            return true;
        }
        if (args[0] != WorkerSwitch) return false;
        if (args.Length < 6) { exitCode = 2; return true; }
        try
        {
            using var log = new StreamWriter(new FileStream(args[1], FileMode.Append, FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete)) { AutoFlush = true };
            Console.SetOut(log);
            Console.SetError(log);
            string startSignal = args[2];
            string stopSignal = args[3];
            DateTime deadline = DateTime.UtcNow.AddSeconds(12);
            while (!File.Exists(startSignal) && !File.Exists(stopSignal) && DateTime.UtcNow < deadline)
                Thread.Sleep(20);
            if (!File.Exists(startSignal) || File.Exists(stopSignal))
            {
                Console.Error.WriteLine("【错误】探针启动闸门未放行；未附加游戏调试器。");
                exitCode = 22;
            }
            else
            {
                exitCode = ProbeWorker.Run(args[4..]);
            }
        }
        catch (Exception error)
        {
            try { File.AppendAllText(args[1], "【错误】探针工作进程：" + error + Environment.NewLine); }
            catch (IOException) { }
            exitCode = 21;
        }
        return true;
    }
}
