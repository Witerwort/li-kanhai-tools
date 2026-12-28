using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal sealed record HelperSetting(string Name, string Value, string[]? Choices, string? Issue = null);
    internal sealed record HelperSettings(LiveBattle? Battle, string Group, HelperSetting[] Items, Dictionary<int, byte[]> Bytes)
    {
        internal ushort? Turn { get; init; }
        internal long ProcessStarted { get; init; }
        internal long ModuleBase { get; init; }
        internal int ProcessId { get; init; }
    }
    internal sealed record HelperSettingUndo(HelperSettings Target, LiveOfficerWrite[] Reverse);
    private sealed record HelperPatch(int Rva, string Off, string On);
    private sealed record HelperToggle(string Name, HelperPatch[] Patches);
    private static readonly string[] HelperSwitch = ["关闭", "开启"];
    private static readonly string[] HelperPresence = ["有", "无"];
    private static readonly string[] HelperColor = ["2 · 红色", "3 · 金色", "5 · 蓝色"];
    private static readonly (string Name, int Offset, string[] Choices)[] HelperScenarioOptions =
    [
        ("战死", 0x08, ["少", "标准", "多", "无"]),
        ("单挑", 0x94, HelperPresence),
        ("包围占领", 0x98, HelperPresence),
        ("显示敌部队情报", 0xAC, ["全部", "部分"]),
        ("合并势力", 0xD0, HelperPresence),
        ("敌势力的计略执行", 0xE4, HelperPresence),
        ("敌势力的摒弃执行", 0xE8, ["标准", "多"])
    ];
    private static readonly HelperToggle[] HelperGameOptions =
    [
        new("能力上限突破", [new(0x204802, "0F47", "0F44"), new(0x20D194, "0F4F", "0F44"), new(0x5B5A4E, "0F47", "0F44")]),
        new("新武将能力上限", [new(0x1EAABE, "0F47", "0F44")]),
        new("武将个性上限（9 个）", [new(0x1EAB59, "7411", "9090"), new(0x1F7375, "740C", "9090"),
            new(0x1F7509, "7413", "6690"), new(0x204601, "66418936", "90909090"),
            new(0x20D986, "75", "EB"), new(0x20D99C, "05", "09")]),
        new("编辑武将个性上限", [new(0x6236BF, "72", "EB"), new(0x7EC6C0, "72", "EB"),
            new(0x4A4248, "7305", "9090"), new(0x78B39F, "0F829A000000", "E99B00000090")])
    ];

    internal HelperSettings LoadHelperSettings(string group)
    {
        RequireHelper108();
        var battle = group == "游戏设置" ? null : CurrentLiveBattle();
        ushort? turn = battle is null ? null : HelperTurn(battle);
        var bytes = new Dictionary<int, byte[]>();
        var items = new List<HelperSetting>();
        byte[] Capture(int rva, int width) => bytes[rva] = Read(_moduleBase + rva, width);
        switch (group)
        {
            case "剧本设定":
                foreach (var option in HelperScenarioOptions)
                {
                    int index = BitConverter.ToInt32(Capture(0x18EA648 + option.Offset, 4));
                    items.Add(index >= 0 && index < option.Choices.Length
                        ? new(option.Name, option.Choices[index], option.Choices)
                        : new(option.Name, "无法识别", option.Choices, "当前索引不在原助手支持范围。"));
                }
                break;
            case "游戏设置":
                foreach (var option in HelperGameOptions)
                {
                    int[] states = option.Patches.Select(patch =>
                    {
                        var off = Convert.FromHexString(patch.Off);
                        var actual = Capture(patch.Rva, off.Length);
                        return actual.AsSpan().SequenceEqual(off) ? 0 :
                            actual.AsSpan().SequenceEqual(Convert.FromHexString(patch.On)) ? 1 : -1;
                    }).ToArray();
                    bool known = !states.Contains(-1);
                    string state = states.All(value => value == 1) ? HelperSwitch[1] :
                        states.All(value => value == 0) ? HelperSwitch[0] : known ? "混合" : "无法识别";
                    items.Add(new(option.Name, state, HelperSwitch, known ? null : "运行中的指令与基线不匹配。"));
                }
                byte firstColor = Capture(0x1E5CBD, 1)[0];
                byte secondColor = Capture(0x1F8B9B, 1)[0];
                string? color = HelperColor.FirstOrDefault(item => item[0] - '0' == firstColor);
                bool knownColors = color != null && HelperColor.Any(item => item[0] - '0' == secondColor);
                items.Add(new("新个性颜色", knownColors ? firstColor == secondColor ? color! : "混合" : "无法识别",
                    HelperColor, knownColors ? null : "当前颜色值不在原助手支持范围。"));
                break;
            case "看海设置":
                Capture(0xD016, 6);
                Capture(0xD024, 6);
                Capture(0x28C8AC, 10);
                byte[] cmp = bytes[0xD016], mov = bytes[0xD024], recruit = bytes[0x28C8AC];
                bool knownCamera = cmp[0] == 0x48 && cmp[1] == 0x83 && cmp[2] == 0xF8 && cmp[4] == 0x7E && cmp[5] == 0xC4 &&
                    mov[0] == 0xC7 && mov[1] == 0x02 && mov[3] == 0 && mov[4] == 0 && mov[5] == 0 && cmp[3] <= 6 && mov[2] <= 6;
                bool knownRecruit = recruit[0] == 0xB9 && recruit.AsSpan(5).SequenceEqual(Convert.FromHexString("85C00F450D"));
                float filter = BitConverter.ToSingle(Capture(0x123EA38, 4));
                items.Add(new("视角上限", knownCamera ? cmp[3] == mov[2] && cmp[3] == filter ? cmp[3].ToString() : "混合" : "无法识别",
                    null, knownCamera && float.IsFinite(filter) ? null : "镜头指令或滤镜未通过校验。"));
                items.Add(new("当前视角", Capture(0x19E68D0, 1)[0].ToString(), null));
                items.Add(new("地图滤镜一", DisplayFloat(Capture(0x123EA2C, 4)), null));
                items.Add(new("地图滤镜二", DisplayFloat(Capture(0x123EA34, 4)), null));
                items.Add(new("死亡播报", Capture(0x18EB418, 1)[0].ToString(), null));
                items.Add(new("征兵系数", knownRecruit ? BitConverter.ToInt32(recruit.AsSpan(1)).ToString() : "无法识别",
                    null, knownRecruit ? null : "征兵指令未通过校验。"));
                break;
            default: throw new ArgumentOutOfRangeException(nameof(group));
        }
        if (battle != null) CheckHelperBattle(battle, turn);
        return new(battle, group, items.ToArray(), bytes)
        {
            Turn = turn, ProcessStarted = ProcessStart, ModuleBase = _moduleBase, ProcessId = ProcessId
        };

        static string DisplayFloat(byte[] value) => BitConverter.ToSingle(value).ToString("G", CultureInfo.InvariantCulture);
    }

    internal int ApplyHelperSettings(HelperSettings expected, IReadOnlyDictionary<string, string> input)
        => ApplyHelperSettingsWithUndo(expected, input).Reverse.Length;

    internal HelperSettingUndo ApplyHelperSettingsWithUndo(HelperSettings expected, IReadOnlyDictionary<string, string> input)
    {
        if (!_writable) throw new InvalidOperationException("游戏进程未以写入权限打开。");
        ValidateHelperSettingsTarget(expected);
        var changes = new List<LiveOfficerWrite>();
        foreach (var (name, value) in input)
        {
            var item = expected.Items.SingleOrDefault(item => item.Name == name)
                ?? throw new InvalidDataException("无法识别所选设置。");
            if (item.Issue != null) throw new NotSupportedException(item.Issue);
            int choice = item.Choices == null ? -1 : Array.IndexOf(item.Choices, value);
            if (item.Choices != null && choice < 0) throw new InvalidDataException($"请选择{name}的有效值。");
            if (expected.Group == "剧本设定")
            {
                var option = HelperScenarioOptions.Single(option => option.Name == name);
                Queue(0x18EA648 + option.Offset, BitConverter.GetBytes(choice));
            }
            else if (expected.Group == "游戏设置")
            {
                if (name == "新个性颜色")
                {
                    byte color = (byte)(HelperColor[choice][0] - '0');
                    Queue(0x1E5CBD, [color]);
                    Queue(0x1F8B9B, [color]);
                }
                else foreach (var patch in HelperGameOptions.Single(option => option.Name == name).Patches)
                    Queue(patch.Rva, Convert.FromHexString(choice == 0 ? patch.Off : patch.On));
            }
            else
            {
                switch (name)
                {
                    case "视角上限":
                        byte limit = (byte)Number(1, 6);
                        QueuePart(0xD016, 3, [limit]);
                        QueuePart(0xD024, 2, [limit]);
                        Queue(0x123EA38, BitConverter.GetBytes((float)limit));
                        break;
                    case "当前视角": Queue(0x19E68D0, [(byte)Number(1, 6)]); break;
                    case "地图滤镜一": Queue(0x123EA2C, Filter()); break;
                    case "地图滤镜二": Queue(0x123EA34, Filter()); break;
                    case "死亡播报": Queue(0x18EB418, [(byte)Number(0, 255)]); break;
                    case "征兵系数": QueuePart(0x28C8AC, 1, BitConverter.GetBytes(Number(0, 10000))); break;
                    default: throw new InvalidDataException("无法识别所选看海设置。");
                }
            }

            int Number(int min, int max) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) &&
                number >= min && number <= max ? number : throw new InvalidDataException($"{name}须为 {min}–{max} 的整数。");
            byte[] Filter() => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var filter) &&
                filter is >= 0 and <= 100 ? BitConverter.GetBytes(filter) : throw new InvalidDataException($"{name}须为 0–100 的有限数值。");
        }
        ApplyHelperSettingWrites(expected, changes);
        return new(expected, changes.AsEnumerable().Reverse().Select(edit => new LiveOfficerWrite(edit.Offset, edit.After, edit.Before)).ToArray());

        void Queue(int offset, byte[] after) => QueuePart(offset, 0, after);
        void QueuePart(int offset, int part, byte[] after)
        {
            var baseline = expected.Bytes[offset];
            if (!Read(_moduleBase + offset, baseline.Length).AsSpan().SequenceEqual(baseline))
                throw new IOException("待改设置或指令上下文已变化，请重新读取。");
            var before = baseline.AsSpan(part, after.Length);
            if (!before.SequenceEqual(after)) changes.Add(new(offset + part, before.ToArray(), after));
        }
    }

    internal int UndoHelperSettings(HelperSettingUndo undo)
    {
        if (!_writable) throw new InvalidOperationException("游戏进程未以写入权限打开。");
        ValidateHelperSettingsTarget(undo.Target);
        ApplyHelperSettingWrites(undo.Target, undo.Reverse);
        return undo.Reverse.Length;
    }

    private void ApplyHelperSettingWrites(HelperSettings expected, IReadOnlyList<LiveOfficerWrite> edits)
    {
        foreach (var edit in edits)
            if (!Read(_moduleBase + edit.Offset, edit.Before.Length).AsSpan().SequenceEqual(edit.Before))
                throw new IOException("待改设置已变化，请重新读取。");
        ApplyLiveWrites(edits, () => CheckHelperSettingsTarget(expected),
            edit => Read(_moduleBase + edit.Offset, edit.Before.Length),
            (edit, bytes) => WriteHelperSetting(edit.Offset, bytes), () =>
            {
                foreach (var edit in edits)
                    if (!Read(_moduleBase + edit.Offset, edit.After.Length).AsSpan().SequenceEqual(edit.After))
                        throw new IOException("设置的最终复核不符。");
            });
    }

    internal void ValidateHelperSettingsTarget(HelperSettings expected)
    {
        RequireHelper108();
        CheckHelperSettingsTarget(expected);
        if (expected.Battle is { } battle) RequireHelperBattle(battle, expected.Turn);
    }

    private void CheckHelperSettingsTarget(HelperSettings expected)
    {
        if (expected.ProcessId != ProcessId || expected.ProcessStarted != ProcessStart || expected.ModuleBase != _moduleBase)
            throw new IOException("运行中的游戏进程已变化，请重新读取。");
        if (expected.Battle is { } battle) CheckHelperBattle(battle, expected.Turn);
    }

    private void WriteHelperSetting(int rva, byte[] bytes)
    {
        var address = new IntPtr(_moduleBase + rva);
        bool code = rva < 0x1000000;
        if (rva >= 0x18EA648)
        {
            WriteLiveField(address.ToInt64(), bytes);
            return;
        }
        if (!VirtualProtectEx(_handle, address, (nuint)bytes.Length, code ? 0x40u : 0x04u, out var previous))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法设置游戏内存页保护。");
        try
        {
            WriteLiveField(address.ToInt64(), bytes);
            if (code && !FlushInstructionCache(_handle, address, (nuint)bytes.Length))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法刷新游戏指令缓存。");
        }
        finally
        {
            if (!VirtualProtectEx(_handle, address, (nuint)bytes.Length, previous, out _))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "游戏内存页保护未能还原，请重新启动游戏。");
        }
    }

    private void RequireHelper108()
    {
        if (FileVersionInfo.GetVersionInfo(ExecutablePath) is not
            { FileMajorPart: 1, FileMinorPart: 0, FileBuildPart: 8, FileVersion: "1.0.8.0" })
            throw new NotSupportedException("此项需要已识别的简中 1.0.8.0 主程序布局。");
        RequireLiveBytes(0x214228, "488D5712");
    }
}
