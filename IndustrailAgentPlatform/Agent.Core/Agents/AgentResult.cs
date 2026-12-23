using Agent.Core.Llm;

namespace Agent.Core.Agents;

/// <summary>
/// Agent 单次任务执行（<see cref="IAgent.ExecuteAsync"/>）的最终结果。
/// </summary>
public record AgentResult
{
    /// <summary>模型最终回复内容（未再请求工具调用的回复）。</summary>
    public required string Content { get; init; }

    /// <summary>实际处理最终回复的模型名称。</summary>
    public required string Model { get; init; }

    /// <summary>结束原因，如 stop、length、content_filter；接口未返回时为 null。</summary>
    public string? FinishReason { get; init; }

    /// <summary>本次执行工具调用的总次数。</summary>
    public required int ToolCallCount { get; init; }

    /// <summary>本次执行发生的工具调用轮次数量。</summary>
    public required int ToolRoundCount { get; init; }

    /// <summary>实例累计 Token 用量（含本次执行产生的全部模型请求）。</summary>
    public required TokenUsage Usage { get; init; }

    /// <summary>本次执行总耗时。</summary>
    public required TimeSpan Duration { get; init; }
}
