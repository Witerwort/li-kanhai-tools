using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace LiKanhaiTools.Native.Records.Capture.Probes;

// Experimental capture probe. The one-byte breakpoint is restored on detach.
// The debugger explicitly keeps the game alive if this helper exits.
internal static class ProbeWorker
{
    const uint ProcessAccess = 0x0010 | 0x0020 | 0x0008 | 0x0400;
    const uint ThreadAccess = 0x0008 | 0x0010 | 0x0002;
    const uint DbgContinue = 0x00010002;
    const uint DbgExceptionNotHandled = 0x80010001;
    const uint ExceptionDebugEvent = 1;
    const uint CreateThreadDebugEvent = 2;
    const uint CreateProcessDebugEvent = 3;
    const uint ExitProcessDebugEvent = 5;
    const uint ExceptionBreakpoint = 0x80000003;
    const uint ExceptionSingleStep = 0x80000004;
    const uint ContextControlInteger = 0x00100003;
    const uint ContextDebugRegisters = 0x00100010;
    static volatile bool _stopping;

    internal static int Run(string[] args)
    {
        // Acquire before opening output or touching game instructions. The kernel
        // releases this mutex on exit, including a crash; no stale lock to delete.
        try
        {
            if (args.Length == 0 || !int.TryParse(args[0], out int pid)) return RunCore(args);
            using var owner = new Mutex(false, $@"Local\LiKanhaiCaptureProbe-{pid}");
            bool acquired;
            try { acquired = owner.WaitOne(0); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired)
            {
                Console.Error.WriteLine($"【错误】抓捕探针重复启动：游戏 PID={pid} 已有探针，本次取消；保留正在运行的探针。");
                return 20;
            }
            try { return RunCore(args); }
            finally { owner.ReleaseMutex(); }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"【错误】抓捕/单挑探针：{error.GetType().FullName}; HResult=0x{error.HResult:X8}; {error}");
            return 21;
        }
    }

    static int RunCore(string[] args)
    {
        if (args.Length is not (4 or 5 or 6 or 7 or 8 or 9) || !int.TryParse(args[0], out int pid) ||
            !ulong.TryParse(args[1].Replace("0x", "", StringComparison.OrdinalIgnoreCase),
                System.Globalization.NumberStyles.HexNumber, null, out ulong breakpoint) ||
            !int.TryParse(args[3], out int durationSeconds) || durationSeconds < 1)
        {
            Console.Error.WriteLine("Usage: CaptureHook <pid> <capture-breakpoint-hex> <output-jsonl> <duration-seconds> [stop-file] [duel-start-breakpoint-hex duel-result-breakpoint-hex] [watch-address-hex]");
            return 2;
        }
        if (!TryParseOptions(args, out var watchAddress, out var duelBreakpoint, out var duelResultBreakpoint))
            return 2;
        ulong defeat = 0, units = 0;
        if (args.Length == 9 &&
            (!ulong.TryParse(args[7].Replace("0x", "", StringComparison.OrdinalIgnoreCase),
                System.Globalization.NumberStyles.HexNumber, null, out defeat) ||
             !ulong.TryParse(args[8].Replace("0x", "", StringComparison.OrdinalIgnoreCase),
                System.Globalization.NumberStyles.HexNumber, null, out units) ||
             defeat < 0x10000 || units < 0x10000)) return 2;
        Console.CancelKeyPress += (_, eventArgs) => { eventArgs.Cancel = true; _stopping = true; };
        using var output = new StreamWriter(new FileStream(args[2], FileMode.Append, FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete)) { AutoFlush = true };
        IntPtr process = OpenProcess(ProcessAccess, false, pid);
        if (process == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "OpenProcess");
        var session = new Session(pid, process, output, breakpoint, watchAddress, duelBreakpoint, duelResultBreakpoint, defeat, units);
        return session.Run(args, durationSeconds);
    }

    private static bool TryParseOptions(string[] args, out ulong watchAddress,
        out ulong duelBreakpoint, out ulong duelResultBreakpoint)
    {
        watchAddress = duelBreakpoint = duelResultBreakpoint = 0;
        if (args.Length is 6 or 8 &&
            !ulong.TryParse(args[^1].Replace("0x", "", StringComparison.OrdinalIgnoreCase),
                System.Globalization.NumberStyles.HexNumber, null, out watchAddress))
            return false;
        bool hasDuel = args.Length is 7 or 8 or 9;
        if (hasDuel && !ulong.TryParse(args[5].Replace("0x", "", StringComparison.OrdinalIgnoreCase),
                System.Globalization.NumberStyles.HexNumber, null, out duelBreakpoint))
            return false;
        if (hasDuel && !ulong.TryParse(args[6].Replace("0x", "", StringComparison.OrdinalIgnoreCase),
                System.Globalization.NumberStyles.HexNumber, null, out duelResultBreakpoint))
            return false;
        return true;
    }

    // 每次调用独占事件状态，原有取消标志仍由进程共享。
    private sealed class Session(int pid, IntPtr process, StreamWriter output, ulong breakpoint,
        ulong watchAddress, ulong duelBreakpoint, ulong duelResultBreakpoint, ulong defeat, ulong units)
    {
        private bool defeatArmed;
        private bool armed = false, duelArmed = false, duelResultArmed = false;
        private byte original = 0, duelOriginal = 0, duelResultOriginal = 0, siegeOriginal = 0;
        private uint steppingThread = 0;
        private ulong steppingAddress = 0;
        private readonly System.Collections.Generic.List<uint> watchedThreads = new();

        internal int Run(string[] args, int durationSeconds)
        {
            bool attached = false;
            IntPtr eventBuffer = Marshal.AllocHGlobal(1024);
            try
            {
                if (!DebugActiveProcess((uint)pid)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "DebugActiveProcess");
                attached = true;
                if (!DebugSetProcessKillOnExit(false))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "DebugSetProcessKillOnExit");
                var deadline = DateTime.UtcNow.AddSeconds(durationSeconds);
                Console.WriteLine($"attached pid {pid}; breakpoint 0x{breakpoint:X}; game survives debugger exit");
                ProcessEvents(args, deadline, eventBuffer);
            }
            finally
            {
                if (watchAddress != 0)
                {
                    foreach (uint tid in watchedThreads)
                    {
                        try { SetHardwareBreakpoint(tid, 0, 0); } catch { /* thread gone */ }
                    }
                }
                var failures = new List<Exception>();
                void Restore(bool active, ulong address, byte value)
                {
                    if (!active) return;
                    try { Patch(process, address, value); }
                    catch (System.ComponentModel.Win32Exception error) { failures.Add(error); }
                }
                Restore(defeatArmed, defeat, 0x44);
                Restore(armed, breakpoint, original);
                Restore(duelArmed, duelBreakpoint, duelOriginal);
                Restore(duelResultArmed, duelResultBreakpoint, duelResultOriginal);
                if (attached && !DebugActiveProcessStop((uint)pid))
                    failures.Add(new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "DebugActiveProcessStop"));
                Marshal.FreeHGlobal(eventBuffer);
                CloseHandle(process);
                if (failures.Count > 0) throw new AggregateException("断点恢复待守护复核", failures);
                Console.WriteLine("detached; original game instruction restored");
            }
            return 0;
        }

        private void ProcessEvents(string[] args, DateTime deadline, IntPtr eventBuffer)
        {
            while ((!_stopping && DateTime.UtcNow < deadline &&
                    (args.Length < 5 || !File.Exists(args[4]))) || steppingThread != 0)
            {
                if (!WaitForDebugEvent(eventBuffer, 100))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 121) continue; // ERROR_SEM_TIMEOUT
                    throw new System.ComponentModel.Win32Exception(error, "WaitForDebugEvent");
                }
                uint eventCode = unchecked((uint)Marshal.ReadInt32(eventBuffer, 0));
                uint eventPid = unchecked((uint)Marshal.ReadInt32(eventBuffer, 4));
                uint threadId = unchecked((uint)Marshal.ReadInt32(eventBuffer, 8));
                uint status = DbgContinue;
                try
                {
                    Dispatch(eventCode, threadId, eventBuffer, ref status);
                }
                finally
                {
                    if (!ContinueDebugEvent(eventPid, threadId, status))
                        Console.Error.WriteLine($"ContinueDebugEvent failed: {Marshal.GetLastWin32Error()}");
                }
            }
        }

        private void Dispatch(uint eventCode, uint threadId, IntPtr eventBuffer, ref uint status)
        {
            if (eventCode == CreateThreadDebugEvent && watchAddress != 0)
            {
                watchedThreads.Add(threadId);
                ArmHardwareBreakpoint(threadId, watchAddress);
            }
            if (eventCode == CreateProcessDebugEvent && !armed)
                OnCreated();
            else if (eventCode == ExceptionDebugEvent)
                OnException(threadId, eventBuffer, ref status);
            if (eventCode == ExitProcessDebugEvent) _stopping = true;
        }

        private void OnCreated()
        {
            if (defeat != 0)
            {
                var signature = ProbePlanner.DefeatSignature;
                if (!Read(process, defeat - 9, signature.Length).AsSpan().SequenceEqual(signature))
                    throw new InvalidDataException("击破结算特征与运行版本不一致，停止采集。");
                Patch(process, defeat, 0xCC);
                defeatArmed = true;
            }
            original = Read(process, breakpoint, 1)[0];
            Patch(process, breakpoint, 0xCC);
            armed = true;
            Console.WriteLine($"breakpoint armed; original byte 0x{original:X2}");
            if (duelBreakpoint != 0)
            {
                duelOriginal = Read(process, duelBreakpoint, 1)[0];
                Patch(process, duelBreakpoint, 0xCC);
                duelArmed = true;
                Console.WriteLine($"duel-start breakpoint armed at 0x{duelBreakpoint:X}");
            }
            if (duelResultBreakpoint != 0)
            {
                duelResultOriginal = Read(process, duelResultBreakpoint, 1)[0];
                Patch(process, duelResultBreakpoint, 0xCC);
                duelResultArmed = true;
                Console.WriteLine($"duel-result breakpoint armed at 0x{duelResultBreakpoint:X}");
            }
            Console.WriteLine($"READY capture=1 duel={(duelArmed && duelResultArmed ? 1 : 0)} pid={pid}");
            // watchAddress 现在作为硬件写断点使用（不修改游戏指令）。
        }

        private void OnException(uint threadId, IntPtr eventBuffer, ref uint status)
        {
            uint code = unchecked((uint)Marshal.ReadInt32(eventBuffer, 16));
            ulong address = unchecked((ulong)Marshal.ReadInt64(eventBuffer, 32));
            if (code == ExceptionBreakpoint && (address == breakpoint || address == duelBreakpoint || address == duelResultBreakpoint || address == defeat || address == watchAddress))
                RecordEvent(threadId, address);
            else if (code == ExceptionSingleStep && watchAddress != 0 && threadId != steppingThread)
                RecordObservation(threadId);
            else if (code == ExceptionSingleStep && threadId == steppingThread)
                CompleteStep(threadId);
            else if (code != ExceptionBreakpoint) status = DbgExceptionNotHandled;
        }

        private void RecordEvent(uint threadId, ulong address)
        {
            IntPtr thread = OpenThread(ThreadAccess, false, threadId);
            if (thread == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "OpenThread");
            try
            {
                IntPtr raw = Marshal.AllocHGlobal(1264);
                try
                {
                    IntPtr context = new((raw.ToInt64() + 15) & ~15L);
                    Marshal.WriteInt32(context, 48, unchecked((int)ContextControlInteger));
                    if (!GetThreadContext(thread, context)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "GetThreadContext");
                    // 采样和文件 I/O 可能失败。先恢复游戏指令和 RIP，再读取本次冻结的参数。
                    Patch(process, address, address == breakpoint ? original :
                          address == duelBreakpoint ? duelOriginal :
                          address == duelResultBreakpoint ? duelResultOriginal : address == defeat ? (byte)0x44 : siegeOriginal);
                    if (address == breakpoint) armed = false;
                    else if (address == duelBreakpoint) duelArmed = false;
                    else if (address == duelResultBreakpoint) duelResultArmed = false;
                    else if (address == defeat) defeatArmed = false;
                    Marshal.WriteInt64(context, 248, unchecked((long)address)); // RIP before INT3
                    Marshal.WriteInt32(context, 68, Marshal.ReadInt32(context, 68) | 0x100); // trap flag
                    if (!SetThreadContext(thread, context)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "SetThreadContext");
                    steppingThread = threadId;
                    steppingAddress = address;
                    try
                    {
                        string line = EventLine(threadId, address, context);
                        output.WriteLine(line);
                        Console.WriteLine(line);
                    }
                    catch (System.ComponentModel.Win32Exception error)
                    {
                        Console.Error.WriteLine($"本次战绩证据读取失败，已放弃该条。{error.Message}");
                    }
                    catch (IOException)
                    {
                        // 检查点单步完成再停止，避免留下未复位的跟踪标志。
                        _stopping = true;
                    }
                }
                finally { Marshal.FreeHGlobal(raw); }
            }
            finally { CloseHandle(thread); }
        }

        private string EventLine(uint threadId, ulong address, IntPtr context)
        {
            if (address == defeat) return DefeatLine(context);
            if (address == breakpoint)
            {
                ulong victimPointer = unchecked((ulong)Marshal.ReadInt64(context, 160)); // RBP
                ulong unitPointer = unchecked((ulong)Marshal.ReadInt64(context, 240));   // R15
                ushort victim = ReadUInt16(process, victimPointer + 0x10);
                ushort leader = unitPointer != 0 ? ReadUInt16(process, unitPointer + 0x12) : (ushort)0;
                return JsonSerializer.Serialize(new { event_type = "capture", observed_at = DateTime.UtcNow.ToString("O"), pid,
                    thread_id = threadId, call_rva_address = $"0x{breakpoint:X}", victim_id = victim,
                    unit_leader_id = leader, person_pointer = $"0x{victimPointer:X}",
                    unit_pointer = $"0x{unitPointer:X}" });
            }
            else if (address == duelBreakpoint)
            {
                ulong inputPointer = unchecked((ulong)Marshal.ReadInt64(context, 136)); // RDX
                byte[] input = Read(process, inputPointer, 16);
                ulong firstPointer = BitConverter.ToUInt64(input, 0);
                ulong secondPointer = BitConverter.ToUInt64(input, 8);
                ushort firstId = ReadUInt16(process, firstPointer + 0x10);
                ushort secondId = ReadUInt16(process, secondPointer + 0x10);
                return JsonSerializer.Serialize(new { event_type = "duel_started", observed_at = DateTime.UtcNow.ToString("O"), pid,
                    thread_id = threadId, call_rva_address = $"0x{duelBreakpoint:X}",
                    first_id = firstId, second_id = secondId,
                    first_pointer = $"0x{firstPointer:X}", second_pointer = $"0x{secondPointer:X}" });
            }
            else if (address == duelResultBreakpoint)
            {
                return DuelResultLine(threadId, context);
            }
            else
            {
                ulong cityPointer = unchecked((ulong)Marshal.ReadInt64(context, 168)); // RSI
                ulong unitPointer = unchecked((ulong)Marshal.ReadInt64(context, 232)); // R14
                ushort cityId = cityPointer != 0 ? ReadUInt16(process, cityPointer + 0x4E) : (ushort)0;
                ushort leaderId = unitPointer != 0 ? ReadUInt16(process, unitPointer + 0x12) : (ushort)0;
                long newValue = unchecked((long)Marshal.ReadInt64(context, 144)) & 0xFFFF; // RBX low 16
                long damage = unchecked((long)Marshal.ReadInt64(context, 136));            // RDX
                return JsonSerializer.Serialize(new { event_type = "siege_hit", observed_at = DateTime.UtcNow.ToString("O"), pid,
                    thread_id = threadId, call_rva_address = $"0x{watchAddress:X}",
                    city_id = cityId, leader_id = leaderId,
                    damage = (int)(damage & 0xFFFFFFFF), new_value = newValue,
                    city_pointer = $"0x{cityPointer:X}", unit_pointer = $"0x{unitPointer:X}" });
            }
        }

        private string DefeatLine(IntPtr context)
        {
            ulong stack = unchecked((ulong)Marshal.ReadInt64(context, 152));
            ulong victim = unchecked((ulong)Marshal.ReadInt64(context, 168));
            byte[] args = Read(process, stack, 0xC4);
            int slot = BitConverter.ToInt32(args, 0xA8);
            int sourceType = BitConverter.ToInt32(args, 0xB8);
            int source = BitConverter.ToInt32(args, 0xC0);
            if (!UnitDefeatEvidence.IsUnit(BitConverter.ToInt32(args, 0xA0), slot, BitConverter.ToInt32(args, 0x30)) ||
                victim != units + (ulong)slot * 0x200 || ReadUInt16(process, victim + 0x16) != 0)
                return JsonSerializer.Serialize(new { event_type = "unverified_defeat", pid });
            int? actor = null;
            if (sourceType == 27 && source is >= 0 and <= 500 && source != slot)
            {
                int leader = TryReadUInt16(process, units + (ulong)source * 0x200 + 0x12);
                if (leader is > 0 and < 5000) actor = leader;
            }
            return JsonSerializer.Serialize(new { event_type = "unit_defeat", observed_at = DateTime.UtcNow.ToString("O"),
                pid, victim_slot = slot, victim_id = ReadUInt16(process, victim + 0x12), actor_id = actor });
        }

        private string DuelResultLine(uint threadId, IntPtr context)
        {
            ulong manager = unchecked((ulong)Marshal.ReadInt64(context, 176)); // RDI
            byte[] result = Read(process, manager + 0x20, 0xB8);
            ulong firstPointer = BitConverter.ToUInt64(result, 0);
            ulong secondPointer = BitConverter.ToUInt64(result, 8);
            ushort firstId = ReadUInt16(process, firstPointer + 0x10);
            ushort secondId = ReadUInt16(process, secondPointer + 0x10);
            int firstResult = BitConverter.ToInt32(result, 0x50); // manager + 0x70
            int secondResult = BitConverter.ToInt32(result, 0xA8); // manager + 0xC8
            int firstHp = BitConverter.ToInt32(result, 0x5C);
            int secondHp = BitConverter.ToInt32(result, 0xB4);
            bool plausible = firstHp is >= 0 and <= 100 && secondHp is >= 0 and <= 100;
            int? winnerId = plausible && firstResult == 0 && secondResult == 1 && firstHp > secondHp ? firstId :
                            plausible && firstResult == 1 && secondResult == 0 && secondHp > firstHp ? secondId : null;
            int? loserId = winnerId == firstId ? secondId : winnerId == secondId ? firstId : null;
            return JsonSerializer.Serialize(new { event_type = "duel_resolved", observed_at = DateTime.UtcNow.ToString("O"), pid,
                thread_id = threadId, call_rva_address = $"0x{duelResultBreakpoint:X}",
                first_id = firstId, second_id = secondId, winner_id = winnerId, loser_id = loserId,
                first_result = firstResult, second_result = secondResult,
                first_hp = firstHp, second_hp = secondHp });
        }

        private void RecordObservation(uint threadId)
        {
            IntPtr thread = OpenThread(ThreadAccess, false, threadId);
            if (thread == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "OpenThread");
            try
            {
                IntPtr raw = Marshal.AllocHGlobal(1264);
                try
                {
                    IntPtr context = new((raw.ToInt64() + 15) & ~15L);
                    Marshal.WriteInt32(context, 48, unchecked((int)ContextControlInteger));
                    if (!GetThreadContext(thread, context)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "GetThreadContext");
                    WriteObservation(threadId, context);
                }
                finally { Marshal.FreeHGlobal(raw); }
            }
            finally { CloseHandle(thread); }
        }

        private void WriteObservation(uint threadId, IntPtr context)
        {
            ulong rip = unchecked((ulong)Marshal.ReadInt64(context, 248));
            ulong rax = unchecked((ulong)Marshal.ReadInt64(context, 120));
            ulong rcx = unchecked((ulong)Marshal.ReadInt64(context, 128));
            ulong rdx = unchecked((ulong)Marshal.ReadInt64(context, 136));
            ulong rbx = unchecked((ulong)Marshal.ReadInt64(context, 144));
            ulong rsp = unchecked((ulong)Marshal.ReadInt64(context, 152));
            ulong rbp = unchecked((ulong)Marshal.ReadInt64(context, 160));
            ulong rsi = unchecked((ulong)Marshal.ReadInt64(context, 168));
            ulong rdi = unchecked((ulong)Marshal.ReadInt64(context, 176));
            ulong r13 = unchecked((ulong)Marshal.ReadInt64(context, 224));
            ulong r14 = unchecked((ulong)Marshal.ReadInt64(context, 232));
            ulong r15 = unchecked((ulong)Marshal.ReadInt64(context, 240));
            string[] stack = new string[16];
            ulong[] stackValues = new ulong[16];
            for (int i = 0; i < 16; i++)
            {
                stackValues[i] = BitConverter.ToUInt64(Read(process, rsp + (ulong)(i * 8), 8));
                stack[i] = $"0x{stackValues[i]:X}";
            }
            ushort value = ReadUInt16(process, watchAddress);
            ulong s4 = stackValues[4], s7 = stackValues[7];
            ulong s4obj = 0, s7obj = 0;
            try { if (s4 > 0x10000) s4obj = BitConverter.ToUInt64(Read(process, s4 + 0x20, 8)); } catch { }
            try { if (s7 > 0x10000) s7obj = BitConverter.ToUInt64(Read(process, s7 + 0x20, 8)); } catch { }
            string watchLine = JsonSerializer.Serialize(new { event_type = "city_watch", observed_at = DateTime.UtcNow.ToString("O"), pid,
                thread_id = threadId, rip = $"0x{rip:X}", rax = $"0x{rax:X}", rcx = $"0x{rcx:X}",
                rdx = $"0x{rdx:X}", rbx = $"0x{rbx:X}", rsp = $"0x{rsp:X}", rbp = $"0x{rbp:X}",
                rsi = $"0x{rsi:X}", rdi = $"0x{rdi:X}", r13 = $"0x{r13:X}", r14 = $"0x{r14:X}",
                r15 = $"0x{r15:X}", stack, watch_address = $"0x{watchAddress:X}", watch_value = value,
                stack4_obj = $"0x{s4obj:X}", stack4_leader = TryReadUInt16(process, s4obj + 0x12),
                stack7_obj = $"0x{s7obj:X}", stack7_city = TryReadUInt16(process, s7obj + 0x4E),
                r13_leader = TryReadUInt16(process, r13 + 0x12),
                r14_leader = TryReadUInt16(process, r14 + 0x12),
                r15_person = TryReadUInt16(process, r15 + 0x10),
                r15_obj = r15 > 0x10000 ? BitConverter.ToUInt16(Read(process, r15 + 0x10, 2)) : (ushort)0 });
            output.WriteLine(watchLine);
            Console.WriteLine(watchLine);
            ushort hitCity = TryReadUInt16(process, rsi + 0x4E);
            ushort hitLeader = TryReadUInt16(process, r13 + 0x12);
            ushort hitAlt = TryReadUInt16(process, r14 + 0x12);
            ushort hitPerson = TryReadUInt16(process, r15 + 0x10);
            if (hitCity is >= 1 and <= 51 && hitLeader is >= 1 and <= 6000)
            {
                string hitLine = JsonSerializer.Serialize(new { event_type = "siege_hit",
                    observed_at = DateTime.UtcNow.ToString("O"), pid, thread_id = threadId,
                    city_id = hitCity, leader_id = hitLeader, alt_leader_id = hitAlt,
                    person_id = hitPerson, damage = (int)(rdx & 0xFFFFFFFF), new_value = value });
                output.WriteLine(hitLine);
                Console.WriteLine(hitLine);
            }
        }

        private void CompleteStep(uint threadId)
        {
            IntPtr thread = OpenThread(ThreadAccess, false, threadId);
            if (thread == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "OpenThread");
            try
            {
                IntPtr raw = Marshal.AllocHGlobal(1264);
                try
                {
                    IntPtr context = new((raw.ToInt64() + 15) & ~15L);
                    Marshal.WriteInt32(context, 48, unchecked((int)ContextControlInteger));
                    if (!GetThreadContext(thread, context)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "GetThreadContext");
                    Marshal.WriteInt32(context, 68, Marshal.ReadInt32(context, 68) & ~0x100);
                    if (!SetThreadContext(thread, context)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "SetThreadContext");
                    Patch(process, steppingAddress, 0xCC);
                    if (steppingAddress == breakpoint) armed = true;
                    else if (steppingAddress == duelBreakpoint) duelArmed = true;
                    else if (steppingAddress == duelResultBreakpoint) duelResultArmed = true;
                    else if (steppingAddress == defeat) defeatArmed = true;
                    steppingThread = 0;
                    steppingAddress = 0;
                }
                finally { Marshal.FreeHGlobal(raw); }
            }
            finally { CloseHandle(thread); }
        }
    }

    static void ArmHardwareBreakpoint(uint threadId, ulong address)
    {
        // Dr0 = watched address, Dr7: L0=1, RW0=write, LEN0=2 bytes.
        SetHardwareBreakpoint(threadId, address, 0x00050001L);
    }

    static void SetHardwareBreakpoint(uint threadId, ulong address, long dr7)
    {
        IntPtr thread = OpenThread(ThreadAccess, false, threadId);
        if (thread == IntPtr.Zero) return;
        try
        {
            IntPtr raw = Marshal.AllocHGlobal(1264);
            try
            {
                IntPtr context = new((raw.ToInt64() + 15) & ~15L);
                Marshal.WriteInt32(context, 48, unchecked((int)ContextDebugRegisters));
                if (!GetThreadContext(thread, context)) return;
                Marshal.WriteInt64(context, 0x48, unchecked((long)address)); // Dr0
                Marshal.WriteInt64(context, 0x70, dr7);                      // Dr7
                if (!SetThreadContext(thread, context))
                    Console.Error.WriteLine($"SetThreadContext hardware breakpoint failed: {Marshal.GetLastWin32Error()}");
            }
            finally { Marshal.FreeHGlobal(raw); }
        }
        finally { CloseHandle(thread); }
    }

    static string TryHex(IntPtr process, ulong address, int count)
    {
        if (address < 0x10000) return "";
        try { return Convert.ToHexString(Read(process, address, count)); }
        catch { return ""; }
    }

    static ushort TryReadUInt16(IntPtr process, ulong address)
    {
        if (address < 0x10000) return 0;
        try { return ReadUInt16(process, address); }
        catch { return 0; }
    }

    static ushort ReadUInt16(IntPtr process, ulong address)
    {
        var bytes = Read(process, address, 2);
        return BitConverter.ToUInt16(bytes);
    }
    static byte[] Read(IntPtr process, ulong address, int count)
    {
        byte[] bytes = new byte[count];
        if (!ReadProcessMemory(process, new IntPtr(unchecked((long)address)), bytes, (nuint)count, out nuint read) || read != (nuint)count)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), $"ReadProcessMemory 0x{address:X}");
        return bytes;
    }
    static void Patch(IntPtr process, ulong address, byte value)
    {
        IntPtr location = new(unchecked((long)address));
        if (!VirtualProtectEx(process, location, 1, 0x40, out uint prior))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "VirtualProtectEx");
        try
        {
            if (!WriteProcessMemory(process, location, new[] { value }, 1, out nuint written) || written != 1)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "WriteProcessMemory");
            FlushInstructionCache(process, location, 1);
        }
        finally { VirtualProtectEx(process, location, 1, prior, out _); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenThread(uint access, bool inherit, uint tid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DebugActiveProcess(uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DebugActiveProcessStop(uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DebugSetProcessKillOnExit(bool value);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WaitForDebugEvent(IntPtr debugEvent, uint timeout);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool ContinueDebugEvent(uint pid, uint tid, uint status);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetThreadContext(IntPtr thread, IntPtr context);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetThreadContext(IntPtr thread, IntPtr context);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadProcessMemory(IntPtr process, IntPtr address, [Out] byte[] bytes, nuint count, out nuint read);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] bytes, nuint count, out nuint written);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool VirtualProtectEx(IntPtr process, IntPtr address, nuint size, uint protect, out uint oldProtect);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool FlushInstructionCache(IntPtr process, IntPtr address, nuint size);
}
