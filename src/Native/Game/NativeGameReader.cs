using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LiKanhaiTools.Native.Game;

/// <summary>
/// SAN14PK_SC queries and edits bound to one running game process.
/// Unsupported layouts fail closed before any query is exposed.
/// </summary>
internal sealed partial class NativeGameReader : IDisposable
{
    private const int PersonCount = 1650;
    private const int PersonStride = 0x200;
    private const int ForceStride = 0x1D0;
    private const int CorpsStride = 0x28;
    private const int CityStride = 0x168;
    private const int CityCount = 51;
    private const int ForceCount = 52;
    private const int CorpsCount = 52;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint ProcessVmRead = 0x0010;
    private const uint ProcessVmWrite = 0x0020;
    private const uint ProcessVmOperation = 0x0008;

    private static readonly string[] DefaultCities =
    [
        "", "盛京", "北平", "代", "晋阳", "河间", "安阳", "清河", "临淄", "下邳", "睢阳", "扬州",
        "寿春", "庐江", "濮阳", "开封", "许昌", "汝南", "洛阳", "南阳", "长安", "上庸",
        "安定", "天水", "敦煌", "南京", "苏州", "绍兴", "豫章", "福州", "广州", "交趾",
        "黄州", "新野", "襄阳", "江陵", "长沙", "常德", "郴州", "桂林", "巴东", "汉中",
        "梓潼", "重庆", "成都", "昆明", "永昌", "龙城", "朔州", "拉萨", "衢州", "日南",
        "壶关", "虎牢关", "潼关", "韶关", "武关", "阳平关", "白水关", "剑阁", "山海关", "绵竹关"
    ];

    /// <summary>Fallback city/gate name used by UI that cannot open the game process.</summary>
    internal static string DefaultCityName(int cityId)
        => cityId > 0 && cityId < DefaultCities.Length ? DefaultCities[cityId] : $"城市{cityId}";

    private readonly SafeProcessHandle _handle;
    private readonly long _persons;
    private readonly long _moduleBase;
    private readonly long _root;
    private readonly long _forces;
    private readonly long _corps;
    private readonly long _cities;
    private readonly string[] _cityNames;
    private readonly bool _writable;

    public int ProcessId { get; }
    private long ProcessStart { get; }
    public string ExecutablePath { get; }

