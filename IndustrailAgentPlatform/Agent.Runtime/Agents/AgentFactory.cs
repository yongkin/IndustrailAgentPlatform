using Agent.Core.Agents;
using Agent.Core.Llm;
using Agent.Core.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Agent.Runtime.Agents;

/// <summary>
/// Agent 工厂：按 <see cref="AgentDefinition"/> 创建相互隔离的运行实例（<see cref="AgentInstance"/>）。
/// 每个实例通过独立的依赖注入作用域解析 ILLMClient 与 IToolExecutor，
/// 并把定义中的 Model / SystemPrompt / Tools 真正注入实例，再完成初始化（Created → Ready）。
/// </summary>
public sealed class AgentFactory : IAgentFactory
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AgentFactory> _logger;

    /// <summary>初始化工厂。</summary>
    public AgentFactory(
        IServiceScopeFactory scopeFactory,
        ILogger<AgentFactory> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// 按定义创建 Agent 运行实例并完成初始化。
    /// 每次调用都会在独立的依赖注入作用域内解析新的 ILLMClient 并创建空对话上下文，
    /// 实例上的配置与消息不会影响其他实例，也不会修改传入的定义；实例释放时一并释放该作用域。
    /// </summary>
    /// <param name="definition">Agent 定义。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>已完成初始化的运行实例（状态为 Ready）。</returns>
    /// <exception cref="ArgumentException">定义校验失败（Id/Name 为空或 MaxToolRounds 为负数）。</exception>
    /// <exception cref="InvalidOperationException">定义引用了未注册的工具名。</exception>
    public async Task<IAgent> CreateAsync(AgentDefinition definition, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ValidateDefinition(definition);

        // 实例级作用域：实例生命周期内共享该作用域解析的对象，实例释放时统一释放。
        var scope = _scopeFactory.CreateAsyncScope();
        try
        {
            var llmClient = scope.ServiceProvider.GetRequiredService<ILLMClient>();
            var toolExecutor = scope.ServiceProvider.GetRequiredService<IToolExecutor>();
            var tools = ResolveTools(definition, toolExecutor);

            var instance = new AgentInstance(definition, llmClient, toolExecutor, tools, scope);
            await instance.InitializeAsync(cancellationToken).ConfigureAwait(false);

            _logger.LogDebug(
                "已创建 Agent 实例：定义={DefinitionId}，实例={InstanceId}，模型={Model}，工具数={ToolCount}，最大工具轮次={MaxToolRounds}",
                definition.Id,
                instance.Id,
                string.IsNullOrWhiteSpace(definition.Model) ? "(默认)" : definition.Model,
                tools.Count,
                definition.MaxToolRounds);

            return instance;
        }
        catch
        {
            // 创建或初始化失败时释放作用域，避免资源泄漏。
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static void ValidateDefinition(AgentDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(definition.Id))
        {
            throw new ArgumentException("AgentDefinition.Id 不能为空。", nameof(definition));
        }
        if (string.IsNullOrWhiteSpace(definition.Name))
        {
            throw new ArgumentException("AgentDefinition.Name 不能为空。", nameof(definition));
        }
        if (definition.MaxToolRounds < 0)
        {
            throw new ArgumentException("AgentDefinition.MaxToolRounds 不能为负数。", nameof(definition));
        }
    }

    private static IReadOnlyList<ToolDefinition> ResolveTools(
        AgentDefinition definition,
        IToolExecutor toolExecutor)
    {
        var available = toolExecutor.GetDefinitions();
        if (available.Count == 0)
        {
            return [];
        }

        // Tools 为 null 时暴露全部已注册工具。
        if (definition.Tools is null)
        {
            return available;
        }

        // 按定义声明的顺序选取并去重；未知工具名视为定义错误，创建时快速失败。
        var byName = available.ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
        var selected = new List<ToolDefinition>(definition.Tools.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in definition.Tools)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new InvalidOperationException($"Agent {definition.Id} 的 Tools 包含空白工具名。");
            }
            if (!byName.TryGetValue(name, out var toolDefinition))
            {
                throw new InvalidOperationException(
                    $"Agent {definition.Id} 引用了未注册的工具：{name}。已注册工具：{string.Join("、", available.Select(item => item.Name))}。");
            }
            if (seen.Add(toolDefinition.Name))
            {
                selected.Add(toolDefinition);
            }
        }

        return selected;
    }
}
