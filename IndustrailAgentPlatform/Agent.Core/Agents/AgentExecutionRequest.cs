namespace Agent.Core.Agents;

/// <summary>
/// 提交给 <see cref="IAgentRuntime.ExecuteAsync"/> 的执行请求：
/// 同时携带 Agent 定义与本次任务请求，定义与运行实例完全分离。
/// </summary>
public sealed record AgentExecutionRequest
{
    /// <summary>本次执行所使用的 Agent 定义。</summary>
    public required AgentDefinition Definition { get; init; }

    /// <summary>本次任务请求。</summary>
    public required AgentRequest Request { get; init; }
}
