namespace Agent.Core.Agents;

/// <summary>
/// Agent 运行时抽象：按定义创建实例、执行任务并回收实例。
/// Runtime 不直接依赖具体业务模块，业务 Agent 通过它执行任务。
/// </summary>
public interface IAgentRuntime
{
    /// <summary>
    /// 按请求中的定义创建 Agent 实例并执行一次任务，执行结束后释放实例。
    /// </summary>
    /// <param name="request">执行请求（包含定义与任务输入）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>执行结果。</returns>
    Task<AgentExecutionResult> ExecuteAsync(AgentExecutionRequest request, CancellationToken cancellationToken = default);
}
