namespace Agent.Runtime.Conversations;

/// <summary>
/// 会话管理参数，对应配置节 "Conversation"。
/// </summary>
public sealed class ConversationOptions
{
    /// <summary>配置节名称。</summary>
    public const string SectionName = "Conversation";

    /// <summary>每次请求最多携带的历史消息数（不含本轮新消息），超出时丢弃最旧的。</summary>
    public int MaxHistoryMessages { get; set; } = 40;

    /// <summary>内存中保留的最大会话数，超出时淘汰最久未使用的会话。</summary>
    public int MaxSessions { get; set; } = 1000;
}
