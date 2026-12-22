using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LiKanhaiTools.Native.Records.Capture.Probes;

/// <summary>
/// Detached copy of the former CaptureGuard lifecycle. It runs as a second
/// instance of the *same* native EXE, so the product still ships one binary.
/// A parent crash requests cooperative worker detach before touching bytes.
/// </summary>
internal static class ProbeGuard
{
    private const uint Synchronize = 0x00100000;
    private const uint ProcessReadWrite = 0x0400 | 0x0010 | 0x0020 | 0x0008;
    private const uint PageExecuteReadWrite = 0x40;
    private const uint WaitObject0 = 0;
    private const uint WaitTimeout = 0x102;

    internal static int Run(string[] args)
    {
        if (args.Length < 8 || !int.TryParse(args[1], out int gamePid) ||
            !int.TryParse(args[2], out int workerPid) || !int.TryParse(args[3], out int parentPid) ||
            !ulong.TryParse(args[6].Replace("0x", "", StringComparison.OrdinalIgnoreCase),
                System.Globalization.NumberStyles.HexNumber, null, out ulong moduleBase))
            return 2;
        string logPath = args[0];
        string stopPath = args[4];
        string gameExePath = args[5];
        if (!File.Exists(gameExePath) || moduleBase < 0x10000) return 2;
        var breakpoints = ParseBreakpoints(args);
        if (breakpoints is null) return 2;

        using var log = new StreamWriter(new FileStream(logPath, FileMode.Append, FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete)) { AutoFlush = true };
        void Say(string message) => log.WriteLine($"{DateTimeOffset.Now:O} {message}");
        IntPtr worker = IntPtr.Zero;
        IntPtr parent = IntPtr.Zero;
        try
        {
            worker = OpenProcess(Synchronize, false, workerPid);
            parent = OpenProcess(Synchronize, false, parentPid);
            if (worker == IntPtr.Zero || parent == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenProcess worker/parent");
            Say($"GUARD READY helper={workerPid} parent={parentPid} game={gamePid}");
            WaitForWorker(worker, parent, stopPath, Say);
            Restore(gamePid, gameExePath, moduleBase, breakpoints, Say);
            Say("GUARD COMPLETE");
            return 0;
        }
        catch (Exception error)
        {
            Say("【错误】探针守护：" + error);
            return 21;
        }
        finally
        {
            if (worker != IntPtr.Zero) CloseHandle(worker);
            if (parent != IntPtr.Zero) CloseHandle(parent);
        }
    }

    private static List<(ulong Address, byte Original)>? ParseBreakpoints(string[] args)
    {
        var breakpoints = new List<(ulong Address, byte Original)>();
        foreach (string token in args.Skip(7))
        {
            string[] parts = token.Split(':', 2);
            if (parts.Length != 2 || !ulong.TryParse(parts[0], System.Globalization.NumberStyles.HexNumber,
                    null, out ulong address) ||
                !byte.TryParse(parts[1], System.Globalization.NumberStyles.HexNumber, null, out byte original) ||
                address < 0x10000 || original == 0xCC)
                return null;
            breakpoints.Add((address, original));
        }
        if (breakpoints.Count is < 1 or > 4 || breakpoints.Select(item => item.Address).Distinct().Count() != breakpoints.Count)
            return null;
        return breakpoints;
    }

    private static void WaitForWorker(IntPtr worker, IntPtr parent, string stopPath, Action<string> say)
    {
        bool stopRequested = false;
        while (true)
        {
            uint result = WaitForSingleObject(worker, 20);
            if (result == WaitObject0) break;
            if (result != WaitTimeout)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WaitForSingleObject worker");
            if (stopRequested) continue;
            uint parentState = WaitForSingleObject(parent, 0);
            if (parentState == WaitTimeout) continue;
            if (parentState != WaitObject0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WaitForSingleObject parent");
            File.WriteAllText(stopPath, "parent-exited\n");
            stopRequested = true;
            say("父进程已退出，已请求探针协作解除断点。");
        }
    }

    private static void Restore(int gamePid, string gameExePath, ulong moduleBase,
        IReadOnlyList<(ulong Address, byte Original)> breakpoints,
        Action<string> say)
    {
        Process gameProcess;
        try { gameProcess = Process.GetProcessById(gamePid); }
        catch (ArgumentException) { say("游戏已退出，无需恢复断点。"); return; }
        using (gameProcess)
        {
            if (gameProcess.HasExited) { say("游戏已退出，无需恢复断点。"); return; }
            ProcessModule module = gameProcess.MainModule
                ?? throw new InvalidOperationException("守护无法读取游戏主模块。");
            if (!Path.GetFullPath(module.FileName).Equals(Path.GetFullPath(gameExePath),
                    StringComparison.OrdinalIgnoreCase) ||
                unchecked((ulong)module.BaseAddress.ToInt64()) != moduleBase)
                throw new InvalidOperationException("游戏 PID 已变化；守护拒绝向其他进程写入断点字节。");
            IntPtr game = OpenProcess(ProcessReadWrite, false, gamePid);
            if (game == IntPtr.Zero)
            {
                // The game has already exited; a stale breakpoint cannot survive it.
                try { using var exited = Process.GetProcessById(gamePid); if (!exited.HasExited) throw new Win32Exception(Marshal.GetLastWin32Error()); }
                catch (ArgumentException) { say("游戏已退出，无需恢复断点。"); return; }
                throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenProcess game");
            }
            try
            {
                if (!CheckRemoteDebuggerPresent(game, out bool debugger))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CheckRemoteDebuggerPresent");
                if (debugger)
                    throw new InvalidOperationException("发现其他调试器，拒绝修改其断点。");
                var errors = new List<Exception>();
                foreach (var (address, original) in breakpoints)
                {
                    try
                    {
                        byte current = ReadByte(game, address);
                        if (current == original) { say($"0x{address:X}: already-original"); continue; }
                        if (current != 0xCC)
                            throw new InvalidOperationException($"0x{address:X} 当前字节 0x{current:X2} 不属于本探针，拒绝覆盖。");
                        WriteByte(game, address, original);
                        if (ReadByte(game, address) != original)
                            throw new IOException($"0x{address:X} 断点恢复后回读不一致。");
                        say($"0x{address:X}: restored 0x{original:X2}");
                    }
                    catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException)
                    {
                        errors.Add(error);
                    }
                }
                if (errors.Count > 0) throw new AggregateException("部分断点未能恢复", errors);
            }
            finally { CloseHandle(game); }
        }
    }

    private static byte ReadByte(IntPtr process, ulong address)
    {
        var result = new byte[1];
        if (!ReadProcessMemory(process, Address(address), result, 1, out nuint read) || read != 1)
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"ReadProcessMemory 0x{address:X}");
        return result[0];
    }

    internal static void WriteByte(IntPtr process, ulong address, byte value)
    {
        IntPtr pointer = Address(address);
        if (!VirtualProtectEx(process, pointer, 1, PageExecuteReadWrite, out uint previous))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "VirtualProtectEx");
        try
        {
            if (!WriteProcessMemory(process, pointer, [value], 1, out nuint written) || written != 1)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WriteProcessMemory");
            if (!FlushInstructionCache(process, pointer, 1))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "FlushInstructionCache");
        }
        finally
        {
            if (!VirtualProtectEx(process, pointer, 1, previous, out _))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "VirtualProtectEx restore");
        }
    }

    private static IntPtr Address(ulong address) => new(unchecked((long)address));

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CheckRemoteDebuggerPresent(IntPtr process, out bool present);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualProtectEx(IntPtr process, IntPtr address, nuint length, uint protection, out uint oldProtection);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, [Out] byte[] bytes, nuint length, out nuint read);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] bytes, nuint length, out nuint written);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, nuint length);
}
