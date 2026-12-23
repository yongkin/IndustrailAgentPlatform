using Agent.Core.Agents;
using Microsoft.Extensions.Logging;

namespace Agent.Runtime.Agents;

/// <summary>
/// 通用 Agent 运行时：按定义创建实例、执行任务并在结束后回收实例。
/// 仅依赖 Agent.Core 提供的抽象（<see cref="IAgentFactory"/>、<see cref="IAgent"/>、<see cref="AgentDefinition"/>），
/// 不直接依赖任何具体业务模块。
/// </summary>
public sealed class AgentRuntime : IAgentRuntime
{
    private readonly IAgentFactory _agentFactory;
    private readonly ILogger<AgentRuntime> _logger;

    /// <summary>初始化运行时。</summary>
    public AgentRuntime(IAgentFactory agentFactory, ILogger<AgentRuntime> logger)
    {
        _agentFactory = agentFactory ?? throw new ArgumentNullException(nameof(agentFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<AgentExecutionResult> ExecuteAsync(
        AgentExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Definition);
        ArgumentNullException.ThrowIfNull(request.Request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Request.Input, nameof(request));

        var definition = request.Definition;

        // 每次执行按定义创建独立的运行实例（已完成初始化，状态 Ready）。
        var agent = await _agentFactory.CreateAsync(definition, cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await agent.ExecuteAsync(request.Request, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation(
                "Agent 运行完成：定义={DefinitionId}，实例={InstanceId}，工具调用 {ToolCalls} 次（{ToolRounds} 轮），输入 {InputTokens} tokens，输出 {OutputTokens} tokens，耗时 {ElapsedMs}ms",
                definition.Id,
                agent.Id,
                result.ToolCallCount,
                result.ToolRoundCount,
                result.Usage.InputTokens,
                result.Usage.OutputTokens,
                (long)result.Duration.TotalMilliseconds);

            return new AgentExecutionResult
            {
                AgentId = definition.Id,
                InstanceId = agent.Id,
                Status = agent.Status,
                Content = result.Content,
                Model = result.Model,
                FinishReason = result.FinishReason,
                ToolCallCount = result.ToolCallCount,
                ToolRoundCount = result.ToolRoundCount,
                Usage = result.Usage,
                Duration = result.Duration,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(
                ex,
                "Agent 运行失败：定义={DefinitionId}，实例={InstanceId}，状态={Status}",
                definition.Id,
                agent.Id,
                agent.Status);
            throw;
        }
        finally
        {
            // 实例生命周期独立于任务生命周期，任务结束后释放本次执行创建的实例及其作用域。
            if (agent is IAsyncDisposable disposable)
            {
                await disposable.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
