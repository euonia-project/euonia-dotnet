namespace Nerosoft.Euonia.Threading.Redis;

/// <summary>
/// 充当 <see cref="Task.Delay(TimeSpan, CancellationToken)"/> 的包装器，当 <see cref="TimeoutTask"/> 被释放时会自动清理。
/// </summary>
/// <remarks>
/// 结构体可能被复制或 default 初始化：清理状态放在共享的内部对象中，
/// 从而保证 double-dispose / default(TimeoutTask).Dispose() 都是安全的空操作。
/// </remarks>
public readonly struct TimeoutTask : IDisposable
{
    private readonly State? _state;

    /// <summary>
    /// 使用指定的超时值初始化 <see cref="TimeoutTask"/> 的新实例。
    /// </summary>
    /// <param name="timeout">超时值。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public TimeoutTask(TimeoutValue timeout, CancellationToken cancellationToken)
    {
        _state = new State(timeout, cancellationToken);
        Task = _state.Task;
    }

    /// <summary>
    /// 获取底层的 <see cref="Task"/>。
    /// </summary>
    public Task Task { get; } = Task.CompletedTask;

    /// <inheritdoc />
    public void Dispose()
    {
        _state?.Dispose();
    }

    /// <summary>
    /// 共享的清理状态：保证无论结构体被复制多少份，取消与释放都只执行一次。
    /// </summary>
    private sealed class State : IDisposable
    {
        private readonly CancellationTokenSource _cleanupTokenSource;
        private readonly CancellationTokenSource? _linkedTokenSource;
        private int _disposed;

        public State(TimeoutValue timeout, CancellationToken cancellationToken)
        {
            _cleanupTokenSource = new CancellationTokenSource();
            _linkedTokenSource = cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cleanupTokenSource.Token)
                : null;
            Task = Task.Delay(timeout.TimeSpan, _linkedTokenSource?.Token ?? _cleanupTokenSource.Token);
        }

        public Task Task { get; }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                _cleanupTokenSource.Cancel();
            }
            finally
            {
                _linkedTokenSource?.Dispose();
                _cleanupTokenSource.Dispose();
            }
        }
    }
}
