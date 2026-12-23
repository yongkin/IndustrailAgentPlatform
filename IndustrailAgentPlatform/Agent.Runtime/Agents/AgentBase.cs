using Agent.Core.Agents;

namespace Agent.Runtime.Agents;

/// <summary>
/// Agent 生命周期基类：通过信号量串行化状态流转，保证并发调用下的状态一致性。
/// <para>
/// 状态流转：<br/>
/// 初始化：Created → Initializing → OnInitializeAsync → Ready（异常 → Failed）<br/>
/// 启动：Ready / Suspended → Running → OnStartAsync → Ready（取消 → Suspended，异常 → Failed）<br/>
/// 停止：Running → Suspended<br/>
/// 任务执行：Ready / Suspended → Running → 执行体 → Ready（取消 → Suspended，异常 → Failed）<br/>
/// 释放：任意状态 → Disposed（幂等）
/// </para>
/// </summary>
public abstract class AgentBase : IAgentLifecycle
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _disposed;

    /// <inheritdoc />
    public AgentStatus Status { get; protected set; } = AgentStatus.Created;

    /// <summary>是否已释放。</summary>
    protected bool IsDisposed => Volatile.Read(ref _disposed) == 1;

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (Status != AgentStatus.Created)
            {
                throw new InvalidOperationException($"状态不允许初始化：{Status}（仅 Created 可初始化）。");
            }

            Status = AgentStatus.Initializing;
            try
            {
                await OnInitializeAsync(cancellationToken).ConfigureAwait(false);
                Status = AgentStatus.Ready;
            }
            catch
            {
                Status = AgentStatus.Failed;
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (Status is not (AgentStatus.Ready or AgentStatus.Suspended))
            {
                throw new InvalidOperationException($"状态不允许启动：{Status}（仅 Ready 或 Suspended 可启动）。");
            }

            Status = AgentStatus.Running;
            try
            {
                await OnStartAsync(cancellationToken).ConfigureAwait(false);
                Status = AgentStatus.Ready;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Status = AgentStatus.Suspended;
                throw;
            }
            catch
            {
                Status = AgentStatus.Failed;
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (Status == AgentStatus.Running)
            {
                Status = AgentStatus.Suspended;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 在 Running 状态下执行任务体：仅 Ready / Suspended 可执行，
    /// 正常结束回到 Ready，调用方取消进入 Suspended，异常进入 Failed。
    /// 执行期间持有状态锁，保证同一实例不会并发执行任务。
    /// </summary>
    protected async Task<T> ExecuteInRunningStateAsync<T>(
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (Status is not (AgentStatus.Ready or AgentStatus.Suspended))
            {
                throw new InvalidOperationException($"状态不允许执行任务：{Status}（仅 Ready 或 Suspended 可执行）。");
            }

            Status = AgentStatus.Running;
            try
            {
                var result = await action(cancellationToken).ConfigureAwait(false);
                Status = AgentStatus.Ready;
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Status = AgentStatus.Suspended;
                throw;
            }
            catch
            {
                Status = AgentStatus.Failed;
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>初始化逻辑（由派生类实现）。</summary>
    protected abstract Task OnInitializeAsync(CancellationToken cancellationToken);

    /// <summary>启动逻辑（由派生类实现）。</summary>
    protected abstract Task OnStartAsync(CancellationToken cancellationToken);

    /// <summary>释放派生类持有的资源（基类状态锁释放后调用）。</summary>
    protected virtual ValueTask DisposeCoreAsync() => ValueTask.CompletedTask;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                Status = AgentStatus.Disposed;
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            // 先释放派生类资源，再释放状态锁，避免在途调用访问已释放资源。
            try
            {
                await DisposeCoreAsync().ConfigureAwait(false);
            }
            finally
            {
                _gate.Dispose();
            }
        }

        GC.SuppressFinalize(this);
    }

    private void ThrowIfDisposed()
    {
        if (IsDisposed)
        {
            throw new ObjectDisposedException(GetType().FullName);
        }
    }
}
