namespace Agent.Core.Agents;

/// <summary>
/// <see cref="IAgentRuntime.ExecuteAsync"/> 的执行结果：
/// 在 <see cref="AgentResult"/> 基础上附带本次执行的 Agent 标识、实例标识与执行结束时的状态。
/// </summary>
public sealed record AgentExecutionResult : AgentResult
{
    /// <summary>执行所使用的 Agent 定义标识（<see cref="AgentDefinition.Id"/>）。</summary>
    public required string AgentId { get; init; }

    /// <summary>执行所用的运行实例标识（<see cref="IAgent.Id"/>）。</summary>
    public required string InstanceId { get; init; }

    /// <summary>执行结束时实例的生命周期状态。</summary>
    public required AgentStatus Status { get; init; }
}
