using System.Diagnostics;
using Agent.Core.Agents;
using Agent.Core.Llm;
using Agent.Core.Tools;

namespace Agent.Runtime.Agents;

/// <summary>
/// Agent 运行实例（由 <see cref="AgentDefinition"/> 通过 <see cref="AgentFactory"/> 创建）：
/// 持有本次运行专属的 <see cref="ILLMClient"/>、工具执行器与对话上下文，
/// 通过继承 <see cref="AgentBase"/> 管理生命周期状态，并实现 <see cref="IAgent.ExecuteAsync"/> 的
/// “模型交互 + 工具调用循环” 执行逻辑。
/// 不同实例之间的模型配置、系统提示词、工具列表、消息历史与 Token 统计互相隔离。
/// </summary>
public sealed class AgentInstance : AgentBase, IAgent
{
    private readonly List<ChatMessage> _messages = [];
    private readonly IToolExecutor _toolExecutor;
    private readonly IReadOnlyList<ToolDefinition> _tools;
    private readonly IAsyncDisposable? _ownedScope;

    /// <summary>初始化运行实例。</summary>
    /// <param name="definition">实例所依据的 Agent 定义（只读共享）。</param>
    /// <param name="llmClient">本实例独占的大模型客户端（Initialize 时按定义注入 Model/SystemPrompt/Tools）。</param>
    /// <param name="toolExecutor">工具执行器（执行模型请求的工具调用）。</param>
    /// <param name="tools">按定义解析后的可用工具定义。</param>
    /// <param name="ownedScope">实例级依赖注入作用域，实例释放时一并释放。</param>
    public AgentInstance(
        AgentDefinition definition,
        ILLMClient llmClient,
        IToolExecutor toolExecutor,
        IReadOnlyList<ToolDefinition>? tools = null,
        IAsyncDisposable? ownedScope = null)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        LlmClient = llmClient ?? throw new ArgumentNullException(nameof(llmClient));
        _toolExecutor = toolExecutor ?? throw new ArgumentNullException(nameof(toolExecutor));
        _tools = tools ?? [];
        _ownedScope = ownedScope;
        Id = Guid.NewGuid().ToString("N");
        CreatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>实例唯一标识。</summary>
    public string Id { get; }

    /// <summary>实例名称（来自定义）。</summary>
    public string Name => Definition.Name;

    /// <summary>实例创建时间（UTC）。</summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>实例所依据的 Agent 定义。</summary>
    public AgentDefinition Definition { get; }

    /// <summary>本实例独占的大模型客户端，配置只作用于该实例。</summary>
    public ILLMClient LlmClient { get; }

    /// <summary>当前对话上下文（只读视图，按追加顺序保存）。</summary>
    public IReadOnlyList<ChatMessage> Messages => _messages;

    /// <summary>本实例累计的 Token 用量。</summary>
    public TokenUsage Usage => LlmClient.TotalUsage;

    /// <summary>在 Running 状态下执行一次任务：追加用户消息、与模型交互并完成工具调用循环。</summary>
    /// <exception cref="LlmResponseException">工具调用轮次超过定义中的上限。</exception>
    public Task<AgentResult> ExecuteAsync(AgentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Input, nameof(request));

        return ExecuteInRunningStateAsync(ct => ExecuteCoreAsync(request.Input, ct), cancellationToken);
    }

    /// <summary>把定义中的 Model / SystemPrompt / Tools 真正注入本实例的 LLM 客户端。</summary>
    protected override Task OnInitializeAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(Definition.Model))
        {
            LlmClient.Model = Definition.Model;
        }

        LlmClient.SystemPrompt = string.IsNullOrWhiteSpace(Definition.SystemPrompt)
            ? null
            : Definition.SystemPrompt;
        LlmClient.Tools = _tools.Count > 0 ? _tools : null;
        return Task.CompletedTask;
    }

    /// <summary>启动逻辑：实例无额外启动动作。</summary>
    protected override Task OnStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>释放实例级依赖作用域。</summary>
    protected override async ValueTask DisposeCoreAsync()
    {
        if (_ownedScope is not null)
        {
            await _ownedScope.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>追加一条用户消息。</summary>
    public void AddUserMessage(string content) => _messages.Add(ChatMessage.User(content));

    /// <summary>追加一条模型回复消息。</summary>
    public void AddAssistantMessage(string content) => _messages.Add(ChatMessage.Assistant(content));

    /// <summary>追加一条携带工具调用请求的模型消息。</summary>
    public void AddAssistantToolCalls(string content, IReadOnlyList<ToolCall> toolCalls) =>
        _messages.Add(ChatMessage.AssistantToolCalls(content, toolCalls));

    /// <summary>追加一条工具执行结果消息。</summary>
    public void AddToolResult(string toolCallId, string content) =>
        _messages.Add(ChatMessage.ToolResult(toolCallId, content));

    /// <summary>清空对话上下文（保留定义、客户端与累计用量）。</summary>
    public void ClearMessages() => _messages.Clear();

    private async Task<AgentResult> ExecuteCoreAsync(string userMessage, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        AddUserMessage(userMessage);

        ChatReply reply;
        var toolRound = 0;
        var toolCallCount = 0;
        while (true)
        {
            reply = await LlmClient.SendAsync(_messages, cancellationToken).ConfigureAwait(false);

            if (reply.ToolCalls is not { Count: > 0 })
            {
                break;
            }

            if (toolRound >= Definition.MaxToolRounds)
            {
                throw new LlmResponseException(
                    $"Agent {Definition.Id} 的工具调用轮次超过上限（{Definition.MaxToolRounds} 轮），无法得到最终回复。");
            }
            toolRound++;

            // 记录 assistant 发起的工具调用，再逐个执行并把结果作为 tool 消息回传。
            AddAssistantToolCalls(reply.Content, reply.ToolCalls);
            foreach (var toolCall in reply.ToolCalls)
            {
                toolCallCount++;
                var output = await _toolExecutor
                    .ExecuteAsync(toolCall.Name, toolCall.Arguments, cancellationToken)
                    .ConfigureAwait(false);
                AddToolResult(toolCall.Id, output);
            }
        }

        if (!string.IsNullOrWhiteSpace(reply.Content))
        {
            AddAssistantMessage(reply.Content);
        }
        stopwatch.Stop();

        return new AgentResult
        {
            Content = reply.Content,
            Model = reply.Model,
            FinishReason = reply.FinishReason,
            ToolCallCount = toolCallCount,
            ToolRoundCount = toolRound,
            Usage = Usage,
            Duration = stopwatch.Elapsed,
        };
    }
}
