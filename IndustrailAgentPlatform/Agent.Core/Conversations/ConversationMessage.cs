using Agent.Core.Llm;

namespace Agent.Core.Conversations;

/// <summary>
/// 会话历史中的一条消息，记录角色、内容、写入时间以及助手回复的 Token 用量。
/// </summary>
public sealed record ConversationMessage
{
    /// <summary>消息角色，取值见 <see cref="ChatRoles"/>。</summary>
    public required string Role { get; init; }

    /// <summary>消息文本内容。</summary>
    public required string Content { get; init; }

    /// <summary>消息写入历史的时间。</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>该条消息对应的 Token 用量（仅助手回复有值）。</summary>
    public TokenUsage? Usage { get; init; }

    /// <summary>转换为发送给大模型的消息。</summary>
    public ChatMessage ToChatMessage() => new(Role, Content);
}
