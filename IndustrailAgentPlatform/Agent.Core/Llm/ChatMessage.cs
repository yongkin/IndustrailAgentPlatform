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
}

/// <summary>
/// 一条对话消息。
/// </summary>
/// <param name="Role">消息角色，取值见 <see cref="ChatRoles"/>。</param>
/// <param name="Content">消息文本内容。</param>
public sealed record ChatMessage(string Role, string Content)
{
    /// <summary>创建 system 消息。</summary>
    public static ChatMessage System(string content) => new(ChatRoles.System, content);

    /// <summary>创建 user 消息。</summary>
    public static ChatMessage User(string content) => new(ChatRoles.User, content);

    /// <summary>创建 assistant 消息。</summary>
    public static ChatMessage Assistant(string content) => new(ChatRoles.Assistant, content);
}
