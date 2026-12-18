using Agent.Core.Llm;

namespace Agent.Core.FaultAnalysis;

/// <summary>
/// 设备故障分析 Agent：根据设备报警信息生成结构化故障分析报告。
/// </summary>
public interface IFaultAnalysisAgent
{
    /// <summary>分析一条设备报警，返回结构化故障分析结果。</summary>
    /// <exception cref="ArgumentException">输入为空或超出长度限制。</exception>
    /// <exception cref="LlmException">大模型调用失败，或返回内容不符合 JSON 契约。</exception>
    Task<FaultAnalysisResult> AnalyzeAsync(FaultAnalysisInput input, CancellationToken cancellationToken = default);
}
