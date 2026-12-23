namespace Agent.Core.Agents;

/// <summary>
/// Agent 生命周期状态。
/// </summary>
public enum AgentStatus
{
    /// <summary>已创建，尚未初始化。</summary>
    Created,

    /// <summary>初始化中（加载配置、提示词、工具等）。</summary>
    Initializing,

    /// <summary>就绪，可接收并执行任务。</summary>
    Ready,

    /// <summary>运行中，正在执行任务。</summary>
    Running,

    /// <summary>已挂起（被停止或执行被取消）。</summary>
    Suspended,

    /// <summary>已完成全部工作。</summary>
    Completed,

    /// <summary>失败（初始化或执行过程出错）。</summary>
    Failed,

    /// <summary>已释放，不可再使用。</summary>
    Disposed,
}
