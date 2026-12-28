using System.Net.Sockets;
using Apache.NMS;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Threading;
using Polly;

namespace Nerosoft.Euonia.Bus.ActiveMq;

/// <summary>
/// <see cref="IPersistentConnection"/> 的默认实现。
/// </summary>
internal class DefaultPersistentConnection : DisposableObject, IPersistentConnection
{
	/// <summary>
	/// 用于同步连接操作的异步锁。
	/// </summary>
	private readonly AsyncLock _mutex = new();

	/// <summary>
	/// ActiveMQ 连接工厂，用于创建实际的连接实例。
	/// </summary>
	private readonly IConnectionFactory _factory;

	/// <summary>
	/// 日志记录器实例。
	/// </summary>
	private readonly ILogger<DefaultPersistentConnection> _logger;

	/// <summary>
	/// 连接失败时的最大重试次数。
	/// </summary>
	private readonly int _retryCount;

	/// <summary>
	/// 当前的 ActiveMQ 连接实例。
	/// </summary>
	private IConnection? _connection;

	/// <summary>
	/// 是否已经成功建立过连接；用于区分首次连接与重连。
	/// </summary>
	private bool _hasConnected;

	/// <summary>
	/// 底层连接重新建立后触发，接收者据此重建会话与消费者。
	/// </summary>
	public event EventHandler? Reconnected;

	/// <summary>
	/// 初始化 <see cref="DefaultPersistentConnection"/> 类的新实例。
	/// </summary>
	/// <param name="factory">ActiveMQ 连接工厂实例。</param>
	/// <param name="logger">日志记录器工厂实例。</param>
	/// <param name="options">ActiveMQ 总线选项实例。</param>
	public DefaultPersistentConnection(IConnectionFactory factory, ILoggerFactory logger, IOptions<ActiveMqBusOptions> options)
	{
		_factory = factory;
		_logger = logger.CreateLogger<DefaultPersistentConnection>();
		_retryCount = options.Value.MaxFailureRetries;
	}

	/// <summary>
	/// 获取或设置一个值，指示当前实例是否已被释放。
	/// </summary>
	private bool IsDisposed { get; set; }

	/// <summary>
	/// 释放由 <see cref="DefaultPersistentConnection"/> 占用的资源。
	/// </summary>
	/// <param name="disposing">指示是否为显式释放；当前实现中两种取值执行相同的清理逻辑。</param>
	protected override void Dispose(bool disposing)
	{
		if (IsDisposed)
		{
			return;
		}

		IsDisposed = true;

		try
		{
			if (_connection == null)
			{
				return;
			}

			_connection.ConnectionInterruptedListener -= OnConnectionInterruptedAsync;
			_connection.ExceptionListener -= OnConnectionExceptionAsync;
			_connection.Dispose();
			// 必须置空：否则 TryConnectAsync 会跳过重建（??= 失效）并对已释放的连接调用
			// StartAsync，使 CreateSessionAsync 的等待循环永不终止。
			_connection = null;
		}
		catch (IOException exception)
		{
			_logger.LogCritical(exception, "{Message}", exception.Message);
		}
	}

	/// <summary>
	/// 获取一个值，指示当前 ActiveMQ 连接是否已建立且处于活动状态。
	/// </summary>
	public bool IsConnected => _connection is { IsStarted: true } && !_interrupted && !IsDisposed;

	/// <summary>
	/// 连接中断标志。
	/// </summary>
	private volatile bool _interrupted;

	/// <summary>
	/// 尝试建立 ActiveMQ 持久连接。
	/// </summary>
	public async Task TryConnectAsync()
	{
		using (await _mutex.LockAsync())
		{
			if (IsConnected)
			{
				return;
			}

			if (_connection != null)
			{
				try
				{
					_connection.ConnectionInterruptedListener -= OnConnectionInterruptedAsync;
					_connection.ExceptionListener -= OnConnectionExceptionAsync;
					_connection.Dispose();
				}
				catch (Exception exception)
				{
					_logger.LogDebug(exception, "Failed to dispose the interrupted ActiveMQ connection.");
				}

				_connection = null;
			}

			_interrupted = false;
			_logger.LogInformation("ActiveMQ Client is trying to connect");

			var policy = Policy.Handle<SocketException>()
			                   .Or<Exception>()
			                   .WaitAndRetryAsync(_retryCount, retryAttempt => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt)), (ex, time) =>
			                   {
				                   _logger.LogWarning(ex, "ActiveMQ Client could not connect after {TimeOut}s ({ExceptionMessage})", $"{time.TotalSeconds:n1}", ex.Message);
			                   });

			_connection = await policy.ExecuteAsync(async () =>
			{
				var connection = await _factory.CreateConnectionAsync();
				await connection.StartAsync();
				return connection;
			});

			if (IsConnected && _connection is { } connection)
			{
				connection.ConnectionInterruptedListener += OnConnectionInterruptedAsync;
				connection.ExceptionListener += OnConnectionExceptionAsync;

				_logger.LogInformation("ActiveMQ Client acquired a persistent connection to '{HostName}' and is subscribed to failure events", connection.ClientId);

				if (_hasConnected)
				{
					Reconnected?.Invoke(this, EventArgs.Empty);
				}

				_hasConnected = true;
			}
			else
			{
				_logger.LogCritical("FATAL ERROR: ActiveMQ connections could not be created and opened");
			}
		}
	}

	/// <summary>
	/// 处理连接异常事件。
	/// </summary>
	/// <param name="exception">发生的异常。</param>
	private void OnConnectionExceptionAsync(Exception exception)
	{
		_interrupted = true;
		_logger.LogError(exception, "ActiveMQ connection exception occurred: {Message}", exception.Message);
		_ = ReconnectAsync();
	}

	/// <summary>
	/// 处理连接中断事件，异步重建连接。
	/// </summary>
	private void OnConnectionInterruptedAsync()
	{
		if (IsDisposed)
		{
			return;
		}

		_interrupted = true;

		// 不能在 NMS 回调线程上同步等待异步重连；后台执行并记录失败。
		_ = ReconnectAsync();
	}

	private async Task ReconnectAsync()
	{
		try
		{
			await TryConnectAsync();
		}
		catch (Exception exception)
		{
			_logger.LogError(exception, "ActiveMQ reconnection failed: {Message}", exception.Message);
		}
	}

	/// <summary>
	/// 在持久连接上创建一个新的 ActiveMQ 会话。
	/// </summary>
	/// <returns>表示异步操作的任务，包含创建的 <see cref="ISession"/> 实例。</returns>
	/// <exception cref="ObjectDisposedException">当连接对象已被释放时抛出。</exception>
	/// <remarks>
	/// 已释放的连接不可能再变为已连接状态：若在此处继续循环等待，
	/// <see cref="TryConnectAsync"/> 会对已释放的连接反复调用 <c>StartAsync</c>，循环无延迟且永不终止。
	/// </remarks>
	public async Task<ISession> CreateSessionAsync()
	{
		while (!IsConnected)
		{
			ObjectDisposedException.ThrowIf(IsDisposed, this);
			await TryConnectAsync();
		}

		return await Check.EnsureNotNull(_connection, () => new InvalidOperationException(Resources.IDS_CONNECTION_NOT_INITIALIZED)).CreateSessionAsync(AcknowledgementMode.ClientAcknowledge);
	}
}