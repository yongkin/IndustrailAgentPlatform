namespace Agent.Core.Agents;

/// <summary>
/// Agent 生命周期抽象：描述 Agent 从创建、初始化、启动、停止到释放的状态流转。
/// Agent 生命周期独立于任务生命周期：Agent 可长期处于 Ready 状态驻留，按需执行任务。
/// </summary>
public interface IAgentLifecycle : IAsyncDisposable
{
    /// <summary>当前生命周期状态。</summary>
    AgentStatus Status { get; }

    /// <summary>初始化：仅 Created 状态可调用，成功后进入 Ready。</summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>启动：Ready 或 Suspended 状态可调用，执行 OnStartAsync 后回到 Ready。</summary>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>停止：Running 状态时转为 Suspended。</summary>
    Task StopAsync(CancellationToken cancellationToken = default);
}
