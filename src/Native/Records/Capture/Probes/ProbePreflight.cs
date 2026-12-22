using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LiKanhaiTools.Native.Records.Capture.Probes;

internal static class ProbePreflight
{
    private const uint Access = 0x0400 | 0x0010 | 0x0020 | 0x0008;

    internal static void CheckAndRepair(int pid, string exePath, ulong moduleBase, ProbePlan plan)
    {
        using var process = Process.GetProcessById(pid);
        if (process.HasExited) throw new InvalidOperationException("游戏进程已退出。");
        using ProcessModule module = process.MainModule
            ?? throw new InvalidOperationException("无法取得游戏主模块。");
        if (!Path.GetFullPath(module.FileName).Equals(Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase) ||
            unchecked((ulong)module.BaseAddress.ToInt64()) != moduleBase)
            throw new InvalidOperationException("游戏 PID、主模块地址或 EXE 路径与探针计划不一致。");
        IntPtr handle = OpenProcess(Access, false, pid);
        if (handle == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenProcess probe preflight");
        try
        {
            if (!CheckRemoteDebuggerPresent(handle, out bool debugger))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CheckRemoteDebuggerPresent");
            if (debugger)
                throw new InvalidOperationException("游戏已被调试器或另一份抓捕探针附加，拒绝修改断点。");
            List<ProbeBreakpoint> points = [plan.Capture, plan.DuelStart, plan.DuelResult];
            if (plan.Defeat is { } defeat)
            {
                var signature = ProbePlanner.DefeatSignature;
                for (int i = 0; i < signature.Length; i++)
                {
                    byte actual = ReadByte(handle, defeat.Address - 9 + (ulong)i);
                    if (actual != signature[i] && !(i == 9 && actual == 0xCC))
                        throw new InvalidOperationException("击破分支与游戏文件不符，已停止探针。");
                }
                points.Add(defeat);
            }
            foreach (ProbeBreakpoint point in points)
            {
                if (point.Original == 0xCC)
                    throw new InvalidOperationException($"EXE 文件 0x{point.Rva:X} 原始字节就是 INT3，拒绝探针。");
                byte current = ReadByte(handle, point.Address);
                if (current == point.Original) continue;
                if (current != 0xCC)
                    throw new InvalidOperationException($"0x{point.Address:X} 运行字节 0x{current:X2} 与已验收 EXE 不符，拒绝覆盖。");
                // The old helper may have crashed after leaving its temporary INT3.
                // The breakpoint came from this process's actual EXE and its PE byte was verified.
                ProbeGuard.WriteByte(handle, point.Address, point.Original);
                if (ReadByte(handle, point.Address) != point.Original)
                    throw new IOException($"残留断点 0x{point.Address:X} 恢复后回读不一致。");
            }
        }
        finally { CloseHandle(handle); }
    }

    private static byte ReadByte(IntPtr process, ulong address)
    {
        byte[] bytes = new byte[1];
        if (!ReadProcessMemory(process, new IntPtr(unchecked((long)address)), bytes, 1, out nuint read) || read != 1)
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"ReadProcessMemory 0x{address:X}");
        return bytes[0];
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CheckRemoteDebuggerPresent(IntPtr process, out bool present);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, [Out] byte[] bytes, nuint length, out nuint read);
}
