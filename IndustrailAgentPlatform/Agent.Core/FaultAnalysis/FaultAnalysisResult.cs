namespace Agent.Core.FaultAnalysis;

/// <summary>
/// 故障分析结果，与大模型输出 JSON 契约一一对应
///（snake_case 字段名由序列化层映射，见 Runtime 中的 JSON 选项）。
/// </summary>
public sealed record FaultAnalysisResult
{
    /// <summary>设备名称（回显输入）。</summary>
    public required string DeviceName { get; init; }

    /// <summary>报警代码（回显输入）。</summary>
    public required string AlarmCode { get; init; }

    /// <summary>报警时间（回显输入）。</summary>
    public required string AlarmTime { get; init; }

    /// <summary>故障现象。</summary>
    public required string FaultDescription { get; init; }

    /// <summary>可能原因（信息允许时至少 2 条）。</summary>
    public required IReadOnlyList<FaultCause> PossibleCauses { get; init; }

    /// <summary>需要采集或调取的数据。</summary>
    public required IReadOnlyList<string> RequiredData { get; init; }

    /// <summary>排查步骤，按 priority 升序执行。</summary>
    public required IReadOnlyList<TroubleshootingStep> TroubleshootingSteps { get; init; }

    /// <summary>风险等级：LOW / MEDIUM / HIGH / CRITICAL。</summary>
    public required string RiskLevel { get; init; }

    /// <summary>风险等级判断依据。</summary>
    public required string RiskReason { get; init; }

    /// <summary>分析结论可信度，取值范围 0.0-1.0。</summary>
    public required double Confidence { get; init; }

    /// <summary>分析局限与不确定点。</summary>
    public required IReadOnlyList<string> Limitations { get; init; }
}

/// <summary>一条可能原因。</summary>
public sealed record FaultCause
{
    /// <summary>原因描述。</summary>
    public required string Cause { get; init; }

    /// <summary>判断依据（基于输入事实的推理说明）。</summary>
    public required string Basis { get; init; }

    /// <summary>待验证点：如何验证该原因。</summary>
    public required string Verification { get; init; }
}

/// <summary>一条排查步骤。</summary>
public sealed record TroubleshootingStep
{
    /// <summary>优先级，从 1 开始，按数值升序执行。</summary>
    public required int Priority { get; init; }

    /// <summary>具体检查动作。</summary>
    public required string Action { get; init; }

    /// <summary>该步骤的检查目的。</summary>
    public required string Purpose { get; init; }
}
