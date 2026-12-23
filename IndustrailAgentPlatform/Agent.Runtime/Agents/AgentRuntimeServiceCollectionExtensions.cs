using Agent.Core.Agents;
using Microsoft.Extensions.DependencyInjection;

namespace Agent.Runtime.Agents;

/// <summary>
/// 通用 Agent 运行时的依赖注入注册入口。
/// </summary>
public static class AgentRuntimeServiceCollectionExtensions
{
    /// <summary>
    /// 注册 <see cref="IAgentFactory"/>（<see cref="AgentFactory"/>）与
    /// <see cref="IAgentRuntime"/>（<see cref="AgentRuntime"/>），均为单例。
    /// 需先通过 AddLlmClient 注册 ILLMClient，并注册 IToolExecutor（如 AddDatabaseTools）。
    /// </summary>
    public static IServiceCollection AddAgentRuntime(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IAgentFactory, AgentFactory>();
        services.AddSingleton<IAgentRuntime, AgentRuntime>();

        return services;
    }
}