    public NativeGameReader(int processId, bool writable = false, bool allowWithoutBattle = false)
    {
        ProcessId = processId;
        _writable = writable;
        using var process = Process.GetProcessById(processId);
        ProcessStart = process.StartTime.ToUniversalTime().Ticks;
        ProcessModule module = RequireMainModule(process);
        ExecutablePath = module.FileName;
        RequireSupportedExecutable(ExecutablePath);
        uint access = ProcessQueryInformation | ProcessVmRead;
        if (writable) access |= ProcessVmWrite | ProcessVmOperation;
        _handle = OpenProcess(access, false, processId);
        if (_handle.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法打开游戏进程。");

        try
        {
            _moduleBase = module.BaseAddress.ToInt64();
            long persons = 0, forces = 0, corps = 0, cities = 0;
            foreach (long rva in new long[] { 0x1FC91C0, 0x1FC91D0 })
            {
                long root = TryUInt64(_moduleBase + rva);
                if (root < 0x10000) continue;
                long candidatePersons = TryUInt64(root + 0x148);
                long candidateForces = TryUInt64(root + 0xDCA0);
                long candidateCorps = TryUInt64(root + 0xDE40);
                long candidateCities = TryUInt64(root + 0xDAA8);
                if (Math.Min(candidatePersons, Math.Min(candidateForces, candidateCorps)) < 0x10000 || candidateCities < 0x10000)
                    continue;
                if (TryRead(candidatePersons, PersonStride) is null ||
                    TryRead(candidateForces, ForceStride) is null ||
                    TryRead(candidateCorps, CorpsStride) is null ||
                    TryRead(candidateCities, (CityCount + 1) * CityStride) is null)
                    continue;
                var firstId = TryRead(candidatePersons + PersonStride + 0x10, 2);
                if (firstId is null || BinaryPrimitives.ReadUInt16LittleEndian(firstId) != 1)
                    continue;
                _root = root;
                persons = candidatePersons;
                forces = candidateForces;
                corps = candidateCorps;
                cities = candidateCities;
                break;
            }
            if (persons == 0 && !allowWithoutBattle)
                throw new NotSupportedException("游戏尚未进入可读取的剧本，或当前版本的数据布局不受支持。");
            _persons = persons;
            _forces = forces;
            _corps = corps;
            _cities = cities;
            _cityNames = cities == 0 ? (string[])DefaultCities.Clone() : LoadCityNames(cities);
        }
        catch
        {
            _handle.Dispose();
            throw;
        }
    }

    private static ProcessModule RequireMainModule(Process process)
    {
        try { return process.MainModule ?? throw new InvalidOperationException("无法读取游戏主模块。"); }
        catch (Win32Exception error) when (error.NativeErrorCode == 5)
        {
            throw new Win32Exception(5, "Windows 拒绝读取游戏进程。请确认游戏与看海工具由同一账号以相同权限启动。");
        }
    }

    private static void RequireSupportedExecutable(string path)
    {
        if (!Path.GetFileNameWithoutExtension(path).StartsWith("SAN14PK_SC", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("当前只支持 SAN14PK_SC 游戏主程序。");
    }

    public static IReadOnlyList<(int Id, string Name)> ListGameProcesses()
    {
        var result = new List<(int Id, string Name)>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.ProcessName.StartsWith("SAN14PK_SC", StringComparison.OrdinalIgnoreCase))
                        result.Add((process.Id, process.ProcessName));
                }
                catch (Win32Exception) { } // A process may exit during enumeration.
                catch (InvalidOperationException) { }
            }
        }
        return result.OrderBy(item => item.Id).ToArray();
    }

    public string FindOfficerStats(string name)
    {
        var (record, error) = FindOfficerRecord(name);
        if (error is not null) return error;
        var values = Read(record + 0x124, 5);
        return $"{name.Trim()}五维：统率{values[0]}  武力{values[1]}  智力{values[2]}  政治{values[3]}  魅力{values[4]}";
    }

    public string FindOfficer(string name)
    {
        var (record, error) = FindOfficerRecord(name);
        if (error is not null) return error;
        byte status = Read(record + 0x11E, 1)[0];
        byte corpsId = Read(record + 0x118, 1)[0];
        ushort footholdId = ReadUInt16(record + 0x11A);
        string foothold = footholdId > 0 && footholdId < _cityNames.Length ? _cityNames[footholdId] : "未知据点";
        string force = "无所属势力";
        if (corpsId is > 0 and < CorpsCount)
        {
            byte forceId = Read(_corps + corpsId * CorpsStride + 0x10, 1)[0];
            if (forceId is > 0 and < ForceCount)
            {
                ushort rulerId = ReadUInt16(_forces + forceId * ForceStride + 0x10);
                string ruler = PersonName(PersonIndex(rulerId));
                force = ruler.Length > 0 ? $"{ruler}势力" : $"势力{forceId}";
            }
        }
        return status == 9
            ? $"{name}：地府，最后据点{foothold}"
            : $"{name}：{force}，所在地{foothold}";
    }

    internal sealed record CityResourceChange(int CityId, uint Before, uint After);

    public CityResourceChange AddCityResource(string cityName, int amount, string resource)
        => AddCityResource(cityName, amount, resource, null);

    internal CityResourceChange AddCityResource(string cityName, int amount, string resource, Action<long>? beforeWrite)
    {
        if (!_writable) throw new InvalidOperationException("游戏进程未以写入权限打开。");
        if (amount is < 1 or > 100000) throw new ArgumentOutOfRangeException(nameof(amount), "每次增加数量应为 1–100000。");
        (int offset, uint limit, string label) = resource switch
        {
            "troops" => (0x3C, 300000u, "兵力"),
            "gold" => (0x34, 9999999u, "金钱"),
            "food" => (0x38, 9999999u, "粮草"),
            _ => throw new ArgumentException("未知城市资源。", nameof(resource)),
        };
        int cityId = ResolveCityId(cityName);
        long address = CityRecord(cityId) + offset;
        uint before = BinaryPrimitives.ReadUInt32LittleEndian(Read(address, 4));
        if (before > limit || before + (ulong)amount > limit)
            throw new InvalidOperationException($"{cityName}当前{label} {before}，增加后会超过 {limit}。");
        uint after = before + (uint)amount;
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, after);
        beforeWrite?.Invoke(address - offset);
        if (!WriteProcessMemory(_handle, new IntPtr(address), bytes, (nuint)bytes.Length, out nuint written)
            || written != (nuint)bytes.Length)
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"写入 {cityName}{label}失败。");
        uint actual = BinaryPrimitives.ReadUInt32LittleEndian(Read(address, 4));
        if (actual != after)
            throw new IOException($"写入后回读为 {actual}，预期 {after}；请在游戏中确认。");
        return new CityResourceChange(cityId, before, after);
    }

    public int ResolveCityId(string name)
    {
        string normalized = name.Trim();
        var matches = Enumerable.Range(1, CityCount).Where(id => _cityNames[id] == normalized).ToArray();
        return matches.Length == 1 ? matches[0]
            : throw new ArgumentException($"城市“{name}”不存在或名称不唯一。", nameof(name));
    }

    private long CityRecord(int cityId)
    {
        long found = 0;
        for (int index = 1; index <= CityCount; index++)
        {
            long address = _cities + index * CityStride;
            var id = TryRead(address + 0x4E, 2);
            if (id is null || BinaryPrimitives.ReadUInt16LittleEndian(id) != cityId) continue;
            if (found != 0) throw new InvalidOperationException($"城市 {cityId} 的游戏记录重复。");
            found = address;
        }
        return found != 0 ? found : throw new InvalidOperationException($"城市 {cityId} 的游戏记录未找到。");
    }

    private (long Record, string? Error) FindOfficerRecord(string name)
    {
        name = name.Trim();
        var matches = new List<int>();
        for (int index = 1; index <= PersonCount; index++)
            if (PersonName(index) == name) matches.Add(index);
        if (matches.Count == 0) return (0, $"{name}：未找到该武将");
        if (matches.Count > 1)
        {
            var active = matches.Where(index => Read(_persons + index * PersonStride + 0x11E, 1)[0] is 1 or 2 or 3 or 4).ToArray();
            if (active.Length != 1) return (0, $"{name}：存在同名武将，无法确定是哪一位");
            matches = [active[0]];
        }
        return (_persons + matches[0] * PersonStride, null);
    }

    private string PersonName(int index)
    {
        if (index is < 1 or > PersonCount) return "";
        var data = Read(_persons + index * PersonStride + 0x12, 36);
        return DecodeName(data.AsSpan(0, 18)) + DecodeName(data.AsSpan(18, 18));
    }

    private static int PersonIndex(int personId)
    {
        if (personId is >= 1 and <= 1000) return personId;
        if (personId is >= 2001 and <= 2100) return personId - 1000;
        if (personId is >= 3001 and <= 3150) return personId - 1600;
        if (personId is >= 4001 and <= 4200) return personId - 2900;
        if (personId is >= 5001 and <= 5100) return personId - 3700;
        if (personId is >= 5101 and <= 5200) return personId - 3550;
        return -1;
    }

    private string[] LoadCityNames(long cities)
    {
        var names = (string[])DefaultCities.Clone();
        int loaded = 0;
        for (int cityId = 1; cityId <= CityCount; cityId++)
        {
            var raw = TryRead(cities + 0x17A + (cityId - 1) * CityStride, 16);
            if (raw is null) continue;
            string name = DecodeName(raw);
            if (ValidChineseName(name, 8)) { names[cityId] = name; loaded++; }
        }
        if (loaded >= 40) return names;
        string fixedData = Path.Combine(Path.GetDirectoryName(ExecutablePath)!, "0010_SC", "fixdataex.s14");
        try
        {
            using var file = File.OpenRead(fixedData);
            ReadScenarioNames(file, names);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return names;
    }

    internal static void ReadScenarioNames(Stream file, string[] names)
    {
        ReadNameTable(file, names, 1, CityCount, 1807, 53, 6);
        ReadNameTable(file, names, CityCount + 1, 10, 0x11CE, 40, 10);
    }

    private static void ReadNameTable(Stream file, string[] names, int firstId, int count,
        int offset, int stride, int maxLength)
    {
        for (int index = 0; index < count; index++)
        {
            file.Position = offset + index * stride;
            var raw = new byte[maxLength * 2];
            if (file.Read(raw) != raw.Length) break;
            string name = DecodeName(raw);
            if (ValidChineseName(name, maxLength)) names[firstId + index] = name;
        }
    }

    private static bool ValidChineseName(string name, int maxLength) =>
        name.Length >= 1 && name.Length <= maxLength && name.All(c => c >= '\u3400' && c <= '\u9fff');

    private static string DecodeName(ReadOnlySpan<byte> raw) =>
        Encoding.Unicode.GetString(raw).Split('\0', 2)[0].Trim();

    private ushort ReadUInt16(long address) => BinaryPrimitives.ReadUInt16LittleEndian(Read(address, 2));
    private long TryUInt64(long address)
    {
        var raw = TryRead(address, 8);
        return raw is null ? 0 : unchecked((long)BinaryPrimitives.ReadUInt64LittleEndian(raw));
    }

    private byte[] Read(long address, int length) => TryRead(address, length)
        ?? throw new IOException($"读取游戏数据失败：0x{address:X}");

    private byte[]? TryRead(long address, int length, bool projectCityShuffle = true)
    {
        if (address < 0x10000 || length <= 0 || length > 1_000_000) return null;
        var buffer = new byte[length];
        if (!ReadProcessMemory(_handle, new IntPtr(address), buffer, (nuint)length, out nuint read) ||
            read != (nuint)length)
            return null;
        if (projectCityShuffle)
            _cityShuffleOriginalView?.Overlay(address, buffer);
        return buffer;
    }

    public void Dispose() => _handle.Dispose();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(SafeProcessHandle process, IntPtr baseAddress,
        [Out] byte[] buffer, nuint size, out nuint bytesRead);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteProcessMemory(SafeProcessHandle process, IntPtr baseAddress,
        [In] byte[] buffer, nuint size, out nuint bytesWritten);
}
