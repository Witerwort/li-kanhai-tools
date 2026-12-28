using LiKanhaiTools.Native.Records.Capture;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

namespace LiKanhaiTools;

// 同进程单调序号。仅从与已选程序完全一致的只读会话收集，不打开或变更游戏文件。
internal sealed class AllianceDiagnostics
{
    private const int Size = 65536;
    private const int Row = 128;
    private const uint Count = 511;

    internal static string[] Decode(byte[] ring, uint after)
    {
        if (ring.Length != Size) throw new InvalidDataException("诊断区不完整。");
        if (ring.AsSpan().IndexOfAnyExcept((byte)0)<0) return [];
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(ring.AsSpan(8));
        uint last = BinaryPrimitives.ReadUInt32LittleEndian(ring.AsSpan(4));
        if (BinaryPrimitives.ReadUInt32LittleEndian(ring)!=0x32414C44 ||
            version is not (2 or 3) || after>last)
            throw new InvalidDataException("诊断区版本或进度不匹配。");
        if (last==after) return [];
        var output = new List<string>();
        uint begin=last-Math.Min(last-after,Count);
        if (begin>after) output.Add($"诊断环已覆盖较早的 {begin-after} 行。以下从第 {begin+1} 条开始。");
        for (uint index=begin; index<last; index++)
        {
            int offset=Row*(1+(int)(index%Count));
            int Field(int n)=>BinaryPrimitives.ReadInt32LittleEndian(ring.AsSpan(offset+n*4));
            if (unchecked((uint)Field(0))!=index+1) throw new InvalidDataException("诊断区正在更新，稍后重试。");
            if (version == 3 && Field(2) is >= 50 and <= 52)
            {
                string phase = Field(2) switch { 50 => "原生候选已优先", 51 => "原生移动任务已登记", _ => "回读已到任" };
                int date = Field(3);
                output.Add($"#{index+1} 事件 {Field(1)}  {date&65535}-{(date>>16)&255}-{(date>>24)&255}  " +
                    $"旧臣赴边 · {phase}  武将 {Field(13)}  势力 {Field(20)}  敌方 {Field(8)}  {Field(23)} 城 → {Field(21)} 城");
                continue;
            }
            string source=Field(5) switch
            {
                1=>"队列清理后",2=>"命令后",3=>"部队后",4=>"重置行动状态后",5=>"直接攻城",6=>"队列攻城",_=>"切换战局"
            };
            string reason=Field(2) switch
            {
                1=>"已识别末城，保存战前名单", 2=>"未确认敌对末城或参战方无效",
                3 when version==3=>"没有达到评分门槛的旧臣或未确认原君主",
                3=>"战前旧臣或名将未达门槛",4=>"原生处置后",5=>"已排队，等待后续复核",
                6=>"等待原君主标记清除",7=>"等待胜方接收末城",8=>"已行动，等待行动限制解除",
                9=>"等待军团清零",10=>"尚未转为在野",11=>"俘虏保护或任务、部队、城址未核实",
                12=>"仍有暂态，等待下次复核",13 when version==3=>$"名额核算，范围内合格城市 {Field(22)} 座，待抽 {Field(23)} 人",
                13=>$"名额核算，存续 {Field(22)} 家，最多 {Field(20)}/{Field(21)} 城，待抽 {Field(23)} 人",
                14=>"胜方所得不足两成",15=>"无可分配的人选或合格城市",16=>"入仕前复核不符",
                17=>"原生入仕失败",18=>"入仕后核验失败，停止补兵",19 when version==3=>$"已入仕，实际增兵 {Field(22)}，伤兵 {Field(23)}",
                19=>$"已入仕，计划 {Field(23)}，实际增兵 {Field(22)}",
                20=>"原人物槽位或编号变化，取消",21=>"本次结算结束",22=>"复核超时，跳过尚未就绪者",
                23=>"局势、日期或所属变化，事件过期",24=>"读档或新局，取消待处理事件",
                25=>"重复事件，已跳过",26=>$"队列已满，未登记城 {Field(21)}",27=>"转仕、身份变化或不符合资格，排除",
                28 when version==3=>"按在职总数及比例向下取整，名额为零",
                28=>"剩余势力、占城比或取整后名额为零",29=>"无可投奔名将",
                30=>$"接收方不合格，{Field(22)} 城、驻军 {Field(23)}",31=>"俘虏未能突围",32=>"突围入选",
                33=>"在野入选",34=>"活动任务、部队或位置尚未确认",
                35 when version==3=>$"设置要求：评分至少 {Field(20)}，最远 {Field(21)} 跳，人数上限 {Field(22)}%",
                37=>$"每人士兵 {Field(22)}，伤兵 {Field(23)}",
                38=>$"可接收，距离 {Field(22)} 跳，君主 {Field(23)}",
                39=>"排除厌恶后没有可接收的城市",
                40=>$"抽中接收城，距离 {Field(22)} 跳",
                41=>"城市无效，城号、城址或状态不符",
                42=>"原所属无效，无法确认守方军团或势力",
                43=>"非末城，守方仍有其他城市",
                44=>"攻方无效，军团或敌对势力不符",
                45=>"君主或名单无效，无法核实战前在职人员",
                46=>"末城无法作为寻路起点，请核对城市地物状态",
                47=>$"旧部相随概率 {Field(22)}%，抽取 {Field(23)}，{(Field(23)<Field(22)?"选同城":"重新按权重选城")}",
                48=>$"按关系选城，权重 {Field(22)}/{Field(23)}",
                49=>$"统率折算后计划士兵 {Field(22)}、伤兵 {Field(23)}",
                55=>$"本次突围率 {Field(22)}%，实际抽值 {Field(23)}",
                54=>$"远途队员：{(Field(23) == 0 ? "领队" : Field(23) == 1 ? "名将副手" : "普通旧部")}",
                53=>$"远途在途，超出近程 {Field(22)} 跳，预计 {Field(22) * 10} 个游戏日后到达",
                35=>$"设置要求：评分至少 {Field(20)}，旧臣至少 {Field(22)}，名将至少 {Field(23)}，每批最多 {Field(21)}",
                36=>$"跨日复核 {Field(23)&65535}-{(Field(23)>>16)&255}-{(Field(23)>>24)&255}，距攻城 {Field(22)} 天",
                _=>$"未知事件 {Field(2)}"
            };
            int day=Field(3);
            string line=$"#{index+1} 事件 {Field(1)}  攻城日期 {day&65535}-{(day>>16)&255}-{(day>>24)&255}  " +
                $"{source} 第 {Field(4)} 次  城 {Field(6)}  败方 {Field(7)}  胜方 {Field(8)}  " +
                $"旧臣 {Field(9)}  名将 {Field(10)}  " + (version==2?$"胜方所得 {Field(11)}  ":"") +
                $"名额 {Field(12)}  {reason}";
            if (Field(13)>0)
            {
                string name=Encoding.Unicode.GetString(ring,offset+96,32).TrimEnd('\0');
                if (name.Any(char.IsControl)) throw new InvalidDataException("诊断姓名包含无效字符。");
                line+=$"  {name}（{Field(13)}） 评分 {Field(19)/100m:0.##} 身份 {Field(14)} 军团 {Field(15)} " +
                    $"标志 0x{Field(16):X4} 所属城 {Field(17)} 位置 {Field(18)}";
                if ((Field(16)&1)!=0) line+=" 已行动";
                if ((Field(16)&0x80)!=0) line+=" 有仕历标记";
            }
            if (Field(20)>0 && Field(2) is not (13 or 35)) line+=$" 目标势力 {Field(20)} 目标城 {Field(21)}";
            output.Add(line);
        }
        return [.. output];
    }

