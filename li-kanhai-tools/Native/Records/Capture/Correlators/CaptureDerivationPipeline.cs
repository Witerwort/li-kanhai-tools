namespace LiKanhaiTools.Native.Records.Capture.Correlators;

/// <summary>
/// 战绩派生管线：宿主每取得一批新证据（日志/快照差分/伤害钩子/capture hook JSONL）调用一次
/// <see cref="Run"/>，拿到待写事件后由宿主在自己的事务里落库。
/// 纯函数：不读游戏内存、不读数据库、不写数据库、不依赖当前时间（时间来自 context.Now）。
/// </summary>
internal sealed class CaptureDerivationPipeline : ICaptureDerivationPipeline
{
    public CaptureDerivationPipeline(params ICaptureDeriver[] derivers)
    {
        Derivers = derivers.Length > 0
            ? derivers
            : [new GameLogDeriver(), new SiegeCorrelationDeriver(),
               new CaptureCorrelationDeriver(), new GateRosterDeriver()];
    }

    public IReadOnlyList<ICaptureDeriver> Derivers { get; }

    public static CaptureDerivationPipeline Default { get; } = new();

    public DerivationResult Run(DerivationContext context)
    {
        var events = new List<DerivedEvent>();
        var notes = new List<string>();
        var warnings = new List<string>();
        foreach (var deriver in Derivers)
        {
            try
            {
                var result = deriver.Derive(context);
                events.AddRange(result.Events);
                notes.AddRange(result.Notes);
                warnings.AddRange(result.Warnings);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // 单个派生器失败不能拖垮整条采集管线；缺数据/旧库降级应走 Notes 而不是异常。
                warnings.Add($"{deriver.Name} 派生失败：{error.GetType().Name}: {error.Message}");
            }
        }
        return new DerivationResult(events, notes, warnings);
    }
}
