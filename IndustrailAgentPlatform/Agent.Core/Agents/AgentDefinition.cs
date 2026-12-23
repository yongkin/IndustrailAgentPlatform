namespace Agent.Core.Agents;

/// <summary>
/// Agent 定义（不可变配置）：描述一个 Agent 的身份、模型、系统提示词、可用工具与执行约束。
/// 定义与运行实例分离：同一份定义可以通过 <see cref="IAgentFactory"/> 创建多个互相隔离的运行实例。
/// </summary>
public sealed record AgentDefinition
{
    /// <summary>Agent 唯一标识（如 fault-analysis），用于日志与定位。</summary>
    public required string Id { get; init; }

    /// <summary>Agent 显示名称。</summary>
    public required string Name { get; init; }

    /// <summary>Agent 用途描述，仅用于说明与展示。</summary>
    public string? Description { get; init; }

    /// <summary>
    /// 模型名称（如 deepseek-chat）；为 null 或空白时使用大模型客户端配置中的默认模型。
    /// </summary>
    public string? Model { get; init; }

    /// <summary>System Prompt；为 null 或空白时不向模型发送 system 消息。</summary>
    public string SystemPrompt { get; init; } = string.Empty;

    /// <summary>
    /// 允许使用的工具名称集合：
    /// null 表示使用工具执行器中全部已注册工具；
    /// 空集合表示不启用任何工具；否则仅暴露名称匹配的工具（忽略大小写）。
    /// </summary>
    public IReadOnlyList<string>? Tools { get; init; }

    /// <summary>单次执行允许的最大工具调用轮次，默认 5；为 0 时模型一旦请求工具即视为超出上限。</summary>
    public int MaxToolRounds { get; init; } = 5;
}
