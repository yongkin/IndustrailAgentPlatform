namespace Agent.Core.Llm;

/// <summary>
/// 对话角色常量，与 OpenAI Chat Completions 协议取值保持一致。
/// </summary>
public static class ChatRoles
{
    /// <summary>系统提示词角色。</summary>
    public const string System = "system";

    /// <summary>用户消息角色。</summary>
    public const string User = "user";

    /// <summary>模型回复角色。</summary>
    public const string Assistant = "assistant";

    /// <summary>工具结果消息角色（对应 OpenAI 协议的 tool 角色）。</summary>
    public const string Tool = "tool";
}

/// <summary>
/// 一条对话消息。
/// </summary>
/// <param name="Role">消息角色，取值见 <see cref="ChatRoles"/>。</param>
/// <param name="Content">消息文本内容。</param>
public sealed record ChatMessage(string Role, string Content)
{
    /// <summary>
    /// 模型请求调用的工具列表（仅 assistant 消息使用）；非空时表示模型要求执行工具。
    /// </summary>
    public IReadOnlyList<ToolCall>? ToolCalls { get; init; }

    /// <summary>
    /// 对应的工具调用 ID（仅 tool 角色消息使用），与 <see cref="ToolCall.Id"/> 一致。
    /// </summary>
    public string? ToolCallId { get; init; }

    /// <summary>创建 system 消息。</summary>
    public static ChatMessage System(string content) => new(ChatRoles.System, content);

    /// <summary>创建 user 消息。</summary>
    public static ChatMessage User(string content) => new(ChatRoles.User, content);

    /// <summary>创建 assistant 消息。</summary>
    public static ChatMessage Assistant(string content) => new(ChatRoles.Assistant, content);

    /// <summary>创建携带工具调用请求的 assistant 消息。</summary>
    public static ChatMessage AssistantToolCalls(string content, IReadOnlyList<ToolCall> toolCalls) =>
        new(ChatRoles.Assistant, content) { ToolCalls = toolCalls };

    /// <summary>创建工具执行结果消息，用于把工具输出回传给模型。</summary>
    public static ChatMessage ToolResult(string toolCallId, string content) =>
        new(ChatRoles.Tool, content) { ToolCallId = toolCallId };
}
