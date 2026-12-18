using Agent.Core.Llm;

namespace Agent.Core.Conversations;

/// <summary>
/// 会话历史管理：按“用户 + 会话”隔离保存多轮对话，并在调用大模型时携带历史上下文。
/// </summary>
public interface IConversationManager
{
    /// <summary>
    /// 发送一条用户消息：自动携带该会话的历史上下文调用大模型，
    /// 成功后把本轮问答追加到历史；失败时不写入，避免污染上下文。
    /// </summary>
    /// <param name="userId">用户标识。不同用户即使使用相同 sessionId 也完全隔离。</param>
    /// <param name="sessionId">会话标识。同一用户的不同会话互不影响。</param>
    /// <param name="message">用户消息内容。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <exception cref="LlmException">大模型调用失败，异常详情见子类型。</exception>
    Task<ChatReply> SendMessageAsync(string userId, string sessionId, string message, CancellationToken cancellationToken = default);

    /// <summary>获取指定会话的历史消息快照；会话不存在时返回空列表。</summary>
    Task<IReadOnlyList<ConversationMessage>> GetHistoryAsync(string userId, string sessionId, CancellationToken cancellationToken = default);

    /// <summary>清除指定会话的全部历史；返回是否实际移除了会话。</summary>
    bool RemoveSession(string userId, string sessionId);
}