    private string? _file;
    private uint _after;
    private readonly SemaphoreSlim _gate = new(1,1);

    internal async Task<string?> ArchiveAsync(string exe)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(()=>Archive(exe)).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    private string? Archive(string exe)
    {
        if (string.IsNullOrWhiteSpace(exe) || !Path.IsPathFullyQualified(exe) ||
            !Path.GetFileName(exe).StartsWith(GameProcessDiscovery.GameProcessPrefix,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请先在主程序页选择游戏。");
        var matches=GameProcessDiscovery.FindCandidates(exe).Where(p=>
            StringComparer.OrdinalIgnoreCase.Equals(exe,p.ExePath)).ToArray();
        if (matches.Length==0) return null;
        if (matches.Length!=1) throw new InvalidOperationException("同一路径存在多份游戏，无法区分诊断来源。");
        using var process=Process.GetProcessById(matches[0].ProcessId);
        long start=process.StartTime.ToUniversalTime().Ticks;
        using var game=new ProcessMemorySource(process.Id);
        if (!StringComparer.OrdinalIgnoreCase.Equals(exe,game.ExePath) || process.HasExited)
            throw new IOException("所选程序与运行中的游戏不一致。");
        if (AllianceNativePatch.RuntimeStart((rva, size) => game.Read(game.ModuleBase + (uint)rva, size)) is not int origin)
            throw new InvalidOperationException("未核实运行中的败军归途。请退出游戏，在主程序页保存并应用升级后重启。");
        string folder=Path.Combine(AppContext.BaseDirectory,"logs");
        string path=Path.Combine(folder,$"败军归途-{process.Id}-{start}.log");
        ulong address=game.ModuleBase+(uint)(origin+AllianceNativePatch.JournalOffset);
        var ring=game.Read(address,Size);
        if (!game.Read(address,12).AsSpan().SequenceEqual(ring.AsSpan(0,12)) || !game.IsAlive)
            throw new IOException("诊断记录正在变化，稍后重试。");
        return Append(folder,path,exe,ring);
    }

    internal string Append(string folder,string path,string exe,byte[] ring)
    {
        if (!Path.IsPathFullyQualified(path) || !Path.IsPathFullyQualified(folder) ||
            !StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),Path.GetFullPath(folder)) ||
            !(Path.GetFileName(path).StartsWith("败者联盟-",StringComparison.Ordinal) ||
              Path.GetFileName(path).StartsWith("败军归途-",StringComparison.Ordinal)) ||
            !path.EndsWith(".log",StringComparison.OrdinalIgnoreCase))
            throw new IOException("诊断路径无效。");
        if (Directory.Exists(folder) && File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint) ||
            File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("诊断路径不能是链接。");
        if (path!=_file)
        {
            _file=null;
            _after=0;
            if (File.Exists(path))
            {
                string? line=File.ReadLines(path).LastOrDefault(s=>s.StartsWith('#'));
                if (line!=null && (!uint.TryParse(line.Split(' ')[0].AsSpan(1),out _after)))
                    throw new InvalidDataException("已有诊断文件格式异常，已保留原件。");
            }
            _file=path;
        }
        string[] rows=Decode(ring,_after);
        if (rows.Length==0) return File.Exists(path) ? path : "";
        Directory.CreateDirectory(folder);
        if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint) ||
            File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("诊断路径不能是链接。");
        using (var output=new StreamWriter(path,true,new UTF8Encoding(false)))
        {
            string feature=ring[8]==3?"败军归途":"败者联盟 · 两阶段";
            output.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {feature}　{exe}");
            foreach (string row in rows) output.WriteLine(row);
        }
        _after=BinaryPrimitives.ReadUInt32LittleEndian(ring.AsSpan(4));
        return path;
    }
}
