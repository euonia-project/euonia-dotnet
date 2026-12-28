using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Nerosoft.Euonia.Bus.Behaviors;
using Nerosoft.Euonia.Bus.Telemetry;
using Nerosoft.Euonia.Pipeline;

namespace Nerosoft.Euonia.Bus;

/// <summary>
/// 发件箱（Outbox）后台调度器，定期扫描发送失败的传输记录并重新投递。
/// </summary>
/// <remarks>
/// 调度器以单例激活，每个轮询周期创建独立作用域并从中解析存储与传输器，自身不捕获 scoped 服务。
/// 依赖 <see cref="System.Threading.Timer"/> 定时轮询 <see cref="IOutboxStore.GetFailedMessages"/>，
/// 使用互斥锁保证同一时刻只有一个扫描周期在运行；同一批失败记录并行重投递。
/// </remarks>
internal sealed class OutboxDispatcher : IDisposable
{
	private static readonly ConcurrentDictionary<Type, MethodInfo> _redeliverMethods = new();

	private readonly IServiceProvider _provider;
	private readonly IOutboxStore? _storeOverride;
	private readonly IDeadLetterStore? _deadLetterStoreOverride;
	private readonly OutboxOptions _options;
	private readonly ILogger _logger;
	private readonly MessageExecutionEnvironment _execution;
	private readonly IServiceProviderIsService? _serviceProbe;

	/// <summary>
	/// 本调度器正在重投递的记录；回收遗留 Pending 时必须跳过，避免重复发送仍在进行的记录。
	/// </summary>
	private readonly ConcurrentDictionary<(string MessageId, string Transport), byte> _inFlight = new();

	private Timer? _timer;
	private int _running;

	/// <summary>
	/// 初始化 <see cref="OutboxDispatcher"/> 类的新实例。
	/// </summary>
	/// <param name="provider">宿主容器，用于创建轮询与重投递作用域。</param>
	/// <param name="options">消息总线配置选项。</param>
	/// <param name="loggerFactory">日志工厂。</param>
	public OutboxDispatcher(IServiceProvider provider, IOptions<MessageBusOptions> options, ILoggerFactory loggerFactory)
		: this(provider, options?.Value?.Outbox ?? new OutboxOptions(), loggerFactory?.CreateLogger<OutboxDispatcher>(), null, null)
	{
	}

	/// <summary>
	/// 使用显式存储创建调度器的测试/直接构造入口。
	/// </summary>
	internal OutboxDispatcher(IServiceProvider provider, IOutboxStore store, OutboxOptions options, IDeadLetterStore? deadLetterStore = null, ILogger? logger = null)
		: this(provider, options ?? new OutboxOptions(), logger ?? provider.GetService<ILoggerFactory>()?.CreateLogger<OutboxDispatcher>(), store, deadLetterStore)
	{
	}

	private OutboxDispatcher(IServiceProvider provider, OutboxOptions options, ILogger? logger, IOutboxStore? storeOverride, IDeadLetterStore? deadLetterStoreOverride)
	{
		_provider = provider;
		_options = options;
		_logger = logger ?? NullLogger.Instance;
		_storeOverride = storeOverride;
		_deadLetterStoreOverride = deadLetterStoreOverride;
		_execution = new MessageExecutionEnvironment(provider, logger);
		_serviceProbe = provider.GetService<IServiceProviderIsService>();
	}

	/// <summary>
	/// 启动轮询定时器。无法确定发件箱存储注册时不执行任何操作。
	/// </summary>
	public void Start()
	{
		if (_storeOverride == null && _serviceProbe != null && !_serviceProbe.IsService(typeof(IOutboxStore)))
		{
			return;
		}

		var interval = _options.PollingInterval > TimeSpan.Zero ? _options.PollingInterval : TimeSpan.FromSeconds(60);
		_timer = new Timer(OnTimerTick, null, interval, interval);
	}

	private void OnTimerTick(object? state)
	{
		// 互斥由 RetryAllAsync 自身保证：直接调用与定时器调用不会并发扫描同一批记录。
		BackgroundExecution.Run(RetryAllAsync);
	}

