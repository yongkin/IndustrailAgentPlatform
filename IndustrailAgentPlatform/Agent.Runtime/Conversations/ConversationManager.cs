using System.Collections.Concurrent;
using Agent.Core.Conversations;
using Agent.Core.Llm;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Agent.Runtime.Conversations;

/// <summary>
/// 基于内存的会话历史管理：按“用户 + 会话”复合键隔离，线程安全。
/// 同一会话内的对话轮次串行执行（保证上下文一致），不同会话可并行。
/// </summary>
public sealed class ConversationManager : IConversationManager
{
    private readonly ILLMClient _llmClient;
    private readonly ConversationOptions _options;
    private readonly ILogger<ConversationManager> _logger;
    private readonly ConcurrentDictionary<ConversationKey, Session> _sessions = new();

    /// <summary>初始化会话管理器。</summary>
    public ConversationManager(
        ILLMClient llmClient,
        IOptions<ConversationOptions> options,
        ILogger<ConversationManager> logger)
    {
        _llmClient = llmClient ?? throw new ArgumentNullException(nameof(llmClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
    }

    /// <inheritdoc />
    public async Task<ChatReply> SendMessageAsync(
        string userId,
        string sessionId,
        string message,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        var session = GetOrCreate(new ConversationKey(userId, sessionId));
        await session.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            session.Touch();

            var context = BuildContext(session);
            context.Add(ChatMessage.User(message));

            var reply = await _llmClient.SendAsync(context, cancellationToken).ConfigureAwait(false);

            session.Entries.Add(new ConversationMessage
            {
                Role = ChatRoles.User,
                Content = message,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            session.Entries.Add(new ConversationMessage
            {
                Role = ChatRoles.Assistant,
                Content = reply.Content,
                CreatedAt = DateTimeOffset.UtcNow,
                Usage = reply.Usage,
            });
            Trim(session);

            _logger.LogDebug(
                "会话 {SessionId}（用户 {UserId}）完成一轮对话，上下文携带 {ContextCount} 条消息，历史共 {Count} 条",
                sessionId,
                userId,
                context.Count,
                session.Entries.Count);

            return reply;
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationMessage>> GetHistoryAsync(
        string userId,
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        if (!_sessions.TryGetValue(new ConversationKey(userId, sessionId), out var session))
        {
            return [];
        }

        await session.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            session.Touch();
            return session.Entries.ToArray();
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <inheritdoc />
    public bool RemoveSession(string userId, string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        var removed = _sessions.TryRemove(new ConversationKey(userId, sessionId), out _);
        if (removed)
        {
            _logger.LogDebug("已清除会话 {SessionId}（用户 {UserId}）", sessionId, userId);
        }

        return removed;
    }

    private Session GetOrCreate(ConversationKey key)
    {
        if (_sessions.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var created = new Session();
        var session = _sessions.GetOrAdd(key, created);
        if (ReferenceEquals(session, created) && _sessions.Count > _options.MaxSessions)
        {
            EvictLeastRecentlyUsed(key);
        }

        return session;
    }

    private void EvictLeastRecentlyUsed(ConversationKey keep)
    {
        var overflow = _sessions.Count - _options.MaxSessions;
        if (overflow <= 0)
        {
            return;
        }

        // 多取一个是为了抵消 keep 本身可能位于最旧一端的情况。
        foreach (var pair in _sessions.OrderBy(p => p.Value.LastAccessAt).Take(overflow + 1))
        {
            if (pair.Key != keep)
            {
                _sessions.TryRemove(pair.Key, out _);
            }
        }
    }

    private static List<ChatMessage> BuildContext(Session session)
    {
        var messages = new List<ChatMessage>(session.Entries.Count + 1);
        foreach (var entry in session.Entries)
        {
            messages.Add(entry.ToChatMessage());
        }

        // 历史裁剪可能让上下文以 assistant 开头，这样的序列对模型不友好，直接去掉。
        while (messages.Count > 0 && messages[0].Role == ChatRoles.Assistant)
        {
            messages.RemoveAt(0);
        }

        return messages;
    }

    private void Trim(Session session)
    {
        var overflow = session.Entries.Count - _options.MaxHistoryMessages;
        if (overflow > 0)
        {
            session.Entries.RemoveRange(0, overflow);
        }
    }

    private readonly record struct ConversationKey(string UserId, string SessionId);

    private sealed class Session
    {
        private long _lastAccessTicks = DateTimeOffset.UtcNow.UtcTicks;

        /// <summary>会话级异步锁：同一会话的轮次串行，避免上下文交错。</summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>历史消息，仅在持有 <see cref="Gate"/> 时读写。</summary>
        public List<ConversationMessage> Entries { get; } = [];

        public DateTimeOffset LastAccessAt => new(Volatile.Read(ref _lastAccessTicks), TimeSpan.Zero);

        public void Touch() => Volatile.Write(ref _lastAccessTicks, DateTimeOffset.UtcNow.UtcTicks);
    }
}
