namespace Agent.Core.Agents;

/// <summary>
/// 交给 Agent 实例执行的任务请求。
/// </summary>
public sealed record AgentRequest
{
    /// <summary>任务输入文本（用户消息 / 待分析内容）。不能为空。</summary>
    public required string Input { get; init; }
}
