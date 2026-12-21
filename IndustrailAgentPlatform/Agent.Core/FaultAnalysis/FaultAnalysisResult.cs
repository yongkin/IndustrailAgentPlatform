namespace Agent.Core.FaultAnalysis;

/// <summary>
/// 故障分析结果：与大模型结构化输出 JSON 契约一一对应
///（snake_case 字段名由序列化层映射，见 Runtime 中的 JSON 选项）。
/// </summary>
public class FaultAnalysisResult
{
    /// <summary>设备编号（设备标识）。</summary>
    public string DeviceCode { get; set; } = "";

    /// <summary>故障现象描述。</summary>
    public string FaultDescription { get; set; } = "";

    /// <summary>根本原因。</summary>
    public string RootCause { get; set; } = "";

    /// <summary>风险等级：LOW / MEDIUM / HIGH / CRITICAL。</summary>
    public string RiskLevel { get; set; } = "";

    /// <summary>处理建议。</summary>
    public List<string> Suggestions { get; set; } = [];
}
