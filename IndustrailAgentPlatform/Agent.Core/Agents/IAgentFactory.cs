namespace Agent.Core.Agents;

/// <summary>
/// Agent 工厂抽象：按 <see cref="AgentDefinition"/> 创建并初始化运行实例。
/// 同一份定义可创建多个互相隔离的实例。
/// </summary>
public interface IAgentFactory
{
    /// <summary>
    /// 按定义创建 Agent 运行实例并完成初始化（Created → Initializing → Ready）。
    /// </summary>
    /// <param name="definition">Agent 定义。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>初始化完成的运行实例。</returns>
    Task<IAgent> CreateAsync(AgentDefinition definition, CancellationToken cancellationToken = default);
}
