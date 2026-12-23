namespace Agent.Core.Agents;

/// <summary>
/// Agent 运行实例抽象：承担单次任务执行（<see cref="ExecuteAsync"/>），
/// 并把执行结果包装为 <see cref="AgentResult"/>。
/// </summary>
public interface IAgent
{
    /// <summary>运行实例唯一标识。</summary>
    string Id { get; }

    /// <summary>实例名称（来自定义）。</summary>
    string Name { get; }

    /// <summary>当前生命周期状态。</summary>
    AgentStatus Status { get; }

    /// <summary>执行一次任务：追加用户输入，完成模型交互与工具调用循环，返回最终结果。</summary>
    Task<AgentResult> ExecuteAsync(AgentRequest request, CancellationToken cancellationToken = default);
}