	/// <summary>
	/// 重试所有发送失败的传输记录。
	/// </summary>
	public async Task RetryAllAsync()
	{
		if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
		{
			return;
		}

		IServiceScope? scope = null;
		IOutboxStore? store = null;

		try
		{
			scope = _provider.CreateScope();
			store = _storeOverride ?? scope.ServiceProvider.GetService<IOutboxStore>();
			if (store == null)
			{
				return;
			}

			var deadLetterStore = _deadLetterStoreOverride ?? scope.ServiceProvider.GetService<IDeadLetterStore>();

			// 每轮顺带按保留策略清理已终结的旧条目，避免内存实现无界增长。
			CleanupExpired(store);

			// 回收本进程启动前遗留的 Pending 记录：它们对应的分发流程已不存在，
			// 不回收就会永远停留在 Pending（既不重试也不清理）。
			ReclaimAbandonedPending(store);

			var items = store.GetFailedMessages();
			if (items == null || items.Count == 0)
			{
				return;
			}

			var tasks = new List<Task>(items.Count);
			foreach (var item in items)
			{
				var entry = store.GetAndCache(item.MessageId);
				if (entry == null)
				{
					continue;
				}

				if (!CanRetry(item))
				{
					DeadLetter(store, deadLetterStore, entry, item);
					continue;
				}

				tasks.Add(RedeliverSafeAsync(entry, item));
			}

			if (tasks.Count > 0)
			{
				await Task.WhenAll(tasks);
			}
		}
		catch (Exception exception)
		{
			_logger?.LogError(exception, "Outbox retry failed: {Error}", exception.Message);
		}
		finally
		{
			Interlocked.Exchange(ref _running, 0);

			try
			{
				store?.ClearCache();
				scope?.Dispose();
			}
			catch (Exception exception)
			{
				_logger?.LogWarning(exception, "Failed to release the outbox retry scope.");
			}
		}
	}

	private async Task RedeliverSafeAsync(OutboxEntry entry, OutboxTransport item)
	{
		BusTelemetry.OutboxRetries.Add(1, new TagList { { "messaging.destination.name", item.Name } });

		var key = (item.MessageId, item.Name);
		if (!_inFlight.TryAdd(key, 0))
		{
			return;
		}

		try
		{
			var envelope = Check.EnsureNotNull(entry.Content, () => new InvalidOperationException(Resources.IDS_OUTBOX_ENTRY_CONTENT_MISSING));
			await RedeliverAsync(envelope, item.Name);
		}
		catch (Exception exception)
		{
			_logger?.LogWarning(exception, "Failed to redeliver outbox message {MessageId} on transport {Transport}.", item.MessageId, item.Name);
		}
		finally
		{
			_inFlight.TryRemove(key, out _);
		}
	}

	/// <summary>
	/// 将长时间停留在 Pending 的传输记录标记为失败，使其重新进入正常重试流程。
	/// </summary>
	/// <remarks>
	/// 使用「相对当前时间」的宽限期而不是「相对进程启动时间」：这样崩溃前最后几分钟写入的记录
	/// 会在宽限期结束后被回收，不会像旧实现那样永久滞留；同时也不会误判本进程内正在等待
	/// 延迟分发的记录。
	/// </remarks>
	private void ReclaimAbandonedPending(IOutboxStore store)
	{
		var cutoff = _options.PendingReclaimGracePeriod > TimeSpan.Zero
			             ? DateTime.Now - _options.PendingReclaimGracePeriod
			             : DateTime.Now;
		var pending = store.GetPendingMessages(cutoff);
		if (pending == null || pending.Count == 0)
		{
			return;
		}

		foreach (var item in pending)
		{
			// 仍在进行中的重投递不能被当作“遗留 Pending”回收并再次发送。
			if (_inFlight.ContainsKey((item.MessageId, item.Name)))
			{
				continue;
			}

			store.MarkAsFailed(item.MessageId, item.Name, "Pending dispatch was abandoned before the dispatcher started; reclaimed for retry.");
			_logger?.LogWarning("Reclaimed abandoned pending outbox message {MessageId} on transport {Transport}.", item.MessageId, item.Name);
		}
	}

	private bool CanRetry(OutboxTransport item)
	{
		return _options.MaxRetryAttempts <= 0 || item.RetryAttempts <= _options.MaxRetryAttempts;
	}

