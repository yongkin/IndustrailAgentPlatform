namespace Agent.Core.FaultAnalysis;

/// <summary>
/// 故障分析输入：一条设备报警的基本信息。
/// </summary>
public sealed record FaultAnalysisInput
{
    /// <summary>设备名称，例如“3号堆垛机”。</summary>
    public required string DeviceName { get; init; }

    /// <summary>报警代码，例如“E102”。</summary>
    public required string AlarmCode { get; init; }

    /// <summary>报警时间，例如“2026-12-07 10:30”。</summary>
    public required string AlarmTime { get; init; }

    /// <summary>设备状态，例如“故障停机”“降级运行”“正常”。</summary>
    public required string DeviceStatus { get; init; }

    /// <summary>报警描述（可选），例如“安全门未关闭”。</summary>
    public string? AlarmDescription { get; init; }
}
