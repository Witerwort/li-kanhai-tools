using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    private const int RegisterLivePersonRva = 0x2E58A0;
    private const string RegisterLivePersonSignature = "48895C2408574883EC20488BDA488BF94885D20F84E6000000";
    internal sealed class LiveRosterRegistrationUncertainException(Exception cause)
        : IOException("无法确认游戏名册登记结果。请重新读取战局并检查任务名单，再决定是否保存。", cause);

    private bool LiveRosterContains(long person) => LiveRosterMembers().Contains(person);

    private IEnumerable<long> LiveRosterMembers()
    {
        RequireLiveBytes(RegisterLivePersonRva, RegisterLivePersonSignature);
        long handle = TryUInt64(_root + 0x100);
        long pool = TryUInt64(_moduleBase + 0x201C350);
        if (handle < 0x10000 || pool < 0x10000 || TryUInt64(_moduleBase + 0x201C348) == 0)
            throw new IOException("游戏武将名册尚未加载，请回到战局地图后重试。");
        uint index = BinaryPrimitives.ReadUInt32LittleEndian(Read(handle, sizeof(uint)));
        uint capacity = BinaryPrimitives.ReadUInt32LittleEndian(Read(_moduleBase + 0x201C380, sizeof(uint)));
        if (index >= capacity) throw new IOException("游戏武将名册索引无法确认。");

        long Pointer(long address) => BinaryPrimitives.ReadInt64LittleEndian(Read(address, sizeof(long)));
        int count = 0;
        for (long node = Pointer(pool + index * 8L); node != 0; node = Pointer(node + 8))
        {
            if (node < 0x10000 || ++count > PersonCount + 1)
                throw new IOException("游戏武将名册结构无法确认。");
            yield return Pointer(node);
        }
    }

    private SafeProcessHandle OpenLiveRosterRegistration()
    {
        const uint createThread = 0x0002;
        var process = OpenProcess(createThread | ProcessQueryInformation | ProcessVmRead | ProcessVmWrite | ProcessVmOperation,
            false, ProcessId);
        if (!process.IsInvalid) return process;
        int error = Marshal.GetLastWin32Error();
        process.Dispose();
        throw new Win32Exception(error, "无法取得游戏武将名册登记权限。");
    }

    private void RegisterLiveOfficer(SafeProcessHandle process, long person)
    {
        if (LiveRosterContains(person)) return;

        // Windows x64 calling convention: game database in RCX, CPersonData in RDX.
        byte[] call =
        [
            0x48, 0x83, 0xEC, 0x28,
            0x48, 0xB9, 0, 0, 0, 0, 0, 0, 0, 0,
            0x48, 0xBA, 0, 0, 0, 0, 0, 0, 0, 0,
            0x48, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0,
            0xFF, 0xD0, 0x48, 0x83, 0xC4, 0x28, 0xC3
        ];
        BinaryPrimitives.WriteInt64LittleEndian(call.AsSpan(6), _root);
        BinaryPrimitives.WriteInt64LittleEndian(call.AsSpan(16), person);
        BinaryPrimitives.WriteInt64LittleEndian(call.AsSpan(26), _moduleBase + RegisterLivePersonRva);
        nuint length = (nuint)call.Length;
        IntPtr buffer = VirtualAllocEx(process, IntPtr.Zero, length, 0x3000, 0x04);
        if (buffer == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法准备游戏武将名册登记。");
        bool threadFinished = true;
        try
        {
            if (!WriteProcessMemory(process, buffer, call, length, out nuint written) || written != length ||
                !VirtualProtectEx(process, buffer, length, 0x20, out _) || !FlushInstructionCache(process, buffer, length))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法准备游戏武将名册登记。");
            using var thread = CreateRemoteThread(process, IntPtr.Zero, 0, buffer, IntPtr.Zero, 0, IntPtr.Zero);
            if (thread.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法启动游戏武将名册登记。");
            threadFinished = WaitForSingleObject(thread, 5000) == 0;
            if (!threadFinished)
                throw new LiveRosterRegistrationUncertainException(new TimeoutException("等待游戏登记超时。"));
            // The native function may report success even when it could not allocate a list node.
            bool listed;
            try { listed = LiveRosterContains(person); }
            catch (Exception error) { throw new LiveRosterRegistrationUncertainException(error); }
            if (!listed) throw new IOException("游戏未将武将加入任务名册。");
        }
        finally
        {
            if (threadFinished) VirtualFreeEx(process, buffer, 0, 0x8000);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(SafeProcessHandle process, IntPtr address, nuint size, uint type, uint protection);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtectEx(SafeProcessHandle process, IntPtr address, nuint size, uint protection, out uint previous);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(SafeProcessHandle process, IntPtr address, nuint size, uint type);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FlushInstructionCache(SafeProcessHandle process, IntPtr address, nuint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeWaitHandle CreateRemoteThread(SafeProcessHandle process, IntPtr attributes, nuint stackSize,
        IntPtr start, IntPtr parameter, uint flags, IntPtr threadId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);
}