	/// <summary>
	/// 按 <see cref="OutboxOptions.RetentionPeriod"/> 清理已终结的旧条目。
	/// </summary>
	/// <remarks>
	/// 清理失败不应影响本轮重投递，因此仅记录警告。
	/// </remarks>
	private void CleanupExpired(IOutboxStore store)
	{
		if (store == null || _options.RetentionPeriod <= TimeSpan.Zero)
		{
			return;
		}

		try
		{
			store.Cleanup(DateTime.Now - _options.RetentionPeriod);
		}
		catch (Exception exception)
		{
			_logger?.LogWarning(exception, "Failed to clean up expired outbox entries.");
		}
	}

	/// <summary>
	/// 将重试次数耗尽的传输记录转入死信：标记为 <see cref="OutboxTransportStatus.DeadLettered"/>
	/// （从而被 <see cref="IOutboxStore.GetFailedMessages"/> 排除，不再被每轮轮询重复扫描），
	/// 并在已注册死信存储时写入一条死信记录。
	/// </summary>
	private void DeadLetter(IOutboxStore store, IDeadLetterStore? deadLetterStore, OutboxEntry entry, OutboxTransport item)
	{
		// 必须经存储接口持久化终态：item 只是 GetFailedMessages 返回的快照，
		// 直接调用 item.MarkAsDeadLettered 在持久化实现中不会落库，记录会每轮被重复扫描。
		store.MarkAsDeadLettered(entry.MessageId, item.Name, item.Error ?? string.Empty);
		BusTelemetry.OutboxDeadLettered.Add(1, new TagList { { "messaging.channel", entry.Channel }, { "messaging.destination.name", item.Name } });

		if (deadLetterStore == null)
		{
			_logger?.LogWarning("Outbox message {MessageId} on transport {Transport} has exceeded the maximum retry attempts ({Attempts}) and will be skipped. Register an IDeadLetterStore (e.g. services.AddInMemoryDeadLetters()) to capture dead letters.", item.MessageId, item.Name, item.RetryAttempts);
			return;
		}

		deadLetterStore.Add(new DeadLetterEntry
		{
			MessageId = entry.MessageId,
			Channel = entry.Channel,
			MessageType = entry.MessageType,
			Content = entry.Content,
			Source = DeadLetterSource.Outbox,
			Target = item.Name,
			Error = item.Error,
			RetryAttempts = item.RetryAttempts,
		});

		_logger?.LogWarning("Outbox message {MessageId} on transport {Transport} has exceeded the maximum retry attempts ({Attempts}) and was moved to the dead letter store.", item.MessageId, item.Name, item.RetryAttempts);
	}

	private Task RedeliverAsync(IMessageEnvelope envelope, string transportName)
	{
		var payloadType = EnvelopeTypeResolver.GetMessageType(envelope);
		var method = _redeliverMethods.GetOrAdd(payloadType, type => Check.EnsureNotNull(typeof(OutboxDispatcher).GetMethod(nameof(RedeliverCoreAsync), BindingFlags.Instance | BindingFlags.NonPublic), () => new MissingMethodException(nameof(RedeliverCoreAsync))).MakeGenericMethod(type));
		return method.Invoke(this, [envelope, transportName]) is Task task ? task : throw new InvalidOperationException(Resources.IDS_OUTBOX_REDELIVER_TASK_REQUIRED);
	}

	private Task RedeliverCoreAsync<TMessage>(IMessageEnvelope envelope, string transportName)
	{
		return _execution.RunAsync(
			MessageExecutionDescriptor.OutboxDispatch,
			null,
			async provider =>
			{
				var pipeline = provider.GetRequiredService<IPipeline<IMessageEnvelope<TMessage>, Unit>>();
				pipeline.Use(typeof(OutgoingLoggingBehavior<TMessage, Unit>), transportName, _logger);
				pipeline.Use(typeof(OutgoingOutboxBehavior<TMessage, Unit>), transportName);
				pipeline.UseOf(envelope.Payload.GetType(), true);

				var transport = Check.EnsureNotNull(provider.GetKeyedService<ITransporter>(transportName), () => new MessageTransportException(string.Format(Resources.IDS_TRANSPORT_NOT_REGISTERED, transportName)));
				await pipeline.RunAsync((IMessageEnvelope<TMessage>)envelope, async message =>
				{
					// 重投递失败必须向上传播，否则发件箱会把该传输记录标记为成功并停止重试。
					await transport.PublishAsync(message, CancellationToken.None).ConfigureAwait(false);
					return Unit.Value;
				}).ConfigureAwait(false);
			});
	}

	/// <inheritdoc/>
	public void Dispose()
	{
		_timer?.Dispose();
		_timer = null;
	}
}
