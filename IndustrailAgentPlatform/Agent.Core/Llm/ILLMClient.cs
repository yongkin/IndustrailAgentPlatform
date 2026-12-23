namespace Agent.Core.Llm;

/// <summary>
/// 大模型客户端抽象：发送用户消息并接收模型回复。
/// </summary>
public interface ILLMClient
{
    /// <summary>
    /// 模型名称。设置后覆盖客户端配置中的默认模型；为 null 或空白时使用默认模型。
    /// </summary>
    string? Model { get; set; }

    /// <summary>
    /// System Prompt。设置后每次请求都作为 system 消息发送；为 null 或空白时不发送。
    /// </summary>
    string? SystemPrompt { get; set; }

    /// <summary>
    /// 暴露给大模型的工具列表。设置后请求携带 tools 字段，模型可返回 tool_calls 请求调用工具；
    /// 为 null 或空集合时不发送 tools 字段（不启用工具调用）。
    /// </summary>
    IReadOnlyList<ToolDefinition>? Tools { get; set; }

    /// <summary>当前客户端实例累计的 Token 用量（仅统计成功调用）。</summary>
    TokenUsage TotalUsage { get; }

    /// <summary>
    /// 发送一条用户消息并返回模型回复。
    /// </summary>
    /// <exception cref="LlmException">调用失败，异常详情见子类型。</exception>
    Task<ChatReply> SendAsync(string userMessage, CancellationToken cancellationToken = default);

    /// <summary>
    /// 发送一组完整的对话消息并返回模型回复。
    /// 调用方自行维护会话上下文，适合多轮对话场景。
    /// </summary>
    /// <exception cref="LlmException">调用失败，异常详情见子类型。</exception>
    Task<ChatReply> SendAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default);
}
